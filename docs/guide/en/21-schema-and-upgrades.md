# 21. Schema Management and Upgrades

This chapter explains how database tables are created and modified, and how core schema changes reach your fork. If your database was built by v0.8.x CodeFirst, first bring it under migrations using [Chapter 24: Joining a Database Built by v0.8.x](24-upgrading-from-0-8.md).

## Migrations are the only schema source

Every table, column, and index in the system comes from a FluentMigrator migration. The API never creates or alters tables directly from entity classes. Applied migrations are recorded in `{prefix}schema_versions`, where `{prefix}` is `Database:TablePrefix` (default `struo_`).

Migrations live in three locations:

- **Core (`src/Struo.Infrastructure/Migrations/Core/`)**:
  - `CreateCoreSchema`: creates the framework tables.
  - `SeedCoreData`: seeds languages, the `admin` and `public` roles, the bootstrap administrator, and public read grants from `Rbac:PublicReadCollections`.
  - `AddLanguageCodeUniqueIndex`: adds a unique index on the language `code` column.
  - `CreateRoleCapabilities` and `DropRoleCapabilities`: creates and later removes the role capabilities table.
  - `ConvertStringColumnsToUtf8Mb4`: converts core-table string columns to `utf8mb4` on MySQL/MariaDB (no-op on other backends).
  - `AddFileStorageKeyIndex`: adds a non-unique index on the files table's `storagekey` column (on a large table, writes may be blocked while the index builds).
- **Blog sample (`Migrations/` in `src/Struo.Api` after running `./struo sample:install`)**: `CreateBlogSchema`, scanned alongside the host assembly once installed; absent until installed.
- **Your fork**: placed in the API host project or in any content project listed in `Struo:ContentAssemblies` that references `Struo.Infrastructure`.

Migration commands scan `Struo.Infrastructure`, the API host project, and every assembly listed in `Struo:ContentAssemblies`, executing migrations in ascending version order. Because seeding is itself a migration, it runs only via `migrate` or `MigrateOnStartup`.

## Schema and maintenance commands

The six migration commands are passed as the first argument to `Struo.Api`:

| Command | Purpose |
|---|---|
| `migrate` | Applies all pending migrations |
| `migrate:status` | Lists the status of every migration |
| `migrate:preview` | Prints pending migration SQL without executing it |
| `migrate:check` | Read-only comparison of live tables against entities |
| `migrate:baseline` | Marks v0.8-schema migrations as applied without running them |
| `make:migration` | Scaffolds a new migration file |

Alongside the schema commands, `Struo.Api` exposes two operational commands:

| Maintenance command | Purpose |
|---|---|
| `files:sweep` | Find and optionally delete orphaned file blobs |
| `auth:unlock --email <email>` | Clear a single account's login lock from the server |

