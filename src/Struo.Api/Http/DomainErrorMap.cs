using Microsoft.AspNetCore.Http;
using Struo.Application.Security;
using Struo.Domain;
using Struo.Domain.Query;
using Struo.Infrastructure.Persistence;

namespace Struo.Api.Http;

/// <summary>
/// Single source of truth for StruoCMS domain-exception → stable error <c>code</c> mapping,
/// shared by the REST <see cref="StruoExceptionHandler"/> and the GraphQL
/// <c>StruoErrorFilter</c> so the two protocols can never drift. Pure and side-effect free:
/// it never logs (the REST handler owns logging/masking of unmapped exceptions) and it never
/// touches HTTP — callers layer transport concerns on top (REST derives an HTTP status via
/// <see cref="StatusFor"/>; GraphQL stamps the code, message and details; its HTTP status is 200 except for
/// <see cref="ErrorCodes.DatabaseUnavailable"/>, which <c>DatabaseUnavailableResponseFormatter</c> answers 503).
/// </summary>
public static class DomainErrorMap
{
    /// <summary>The masked message of <see cref="ErrorCodes.Internal"/>; it names no detail of the failure.</summary>
    internal const string InternalErrorMessage = "An internal error occurred.";

    /// <summary>
    /// Maps <paramref name="exception"/> to an <c>(code, message)</c> pair using
    /// <see cref="ErrorCodes"/> constants. An unauthenticated <see cref="PermissionDeniedException"/>
    /// yields <see cref="ErrorCodes.Unauthorized"/> (REST semantics govern); an authenticated one
    /// yields <see cref="ErrorCodes.Forbidden"/>. A <see cref="StruoDomainException"/> (a fork's own error)
    /// is matched first and surfaces its own code and message. Mapped domain exceptions surface their
    /// client-safe <see cref="System.Exception.Message"/> verbatim. Five cases carry a fixed message
    /// instead. Four because the exception's own text names internals:
    /// <see cref="SearchUnavailableException"/> (<see cref="SearchUnavailableMessage"/>, the provider
    /// host), a database unique-key violation (<see cref="UniqueViolationMessage"/>, the
    /// constraint, index or column), a database deadlock victim (<see cref="DeadlockMessage"/>) and a database
    /// that cannot serve the request (<see cref="DatabaseUnavailableMessage"/>, the database host). The
    /// fifth is Kestrel's <c>BadHttpRequestException</c>: its 413, an over-limit request body, maps
    /// to <see cref="ErrorCodes.PayloadTooLarge"/> with a fixed text, and any other 4xx (a request body that
    /// timed out or that the server rejected) maps to <see cref="ErrorCodes.BadUserInput"/> with
    /// <see cref="JsonBodyLimitMiddleware.UnreadableBodyMessage"/>; one whose status is not 4xx is not mapped.
    /// Any other unmapped type collapses to <see cref="ErrorCodes.Internal"/> with a masked generic message
    /// (no internal detail leaked); logging of that case is the caller's responsibility.
    /// </summary>
    public static (string Code, string Message) Map(Exception exception, bool authenticated) =>
        exception switch
        {
            StruoDomainException domain => (domain.Code, domain.Message),
            PermissionDeniedException when !authenticated => (ErrorCodes.Unauthorized, exception.Message),
            PermissionDeniedException => (ErrorCodes.Forbidden, exception.Message),
            CollectionNotFoundException => (ErrorCodes.NotFound, exception.Message),
            FileBlobNotFoundException => (ErrorCodes.NotFound, exception.Message),
            ConcurrencyConflictException => (ErrorCodes.VersionConflict, exception.Message),
            InvalidVersionException => (ErrorCodes.InvalidVersion, exception.Message),
            LastSuperAdminException => (ErrorCodes.LastSuperAdmin, exception.Message),
            ConflictException => (ErrorCodes.Conflict, exception.Message),
            RelationConflictException => (ErrorCodes.Conflict, exception.Message),
            QueryException => (ErrorCodes.BadUserInput, exception.Message),
            PayloadTooLargeException => (ErrorCodes.PayloadTooLarge, exception.Message),
            BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge } =>
                (ErrorCodes.PayloadTooLarge, JsonBodyLimitMiddleware.TooLargeMessage),
            BadHttpRequestException rejected when HttpStatusClass.IsClientError(rejected.StatusCode) =>
                (ErrorCodes.BadUserInput, JsonBodyLimitMiddleware.UnreadableBodyMessage),
            SessionRevocationFailedException => (ErrorCodes.SessionRevocationFailed, exception.Message),
            SearchUnavailableException => (ErrorCodes.SearchUnavailable, SearchUnavailableMessage),
            _ when IsUniqueViolation(exception) => (ErrorCodes.Conflict, UniqueViolationMessage),
            _ when IsDeadlockVictim(exception) => (ErrorCodes.Conflict, DeadlockMessage),
            _ when IsDatabaseUnavailable(exception) => (ErrorCodes.DatabaseUnavailable, DatabaseUnavailableMessage),
            _ => (ErrorCodes.Internal, InternalErrorMessage),
        };

    /// <summary>
    /// The field-level details a <see cref="QueryException"/> carries, or the limit a
    /// <see cref="PayloadTooLargeException"/> names, or null when <paramref name="exception"/> has none.
    /// Shared by REST (<c>error.details</c>) and GraphQL (the <c>details</c> error extension).
    /// </summary>
    public static IReadOnlyList<ValidationDetail>? DetailsFor(Exception exception) => exception switch
    {
        QueryException { Details: { Count: > 0 } details } =>
            details.Select(d => new ValidationDetail(d.Field, d.Message, d.Locale, Kind: d.Kind)).ToList(),
        PayloadTooLargeException { Field: { } field, MaxBytes: { } maxBytes } =>
            [new ValidationDetail(field, exception.Message, null, maxBytes)],
        _ => null,
    };

    /// <summary>
    /// Fixed client-facing message for <see cref="ErrorCodes.SearchUnavailable"/>. Never the
    /// exception's own <see cref="System.Exception.Message"/>, which may name an internal provider
    /// host — that detail only ever reaches the Warning-level server log.
    /// </summary>
    public const string SearchUnavailableMessage = "Search is temporarily unavailable.";

    /// <summary>
    /// Fixed client-facing message for <see cref="ErrorCodes.DatabaseUnavailable"/>. Never the exception's own
    /// message or its inner exception's, which may name the database host.
    /// </summary>
    public const string DatabaseUnavailableMessage = "The database is temporarily unavailable.";

    /// <summary>
    /// True when <paramref name="exception"/> shows the database to be unavailable: a
    /// <see cref="DatabaseUnavailableException"/>, or a provider exception in its chain that
    /// <see cref="DatabaseUnavailable.IsMatch"/> recognises. Asked after <see cref="IsUniqueViolation"/> and
    /// <see cref="IsDeadlockVictim"/>, which a transient provider exception can also satisfy.
    /// </summary>
    public static bool IsDatabaseUnavailable(Exception exception) => DatabaseUnavailable.IsMatch(exception);

    /// <summary>True when <paramref name="exception"/> is a database duplicate-key violation.</summary>
    public static bool IsUniqueViolation(Exception exception) => UniqueViolation.IsMatch(exception);

    /// <summary>
    /// Fixed client-facing message for a database unique-key violation. Never the provider's own
    /// message, which names the constraint, index or column.
    /// </summary>
    public const string UniqueViolationMessage = "A record with the same unique value already exists.";

    /// <summary>
    /// True when the database ended <paramref name="exception"/>'s transaction as a deadlock victim (or, on
    /// MariaDB, because a record changed since it was read). Inside a write transaction nothing was
    /// written; work done after the commit follows a write that is already applied.
    /// </summary>
    public static bool IsDeadlockVictim(Exception exception) => DeadlockVictim.IsMatch(exception);

    /// <summary>
    /// Fixed client-facing message for a request that lost a database deadlock. Never the provider's own
    /// message, which names internals.
    /// </summary>
    public const string DeadlockMessage = "The request lost a database deadlock.";

    /// <summary>
    /// REST-only: the HTTP status for <paramref name="exception"/>. A <see cref="StruoDomainException"/>
    /// carries its own status, so does a Kestrel 4xx <c>BadHttpRequestException</c>; any other exception
    /// takes the status of its mapped <paramref name="code"/>.
    /// </summary>
    public static int StatusFor(Exception exception, string code) => exception switch
    {
        StruoDomainException domain => domain.Status,
        BadHttpRequestException rejected when HttpStatusClass.IsClientError(rejected.StatusCode) =>
            rejected.StatusCode,
        _ => StatusFor(code),
    };

    /// <summary>
    /// REST-only: derives the HTTP status for a mapped <paramref name="code"/>. Co-located with the
    /// exception→code map so all code/status knowledge lives in one place (the inverse direction,
    /// status→code, stays in <see cref="ErrorCodes.ForStatus"/> and is unaffected).
    /// </summary>
    public static int StatusFor(string code) => code switch
    {
        ErrorCodes.Unauthorized => StatusCodes.Status401Unauthorized,
        ErrorCodes.Forbidden => StatusCodes.Status403Forbidden,
        ErrorCodes.NotFound => StatusCodes.Status404NotFound,
        ErrorCodes.Conflict => StatusCodes.Status409Conflict,
        ErrorCodes.VersionConflict => StatusCodes.Status409Conflict,
        ErrorCodes.LastSuperAdmin => StatusCodes.Status409Conflict,
        ErrorCodes.BadUserInput => StatusCodes.Status400BadRequest,
        ErrorCodes.InvalidVersion => StatusCodes.Status400BadRequest,
        ErrorCodes.Validation => StatusCodes.Status400BadRequest,
        ErrorCodes.PayloadTooLarge => StatusCodes.Status413PayloadTooLarge,
        ErrorCodes.SearchUnavailable => StatusCodes.Status503ServiceUnavailable,
        ErrorCodes.DatabaseUnavailable => StatusCodes.Status503ServiceUnavailable,
        _ => StatusCodes.Status500InternalServerError,
    };
}
