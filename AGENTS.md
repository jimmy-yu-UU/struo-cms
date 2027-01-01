# AGENTS.md

Guidance for any AI coding agent working in this repository. This file is meant to stand on its own —
read it first, every session. See "Where to read more" below for the deeper references.

## What this repository is

StruoCMS is a reusable, forkable **headless-CMS template**, not a finished product. It ships only
core framework/system capability — metadata-driven collections, identity/RBAC, files/media, revisions,
i18n, site settings, a query DSL, REST + GraphQL, and the admin SPA shell. It ships **no business
content models**. Downstream teams fork it and add their own collections and migrations for their
actual project.

## Core vs. sample boundary

**Core** = `src/Struo.*` plus the eleven `FrameworkEntityTypes.All` types
(`src/Struo.Infrastructure/Metadata/FrameworkEntityTypes.cs`): `Language`, `File`, `FileTranslation`,
`MediaFolder`, `User`, `Role`, `Permission`, `UserRole`, `Revision`, `SiteSettings`, `UserSession`. Of
these, seven carry `[CmsCollection]` (are themselves collections): `Language`, `File`, `MediaFolder`,
`User`, `Role`, `Permission`, `UserRole` — `FileTranslation`, `Revision`, `SiteSettings`, and
`UserSession` are framework tables but not collections.

Inside `src/Struo.Api`, `Program.cs` and the `Content/` and `Migrations/` directories are owned by the
fork. The template ships nothing in `Content/` or `Migrations/` (a step of the CI `backend` job that
runs only in the template repository fails on a tracked file there), and a fork puts its collections
and their migrations there, or in a separate content
class library listed in `Struo:ContentAssemblies`. Everything else under `src/Struo.*` is core.

`frontend/src/extensions/` is the fork's too: it registers extra buttons on the admin's list and edit
pages and ships empty; core code never edits it (`docs/ai/architecture.md`, "Admin action extensions").
`tests/Struo.Tests.Template` guards that the registry stays empty; a project that registers actions
deletes that guard.

`struo.project.props` at the repository root is the fork's own too: it holds the project name and the
user-secrets id, and a fork's first step is `./struo project:init <Name>`, which sets both and renames
the solution file.

If you're unsure whether something is core, it's core only if it lives in `src/Struo.*` outside those
three paths — with a few named exceptions that are core despite living elsewhere, `frontend/` among
them. `schema/` is core too, despite living outside that path: it holds the
committed snapshots of these seven collections' wire metadata, of the declared interface enums and of
the core GraphQL schema (`schema/README.md`), and a fork keeps
it alongside `src/Struo.*`.

The blog sample (Article/Tag/Category/…) is optional **starter content** — it shows how to define
collections using the same primitives a fork would use. It is not shipped capability: it exists as
uncompiled template files in `templates/samples/blog/`, which belong to no project (the
`tests/Struo.Tests.SampleTemplate` test project compiles generated copies), and `./struo
sample:install` copies them into the host project (its `Content/Blog/` and
`Migrations/` directories) with the host's root namespace. From then on the copies are the fork's own
source: it may keep, edit or delete them, and nothing else references them. The host has no
`ProjectReference` into `templates/`, `Struo:ContentAssemblies` ships as `[]`, and framework code never
references the sample. `frontend/e2e/sample/` holds the specs that need it installed. The core tests run
on `tests/Struo.Tests.Fixtures` instead. A separate content class library listed in
`Struo:ContentAssemblies` stays supported for content that should not live in the host project.

`sample:install [<name>]` (`blog` is the only name and the default) runs from a source tree. The host
project's content root must contain a `*.csproj`, otherwise it fails with one line and exit 1 (a published
folder or container holds none). It finds the template directory by walking up from the content root to
the first directory that contains `templates/samples`; the walk ends at the first directory that holds
`.git` (file or directory), a `*.slnx` or a `*.sln`, which is the last one examined, so a `templates/samples`
outside the solution is never used. When none is found it fails with one line and exit 1. The root
namespace is `IHostEnvironment.ApplicationName`, and a name that is not a valid namespace fails with one
line naming it. The command writes source files only and does not connect to the database. It never
overwrites: when a destination file exists, or the sample would add a collection name, an entity type
name or a table name that is already registered, or a migration named `CreateBlogSchema` exists in a scanned
assembly, it writes nothing, names what is in the way and exits 2. A failed write removes the files and the
empty directories the command created, and names any file it cannot remove. The migration gets the next
free `yyyyMMddHHmm` version, as `make:migration` does.

`project:init <Name>` runs from a source tree, needs no database and writes files only. `<Name>` is 1 to 64
ASCII characters: letters, digits, `.`, `_` or `-`, starting and ending with a letter or digit; a missing name, an extra
argument, an option or any other name exits 2 with the usage line. It finds the root by walking up from the
host project's content root to the directory holding `struo.project.props`; the walk ends at the first directory that holds `.git`, which is the last one examined (none found: one line, exit 1). It
plans first, then applies: the root's only `*.slnx` becomes `<Name>.slnx` (none or several: it fails naming
what it found), `StruoProjectName` in the props file becomes `<Name>`, and `StruoUserSecretsId` becomes a new
GUID when it still holds the template's. A failed step, or an unreadable file, prints a `project:init failed:` line, then undoes the steps already applied (one `could not restore …` line for each undo that fails), and exits 1. The file keeps its encoding
and line endings. A run that changes nothing says so and exits 0. Every assembly built in the
tree carries the name as `StruoProjectName` assembly metadata (`Directory.Build.props`), and the host reads
the entry assembly's (an entry assembly without it, such as a test host, is named `StruoCMS`); `Branding:Name` and
`DataProtection:ApplicationName` default to it: the project name is applied first, then the
configuration, then a fork's own `Configure`, so either overrides it. The name and the user-secrets id are compiled into the assemblies and take effect at the next build: a published build, or a run with
`--no-build`, keeps the earlier values.

## Repo map

