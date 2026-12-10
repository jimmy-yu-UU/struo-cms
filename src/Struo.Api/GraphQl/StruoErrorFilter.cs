// src/Struo.Api/GraphQl/StruoErrorFilter.cs
using HotChocolate;
using HotChocolate.Execution;
using HotChocolate.Language;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Struo.Api.Http;
using Struo.Domain;

namespace Struo.Api.GraphQl;

/// <summary>
/// Maps StruoCMS domain exceptions to GraphQL errors carrying a stable <c>code</c> extension.
/// The exception→code decision is delegated to the shared <see cref="DomainErrorMap"/> — the same
/// single source the REST <see cref="StruoExceptionHandler"/> uses — so the two protocols can never
/// drift (notably: an unauthenticated <c>PermissionDeniedException</c> is <c>UNAUTHORIZED</c> on
/// both). GraphQL stamps the code and message, plus <c>extensions.details</c> when the exception
/// carries them; it does not carry an HTTP status (the HTTP status of a response whose errors carry
/// <c>DATABASE_UNAVAILABLE</c> is set by <see cref="DatabaseUnavailableResponseFormatter"/>, every other
/// one is unchanged). A request the
/// parser rejects as malformed is <c>BAD_USER_INPUT</c> with the parser's message. Unmapped
/// exceptions are masked and logged server-side.
/// </summary>
public sealed class StruoErrorFilter(
    ILogger<StruoErrorFilter> logger,
    IHttpContextAccessor httpContextAccessor) : IErrorFilter
{
    public IError OnError(IError error)
    {
        var mapped = MapError(error);
        return RequestTraceId.For(httpContextAccessor.HttpContext) is { } traceId
            ? mapped.SetExtension("traceId", traceId)
            : mapped;
    }

    private IError MapError(IError error)
    {
        var exception = error.Exception;
        if (exception is null)
        {
            // Parse and variable errors carry no exception to map; a number the framework refused to
            // coerce is the one kind that still gets a stable code.
            return NumberCoercionError.Classify(error, null) is { } mismatch
                ? error.WithMessage(mismatch.Message).WithCode(mismatch.Code)
                : error;
        }

        // The request parser rejects a malformed request before any resolver runs, so its error has no path;
        // the same exception type raised inside a resolver keeps the masked internal error.
        if (exception is InvalidGraphQLRequestException && error.Path is null)
            return error.WithMessage(exception.Message).WithCode(Http.ErrorCodes.BadUserInput).WithException(null!);

        // No HttpContext (non-HTTP execution, e.g. the in-process request executor) or an absent
        // ClaimsPrincipal ⇒ unauthenticated, mirroring the REST handler's authenticated bit.
        var authenticated = httpContextAccessor.HttpContext?.User.Identity?.IsAuthenticated == true;
        var (code, message) = DomainErrorMap.Map(exception, authenticated);

        // A fork's own error is a client error by construction; its code may equal one the branches below
        // key on, so the type decides before the code does.
        if (exception is StruoDomainException)
            return error.WithMessage(message).WithCode(code);

        if (NumberCoercionError.Classify(error, exception) is { } coercion)
            return error.WithMessage(coercion.Message).WithCode(coercion.Code).WithException(null!);

        if (code == Http.ErrorCodes.Internal)
        {
            logger.LogError(exception, "Unhandled GraphQL resolver exception");
            return error
                .WithMessage(message)
                .WithCode(code)
                .WithException(null!); // IError has no RemoveException() in the installed HotChocolate version
        }

        if (code == Http.ErrorCodes.DatabaseUnavailable)
        {
            logger.LogWarning(exception, "The database is unavailable");
            RequestLogLevel.MarkUnavailable(httpContextAccessor.HttpContext);
            return error.WithMessage(message).WithCode(code).WithException(null!);
        }

        if (code == Http.ErrorCodes.SearchUnavailable)
        {
            logger.LogWarning(exception, "Search provider unavailable");
            RequestLogLevel.MarkUnavailable(httpContextAccessor.HttpContext);
            return error.WithMessage(message).WithCode(code).WithException(null!);
        }

        if (code == Http.ErrorCodes.Conflict && DomainErrorMap.IsUniqueViolation(exception))
        {
            logger.LogWarning(exception, "Unique constraint violation");
            return error.WithMessage(message).WithCode(code).WithException(null!);
        }

        if (code == Http.ErrorCodes.Conflict && DomainErrorMap.IsDeadlockVictim(exception))
        {
            logger.LogWarning(exception, "The request lost a database deadlock");
            return error.WithMessage(message).WithCode(code).WithException(null!);
        }

        var coded = error.WithMessage(message).WithCode(code);
        var details = DomainErrorMap.DetailsFor(exception);
        return details is null
            ? coded
            : coded.SetExtension("details", details.Select(ToExtension).ToList());
    }

    private static Dictionary<string, object?> ToExtension(ValidationDetail d)
    {
        var item = new Dictionary<string, object?> { ["field"] = d.Field, ["message"] = d.Message };
        if (d.Locale is not null) item["locale"] = d.Locale;
        if (d.MaxBytes is not null) item["maxBytes"] = d.MaxBytes;
        if (d.Kind is not null) item["kind"] = d.Kind;
        return item;
    }
}
