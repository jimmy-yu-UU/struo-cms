# 2. Architecture

After forking StruoCMS, you will add your own content models and potentially swap out infrastructure components. Before making changes, it helps to understand how the codebase is layered, where the core/sample boundary sits, and which pieces are designed to be replaced.

## Four projects and the dependency direction

The backend solution under `src/` is split into four projects, each with a clear responsibility:

- **`Struo.Domain`**: Pure domain types.
- **`Struo.Application`**: Application-layer interfaces, configuration options, and query/security contracts.
- **`Struo.Infrastructure`**: SqlSugar wiring, authentication, file storage, health checks, and DI extensions.
- **`Struo.Api`**: The ASP.NET Core host—controllers, GraphQL, Scalar, Serilog, the host composition behind `AddStruoCms()`, and the fork-owned `Program.cs`.

Dependencies strictly flow in one direction:

- `Struo.Domain` depends on nothing.
- `Struo.Application` depends on `Struo.Domain`.
- `Struo.Infrastructure` depends on `Struo.Application` and `Struo.Domain`.
- `Struo.Api` depends on `Struo.Application` and `Struo.Infrastructure` (it never references `Struo.Domain` directly, reaching it only through the two middle layers).

`Struo.Domain` has zero `PackageReference` or `ProjectReference` entries—not even SqlSugar persistence attributes appear on domain types.

::: info Test projects and `InternalsVisibleTo`
The backend test suite (`tests/Struo.Tests`) references all four projects alongside `tests/Struo.Tests.Support` and the test-only `tests/Struo.Tests.Fixtures` and `tests/Struo.Tests.InvalidFixtures`.

`Struo.Api`, `Struo.Application`, and `Struo.Infrastructure` each grant `InternalsVisibleTo` to `Struo.Tests`. If your fork renames the test project, update all three `InternalsVisibleTo` declarations together.
:::

## The core/sample boundary

The core consists of everything under `src/Struo.*` plus the eleven framework entities persisted by the platform itself (listed in `FrameworkEntityTypes.All`).

A framework table's physical name is `Database:TablePrefix` plus its base name. The prefix defaults to `struo_`, so `User` maps to `struo_users`; setting an empty prefix uses the base name directly. Sample and fork collections are never prefixed.

| Entity | Base name | Collection (`[CmsCollection]`) |
|---|---|---|
| `Language` | `languages` | Yes |
| `File` | `files` | Yes |
| `FileTranslation` | `file_translations` | No |
| `MediaFolder` | `media_folders` | Yes |
| `User` | `users` | Yes |
| `Role` | `roles` | Yes |
| `Permission` | `permissions` | Yes |
| `UserRole` | `user_roles` | Yes |
| `Revision` | `revisions` | No |
| `SiteSettings` | `site_settings` | No |
| `UserSession` | `user_sessions` | No |

The seven rows marked **Yes** carry `[CmsCollection]` and are exposed as full collections; the remaining four are framework tables only.

Two folders outside `src/Struo.*` are also part of the core and must be kept when forking:

- **`frontend/`**: The Vue 3 admin SPA.
- **`schema/`**: Contract snapshots checked by the schema gate to keep frontend and backend contracts aligned.

Framework tables are created and maintained by the core migrations in `Struo.Infrastructure`:

- `CreateCoreSchema`: Creates the framework tables.
- `SeedCoreData`: Seeds initial languages, roles, and the bootstrap admin account.
- `AddLanguageCodeUniqueIndex`: Adds a unique index on language `code`.
- `CreateRoleCapabilities` and `DropRoleCapabilities`: Creates and then drops a `role_capabilities` table, so a fully migrated database contains no `role_capabilities` table.
- `ConvertStringColumnsToUtf8Mb4`: Converts core table string columns to `utf8mb4` on MySQL/MariaDB (a no-op on other backends).
- `AddFileStorageKeyIndex`: Adds an index on `files.storagekey` for `files:sweep` blob reference lookups.

All migrations are applied via the `migrate` command or `Database:MigrateOnStartup`. The API never creates tables directly from entity classes, and migrations for custom collections belong to the fork. The optional blog sample lives as template files in `templates/samples/blog/` and is copied into `src/Struo.Api` (entities and migration alike) only when you run `./struo sample:install`. Framework code never references anything under `templates/`—an automated test enforces this boundary.

## One declaration drives everything

A single entity class declaration defines five interfaces at once: the database table schema, REST endpoints, GraphQL schema, query DSL, and admin SPA form.

Rather than splitting persistence and CMS definitions into separate models, a content entity carries both sets of attributes on the same class:

- SqlSugar attributes: `[SugarTable]`, `[SugarColumn]`, `[SugarIndex]`, `[Navigate]`
- StruoCMS attributes: `[CmsCollection]`, `[CmsField]`

Attributes are scanned once at startup and cached in a singleton metadata provider; they are never rescanned per request.

## What can be swapped, what can't

### Swappable components

