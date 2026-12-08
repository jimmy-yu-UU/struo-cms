using Struo.Api.Auth;
using Struo.Application.Configuration;

namespace Struo.Api.Hosting;

/// <summary>
/// Production startup warnings for a project that still carries the template's identity: one when the
/// effective <c>DataProtection:ApplicationName</c> is the template's default project name, one when the
/// host assembly's user-secrets id is the template's. The name is shared by the data-protection keys of every
/// project that kept it; the id is shared by their Development user-secrets stores. The values compared are
/// passed in, and only key names and the template's own defaults are logged.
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
                "The host assembly carries the template's user-secrets id, so in Development this project reads " +
                "the same user-secrets store as every other project that kept it. Run {Command} to give the " +
                "project its own id.",
                InitCommand);
        }
    }

    private const string InitCommand = "./struo project:init <Name>";

    private static string WayOut { get; } =
        "Run " + InitCommand + ", or set " + NameKey + " (environment variable " +
        ConfigurationPlaceholders.EnvironmentVariable(NameKey) + ").";
}