- **`files:sweep`**: Dry run unless `--apply` is passed; `--force` allows deletion when over 50% of blobs are orphans; `--min-age-hours N` sets the grace period (default `24`). Uses the exit codes below plus `3` when blocked by the 50% safeguard (see [Removing orphaned blobs](20-deployment.md#removing-orphaned-blobs)).
- **`auth:unlock`**: Recovery path when no administrator can sign in. Requires `Redis:ConnectionString` (without Redis, counts live in the API process's memory — the command reports this, exits `1`, and requires an API restart to clear); missing or unusable `--email` exits `2` (see [Recovering a locked account](16-authentication.md#recovering-a-locked-account)).

`Struo.Api` also provides `sample:install [blog]` (`blog` is the only name and the default), which copies the blog sample's source files into the host project; it writes source files only, never connects to the database, and runs only inside a source tree (see [Chapter 23: Blog Sample Walkthrough](23-sample-walkthrough.md)).

If the first argument is a plain word (not starting with `-` or `/` and containing no `=`) that does not match a known command (such as `migrat`, `migrate-status`, or `bogus:cmd`), the CLI prints `Unknown command '<word>'. Available: …` to stderr and exits `2` without starting the host. Arguments starting with `-` or `/` or containing `=` (such as `--urls …`, `--Key:Sub=v`, or `Key:Sub=v`) are treated as host configuration and start the host as usual.

### Invocation and shared behavior

- **Inside the repository**: Run `./struo <command>` from the repository root (on Windows cmd and PowerShell, use `.\struo <command>`; running `./struo` with no arguments starts the host). The wrapper runs `dotnet run --project src/Struo.Api -- <command>`—the long form still works, and both apply the `http` launch profile (`Development` environment, reading `appsettings.Development.json`). On Windows, quote arguments containing `& ^ | < >`. Two environment variables customize the wrapper:
  - `STRUO_HOST_PROJECT`: Path to the host project if renamed or moved (absolute or relative to the repository root; default `src/Struo.Api`).
  - `STRUO_RUN_OPTIONS`: Extra options passed to `dotnet run` (for example, `--no-build` or `--configuration Release`).
- **Published builds and container images**: Run `dotnet Struo.Api.dll <command>`, or `docker run --rm … <image> <command>`.
- **Configuration**: Commands load the same configuration as the API (`appsettings.*`, `Section__Key` environment variables, and trailing CLI arguments such as `--Database:ConnectionString=…`). Configuration files load from the content root (current working directory by default, overridable via `--contentRoot <directory>`).
- **Exit codes**: `0` success, `1` failure, `2` usage error (`files:sweep` also uses `3` when blocked by the 50% safeguard).

### Command output and behavior

#### `migrate`

Prints FluentMigrator step logs followed by `Applied <version>  <name>` for each applied migration. When the seed migration runs, a final line reports whether the bootstrap admin was created. If nothing is pending, it prints only `Nothing to migrate.`.

#### `migrate:status`

Prints one line per migration:

```
$ ./struo migrate:status
202610080000   Applied   2026-12-04 13:38:33Z  CreateCoreSchema
202610080001   Applied   2026-12-04 13:38:33Z  SeedCoreData
202611030000   Applied   2026-12-04 13:38:33Z  AddLanguageCodeUniqueIndex
202611040000   Applied   2026-12-04 13:38:33Z  CreateRoleCapabilities
202611060000   Applied   2026-12-04 13:38:33Z  DropRoleCapabilities
202611170000   Applied   2026-12-04 13:38:33Z  ConvertStringColumnsToUtf8Mb4
202612030000   Applied   2026-12-04 13:38:33Z  AddFileStorageKeyIndex
202612041338   Applied   2026-12-04 13:38:58Z  CreateBlogSchema
8 applied, 0 pending, 0 orphaned
```

`CreateBlogSchema` appears only when the blog sample has been installed (`./struo sample:install`); with the shipped configuration, seven core migrations are listed (the seventh is `AddFileStorageKeyIndex`) and the summary ends with `7 applied, 0 pending, 0 orphaned`.

`Pending` indicates an unapplied migration; `Orphaned` indicates a record in the version table whose migration class is absent from the scanned assemblies (for example, after deleting an already-applied migration file). Orphaned records do not block startup.

#### `migrate:preview`

Outputs the SQL pending migrations would run without modifying the database, ending with `-- <n> migration(s) pending`.

::: info Password hash redaction in previews
On a fresh database, the preview includes `SeedCoreData`'s `INSERT` statement with the bootstrap admin's email, while the password hash is shown as `<redacted>`. Running `migrate` writes the real hash.
:::

#### `migrate:check`

Performs a read-only comparison between the live schema and entity metadata without locking; prints `0 error(s), 0 warning(s)` when clean.

- **Errors (exit code `1`)**: Missing tables or columns, nullability mismatches, type-category mismatches, string-length differences, and missing required unique indexes.
- **Warnings (exit code `0`)**: Extra columns in the database not declared on any entity, non-Unicode string columns on SQL Server, and non-`utf8mb4` string columns on MySQL/MariaDB (see [Chapter 24](24-upgrading-from-0-8.md) for conversion statements).

::: warning MySQL/MariaDB `utf8mb4` pre-flight check
On MySQL and MariaDB, whenever migrations are pending, `migrate` and `Database:MigrateOnStartup` verify before applying anything that the database default and every existing framework table's default character set is `utf8mb4`. If any item fails, nothing is applied or modified, `migrate` exits `1`, the API refuses to start, and the error lists the exact `ALTER` statements to run (see [Chapter 24](24-upgrading-from-0-8.md#mysql-mariadb-character-set-to-utf8mb4)). Empty databases are checked on their database default alone; non-existent tables and your fork's own tables are not checked.
:::

`make:migration` is covered in "Writing a migration" below; `migrate:baseline` is covered in [Chapter 24](24-upgrading-from-0-8.md).

## What startup checks

Before serving requests, `StartupMigrationGate` inspects the database:

1. **Pending migrations**: `Database:MigrateOnStartup` defaults to `false` in every environment. If any migration is pending, startup stops with exit code `1`:

```
[10:15:06 FTL]  StruoCMS host terminated unexpectedly <s:>
System.InvalidOperationException: 7 migration(s) pending, the lowest is 202610080000; run the 'migrate' command, or set Database:MigrateOnStartup to true.
…
```

Production deployments should therefore run `migrate` as a standalone step before rolling out the new API. When set to `true`, the API acquires the migration lock and applies pending migrations before serving (the local Compose stack uses this mode).
2. **Existing framework tables without a version table**: Regardless of `MigrateOnStartup`, startup fails and instructs you to run `migrate:baseline` once ([Chapter 24](24-upgrading-from-0-8.md)).
3. **MySQL/MariaDB character set check**: With `MigrateOnStartup=true`, a non-`utf8mb4` database or framework table stops startup before applying the first migration, printing the same message as `migrate`.
4. **Development schema check**: In Development, startup also runs the same check as `migrate:check` and fails on any error. Other environments skip this check, so run `migrate:check` yourself.

## Version table, lock, and transactions

- **Version table**: `{prefix}schema_versions` stores `version`, `appliedon`, and `description` with a unique index on `version`. Applied status is determined solely by version number.
- **Advisory migration lock**: `migrate`, `migrate:baseline`, and `MigrateOnStartup` acquire an advisory lock keyed by the table prefix:
  - PostgreSQL: `pg_try_advisory_lock`
  - MySQL/MariaDB: `GET_LOCK`
  - SQL Server: `sp_getapplock`
  - **Multi-replica queueing and timeout**: When multiple replicas start simultaneously, one applies migrations while others wait and then find nothing pending. Waiting is bounded by `Database:MigrationLockTimeoutSeconds` (default `60`, range `1`–`3600`); exceeding it fails the command.
  - **Why standalone `migrate` is safer in production**: With `MigrateOnStartup`, Kestrel does not begin listening until migrations complete — if a migration runs for several minutes (such as indexing a large table), container liveness probes can terminate the container mid-run, so running `migrate` as a separate job ([Chapter 20](20-deployment.md)) is safer.
  - **Backends without locks**: SQLite and Oracle take no lock (Oracle logs a warning; concurrent `migrate` runs are unsupported).
- **Transactions**: Each migration runs in its own transaction. On failure, that migration rolls back, the error names the lowest unapplied version, and earlier migrations remain applied.

::: danger Implicit DDL commits and no rollback command
MySQL, MariaDB, and Oracle commit DDL statements implicitly, so a failed migration there can leave partial changes behind. Migrations only move forward and there is no rollback command — always back up the database before deploying.
:::

## Writing a migration

Use `make:migration` to scaffold a migration file. It inspects entity metadata only, never connects to the database, and never overwrites an existing file:

```
make:migration <Name> [--entity <Type>] --output <dir> [--namespace <Ns>]
```

- **Version number**: Uses UTC time to the minute (`yyyyMMddHHmm`), advancing by one minute if a file in the target directory already claims that version.
- **`--entity`**: Accepts the type name of a collection, translation sidecar, or junction entity and generates a metadata-driven `Create.Table`; omit it for an empty skeleton.
- **`--output`**: Must point to an existing directory. When invoked via `./struo`, relative paths resolve against the **directory where the command was started**; when invoked via the long form `dotnet run --project src/Struo.Api`, relative paths resolve against `src/Struo.Api` (requiring `../../<your-project>/Migrations` or an absolute path). A non-existent directory fails with exit code `2` and prints the full path (`Output directory '<full path>' does not exist.`); passing an empty value (`--output ""`) is also a usage error (`Option '--output' needs a value.`, exit code `2`).

Generated output for the sample's `Tag` entity (imports, namespace, trailing columns, and `Down()` omitted):

```csharp
[Migration(202610120958, "CreateTags")]
public sealed class CreateTags : StruoMigration
{
    public override void Up()
    {
        Create.Table("tags")
            .WithColumn("id").AsGuid().PrimaryKey()
            .WithColumn("name").AsString(255).NotNullable()
            .WithColumn("createdat").AsTimestamp(Db).NotNullable()
…
```

### Authoring rules

- **Use portable calls**: Inherit from `StruoMigration` and use FluentMigrator's portable API (`Create.Table`, `Alter.Table`, `Create.Index`, `Insert.IntoTable`). For backend-specific column types, use `AsTimestamp(Db)`, `AsJson(Db)`, `AsLongText(Db)`, or `AsShape(ColumnShape.<shape>, Db)`.
- **Table names**: Reference framework tables with `FrameworkTable("users")` to apply the table prefix; your own tables carry no prefix.
- **Avoid raw SQL and entity references**: Do not embed SQL strings or reference entity classes — a migration is a permanent snapshot of the schema at the time it was authored.
- **Never edit applied migrations**: Once a migration may have run anywhere, leave it untouched and create a new migration instead.

::: warning Avoid `IfDatabase("…")` for backend branching
Branch only when a backend truly needs a different definition, and branch on the typed constant (`if (Db == StruoDbType.MySql)`). Never use FluentMigrator's `IfDatabase("…")`: it takes an unchecked string, silently does nothing on a typo, and still records the migration as applied.
:::

### Multi-step changes on existing data

Automatic schema diffs cannot infer intent. Split data-sensitive changes into safe steps:

1. **Renaming a column**: Author a `Rename.Column` migration before updating the entity; dropping and re-adding loses data.
2. **Removing a property**: Once certain the column is unused, drop it with a dedicated `Delete.Column` migration.
3. **Narrowing a type**: Add the new column, backfill and verify data, switch over, and drop the original column; narrowing in place fails or truncates data.
4. **Adding `NOT NULL` to a populated table**: Add the column as nullable, backfill values, then alter it to `NOT NULL`.
5. **Adding a unique index with duplicates present**: Deduplicate existing rows before creating the index.
6. **Splitting or merging columns**: Always include a migration that moves the data.

::: tip Testing new migrations
Review the generated SQL with `migrate:preview`, then run `migrate` and `migrate:check` against a disposable database of your actual target backend (DDL accepted by SQLite may fail elsewhere). In your fork's test suite, call `SchemaChecker.Check` from an `async` test method and assert zero errors.
:::

## The four raw-SQL exceptions in core

The invariant that all database access goes through SqlSugar ([Chapter 2: Architecture](02-architecture.md)) has exactly four deliberate exceptions; because three of them belong to migrations and schema checks, all four are summarized here:

1. **Relation-filter subquery wrapper**: Four fixed string wrappers assembled around SQL generated by SqlSugar.
2. **Migration lock (`MigrationLockSql`)**: One parameterized acquire statement and one release statement per backend.
3. **`IndexCatalog` queries**: Read-only system catalog queries used by `migrate:check` (Oracle has none, so the index check is skipped with a warning).
4. **SQL Server isolation check**: One read-only startup query checking `READ_COMMITTED_SNAPSHOT` ([Chapter 20](20-deployment.md#sql-server-turn-on-read-committed-snapshot)).

::: details Advanced details: Typed MySQL/MariaDB catalog reads and sorting
- **Three typed catalog reads (not raw SQL; MySQL/MariaDB only)**: `migrate:check` and the Development startup check read column character sets from `information_schema.COLUMNS` via a typed `Where` on schema and table name; `migrate` reads database defaults from `information_schema.SCHEMATA` and table defaults from `information_schema.TABLES` via a typed `Where` on schema name. All `Where` values are bound parameters, only the catalog table name is a string, and nothing is written.
- **No SQL text for sorting**: Column, relation-path, and translated-field sorts are all typed SqlSugar expressions, with translated-field sorts binding the language code as a SQL parameter.
:::

## Upgrading core

Core schema changes ship as core migrations inside `Struo.Infrastructure`, arriving automatically when you merge a newer core release (every new core migration is listed in the [changelog](changelog.md)). Follow this workflow after merging:

1. Run `migrate:status` to see the new `Pending` migrations.
2. Inspect the SQL with `migrate:preview`.
3. Check the release's "Upgrade notes" in the [changelog](changelog.md) for any manual data fixes.
4. Back up the database, run `migrate`, and verify with `migrate:check`.

### Out-of-order migrations

When two branches each add a migration and the lower-version branch merges last, a database that already applied the higher version sees the lower version as `Pending` even though it is older than the latest applied version — whereas a fresh database applies both in version order.

StruoCMS still applies out-of-order migrations while flagging them clearly:

- `migrate` and a `MigrateOnStartup=true` start log a warning naming the out-of-order versions and the highest applied version.
- `migrate:status` annotates the row with `(out of order)`.
- When `MigrateOnStartup` is `false`, startup logs the same warning before refusing to start on the pending migration.

For example, when an older fork migration (`CreateNotes`, version `202611100000`) is introduced after all seven core migrations have already been applied:

```
$ ./struo migrate:status
202610080000   Applied   2026-12-04 13:38:33Z  CreateCoreSchema
202610080001   Applied   2026-12-04 13:38:33Z  SeedCoreData
202611030000   Applied   2026-12-04 13:38:33Z  AddLanguageCodeUniqueIndex
202611040000   Applied   2026-12-04 13:38:33Z  CreateRoleCapabilities
202611060000   Applied   2026-12-04 13:38:33Z  DropRoleCapabilities
202611100000   Pending   -                     CreateNotes  (out of order)
202611170000   Applied   2026-12-04 13:38:33Z  ConvertStringColumnsToUtf8Mb4
202612030000   Applied   2026-12-04 13:38:33Z  AddFileStorageKeyIndex
7 applied, 1 pending, 0 orphaned
```

::: warning Handling out-of-order migrations
1. Inspect the SQL with `migrate:preview` to confirm it does not depend on columns renamed or dropped by a later migration.
2. If it does conflict and **no database has applied it yet**, bump its version above the highest applied version. Once it has run anywhere, leave its version unchanged and add a follow-up migration instead.
3. Test both orderings: a fresh database and one that already ran the later migration.
:::

## Backend differences

- **MySQL/MariaDB**:
  - **Character set and `utf8mb4`**: Migrations specify no character set — tables inherit the database default and `AsString` columns inherit their table's default. Always create databases with `CHARACTER SET utf8mb4` (tools like SqlSugar's `CreateDatabase` may create `utf8mb3`, which cannot store emoji). `migrate`'s pre-flight check refuses non-`utf8mb4` databases or framework tables with the conversion statements to run, and `migrate:check` warns on non-`utf8mb4` string columns ([Chapter 24](24-upgrading-from-0-8.md)).
  - **Strict `sql_mode`**: Keep the server's default strict `sql_mode` so invalid values are rejected rather than silently truncated or replaced.
- **SQL Server**: `migrate:check` warns on `varchar` columns because characters outside the collation code page are stored as `?`.
- **Oracle**: Type-mapped only and unverified against a live instance. Takes no migration lock, and `migrate:check` skips type, length, and index checks with warnings.
- **Unit-test CodeFirst unique group indexes**: Unit tests using CodeFirst generate unique group indexes named `Index_{table}_{columns}_Unique`. Keep these names within **63 characters** — MySQL/MariaDB reject identifiers over 64 characters and PostgreSQL truncates names over 63.

## What's next

With schema management and upgrades covered, see [Chapter 22: Testing and CI](22-testing.md) for the test layers and CI gates in this repository.