- **Database engine**: The five `Database:DbType` values map one-to-one to SqlSugar's `DbType`, swapping the underlying provider rather than SqlSugar itself. Migrations resolve column types through the vendor-neutral `[ColumnShape]`/`ColumnTypeMap` layer and the `AsShape`, `AsJson`, `AsLongText`, and `AsTimestamp` helpers so all five engines share a single migration set (see Chapter 1 for verification status).
- **File storage backend**: Exposed through `IFileStorage`, with built-in implementations for local disk and S3-compatible storage.
- **Search provider**: Exposed through `ISearchProvider`. Core registers `NullSearchProvider` via `TryAddScoped` as a no-op placeholder; until a fork registers its own implementation, search falls back to the built-in `LIKE` scan.
- **Change notifications**: Exposed through `IItemChangeListener`. Core registers `ItemChangeNotifier` by default; no listeners are registered out of the box, and forks can register as many as needed.
- **Identity stores**: Identity persistence sits behind seven interfaces under `Struo.Application/Security/`. Core registers each `SqlSugar*` implementation with `AddScoped` inside `AddStruoInfrastructure` (not `TryAdd`). To replace one, register your custom implementation after calling `AddStruoCms()` so the later registration wins.
  - The seven interfaces are `IUserCredentialStore`, `IUserAccountStore`, `IPermissionGrantStore`, `IRolePermissionStore`, `ISuperAdminDirectory`, `IExternalUserStore`, and `IUserSessionStore`.

### Non-swappable components

- **SqlSugar and core persistence**: Every content entity carries SqlSugar attributes directly and inherits its semantics. `IItemRepository` has only one implementation (`SqlSugarItemRepository`) and is not a removable ORM abstraction.
- **FluentMigrator**: Every migration derives from `StruoMigration` (a FluentMigrator base class), and the `migrate` CLI commands are built directly on it.

::: warning Caution: Reviewing SqlSugar upgrades
A major SqlSugar upgrade—or a semantic change to an attribute such as `[SugarIndex]`—directly affects every entity class in your fork, and core cannot shield you from it. Before upgrading, check the `SqlSugarCore` version in `Directory.Packages.props` and review its changelog.
:::

::: details Advanced details: `SqlSugarClientFactory` conventions and raw SQL exceptions
**Built-in factory conventions (no fork setup required)**:
- Bare JSON column widths for framework tables are computed internally by `SqlSugarClientFactory`.
- Translation sidecar unique indexes are derived by `TranslationSidecarIndexPolicy` and applied by the same factory.
- Soft-delete query filtering (`db.QueryFilter.AddTableFilter<ISoftDeletable>`) is registered automatically by the same factory.

**Database access invariant and raw SQL exceptions**:
All application queries go through SqlSugar, and schema and seed changes go through FluentMigrator migrations. Core maintains exactly four deliberate raw-SQL string exceptions:
1. Subquery wrappers for relation-filter pushdown.
2. Migration lock statements (`MigrationLockSql`).
3. Read-only system catalog queries for indexes (`IndexCatalog`).
4. The SQL Server startup check reading `READ_COMMITTED_SNAPSHOT`.

Additionally, three typed catalog reads on MySQL/MariaDB inspect column character sets and database/table default character sets, using a string only for the catalog table name. See [Chapter 21](21-schema-and-upgrades.md#the-four-raw-sql-exceptions-in-core) for details.
:::

## Technology stack

| Layer | Technology | Version or source |
|---|---|---|
| .NET SDK | 10.0.0 (`rollForward: latestMinor`) | `global.json` |
| Backend build | `net10.0`, nullable, warnings as errors | `Directory.Build.props` |
| Dev database | PostgreSQL `17-alpine` | `docker-compose.yml` |
| Dev cache | Redis `7-alpine` (cache + session tickets) | `docker-compose.yml` |
| API docs | Scalar (Mars theme, default JS/Axios) | `Struo.Api` |
| Frontend framework | Vue 3.5.x, Vite 8.3.2, TypeScript 6.0.x | `frontend/package.json` |
| Frontend styling | Tailwind CSS 4.3.x, shadcn-vue | `frontend/package.json` |
| UI & editor | reka-ui 2.10.x, TipTap 3.31.x | `frontend/package.json` |
| State & routing | Pinia 4.x, vue-router 5.x, vue-i18n 11.x | `frontend/package.json` |
| Frontend testing | Playwright 1.63.x, Vitest 4.1.x | `frontend/package.json` |
| CI version pins | Node 24, pnpm 10, .NET SDK `10.0.x` | `.github/workflows/ci.yml` |

- **Shared build settings and SDK pins**: `Directory.Build.props` applies solution-wide, so new projects added by a fork inherit it automatically. The `10.0.0` + `latestMinor` pin in `global.json` and the `10.0.x` SDK installed in CI are independent.
- **Outer-layer packages**: `Struo.Api` carries GraphQL, OpenAPI, and Serilog; `Struo.Infrastructure` carries `SqlSugarCore`, FluentMigrator, S3, password hashing, and image processing (see each `.csproj`). When `Redis:ConnectionString` is configured, Redis stores cookie-authentication session tickets in addition to acting as the distributed cache.

## Request lifecycle

Before reaching a controller or GraphQL executor, every HTTP request passes through middleware in this exact order:

1. `X-Content-Type-Options: nosniff` header
2. Serilog request logging
3. CORS
4. Global exception handling
5. Authentication
6. Authorization
7. CSRF protection
8. Permission resolution
9. Rate limiter
10. Controller or GraphQL endpoint

::: info Why exception handling precedes authentication
Global exception handling is deliberately placed ahead of authentication so that any unexpected failure during the authentication stage still returns a properly enveloped `500` response.
:::

Query parameters are validated against scanned metadata by `QueryValidator` before any SQL is generated. Inside controllers, all data access flows through a single path (`IItemRepository` / `SqlSugarItemRepository`); no controller touches `ISqlSugarClient` directly.

::: warning Caution: Keep custom database access inside `async` methods
`ISqlSugarClient` is a single process-wide `SqlSugarScope`. If your fork's backend code accesses the database, keep all database work inside `async` methods. See "Database access and the shared client" in `docs/ai/conventions.md` for the full rules.
:::

## What's next

With the layering and boundaries clear, run the API and admin SPA locally in [Chapter 3: Getting Started](03-getting-started.md).