| Path | Contents |
|---|---|
| `src/Struo.Domain` | Domain types only — no project or package references at all. |
| `src/Struo.Application` | Application-layer abstractions, use-case contracts, options, query/security contracts. |
| `src/Struo.Infrastructure` | SqlSugar wiring, identity, files, health checks, the general-purpose `AddStruoXxx` DI registration (the host-specific ones — auth, CORS, OIDC, GraphQL — live in `src/Struo.Api`). |
| `src/Struo.Api` | The ASP.NET Core host: controllers, GraphQL, Scalar, Serilog, the host composition (`Hosting/`: `AddStruoCms`, `UseStruoCmsAsync`) and the fork-owned `Program.cs`, `Content/` and `Migrations/` (empty in the template). |
| `frontend/` | The Vue 3 admin SPA, a separate pnpm workspace, on Tailwind v4 + shadcn-vue. |
| `templates/samples/blog` | Uncompiled template files of the optional blog sample, copied into the host by `./struo sample:install` — not shipped capability, in no project. |
| `struo.project.props` | The fork-owned project identity (`StruoProjectName`, `StruoUserSecretsId`), imported by `Directory.Build.props`, which also stamps it on every assembly; `./struo project:init` edits it. Marks the repository root for the test projects. |
| `schema/` | Committed snapshots the schema contract gate checks both stacks against: core-collection wire shape (`core-collections.json`), the declared interface enums (`interfaces.json`) and the core GraphQL SDL (`core-graphql.graphql`) — `schema/README.md`. |
| `docs/` | Only `ai/`: `architecture.md`, `conventions.md`, `task-playbooks.md` and `decisions/` — this reference set. |
| `CHANGELOG.md`, `CHANGELOG.zh-TW.md` | The changelog, one file per language — `docs/ai/conventions.md`, "The changelog". |
| `tests/Struo.Tests` | The backend xUnit suite (unit and integration). |
| `tests/Struo.Tests.Fixtures` | Test-only content project (collections prefixed `fx`, tables `fx_*`) with two migrations; the core tests' content assembly. No host registers it. |
| `tests/Struo.Tests.InvalidFixtures` | Test-only collections the scan rejects; no host uses it. |
| `tests/Struo.Tests.Support` | Class library of shared test helpers (`StruoApiFactory`, `TestBackend`, `TestHostEnvironment`, `StruoTestFramework`). Fork test projects reference it. |
| `tests/Struo.Tests.SampleTemplate` | Compiles generated copies of the `templates/samples/blog` files (placeholders filled in as `sample:install` fills them) and runs the sample's migration and schema check on the selected backend. A fork that deletes `templates/` keeps the project with one trivial test. |
| `tests/Struo.Tests.Template` | The template's own repository guards (documentation conventions, template invariants, CI/Docker/health conventions). A fork may delete it. |

## Hard constraints

