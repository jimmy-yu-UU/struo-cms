using System.Globalization;
using Microsoft.Extensions.Options;
using Struo.Application.Configuration;

namespace Struo.Api.Auth;

/// <summary>Config-bound <c>Struo:Cors</c> settings.</summary>
public sealed class StruoCorsOptions
{
    public const string SectionName = "Struo:Cors";

    public string[] AllowedOrigins { get; set; } = [];
}

/// <summary>Fails startup for a <c>Struo:Cors:AllowedOrigins</c> entry that is not an explicit origin:
/// <c>http://</c> or <c>https://</c>, a host and an optional port. The policy allows credentials, so a
/// bare <c>*</c> would make the first request throw; a wildcard subdomain, a path, a query, a user name
/// or a port written other than as the plain digits of a non-default port matches no browser origin. A message names the key, never the value.</summary>
public sealed class CorsOriginsValidator : IValidateOptions<StruoCorsOptions>
{
    private static readonly char[] NotInAnOrigin = ['/', '?', '#', '@', '\\'];

    public ValidateOptionsResult Validate(string? name, StruoCorsOptions options)
    {
        List<string> failures = [];
        for (var i = 0; i < options.AllowedOrigins.Length; i++)
        {
            var key = $"{StruoCorsOptions.SectionName}:AllowedOrigins:{i}";
            var problem = Problem(options.AllowedOrigins[i]);
            if (problem is not null)
                failures.Add($"{key} {problem}; set it, for example with the " +
                             $"environment variable {ConfigurationPlaceholders.EnvironmentVariable(key)}.");
        }
        return failures.Count > 0 ? ValidateOptionsResult.Fail(failures) : ValidateOptionsResult.Success;
    }

    private static string? Problem(string? origin)
    {
        if (origin?.Trim() == "*")
            return "is a bare '*', which cannot be combined with the credentials this API allows; " +
                   "list each origin explicitly, such as https://admin.example.com";
        if (string.IsNullOrWhiteSpace(origin))
            return "is empty; use an origin such as https://admin.example.com";
        if (origin.Contains('*'))
            return "contains a wildcard, which is not supported; list each origin explicitly, " +
                   "such as https://admin.example.com";

        var schemeEnd = origin.IndexOf("://", StringComparison.Ordinal);
        var hasScheme = schemeEnd > 0
            && (origin.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                || origin.StartsWith("https://", StringComparison.OrdinalIgnoreCase));
        var authority = hasScheme ? origin[(schemeEnd + 3)..] : "";
        var isOrigin = hasScheme
            && authority.IndexOfAny(NotInAnOrigin) < 0
            && !authority.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))
            && Uri.TryCreate(origin, UriKind.Absolute, out var uri)
            && uri.Host.Length > 0;
        if (isOrigin && Uri.TryCreate(origin, UriKind.Absolute, out var parsed) && PortProblem(authority, parsed) is { } portProblem)
            return portProblem;
        return isOrigin
            ? null
            : "must be an origin: http:// or https://, a host and an optional port, with no path, query, " +
              "fragment or user name, such as https://admin.example.com";
    }

    // A browser omits the default port from an Origin header and writes any other port as plain digits, so
    // the configured text must do the same: the port text is whatever follows the last ':' after any ']'.
    private static string? PortProblem(string authority, Uri parsed)
    {
        var colon = authority.LastIndexOf(':');
        if (colon < 0 || colon < authority.LastIndexOf(']')) return null;

        var portText = authority[(colon + 1)..];
        if (portText != parsed.Port.ToString(CultureInfo.InvariantCulture) || portText.Length == 0)
            return "has a port that is empty or not written as plain digits (no leading zeros); " +
                   "write it as a number such as https://admin.example.com:8443";
        return parsed.IsDefaultPort
            ? $"carries the default port {parsed.Port} of its scheme; a browser omits the default port from an " +
              "Origin header, so omit it here as well"
            : null;
    }
}
