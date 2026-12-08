// src/Struo.Api/Hosting/StruoCmsStartupChecks.cs
using System.Reflection;
using Microsoft.Extensions.Options;
using SqlSugar;
using Struo.Infrastructure.Migrations;
using Struo.Infrastructure.Persistence;

namespace Struo.Api.Hosting;

/// <summary>The configuration warnings, migration gate and database checks run by <c>UseStruoCmsAsync</c> before the host starts serving.</summary>
internal static class StruoCmsStartupChecks
{
    private const string StartupLoggerCategory = "Struo.Startup";

    internal static async Task RunStruoStartupChecksAsync(this WebApplication app)
    {
        using var scope = app.Services.CreateScope();
        var sp = scope.ServiceProvider;
        // Need only configuration and DI, so they run before anything touches the database. The startup
        // validator runs every ValidateOnStart() registration, so no invalid setting reaches the migration.
        // Why: docs/ai/decisions/options-are-validated-before-the-startup-migration.md
        sp.GetRequiredService<IStartupValidator>().Validate();
        VerifyCustomFileStorage(sp);
        await StruoCmsGraphQlCheck.RunAsync(sp);
        var startupLogger = sp.GetRequiredService<ILoggerFactory>().CreateLogger(StartupLoggerCategory);
        var dbOptions = sp.GetRequiredService<IOptions<Struo.Application.Configuration.DatabaseOptions>>().Value;
        RemovedDatabaseKeyWarnings.Log(
            app.Configuration, startupLogger);
        var collections = sp.GetRequiredService<Struo.Application.Metadata.IMetadataProvider>().GetCollections();
        RequiredFieldAdminWarnings.Log(
            collections,
            sp.GetRequiredService<Struo.Application.Metadata.IEntityRegistry>(),
            sp.GetRequiredService<Struo.Application.Metadata.IM2MDescriptorSource>(),
            startupLogger);
        Struo.Api.Auth.OidcLegacyKeyWarnings.Log(
            app.Configuration, startupLogger);
        Struo.Api.Auth.OidcDomainOnlyPinWarnings.Log(
            sp.GetRequiredService<IOptions<Struo.Application.Security.OidcOptions>>().Value, startupLogger);
        Struo.Api.Auth.OidcUnrestrictedSignInWarnings.Log(
            sp.GetRequiredService<IOptions<Struo.Application.Security.OidcOptions>>().Value, startupLogger);
        Struo.Api.Auth.AuthWiring.WarnIfSessionsAreInMemory(
            app.Configuration, app.Environment, startupLogger);
        Struo.Api.Auth.DataProtectionWarnings.Log(
            app.Configuration, app.Environment, startupLogger);
        Struo.Api.Auth.RedisTlsWarnings.Log(
            app.Configuration, app.Environment, startupLogger);
        TemplateIdentityWarnings.Log(
            sp.GetRequiredService<IOptions<Struo.Application.Configuration.StruoDataProtectionOptions>>().Value.ApplicationName,
            Assembly.GetEntryAssembly()
                ?.GetCustomAttribute<Microsoft.Extensions.Configuration.UserSecrets.UserSecretsIdAttribute>()?.UserSecretsId,
            app.Environment, startupLogger);
        S3EndpointWarnings.Log(
            sp.GetRequiredService<Struo.Application.Files.FileStorageOptions>(), app.Environment, startupLogger);
        Struo.Infrastructure.Persistence.DatabaseTlsWarnings.Log(
            dbOptions.DbType, dbOptions.ConnectionString, app.Environment, startupLogger);
        var host = new MigrationHost(
            MigrationHostOptions.FromServices(sp, includeSeed: dbOptions.MigrateOnStartup),
            sp.GetRequiredService<ILoggerFactory>());

        await StartupMigrationGate.RunAsync(
            sp.GetRequiredService<ISqlSugarClient>(),
            host,
            dbOptions,
            app.Environment.IsDevelopment(),
            sp.GetRequiredService<Struo.Application.Metadata.IEntityTypeCollector>().CollectForInitTables(),
            sp.GetRequiredService<ILoggerFactory>().CreateLogger("Struo.Migrations"),
            CancellationToken.None);

        await Struo.Infrastructure.Persistence.SqlServerIsolationCheck.WarnIfSnapshotIsolationIsOffAsync(
            sp.GetRequiredService<ISqlSugarClient>(), dbOptions.DbType,
            startupLogger);

        await Struo.Api.Auth.DefaultAdminAccountWarnings.LogAsync(
            sp.GetRequiredService<ISqlSugarClient>(), app.Environment, startupLogger);

        StartImageCacheMaintenance(sp, startupLogger);
    }

    // Removes cache files of the earlier layout, stale temp files and empty cache directories. File work
    // only, so it runs in the background and never delays serving; a failure is logged and the host
    // carries on.
    private static void StartImageCacheMaintenance(IServiceProvider sp, ILogger logger)
    {
        if (sp.GetRequiredService<Struo.Application.Files.IImageVariantCache>()
            is not Struo.Infrastructure.Files.DiskImageVariantCache cache) return;
        _ = Task.Run(() =>
        {
            try
            {
                cache.RunMaintenance();
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Image variant cache upkeep failed.");
            }
        });
    }

    // Backend=custom has no core-built storage: resolving it here makes a missing registration fail
    // startup with the message naming the key, not the first file request.
    private static void VerifyCustomFileStorage(IServiceProvider sp)
    {
        var files = sp.GetRequiredService<Struo.Application.Files.FileStorageOptions>();
        if (string.Equals(files.Backend, "custom", StringComparison.OrdinalIgnoreCase))
            _ = sp.GetRequiredService<Struo.Application.Files.IFileStorage>();
    }
}
