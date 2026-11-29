using System.Net;
using HotChocolate.AspNetCore;
using HotChocolate.AspNetCore.Formatters;
using HotChocolate.Execution;
using Microsoft.AspNetCore.Http;
using Struo.Api.Http;

namespace Struo.Api.GraphQl;

/// <summary>
/// The HTTP response formatter of <c>/graphql</c>. A single result whose errors carry
/// <see cref="Struo.Api.Http.ErrorCodes.DatabaseUnavailable"/> is answered 503 with a <c>Retry-After</c> header, also
/// when the result holds partial data; every other result keeps the status HotChocolate proposes, and
/// so does an incremental or a batched response.
/// </summary>
internal sealed class DatabaseUnavailableResponseFormatter(int retryAfterSeconds, ITimeProvider timeProvider)
    : DefaultHttpResponseFormatter(
        indented: false, encoder: null, timeProvider, IncrementalDeliveryFormat.Version_0_2)
{
    protected override HttpStatusCode OnDetermineStatusCode(
        OperationResult result, FormatInfo format, HttpStatusCode? proposedStatusCode) =>
        IsUnavailable(result)
            ? HttpStatusCode.ServiceUnavailable
            : base.OnDetermineStatusCode(result, format, proposedStatusCode);

    protected override void OnWriteResponseHeaders(OperationResult result, FormatInfo format, IHeaderDictionary headers)
    {
        base.OnWriteResponseHeaders(result, format, headers);
        if (IsUnavailable(result))
            headers.RetryAfter = RetryAfter.Format(retryAfterSeconds);
    }

    private static bool IsUnavailable(OperationResult result) =>
        result.Errors.Any(error => error.Code == Struo.Api.Http.ErrorCodes.DatabaseUnavailable);
}
