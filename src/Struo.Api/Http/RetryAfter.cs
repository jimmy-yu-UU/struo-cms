using System.Globalization;
using Microsoft.AspNetCore.Http;

namespace Struo.Api.Http;

/// <summary>Writes the <c>Retry-After</c> header of a 503 <c>DATABASE_UNAVAILABLE</c> response.</summary>
internal static class RetryAfter
{
    internal static void Set(HttpResponse response, int seconds) =>
        response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
}
