using Struo.Api.Auth;
using Struo.Application.Configuration;

namespace Struo.Api.Hosting;

/// <summary>
/// Production startup warnings for a project that still carries the template's identity: one when the
/// effective <c>DataProtection:ApplicationName</c> is the template's default project name, one when the
/// host assembly's user-secrets id is the template's. Both are shared with every other project that kept
/// them. The values compared are passed in, and only key names and the template's own defaults are logged.
/// </summary>
public static class TemplateIdentityWarnings
{
    private const string NameKey = "DataProtection:ApplicationName";

    public static void Log(string applicationName, string? userSecretsId, IHostEnvironment env, ILogger logger)
    {
        if (!env.IsProduction()) return;

        if (string.Equals(applicationName, ProjectIdentity.DefaultName, StringComparison.Ordinal))
        {
            logger.LogWarning(
                "{Key} is the template's default project name, so this project shares its data-protection " +
                "application name with every other project that kept it, and, with Redis:ConnectionString " +
                "set, the key ring under the Redis key {RingKey}. {WayOut}",
                NameKey, DataProtectionWiring.RedisKeyRingKey, WayOut);
        }

        if (string.Equals(userSecretsId?.Trim(), TemplateIdentity.StoreId, StringComparison.OrdinalIgnoreCase))
        {
            logger.LogWarning(
                "The host assembly carries the template's user-secrets id, so this project shares its identity " +
                "(the data-protection application name and, with Redis:ConnectionString set, the key ring under " +
                "the Redis key {RingKey}) with every other project that kept it. {WayOut}",
                DataProtectionWiring.RedisKeyRingKey, WayOut);
        }
    }

    private static string WayOut { get; } =
        "Run ./struo project:init <Name>, or set " + NameKey + " (environment variable " +
        ConfigurationPlaceholders.EnvironmentVariable(NameKey) + ").";
}
