using FluentMigrator;
using FluentMigrator.Infrastructure;
using FluentMigrator.Runner;
using FluentMigrator.Runner.Exceptions;
using FluentMigrator.Runner.Initialization;
using FluentMigrator.Runner.Logging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SqlSugar;
using Struo.Application.Configuration;
using Struo.Infrastructure.Migrations.Schema;
using Struo.Infrastructure.Persistence;

namespace Struo.Infrastructure.Migrations;

/// <summary>Applies pending migrations and reports status against the prefixed version table.</summary>
public sealed class MigrationHost(MigrationHostOptions options, ILoggerFactory loggerFactory)
{
    internal CoreSeedData? Seed => options.Seed;

    /// <summary>Runs every pending migration in version order; returns the ones applied by this run.</summary>
    public async Task<IReadOnlyList<MigrationInfo>> ApplyAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var logger = loggerFactory.CreateLogger<MigrationHost>();
        await using var gate = await AcquireLockAsync(logger, ct);
        RefuseUnrecordedSchema();
        var before = GetStatus();
        if (before.All(m => m.State != MigrationState.Pending)) return [];
        if (MigrationInfo.OutOfOrderWarning(before) is { } outOfOrder) logger.LogWarning("{Warning}", outOfOrder);
        RefuseNonUtf8Mb4Defaults();
        try
        {
            using var sp = BuildRunner(preview: false, new SqlSuppressingLoggerFactory(loggerFactory));
            using var scope = sp.CreateScope();
            scope.ServiceProvider.GetRequiredService<IMigrationRunner>().MigrateUp();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new MigrationFailedException($"Migration run failed; lowest unrecorded version: {FirstUnrecordedVersion()}. {Innermost(ex).Message}", ex);
        }
        return AppliedSince(before);
    }

    private List<MigrationInfo> AppliedSince(IReadOnlyList<MigrationInfo> before)
    {
        var pendingBefore = before.Where(m => m.State == MigrationState.Pending).Select(m => m.Version).ToHashSet();
        return GetStatus().Where(m => m.State == MigrationState.Applied && pendingBefore.Contains(m.Version)).ToList();
    }

    /// <summary>Records the migrations that describe the schema of a database built by an earlier schema
    /// source as applied, without executing them, so that database joins the migration history. Core
    /// migrations above <see cref="Core.SeedCoreData.Version"/> stay pending; every other migration is
    /// recorded. Refuses a database that already has recorded migrations or lacks the core tables; in
    /// both cases nothing is written.</summary>
    public async Task<IReadOnlyList<MigrationInfo>> BaselineAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var logger = loggerFactory.CreateLogger<MigrationHost>();
        await using var gate = await AcquireLockAsync(logger, ct);
        EnsureBaselineable();
        try
        {
            using var sp = BuildRunner(preview: false, loggerFactory);
            using var scope = sp.CreateScope();
            var loader = scope.ServiceProvider.GetRequiredService<IVersionLoader>();
            loader.LoadVersionInfo();
            var known = scope.ServiceProvider.GetRequiredService<IMigrationInformationLoader>().LoadMigrations();
            RecordAll(scope.ServiceProvider.GetRequiredService<IMigrationProcessor>(), loader, known, logger);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new MigrationFailedException($"Baseline failed: {Innermost(ex).Message}", ex);
        }
        return GetStatus().Where(m => m.State == MigrationState.Applied).ToList();
    }

    // The version loader writes through the scope's processor, so one transaction makes the rows all-or-nothing.
    private static void RecordAll(
        IMigrationProcessor processor, IVersionLoader loader, IDictionary<long, IMigrationInfo> known, ILogger logger)
    {
        processor.BeginTransaction();
        try
        {
            foreach (var (version, migration) in known.Where(kv => !IsAfterBaselineSchema(kv)).OrderBy(kv => kv.Key))
                loader.UpdateVersionInfo(version, migration.Description ?? "");
            processor.CommitTransaction();
        }
        catch
        {
            TryRollback(processor, logger);
            throw;
        }
    }

    // The pre-migration schema matches the core migrations up to SeedCoreData; later core migrations change it.
    private static bool IsAfterBaselineSchema(KeyValuePair<long, IMigrationInfo> known) =>
        known.Key > Core.SeedCoreData.Version && IsCoreMigration(known.Value.Migration.GetType());

    // A core migration lives in the core assembly, in the core namespace or one nested in it.
    internal static bool IsCoreMigration(Type type) =>
        type.Assembly == typeof(Core.SeedCoreData).Assembly && IsCoreNamespace(type.Namespace);

    internal static bool IsCoreNamespace(string? ns)
    {
        var core = typeof(Core.SeedCoreData).Namespace!;
        return ns is not null && (ns == core || ns.StartsWith(core + ".", StringComparison.Ordinal));
    }

    // A failed rollback must not mask the failure that caused it.
    private static void TryRollback(IMigrationProcessor processor, ILogger logger)
    {
        try
        {
            processor.RollbackTransaction();
        }
        catch (Exception rollbackFailure)
        {
            logger.LogError(rollbackFailure, "Rolling back the baseline records failed.");
        }
    }

    /// <summary>A database with the core tables but no version table was built by an earlier schema source;
    /// running the migrations on it would fail on the existing tables, so it must be baselined first.</summary>
    private void RefuseUnrecordedSchema()
    {
        try
        {
            using var db = OpenClient();
            var versionTable = StruoVersionTableMetaData.TableNameFor(options.TablePrefix);
            if (!db.DbMaintenance.IsAnyTable(versionTable, false) && CoreTables.Exist(db, options.TablePrefix))
                throw new MigrationBaselineRefusedException(
                    "the database has the framework tables but no migration history; run the 'migrate:baseline' command once.");
        }
        catch (Exception ex) when (ex is not (MigrationBaselineRefusedException or OperationCanceledException))
        {
            throw new MigrationFailedException($"Could not inspect the database: {Innermost(ex).Message}", ex);
        }
    }

    /// <summary>On MySQL and MariaDB the run needs utf8mb4 defaults on the database and the existing framework
    /// tables; otherwise it stops here, before the runner has executed an expression or written a version row.</summary>
    private void RefuseNonUtf8Mb4Defaults()
    {
        CatalogDefaults? catalog;
        try
        {
            using var db = OpenClient();
            catalog = options.DefaultsCatalog is { } supplied
                ? supplied(db)
                : Utf8Mb4Defaults.CatalogFor(options.DbType, () => DefaultCharacterSetCatalog.Read(db));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new MigrationFailedException($"Could not inspect the database: {Innermost(ex).Message}", ex);
        }
        if (catalog is not null && Utf8Mb4Defaults.Refusal(catalog, options.TablePrefix) is { } refusal)
            throw new MigrationFailedException(refusal);
    }

    private void EnsureBaselineable()
    {
        try
        {
            if (ReadAppliedRows().Count > 0)
                throw new MigrationBaselineRefusedException(
                    "migrations are already recorded in this database; baseline only applies to a database with none.");
            using var db = OpenClient();
            if (!CoreTables.Exist(db, options.TablePrefix))
                throw new MigrationBaselineRefusedException(
                    "the core tables do not exist; run migrate on a new database instead.");
        }
        catch (Exception ex) when (ex is not (MigrationBaselineRefusedException or OperationCanceledException))
        {
            throw new MigrationFailedException($"Could not inspect the database: {Innermost(ex).Message}", ex);
        }
    }

    private SqlSugarClient OpenClient() => OpenClient(options.DbType, options.ConnectionString);

    // The version-table read maps SchemaVersionRow, so the reflection cache is scoped per provider
    // the same way SqlSugarClientFactory scopes it.
    internal static SqlSugarClient OpenClient(StruoDbType dbType, string connectionString)
    {
        var sugarDbType = DbTypeMapper.Map(dbType);
        return new SqlSugarClient(new ConnectionConfig
        {
            DbType = sugarDbType,
            ConnectionString = connectionString,
            IsAutoCloseConnection = true,
            ConfigureExternalServices = new ConfigureExternalServices
            {
                ReflectionInoCacheService = new ProviderScopedReflectionCache(sugarDbType),
            },
        });
    }

    private async Task<IAsyncDisposable> AcquireLockAsync(ILogger logger, CancellationToken ct)
    {
        if (options.DbType == StruoDbType.Oracle)
            logger.LogWarning(
                "Oracle takes no migration lock; running migrate concurrently is unsupported.");
        try
        {
            return await MigrationLock.AcquireAsync(
                options.DbType, options.ConnectionString, options.TablePrefix,
                TimeSpan.FromSeconds(options.LockTimeoutSeconds), ct, logger);
        }
        catch (Exception ex) when (ex is not (MigrationLockTimeoutException or OperationCanceledException))
        {
            throw new MigrationFailedException($"Could not acquire the migration lock: {Innermost(ex).Message}", ex);
        }
    }

    /// <summary>Known and recorded migrations merged by version. Writes nothing to the database.</summary>
    public IReadOnlyList<MigrationInfo> GetStatus()
    {
        IDictionary<long, string> known;
        try
        {
            using var sp = BuildRunner(preview: true, NullLoggerFactory.Instance);
            using var scope = sp.CreateScope();
            known = scope.ServiceProvider.GetRequiredService<IMigrationInformationLoader>()
                .LoadMigrations().ToDictionary(kv => kv.Key, kv => kv.Value.Description ?? "");
        }
        catch (MissingMigrationsException)
        {
            known = new Dictionary<long, string>();
        }
        catch (Exception ex)
        {
            throw new MigrationFailedException($"Could not load migrations: {Innermost(ex).Message}", ex);
        }

        Dictionary<long, SchemaVersionRow> applied;
        try
        {
            applied = ReadAppliedRows();
        }
        catch (Exception ex)
        {
            throw new MigrationFailedException($"Could not read applied migrations: {Innermost(ex).Message}", ex);
        }

        // A pending migration below the highest applied one was merged after a newer one ran. Only a record
        // whose migration is still in the code counts: an orphan says nothing about the code's history.
        var highestApplied = applied.Keys.Where(known.ContainsKey).DefaultIfEmpty(long.MinValue).Max();
        return known.Keys.Union(applied.Keys).Order()
            .Select(v => new MigrationInfo(
                v,
                known.TryGetValue(v, out var d) ? d : applied[v].Description ?? "",
                StateOf(known.ContainsKey(v), applied.ContainsKey(v)),
                applied.TryGetValue(v, out var row) ? row.AppliedOn : null,
                OutOfOrder: !applied.ContainsKey(v) && v < highestApplied))
            .ToList();
    }

    private static MigrationState StateOf(bool known, bool applied)
    {
        if (!known) return MigrationState.Orphaned;
        return applied ? MigrationState.Applied : MigrationState.Pending;
    }

    /// <summary>Pending migrations and their SQL, written to <paramref name="sqlOut"/>. Executes nothing.
    /// The SQL includes the seed as given, so callers pass a redacted seed (the CLI does).</summary>
    public IReadOnlyList<MigrationInfo> Preview(TextWriter sqlOut)
    {
        var pending = GetStatus().Where(m => m.State == MigrationState.Pending).ToList();
        if (pending.Count == 0) return pending;
        using var sqlLogging = LoggerFactory.Create(b => b.AddProvider(
            new SqlScriptFluentMigratorLoggerProvider(sqlOut,
                new SqlScriptFluentMigratorLoggerOptions { ShowSql = true }, disposeWriter: false)));
        try
        {
            using var sp = BuildRunner(preview: true, sqlLogging);
            using var scope = sp.CreateScope();
            scope.ServiceProvider.GetRequiredService<IMigrationRunner>().MigrateUp();
        }
        catch (Exception ex)
        {
            throw new MigrationFailedException($"Preview failed: {Innermost(ex).Message}", ex);
        }
        return pending;
    }

    internal ServiceProvider BuildRunner(bool preview, ILoggerFactory logging)
    {
        if (options.CommandTimeoutSeconds < 0)
            throw new InvalidOperationException(
                $"MigrationHostOptions.CommandTimeoutSeconds must be 0 or greater (0 means no timeout), but is {options.CommandTimeoutSeconds}.");
        var services = new ServiceCollection()
            .AddFluentMigratorCore()
            .ConfigureRunner(rb =>
            {
                MigrationDialect.Register(rb, options.DbType);
                rb.WithGlobalConnectionString(options.ConnectionString)
                  .WithVersionTable(new StruoVersionTableMetaData(options.TablePrefix))
                  .WithGlobalCommandTimeout(TimeSpan.FromSeconds(options.CommandTimeoutSeconds))
                  .AsGlobalPreview(preview)
                  .ScanIn(options.Assemblies.ToArray()).For.Migrations();
            })
            .AddSingleton(new StruoMigrationContext(options.DbType, options.TablePrefix, options.Seed))
            .Configure<TypeFilterOptions>(f => { f.Namespace = options.NamespaceFilter; f.NestedNamespaces = true; })
            .AddLogging();
        services.Replace(ServiceDescriptor.Singleton(logging));
        options.ConfigureRunnerServices?.Invoke(services);
        return services.BuildServiceProvider(validateScopes: false);
    }

    private Dictionary<long, SchemaVersionRow> ReadAppliedRows()
    {
        var table = StruoVersionTableMetaData.TableNameFor(options.TablePrefix);
        using var db = OpenClient();
        if (!db.DbMaintenance.IsAnyTable(table, false)) return [];
        return db.Queryable<SchemaVersionRow>().AS(table).ToList().ToDictionary(r => r.Version);
    }

    /// <summary>The lowest version still unrecorded after a failed run, a pointer for diagnosis rather than a
    /// guarantee of which migration threw. Never throws, so the original failure is always preserved.</summary>
    private string FirstUnrecordedVersion()
    {
        try
        {
            return GetStatus().FirstOrDefault(m => m.State == MigrationState.Pending)?.Version.ToString() ?? "(none)";
        }
        catch (Exception)
        {
            return "(unknown)";
        }
    }

    private static Exception Innermost(Exception ex)
    {
        while (ex.InnerException is not null) ex = ex.InnerException;
        return ex;
    }
}
