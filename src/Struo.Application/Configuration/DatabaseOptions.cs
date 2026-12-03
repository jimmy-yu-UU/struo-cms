using System.ComponentModel.DataAnnotations;

namespace Struo.Application.Configuration;

public sealed class DatabaseOptions
{
    public const string SectionName = "Database";
    public StruoDbType DbType { get; set; } = StruoDbType.PostgreSQL;

    [Required(AllowEmptyStrings = false)]
    public string ConnectionString { get; set; } = string.Empty;

    /// <summary>
    /// Prepended to the table name of every framework-owned entity (<c>FrameworkEntityTypes.All</c>) and
    /// the migration version table; sample and fork entities are unaffected. Lower-case only: PostgreSQL
    /// folds unquoted identifiers and SQLite does not, and every table-name comparison in the
    /// infrastructure layer is case-insensitive. Sixteen characters keeps the longest core index
    /// name under PostgreSQL's 63-byte identifier limit. Empty string means no prefix.
    /// </summary>
    [RegularExpression("^(|[a-z][a-z0-9_]{0,15})$",
        ErrorMessage = "Database:TablePrefix must be empty or a lower-case letter followed by up to 15 lower-case letters, digits or underscores.")]
    public string TablePrefix { get; set; } = "struo_";

    /// <summary>
    /// Seconds the <c>migrate</c> command waits for the migration lock before failing. Range 1-3600.
    /// </summary>
    [Range(1, 3600)]
    public int MigrationLockTimeoutSeconds { get; set; } = 60;

    /// <summary>
    /// Seconds a statement of a migration may run before the provider cancels it. Applies to every command
    /// FluentMigrator's processor issues, in the <c>migrate</c> command and with <c>MigrateOnStartup</c>, never to
    /// request commands, and takes precedence over a command timeout written in the connection string.
    /// A migration that opens its own commands through <c>Execute.WithConnection</c> sets its own timeout.
    /// <c>0</c> means no limit. Range 0-86400.
    /// </summary>
    [Range(0, 86400,
        ErrorMessage = "Database:MigrationCommandTimeoutSeconds (env Database__MigrationCommandTimeoutSeconds) must be between 0 and 86400.")]
    public int MigrationCommandTimeoutSeconds { get; set; } = 300;

    /// <summary>
    /// Seconds <c>/health/ready</c> waits for the database probe before reporting it unhealthy. Range 1-60.
    /// </summary>
    [Range(1, 60)]
    public int ReadinessTimeoutSeconds { get; set; } = 3;

    /// <summary>
    /// Seconds a database command may run before the provider cancels it. Applied to every client
    /// the application builds for requests; the readiness probe keeps its own timeout and the
    /// migrations use <see cref="MigrationCommandTimeoutSeconds"/>. The default equals SqlSugar's own
    /// command timeout. Range 1-86400.
    /// </summary>
    [Range(1, 86400, ErrorMessage = "Database:CommandTimeoutSeconds must be between 1 and 86400.")]
    public int CommandTimeoutSeconds { get; set; } = 300;

    /// <summary>
    /// Seconds named by the <c>Retry-After</c> header of a 503 <c>DATABASE_UNAVAILABLE</c> response.
    /// Range 1-3600.
    /// </summary>
    [Range(1, 3600, ErrorMessage = "Database:UnavailableRetryAfterSeconds must be between 1 and 3600.")]
    public int UnavailableRetryAfterSeconds { get; set; } = 5;

    /// <summary>
    /// Applies pending migrations at startup, under the migration lock, before the host starts serving.
    /// Default <c>false</c>: the host then refuses to start until the <c>migrate</c> command has run.
    /// </summary>
    public bool MigrateOnStartup { get; set; } = false;
}
