using Microsoft.AspNetCore.Http;
using Serilog.Events;

namespace Struo.Api.Http;

/// <summary>
/// The level of the request summary line. A response that answers a database or a search provider that cannot serve
/// the request with a 503 is a Warning: the exception handler and the GraphQL error filter log that failure once at
/// Warning, and the request itself is not a server fault. Every other request has the rule of Serilog's own default:
/// an Error for an unhandled exception or a status above 499, Information otherwise. The 503 of the readiness probe
/// is not marked and stays an Error.
/// </summary>
internal static class RequestLogLevel
{
    private const string UnavailableKey = "Struo.Api.RequestLogLevel.Unavailable";

    /// <summary>Records that the response of <paramref name="context"/> reports an unavailable database or search provider.</summary>
    internal static void MarkUnavailable(HttpContext? context)
    {
        if (context is not null) context.Items[UnavailableKey] = true;
    }

    internal static LogEventLevel For(HttpContext context, double elapsedMilliseconds, Exception? exception)
    {
        if (exception is not null) return LogEventLevel.Error;
        var status = context.Response.StatusCode;
        if (status == StatusCodes.Status503ServiceUnavailable && context.Items.ContainsKey(UnavailableKey))
            return LogEventLevel.Warning;
        return status > 499 ? LogEventLevel.Error : LogEventLevel.Information;
    }
}
