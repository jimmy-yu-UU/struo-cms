using System.Globalization;
using Microsoft.AspNetCore.Http;

namespace Struo.Api.Http;

/// <summary>The <c>Retry-After</c> header of a 503 <c>DATABASE_UNAVAILABLE</c> response, on REST and on GraphQL.</summary>
internal static class RetryAfter
{
    internal static void Set(HttpResponse response, int seconds) =>
        response.Headers.RetryAfter = Format(seconds);

    internal static string Format(int seconds) => seconds.ToString(CultureInfo.InvariantCulture);
}
