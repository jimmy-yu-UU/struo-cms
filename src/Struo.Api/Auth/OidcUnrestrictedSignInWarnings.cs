using Struo.Application.Configuration;
using Struo.Application.Security;

namespace Struo.Api.Auth;

/// <summary>Warns, once per enabled provider, when sign-in requires no verified email and is pinned to neither
/// a tenant nor an email domain: any account at that identity provider whose address matches a local user
/// signs in as that user. Startup is not blocked, in every environment. Only provider ids and key names are
/// logged, never configured values.</summary>
public static class OidcUnrestrictedSignInWarnings
{
    public static void Log(OidcOptions options, ILogger logger)
    {
        foreach (var (id, provider) in options.EnabledProviders())
        {
            if (!provider.AcceptsUnverifiedUnrestrictedIdentities()) continue;

            var key = $"Oidc:Providers:{id}";
            logger.LogWarning(
                "The OIDC provider {Provider} accepts unverified, unrestricted identities: any account at that " +
                "identity provider with a matching email address can sign in as the local user with that address. " +
                "Close it with {RequireVerified} = true, {Tenant} or {Domains} " +
                "(environment variables {RequireVerifiedEnv}, {TenantEnv}, {DomainsEnv}).",
                id,
                $"{key}:RequireEmailVerified", $"{key}:AllowedTenantId", $"{key}:AllowedEmailDomains",
                ConfigurationPlaceholders.EnvironmentVariable($"{key}:RequireEmailVerified"),
                ConfigurationPlaceholders.EnvironmentVariable($"{key}:AllowedTenantId"),
                // The domains are an array, so the variable that binds names an element.
                ConfigurationPlaceholders.EnvironmentVariable($"{key}:AllowedEmailDomains:0"));
        }
    }
}