- **Dependency direction** (structural, visible in each project's `.csproj`): `Struo.Domain` → nothing;
  `Struo.Application` → `Struo.Domain`; `Struo.Infrastructure` → `Struo.Application` + `Struo.Domain`;
  `Struo.Api` → `Struo.Application` + `Struo.Infrastructure`. Never weaken this with a reversed or
  skip-layer project reference: reversing an edge creates a circular project reference and fails the
  build outright, while a skip-layer reference (e.g. `Struo.Api` referencing `Struo.Domain` directly)
  compiles cleanly, so nothing but this rule and code review catches it. Framework code never
  references `templates/*` — this one edge **is** test-enforced:
  `tests/Struo.Tests.Template/TemplateInvariantsTests.cs`'s
  `Host_project_has_no_project_reference_into_templates` fails if `Struo.Api.csproj` ever gains a
  `ProjectReference` into `templates/`.
- `Struo.Domain` stays free of external packages — `Struo.Domain.csproj` declares zero
  `PackageReference`/`ProjectReference` entries; this is a convention checked by reading the file, not
  by an automated test. A package reference here puts an external type in the one assembly every other
  layer compiles against, and nothing fails until a fork tries to swap that package out.
- **Target framework**: .NET 10 (`net10.0`, `Directory.Build.props`). **Database support**: SqlSugar
  is configured for five backends (`Database:DbType`: `PostgreSQL`/`MySql`/`SqlServer`/`Sqlite`/
  `Oracle`). **PostgreSQL, SQL Server, MySQL and MariaDB** (MariaDB on the `MySql` dialect) are
  verified: the whole test suite runs green on each of them (versions under "Verification").
  `Sqlite` is used for the test suite only — CI and a plain `dotnet test` run on it. `Oracle` is
  type-mapped in code but has no instance here, so it is unverified.
  Schema creation (the core migrations, and CodeFirst in unit harnesses) is mapped to run on all
  five backends, via a dialect-neutral `[ColumnShape]`/`ColumnTypeMap` layer that keeps vendor type
  literals in `ColumnTypeMap.cs` — with one gated exception, `SqlSugarClientFactory`'s SQLite
  identity-column rewrite (`ApplySqliteIdentityColumnRewrite`), which hardcodes `INTEGER` for a
  SQLite identity primary key. The per-backend type decisions behind that layer, and what is and is
  not verified about each, are recorded in
  `docs/ai/decisions/column-type-map-per-backend-literals.md`; the behavioral divergences between
  the verified backends are listed under "Verification".

## Invariants

- **All database access is through SqlSugar, with four deliberate exceptions for raw SQL and three
  typed queries that name their table with a string.** (Schema changes and seed inserts are
  FluentMigrator migrations, see "Migrations are the only schema source" below.) The first assembles
  portable SQL text; the second is deliberately per-backend lock SQL that runs wherever
  `migrate` runs; the third is per-backend read-only catalog SQL that runs wherever `migrate:check`
  or the Development startup schema check runs, and wherever a fork's tests call
  `SchemaChecker.Check`; the fourth is one read-only catalog query that runs only on SQL Server startup.
  The first is the subquery wrapper of the relation-filter pushdown and of a string operator on SQLite
  (`src/Struo.Infrastructure/Query/SubQueryConditional.cs`, `OrOfSubqueriesConditional.cs`): SqlSugar's
  `ConditionalModel`/`ConditionalCollections` have no subquery member, so exactly four string forms are
  assembled around SqlSugar-generated SQL — `<col> IN (<sql>)`, `<col> NOT IN (<sql>)`,
  `(<col> IS NULL OR <col> NOT IN (<sql>))` and `(<sql1> OR <sql2> …)` — where `<col>` always comes from
  `GetDbColumnName` and `<sql>` from `ToSql()`.
  The second is the migration lock (`src/Struo.Infrastructure/Migrations/MigrationLockSql.cs`): one
  advisory-lock acquire command and one release command per backend (PostgreSQL
  `pg_try_advisory_lock`, MySQL `GET_LOCK`, SQL Server `sp_getapplock`; SQLite and Oracle take no
  lock), parameterised, with no request input.
  The third is `IndexCatalog`'s read-only index queries
  (`src/Struo.Infrastructure/Migrations/Schema/IndexCatalog.cs`), used by `migrate:check` and
  `SchemaChecker.Check`: one catalog query per backend (PostgreSQL, SQL Server, MySQL/MariaDB, SQLite),
  parameterised with `@table`, with no request input and no writes. Oracle has no index query, so the
  index check is skipped with a warning.
  The fourth is `SqlServerIsolationCheck`'s read of `sys.databases.is_read_committed_snapshot_on`
  (`src/Struo.Infrastructure/Persistence/SqlServerIsolationCheck.cs`): one parameterless read-only query
  at SQL Server startup that warns when `READ_COMMITTED_SNAPSHOT` is off; see
  `docs/ai/decisions/sqlserver-requires-read-committed-snapshot.md`.
  The string-carrying typed queries are three reads of the MySQL and MariaDB catalog, each
  `Queryable<T>().AS("information_schema.<TABLE>")` with a typed `Where` whose values are bound
  parameters. `CharacterSetCatalog.Read`
  (`src/Struo.Infrastructure/Migrations/Schema/CharacterSetCatalog.cs`) reads
  `information_schema.COLUMNS` by schema and table name, for the utf8mb4 warning of `migrate:check`
  and `SchemaChecker.Check`. `DefaultCharacterSetCatalog.Read`
  (`src/Struo.Infrastructure/Migrations/Schema/DefaultCharacterSetCatalog.cs`) reads
  `information_schema.SCHEMATA` and `information_schema.TABLES` by schema name, for the refusal of
  `migrate` below. The `AS` argument is the only string in each, no other SQL text is built, and
  nothing is written; see `docs/ai/decisions/mysql-string-columns-are-utf8mb4.md`.
  Sorting assembles no SQL text: `OrderByExpressionBuilder` returns typed sort-key lambdas
  (`src/Struo.Infrastructure/Query/OrderByExpressionBuilder.cs`, `SortExpressionFactory.cs`) that
  `SqlSugarItemRepository.RunQueryAsync` chains as typed `OrderBy` calls. A translatable-field sort is a
  correlated `SqlFunc.Subqueryable` over the translation sidecar with the locale bound as a SQL parameter,
  and a to-one relation-path sort is one nested typed subquery per hop; a translatable leaf of the path
  is the same translation subquery at the end of the chain, and without a query locale it is a 400.
  Nothing else may assemble SQL text, and SqlSugar's own string overloads
  (`Select<T>(string)`, `GroupBy(string)`, `OrderBy(string)`, `Where(string, …)`) count as hand-written
  SQL outside the exceptions above: use the typed lambda overloads, and when the typed surface
  cannot express something, stop and get the maintainer's explicit approval instead of falling back to
  a string.
- **A filter or id value reaches SQL only through `ValueConditions`**
  (`src/Struo.Infrastructure/Query/ValueConditions.cs`). It parses each value to the column's CLR
  type with the invariant culture and renders the parsed value, so a numeric, boolean, Guid or date
  column never takes caller text; a text set is a group of bound equalities, as is a text `_eq`. A
  string operator on a column that is not text, a null value and a list given to a single-value
  operator are 400s. The value of a string operator is matched as plain text: `ValueConditions`
  escapes the characters a LIKE pattern reads for SQLite, PostgreSQL, MySQL, MariaDB and SQL Server,
  and on SQLite a value with `%` or `_` goes through a typed subquery (`LiteralLikeSubquery.cs`). It
  is the only file that names `ConditionalType.In`, `NotIn`, `Equal`, `Like`, `LikeLeft` or
  `LikeRight`; `ValueConditionsConventionTests` reads the text of `src/` and fails on
  another file that names them, imports or aliases the enum, sets `ConditionalType = default`, or
  builds a `ConditionalModel` initializer, typed or target-typed, without a `ConditionalType`. It
  cannot see a cast from a number, a condition type chosen through reflection or `Enum.Parse`, a
  condition type assigned in a separate statement, a model filled in after `new ConditionalModel()`,
  or braces inside verbatim, raw or interpolated strings or comments of an initializer body. See
  `docs/ai/decisions/query-values-are-parsed-and-bound.md`.
- **`ISqlSugarClient` is one process-wide `SqlSugarScope`.** Database work runs in async methods: no
  DB access from a sync lambda in `Task.Run`, a timer callback or a sync job, because SqlSugar then
  parks a client on the pool thread for unrelated work. `CopyNew()` does not run the configure
  action: the copy takes the hooks of the inner client it is copied from, still bound to that client,
  has SqlSugar's own command timeout and shares the soft-delete filter provider. Use it only for work
  that relies on none of those, such as `DbReadinessCheck`'s one-row read. A fork's
  `ICurrentUserAccessor` must not be scoped and must read the user on each call; startup fails
  otherwise.
  See `docs/ai/decisions/sqlsugarscope-per-request-cost.md`.
- **Schema changes are FluentMigrator migrations** (`src/Struo.Infrastructure/Migrations/`).
  `MigrationHost` runs them and records them in `{TablePrefix}schema_versions`. The commands are
  `migrate`, `migrate:status`, `migrate:preview`, `migrate:baseline`, `make:migration`,
  `sample:install`, `project:init` and `migrate:check`, each the first argument to `Struo.Api`. From the repository root run one as
  `./struo <command>` (`.\struo <command>` on Windows); the wrapper runs
  `dotnet run --project src/Struo.Api -- <command>`. A published build or container runs
  `dotnet Struo.Api.dll <command>`; for a renamed or moved host project set `STRUO_HOST_PROJECT`.
  `STRUO_RUN_OPTIONS` adds `dotnet run` options (`--no-build`, `--no-launch-profile`),
  and a relative `--output` of `make:migration` resolves against the directory the wrapper was started from.
  A first argument that is non-empty, does not start with `-` or `/` and has no `=` is a command name: one
  that does not exist prints `Unknown command` to stderr and exits 2 without starting the host. Any other
  first argument (`--urls`, `--Key:Sub=v`, `Key:Sub=v`) is host configuration.
  `make:migration <Name> [--entity <Type>] --output <dir> [--namespace <Ns>]` writes a new migration
  class; with `--entity` it holds a `Create.Table` built from that entity's metadata, and for a collection
  entity with a translation sidecar a second `Create.Table` for the sidecar. Many-to-many junction tables
  are not added: the command prints one line per junction type naming the `--entity` run it needs. It creates the
  `--output` directory and any missing parents, refuses an `--output` that is a file (exit 2), and never
  overwrites a file. `migrate:check` compares the live schema with entity metadata, writes nothing and
  exits 1 on any error. A fork calls `SchemaChecker.Check` from its own tests and asserts no errors,
  from an `async` test method (`Check` does sync database work, see the `ISqlSugarClient` rule above);
  it needs the application's DI-configured `ISqlSugarClient`, which supplies the table prefix and the
  translation-sidecar policy.
  On Oracle, `migrate:check` skips the type and length checks with one warning. On SQL Server it warns
  about non-Unicode string columns, and on MySQL and MariaDB about string columns whose character
  set is not utf8mb4. Application queries and writes stay on SqlSugar.
  On MySQL and MariaDB, `migrate` and `Database:MigrateOnStartup` read the default character set
  and collation of the database and the default collation of each existing core table when
  migrations are pending, in `MigrationHost.ApplyAsync` before the runner executes anything
  (`Utf8Mb4Defaults`). If one is not utf8mb4 they refuse with a `MigrationFailedException`: nothing
  is applied or changed, and the message names what it found and the `ALTER DATABASE` and
  `ALTER TABLE ... CONVERT TO` statements to run; when the database already defaults to utf8mb4 the
  table statements end in its collation. The migration type map stays free of a character set, so a
  column takes its table's default.
- **`files:sweep` removes orphaned blobs.** It is a command like the migration ones
  (`MigrationCli` dispatches it; `FilesSweepCommand` implements it): a dry run unless `--apply`,
  skipping blobs younger than `--min-age-hours` (default 24) and any blob a `files` row references,
  trashed rows included. It prints its storage and database targets first, and `--apply` refuses
  (exit 3) when over 50% of the eligible blobs are orphans unless `--force`. It lists through
  `IFileStorage.ListAsync`. Exit 0 ok, 1 failure, 2 usage.
- **`auth:unlock --email <email>` clears a login lock from the server.** `MigrationCli` dispatches it and
  `AuthUnlockCommand` implements it. With `Redis:ConnectionString` set it calls `ILoginAttemptThrottle.ResetAsync`
  (the Redis throttle) and exits 0; without Redis the count is in the API process's memory, so it says a restart
  clears it and exits 1. A missing or over-long `--email` (`EmailAddress.IsUsable`, cap `EmailAddress.MaxLength`,
  the `email` column length) exits 2. It never echoes the email.
- **Outbound JSON is camelCase** everywhere (`JsonSerializerDefaults.Web`).
- **The unified response envelope** wraps every REST response: `{success, data, meta?}` or
  `{success:false, error:{code, message, details?, traceId?}}` (`src/Struo.Api/Http/Envelope.cs`,
  `EnvelopeResultFilter.cs`).
- **Metadata is scanned once at startup and cached** in a singleton `IMetadataProvider` — the scan
  itself never re-runs per request (`MetadataScanner.Scan`, called from `AddStruoMetadata`).
- **Contradicting or mismatched field declarations stop startup.** A `[CmsField]` property whose
  type its interface does not accept, `IsJson` on a single-value property, `[ColumnShape]` on the
  wrong type, `MultiSelect`/`CheckboxGroup` without `[CmsOptions]`, a `[Navigate]` foreign-key name
  that is not a property, and a collection with no field GraphQL can write each throw at startup,
  never later; the rules are in `docs/ai/conventions.md`, "Contradicting declarations are rejected
  at startup".
- **Query DSL paths are whitelist-validated** against scanned metadata before any SQL is built
  (`QueryValidator`) — an unknown filter/sort/relation path is rejected, never passed through.
  `QueryValidator` also enforces RBAC on every collection a relation path traverses, not just the root
  — see `docs/ai/conventions.md`'s "Input validation at boundaries".
- **RichText is sanitized server-side** before required-field validation, via `RichTextCleaner`
  (`src/Struo.Application/Query/Write/RichTextCleaner.cs`), which wraps `IHtmlSanitizer` plus
  blank-document coercion. Non-translatable RichText fields are sanitized in `ItemDeserializer.cs`;
  translatable ones are sanitized separately, per locale, in `ItemWriteSideSync.SyncTranslationsAsync`
  (`ItemWriteSideSync.cs`). Skipping this means stored HTML reaches every read path — REST, GraphQL,
  and the admin SPA's renderer — unsanitized: `IHtmlSanitizer`/`RichTextCleaner` is this repository's
  only server-side XSS control for RichText fields.
- **Immutable update patterns**: domain/query model types are `record`s with `init` properties, updated
  via non-destructive `with` expressions, not mutated in place — anything that flows through the
  metadata cache or the query pipeline is shared, longer-lived state, and an in-place mutation there
  would be visible to every subsequent caller.
- **Migrations are the only schema source.** The core migrations
  (`src/Struo.Infrastructure/Migrations/Core/`) create the framework tables and seed the languages,
  RBAC and the bootstrap admin; a fork's own migrations create its collections' tables (the blog sample's
  template carries its own, which `sample:install` copies into the host project's `Migrations/` directory). The host never creates or alters a table
  itself. `StartupMigrationGate` runs before the host serves: with `Database:MigrateOnStartup` set it
  applies pending migrations under the migration lock; otherwise it refuses to start while migrations
  are pending (the message says to run `migrate`) or while the framework tables exist without a
  migration history (the message says to run `migrate:baseline`). `MigrateOnStartup` defaults to
  `false` in every environment, so a deployment runs `migrate` as a step of its own. In Development the
  gate also runs `SchemaChecker` and fails startup when the schema differs from the entity model.
  The seed runs only as part of `migrate` or `MigrateOnStartup`.
  `migrate:baseline` joins a database built by v0.8.x CodeFirst: it records the migrations that
  match the v0.8 schema (core up to `SeedCoreData`, plus every non-core one) as applied without
  running them, and refuses when migration history already exists or the core tables are missing.
  Tests: app-level hosts (`ApiFactory`) run the migrations with `MigrateOnStartup=true`; unit harnesses
  build tables with `db.CodeFirst.InitTables(...)`. That is safe only because `CoreSchemaParityTests`
  (SQLite) and `CoreMigrationsLiveTests` (PostgreSQL, SQL Server, MySQL, MariaDB) prove CodeFirst and
  the core migrations build the same structure. SqlSugar's default `InitTables` also drops columns
  absent from the entity, which is why no running application uses it — see
  `docs/ai/decisions/migrations-are-the-only-schema-source.md`.
- **A Password-interface field is write-only.** Like a Hidden field it is never projected on read (item
  reads, expansions, translation maps, revision snapshots) and refused by name in a filter, sort,
  `fields`, facet, aggregate or relation path; `FieldMetadata.IsNeverSent()` is the one test for both.
  Unlike a Hidden field it stays in `/api/schema`, so the admin can render its input, and it stays
  writable. The value is stored as sent: nothing hashes it. `Searchable = true` on it fails the scan.
  The admin input starts empty and an update leaves an empty one out, so the stored value is kept.
- **Hidden fields are never projected on read** — `[CmsField(Hidden = true)]` is excluded from schema,
  GraphQL, item projections, and query filtering/search/sort. This is a **read-side exclusion only**
  on REST: `Hidden` plays no part in either write-path allowlist. `ItemDeserializer.cs`'s create/update
  allowlist admits every declared field that isn't `IsSystem`/`ReadOnly`, `Hidden` or not, and
  `ItemService.UpdateCoreAsync`'s merge-overlay applies the same `IsSystem`/`ReadOnly` check alone — so
  a client that already knows a hidden field's name can still set it via a normal REST create/update.
  GraphQL is stricter here:
  `CollectionSchemaBuilder` (`src/Struo.Api/GraphQl/CollectionSchemaBuilder.cs`) excludes
  `Hidden`/`ReadOnly`/`IsSystem` fields from every create/update input type, so a hidden field never
  appears as a GraphQL mutation argument in the first place. Do not rely on `Hidden` alone as a write
  guard for a privileged column; pair it with `ReadOnly` (or keep the field off the write path some
  other way) if it must never be client-writable.

## Task playbooks (condensed — see `docs/ai/task-playbooks.md` for the full form)

1. **Add a collection** — new entity class inheriting `AuditableEntity`, with `[CmsCollection]`/`[CmsField]`,
   in the host project's `Content/` directory (the host assembly is scanned with no configuration) or in a
   separate content class library. A class library's assembly is wired into `Struo:ContentAssemblies` via
   `appsettings.Development.json`, an environment-variable override, or the fork's own
   configuration — not the shipped `appsettings.json`, which stays `[]`
   (`TemplateInvariantsTests.Shipped_appsettings_declares_no_content_assemblies` asserts it;
   changing that file on purpose means updating or removing that test as part of the same change)
   — plus a `ProjectReference` from `Struo.Api`; grant RBAC. Create the table with a migration: run
   `make:migration <Name> --entity <Type> --output <dir> [--namespace <Ns>]` (`<dir>` is the `Migrations/`
   directory of the project that holds the entity; the file includes the translation sidecar's table, and a
   many-to-many junction table needs its own run per the lines the command prints), review the generated
   file, then run `migrate`.
   Gate: `dotnet build && dotnet test`.
2. **Add a field type** — swapping an editor for an existing `FieldInterface` is frontend-only
   (`frontend/src/lib/fieldTypes/registry.ts`). A genuinely new `FieldInterface` value touches
   the backend enum, `MetadataScanner`, `src/Struo.Api/GraphQl/SchemaTypeMapper.cs` (an unmapped
   member fails GraphQL schema build, which surfaces as a misleading `ObjectDisposedException` on
   `IServiceProvider` during host startup rather than a clear error — see
   `docs/ai/task-playbooks.md` Playbook 2b), possibly the `FieldInterfaceSets` groupings that
   `SqlSugarClientFactory` reads for column widening (`FieldInterfaceSetsTests` has one row per
   member and fails until the new one is added), and — both required —
   `frontend/src/lib/fieldTypes/types.ts`'s type union/`ALL_FIELD_INTERFACES` and its `registry.ts`
   component. Then regenerate
   `schema/interfaces.json` — required for *every* new member, whether or not a collection uses
   it yet — and `schema/core-collections.json` too if the value is used by a core collection
   (`schema/README.md`; one command does both). A new `RelationInterface` member likewise needs
   an entry in `frontend/src/lib/relationInputKind.ts`, or the relation renders read-only at
   runtime — `pnpm test`'s schema-contract test (`frontend/tests/schemaContract.test.ts`) is what
   catches the missing entry first. Gate: all four standing gates; a live run on each backend
   you verify against if you touched column mapping.
3. **Add an endpoint** — new controller under `src/Struo.Api/Controllers/`, envelope-friendly return
   values, `[Authorize(AuthenticationSchemes = AuthSchemes.CookieOrBearer)]` on any action that must not
   be anonymous, new core domain exceptions mapped in `DomainErrorMap` (a fork's own error derives from `StruoDomainException` instead, no map arm needed). Gate: `dotnet build && dotnet test`.
4. **Add a migration** — a new FluentMigrator class in the fork's migrations directory, versioned
   `yyyyMMddHHmm` and deriving from `StruoMigration`; `make:migration <Name> --output <dir>` writes the
   skeleton. Use portable calls (`Create`/`Alter` with `AsString`, `AsGuid`, …; `AsJson(Db)`,
   `AsLongText(Db)` and `AsTimestamp(Db)` for the types that differ), and branch on
   `StruoMigration.Db` only where a backend needs its own form. Forward-only: never edit a migration
   that may already be applied anywhere — add another. Apply it with `migrate`; `migrate:preview`
   prints the pending DDL first. Gate: `dotnet build && dotnet test`, plus `migrate` and
   `migrate:check` against a disposable database of the backend the deployment actually uses.
5. **Change the admin SPA** — only when metadata isn't enough (new field editor, theming, i18n, a
   bespoke view); the SPA never hardcodes a collection's fields/columns/labels. Gate: `pnpm test &&
   pnpm build`.

## Verification

The **four standing gates** — the same ones CI runs on every push/PR — are `dotnet build`,
`dotnet test`, `pnpm test` and `pnpm build` (the latter two from `frontend/`). Run whichever apply to
your change; run all four before anything touching both the backend and the frontend.

`dotnet test` includes `CoreSchemaSnapshotTests`, which fails when a core collection/field change has
not been mirrored into `schema/core-collections.json`, an enum change into `schema/interfaces.json`,
or a change to the core GraphQL schema into `schema/core-graphql.graphql`;
`pnpm test` includes `frontend/tests/schemaContract.test.ts`, which fails when the admin SPA cannot
handle what those snapshots describe — including a `FieldInterface` or `RelationInterface` member the
frontend has no mirror for, whether or not any collection uses it.
Regenerate with `UPDATE_SCHEMA_SNAPSHOT=1 dotnet test --filter CoreSchemaSnapshot` (bash) and commit the
result — see `schema/README.md` for the full contract, including the PowerShell form of that command.

The documentation guards in `tests/Struo.Tests.Template/Documentation/` scan this repository's agent
documents and code. This repository holds no manual: it is written in its own repository. When
`STRUO_MANUAL_ROOT` is set, the guards also read the `.md` files under the directory it names, which
is how the manual's repository runs them over its text; a set variable naming a missing path or a
file fails them, and an unset or blank one means no manual is scanned. A CI step in the `backend` job,
which runs in the template repository only, fails when a tracked file other than the two root changelogs
names a path into an in-repository manual.

`StaticHostHeadersGuideTests` compares the page headers of the admin image's nginx template
(`frontend/nginx/default.conf.template`) with the manual's "Deployment" chapter. With no manual
configured there is nothing to compare, so the comparison runs in the manual's repository; a change to
those headers needs a manual fix list for that chapter.

**Any change to DB behavior** (a migration, a `SqlSugarClientFactory` column-mapping change, a
query-building change) **should be verified against a live instance of whichever database this
deployment is actually configured for** — SQLite passing is not evidence of correctness on any other
backend, and the SQLite suite is a development convenience, not the portability guarantee. A project
built on this template verifies against the database(s) it actually uses; a change to the original
template project itself is verified against every backend available locally (PostgreSQL, SQL Server,
MySQL, MariaDB, SQLite, and Oracle when an instance exists).

The verified backends, and how long the whole suite takes on each with
`STRUO_TEST_BACKEND=<backend> dotnet test` (maintainer's machine, warm build):

| Backend | Verified version | Full suite |
|---|---|---|
| SQLite (switch unset) | — | ≈ 3 min |
| MySQL | 8.4.11 | ≈ 4 min |
| MariaDB | 11.8.9 | ≈ 3.5 min |
| SQL Server | 2025 (17.0, CU6) | ≈ 5 min |
| PostgreSQL | 13.2 | ≈ 12 min |

- **A live run is strongly recommended for every DB-behavior change**, on each verified backend
  you have. It is a local responsibility, not a CI gate — CI deliberately runs the SQLite suite
  only, because mandating a specific engine in CI would privilege one backend over the
  replaceability the ORM abstraction exists to preserve.
- **A green run on one backend is not evidence for another.** The divergences below are
  type/column-semantics issues, exactly the class the ORM does *not* abstract away. Oracle has no
  verified run at all; a fork on Oracle needs its own live check before relying on a change.

The portability rule that governs application code is "all DB access through SqlSugar, zero vendor
SQL" (see Invariants). That rule keeps *query and command* code portable. It does not make *type
mapping, column semantics, or DDL* portable, and this codebase has concrete counterexamples — which
is why the verification above is per-backend rather than per-codebase. This codebase has documented,
specific divergences: a `DateTime` property with no `[ColumnShape(TimestampWithTimeZone)]` maps to
`timestamp without time zone` on PostgreSQL — the reason `UserSession.CreatedAt`/`ExpiresAt` carry
that shape explicitly — while SQLite has no real column types to show the difference; and a SqlSugar
`ConditionalType.Equal` filter that binds a text value against a `uuid`/`bigint` column throws
`42883` on PostgreSQL ("operator does not exist") but passes silently on SQLite, whose loose typing
accepts the comparison without complaint. The filter DSL never builds that comparison: it parses
each value to the column's type, and a string operator on a column that is not text is a 400 before
any statement runs. The other documented divergences each have a decision file:

- integer `AVG`/`SUM` on SQL Server — `docs/ai/decisions/aggregate-average-per-backend.md`;
- `Guid` ordering on SQL Server — `docs/ai/decisions/guid-ordering-per-backend.md`;
- cancellation on SQL Server —
  `docs/ai/decisions/sqlserver-cancellation-surfaces-as-sqlsugar-exception.md`;
- CodeFirst index-name length limits —
  `docs/ai/decisions/migrations-are-the-only-schema-source.md`;
- per-backend column literals — `docs/ai/decisions/column-type-map-per-backend-literals.md`;
- UTC instants in `TimestampWithTimeZone` columns on PostgreSQL and SQL Server —
  `docs/ai/decisions/timestamptz-columns-are-utc-instants.md`;
- `READ_COMMITTED_SNAPSHOT` on SQL Server databases —
  `docs/ai/decisions/sqlserver-requires-read-committed-snapshot.md`;
- which database failures answer `503 DATABASE_UNAVAILABLE` on each backend —
  `docs/ai/decisions/a-database-that-cannot-serve-answers-503.md`.

Configure `Testing:PostgresConnection` to a disposable database whose name contains `test`: the migration
tests write into it directly, and the other live suites use its server and login to create their own
databases and its name as the name base. The test resolves it from the `STRUO_TEST_PG_CONNECTION`
environment variable first, falling back to the `Testing:PostgresConnection` key in
`src/Struo.Api/appsettings.json`/`appsettings.Development.json` if the env var is unset — or verify
directly against a real PostgreSQL instance. Add `GSS Encryption Mode=Disable` to the PostgreSQL test
connection string: otherwise every new connection tries GSS first, and time-sensitive tests such as
`MigrationLockLiveTests` can time out. The migration
subsystem's live tests (`CoreMigrationsLiveTests` applies the core migrations, runs `SchemaChecker` over
the result and compares it with what CodeFirst builds) also run on SQL Server, MySQL and MariaDB
(MariaDB on the `MySql` dialect). They
resolve `STRUO_TEST_SQLSERVER_CONNECTION` / `Testing:SqlServerConnection`,
`STRUO_TEST_MYSQL_CONNECTION` / `Testing:MySqlConnection` and `STRUO_TEST_MARIADB_CONNECTION` /
`Testing:MariaDbConnection`, apply the same `test`-in-the-name guard, and are reported as skipped, with the
variable that would enable them, when a connection is unset. The
configured database must exist beforehand, for every live suite: the migration tests run in it, and
the other suites connect to it to list and drop the databases they create. SqlSugar's
`CreateDatabase` cannot create a SQL Server database whose name contains a hyphen.

`LiveRepositoryTests` runs on every backend whose test connection is configured, independent of
`STRUO_TEST_BACKEND`; `PostgresOnlyTests` holds the PostgreSQL-specific ones. Each class creates a
fresh database per configured backend and drops it at class teardown, named and guarded the same way
as the API host databases below, so the login needs the same create and drop rights. The leftover
cleanup below covers these databases too.

**`STRUO_TEST_BACKEND`** selects the backend the tests run on: `Sqlite` (the default),
`PostgreSQL`, `SqlServer`, `MySql` or `MariaDb`, case-insensitive. An invalid value, or a live
backend without its test connection, fails the run with a message naming what to set. The switch
moves both kinds of test database:

- **API test hosts** (`ApiFactory` and the CORS host): each instance gets its own database, named
  from the configured test database, the host's purpose, a sequence number and a run id, and
  creates and drops it itself.
- **Unit harnesses** take their database from `TestBackend.CreateUnitDatabase()`. With the switch
  unset that is a SQLite temp file. On a live backend it is a database leased from a per-backend
  pool on the first read of its `ConnectionString` or `Name`, so a test that never opens it creates
  nothing. Every lease is empty; disposing drops all its tables and returns it. A database that
  cannot be emptied (an open transaction holding locks, a view, leftover tables) is dropped; the pool
  creates a new one on a later lease. Pool databases are named `<stem>_unit_<seq>_<runId>`.

The test login therefore needs create and drop database rights, and every generated name contains
`test`. MySQL and MariaDB test databases are created as utf8mb4, because SqlSugar's
`CreateDatabase` uses utf8mb3 unless the connection string names utf8mb4. Run MySQL with the
server's default strict `sql_mode`: non-strict mode silently truncates or replaces values, which
hides length and charset bugs.

A test that only means something on SQLite carries `[SqliteOnlyFact("reason")]` or
`[SqliteOnlyTheory("reason")]` and is skipped on a live backend with a reason starting
"SQLite-only:"; a live run skips 17 of them. `SqliteTestDatabaseUsageTests` fails when a test
outside the Support library (`tests/Struo.Tests.Support/`) or a test project's own top-level
`Support/` folder uses `SqliteTestDatabase` or `SqliteTempTestDatabase` directly, so every other
test follows the switch.

Pool databases are dropped when the test run finishes. On MySQL and MariaDB a discarded database
whose holder connection stays open survives until that connection closes, and a crashed or killed
run can leave databases behind on any backend. After a live run, this drops them on the selected
backend:

```
STRUO_TEST_BACKEND=<backend> STRUO_TEST_DROP_LEFTOVERS=1 dotnet test --filter "FullyQualifiedName~Drop_leftover_databases_on_request"
```

It skips the current run's databases and force-drops every other run's, so do not run it while
another suite uses the same server. It matches names derived from the configured test database
name, so a longer configured name that starts with the same stem can match too.

**The live tests disable Npgsql pooling, deliberately.** Reuse of a pooled physical
connection across a connection-close boundary made the repository suite go red locally with a
`WSA_OPERATION_ABORTED` socket abort; `PgTestConnectionString.DisablePooling` gives each test its own
physical connection. Pooling is off for every live PostgreSQL connection the tests use, including
the API test hosts under `STRUO_TEST_BACKEND=PostgreSQL`. That is test isolation, not tolerance — no
retry, no swallowed exception, no relaxed assertion, and every test still runs real DDL and DML
against a real PostgreSQL. Two things worth knowing before you touch it:

- **If this suite turns red, check whether pooling was re-enabled before assuming you caused it.** The
  abort is not branch-specific and which test goes red is not stable. Setting `Pooling=true` in
  `STRUO_TEST_PG_CONNECTION` restores the reproduction on purpose — `DisablePooling` honours an explicit
  caller choice — and the expected casualty is `Resolved_connection_disables_pooling`, which says so.
- **The mechanism is still unknown, and production was never observed to hit it — but that is a
  non-observation, not a proof of safety.** Don't upgrade it to one.

`PgTestConnectionString`'s class doc points to `docs/ai/decisions/pg-test-connection-pooling.md` for the
full write-up.

**E2E** (`pnpm e2e` for the `core` Playwright project; `pnpm e2e:sample` needs the sample installed with
`./struo sample:install` and migrated; the `sample` project exists only while `frontend/e2e/sample/` does) is a further check for changes
to user-facing flows — locally it needs a live API and a migrated database (run
`./struo migrate` once, or set `Database:MigrateOnStartup=true` in local
configuration; a local database built by v0.8.x CodeFirst needs `migrate:baseline` once instead), and
it is not one of the four standing gates. `pnpm e2e:layout` runs the `layout-*` projects, which answer every `/api`
request from a mock and so need no API, database or password: they open the pages and dialogs their scenarios list
at phone, tablet and desktop widths and check that nothing is cut off (`layout-chromium` always; `E2E_ALL_BROWSERS=1`
adds Firefox and WebKit, and `E2E_ALL_BROWSERS=1 pnpm e2e:layout --project=layout-webkit` runs one engine). `pnpm e2e:typecheck` type-checks the
`core` and `layout` Playwright specs (`e2e/sample` is not included). CI's `e2e` job runs the `core` project in Chromium against the Compose stack; its `layout` job runs
the layout suite, one job per engine, against the admin image alone; the `sample` project is not run by CI.

## Prohibitions

- Never hand-author a package version. Install via the package manager itself (`dotnet add package`,
  `pnpm add <pkg>`) and let it write the version; NuGet versions are centralized in
  `Directory.Packages.props`. A hand-written NuGet version that doesn't exist on nuget.org fails
  `dotnet restore`; a hand-written `package.json` version that `pnpm` didn't resolve itself won't match
  `pnpm-lock.yaml`, and CI's `pnpm install --frozen-lockfile` refuses to proceed. Exception:
  `frontend/pnpm-workspace.yaml` hand-writes bounded
  transitive-dependency `overrides:` ranges for advisories a package hasn't picked up yet — that is the
  one place versions are legitimately hand-authored; see `frontend/pnpm-workspace.yaml` for why every
  entry there carries an upper bound.
- While the project targets .NET 10, never move `Microsoft.OpenApi` to 3.x.
  `docs/ai/decisions/microsoft-openapi-stays-on-2x.md` has the evidence and when to revisit.
- While the project targets .NET 10, never move a package versioned with .NET (`Microsoft.AspNetCore.*`,
  `Microsoft.Extensions.*`, `Microsoft.Bcl.Cryptography`, `Microsoft.Data.Sqlite`,
  `System.Security.Cryptography.Pkcs`) to 11.x, nor `Npgsql` or `Serilog.AspNetCore`, whose 11.x
  requires `Microsoft.Extensions.*` 11.x.
  `docs/ai/decisions/dotnet-versioned-packages-stay-on-10x.md` has the evidence and when to revisit.
- Never add a business collection to core: anything under `src/Struo.*` except `Content/` and
  `Migrations/` in `src/Struo.Api`, which belong to the fork. New content goes in those two directories or
  in a separate content class library; in the template repository they stay empty (a step of the CI
  `backend` job that runs only there fails on a tracked file in them), and the blog sample reaches a
  working tree only through `sample:install`.
  Nothing mechanically stops a business collection elsewhere in `src/Struo.*`; the cost lands on every fork
  that pulls an upstream update, since it inherits business content mixed into what is supposed to be
  reusable core.
- Never reintroduce a sample reference into `Struo.Api` (no `ProjectReference` from
  `Struo.Api.csproj` into `templates/`, no default `Struo:ContentAssemblies` entry for it) — the first is
  caught by `TemplateInvariantsTests.Host_project_has_no_project_reference_into_templates` (Hard
  constraints), the second by `Shipped_appsettings_declares_no_content_assemblies`.
- Never commit `src/Struo.Api/appsettings.Development.json` — it is gitignored and holds local secrets.
- **Never add documentation the reader does not need in order to act.** `docs/ai/conventions.md`,
  "Only the current state" names the section that bans change narratives, misplaced evidence, and
  oversized comments. This cuts *both* ways: do **not** delete a load-bearing caveat (an
  unverified claim, a backend divergence, a security consequence, an honest "the mechanism is
  unknown") to make prose read cleaner — that is a correctness regression. The test is "would a
  reader act differently without this?", never "is this long?". `docs/ai/conventions.md`, "How
  documentation is written", has the full rule for each audience and the anti-patterns.

## Where to read more

- The user manual, in English and Traditional Chinese, is published at
  `https://jimmy-yu-uu.github.io/struo-cms-official-site/`. English chapters are at
  `https://jimmy-yu-uu.github.io/struo-cms-official-site/guide/NN-name`, Traditional Chinese at
  `https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/NN-name`. It is written
  in its own repository, `jimmy-yu-UU/struo-cms-official-site`, not here. A snapshot of the manual for
  each released minor from 0.41 on is at
  `https://jimmy-yu-uu.github.io/struo-cms-official-site/v<major>.<minor>/guide/NN-name`; a fork
  that has not merged the latest core reads the snapshot of the minor it is on.
- `https://jimmy-yu-uu.github.io/struo-cms-official-site/llms.txt` lists the English chapters
  for agents; `https://jimmy-yu-uu.github.io/struo-cms-official-site/llms-full.txt` holds their
  full text.
- A change that alters behaviour the manual documents needs a manual fix list: the chapters (by title,
  with the section) that disagree with the code, what each should say, and the code that shows it.
  Hand the list over with the change; the chapters are not edited here.
- `docs/ai/architecture.md`, `docs/ai/conventions.md`, `docs/ai/task-playbooks.md` — this reference set.
