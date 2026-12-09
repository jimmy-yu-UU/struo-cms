using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using Struo.Application.Configuration;

namespace Struo.Application.Security;

/// <summary>Startup validation of <see cref="OidcOptions"/>. A disabled provider is never checked, so a
/// placeholder entry can stay in the file. Messages name the offending <c>Oidc:Providers:{id}</c> key.
/// <paramref name="allowsPlainHttp"/> decides whether an Authority that is not https may be used (none: never).</summary>
public sealed class OidcOptionsValidator(Func<string, bool>? allowsPlainHttp = null) : IValidateOptions<OidcOptions>
{
    private static readonly Regex ProviderIdRegex =
        new(OidcOptions.ProviderIdPattern, RegexOptions.Compiled, TimeSpan.FromMilliseconds(100));

    public ValidateOptionsResult Validate(string? name, OidcOptions options)
    {
        var failures = new List<string>();
        foreach (var (id, provider) in options.Providers)
        {
            if (!ProviderIdRegex.IsMatch(id))
                failures.Add($"Oidc:Providers:'{id}' is not a valid provider id; use lowercase letters, digits and hyphens");
            if (provider.Enabled) ValidateEnabled(id, provider, failures);
        }
        ValidateUniqueCallbackPaths(options, failures);
        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private void ValidateEnabled(string id, OidcProviderOptions p, List<string> failures)
    {
        var key = $"Oidc:Providers:{id}";
        var required = new[]
        {
            (Key: "DisplayName", Value: p.DisplayName), (Key: "Authority", Value: p.Authority),
            (Key: "ClientId", Value: p.ClientId), (Key: "ClientSecret", Value: p.ClientSecret)
        };
        var missing = required.Where(f => string.IsNullOrWhiteSpace(f.Value)).Select(f => f.Key).ToList();
        if (missing.Count > 0)
            failures.Add($"{key} is enabled and requires {string.Join(", ", missing)}");

        // A non-blank AllowedTenantId counts as a tenant pin, so a placeholder there passes every other
        // check and then rejects each sign-in.
        var placeholderChecked = required.Append((Key: "AllowedTenantId", Value: p.AllowedTenantId));
        foreach (var fieldKey in placeholderChecked.Where(f => ConfigurationPlaceholders.ContainsPlaceholder(f.Value)).Select(f => f.Key))
            failures.Add($"{key}:{fieldKey} is still a shipped placeholder " +
                         $"({ConfigurationPlaceholders.Value} or {ConfigurationPlaceholders.TenantId}); " +
                         $"set a real value, for example with the environment variable " +
                         ConfigurationPlaceholders.EnvironmentVariable($"{key}:{fieldKey}"));

        ValidatePins(key, p, failures);

        // The discovery document and the tokens come from this URL, so it must be reached over TLS.
        if (!string.IsNullOrWhiteSpace(p.Authority) && !ConfigurationPlaceholders.ContainsPlaceholder(p.Authority)
            && !IsAbsoluteHttps(p.Authority) && allowsPlainHttp?.Invoke(p.Authority!) != true)
            failures.Add($"{key}:Authority must be an absolute https URL (http is accepted only in the Development " +
                         $"environment for a loopback host such as localhost); set it, for example with the " +
                         $"environment variable {ConfigurationPlaceholders.EnvironmentVariable($"{key}:Authority")}");

        if (!string.IsNullOrWhiteSpace(p.CallbackPath) && !p.CallbackPath.StartsWith('/'))
            failures.Add($"{key}:CallbackPath must start with '/'");

        if (p.IsUnpinnedMultiTenant())
            failures.Add($"{key}:Authority is multi-tenant (common, organizations or consumers); " +
                         $"set {key}:AllowedTenantId or {key}:AllowedEmailDomains, or use a single-tenant Authority");

        if (p.IsUnpinnedGoogle())
            failures.Add($"{key}:Authority is Google, where any Google account can sign in and get a new account; " +
                         $"set {key}:AllowedEmailDomains");

        if (!p.HasValidPrompt())
            failures.Add($"{key}:Prompt must be empty or space-separated values from: " +
                         string.Join(", ", OidcProviderOptions.AllowedPromptValues));
    }

    private static void ValidatePins(string key, OidcProviderOptions p, List<string> failures)
    {
        // The sign-in checks treat any non-empty tenant id and any listed domain as a pin, so a blank one
        // would refuse every sign-in.
        if (p.AllowedTenantId is { Length: > 0 } && string.IsNullOrWhiteSpace(p.AllowedTenantId))
            failures.Add($"{key}:AllowedTenantId is blank; remove it or set a tenant id, for example with the " +
                         $"environment variable {ConfigurationPlaceholders.EnvironmentVariable($"{key}:AllowedTenantId")}");
        // The sign-in compares a pin to the whole domain or tenant id as written, so an entry with
        // surrounding white space, an '@' or a wildcard can never match.
        if (!string.IsNullOrWhiteSpace(p.AllowedTenantId) && p.AllowedTenantId != p.AllowedTenantId.Trim())
            failures.Add($"{key}:AllowedTenantId has leading or trailing white space, which never matches a " +
                         $"tenant id; remove it, for example with the environment variable " +
                         ConfigurationPlaceholders.EnvironmentVariable($"{key}:AllowedTenantId"));
        for (var i = 0; i < p.AllowedEmailDomains.Length; i++)
        {
            var entryKey = $"{key}:AllowedEmailDomains:{i}";
            var entry = p.AllowedEmailDomains[i];
            var envHint = ConfigurationPlaceholders.EnvironmentVariable(entryKey);
            if (string.IsNullOrWhiteSpace(entry))
                failures.Add($"{entryKey} is empty or blank; remove the entry or set a domain, " +
                             $"for example with the environment variable {envHint}");
            else if (DomainEntryProblem(entry) is { } problem)
                failures.Add($"{entryKey} {problem}; set a bare domain such as example.com, " +
                             $"for example with the environment variable {envHint}");
        }
    }

    private static bool IsAbsoluteHttps(string authority) =>
        Uri.TryCreate(authority, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;

    // What makes a non-blank domain entry unable to match; null when it is usable.
    private static string? DomainEntryProblem(string entry)
    {
        if (entry != entry.Trim())
            return "has leading or trailing white space";
        if (entry.Any(char.IsWhiteSpace))
            return "contains white space";
        if (entry.Contains('@'))
            return "contains '@'";
        if (entry.Contains('*'))
            return "contains '*', and wildcards are not supported";
        return null;
    }

    // The callback and signed-out callback path of every enabled provider are served
    // by the one handler that owns the path, so no two may coincide.
    private static void ValidateUniqueCallbackPaths(OidcOptions options, List<string> failures)
    {
        var groups = options.EnabledProviders()
            .SelectMany(p => new[]
            {
                (p.Id, Path: p.Options.EffectiveCallbackPath(p.Id)),
                (p.Id, Path: OidcProviderOptions.SignedOutCallbackPathFor(p.Id)),
            })
            .GroupBy(x => x.Path.TrimEnd('/'), StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1);
        foreach (var g in groups)
            failures.Add($"Oidc providers {string.Join(", ", g.Select(x => x.Id).Distinct())} share the path " +
                         $"'{g.Key}'; give each its own Oidc:Providers:<id>:CallbackPath");
    }
}
