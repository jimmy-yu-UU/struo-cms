# Architecture Reference (for AI agents)

This document maps the four backend layers plus the frontend workspace, and describes every
extension point an agent is likely to need when working in a fork of this template. It expands on the
condensed version in `AGENTS.md`. For conceptual background, sections name the manual chapter that
covers it in full, by title; `AGENTS.md`, "Where to read more", says where the manual is.

## Layer map

```
Struo.Domain  <──  Struo.Application  <──  Struo.Infrastructure  <──  Struo.Api
   (nothing)         (→ Domain)           (→ Application, Domain)   (→ Application, Infrastructure)

frontend/            Vue 3 admin SPA (separate pnpm workspace), talks to Struo.Api over REST/GraphQL
```

- **`src/Struo.Domain`** — domain types only: metadata attributes/enums/models (`Metadata/`),
  auditing base types (`Auditing/`), the query AST (`Query/`), localization value types
  (`Localization/`), SEO translation types (`Seo/`). `Struo.Domain.csproj` declares **zero**
  `PackageReference` and **zero** `ProjectReference` entries — it is verified by directly reading the
  `.csproj` file, not by an automated test.
- **`src/Struo.Application`** — application-layer abstractions and use cases: the metadata contracts
  (`Metadata/IMetadataProvider.cs`, `IEntityRegistry.cs`, `IEntityTypeCollector.cs`,
  `IRelationshipGraph.cs`), the query/item contracts (`Query/IItemUseCases.cs`, `IItemRepository.cs`,
  `IRelationExpander.cs`), the write-path validators
  (`Query/Write/Validators/`), file storage and security abstractions (`Files/`, `Security/`),
  options records (`Configuration/`). References only `Struo.Domain`.
- **`src/Struo.Infrastructure`** — the concrete implementations: SqlSugar wiring
  (`Persistence/SqlSugarClientFactory.cs`), the FluentMigrator host, base class, startup gate and CLI
  commands (`Migrations/`), the schema reader, generator and checker (`Migrations/Schema/`), metadata scanning and
  caching (`Metadata/MetadataScanner.cs`, `CachedMetadataProvider.cs`, `EntityRegistry.cs`,
  `RelationshipGraph.cs`, `EntityTypeCollector.cs`, `FrameworkEntityTypes.cs`), the query
  implementations (`Query/SqlSugarItemRepository.cs`, `RelationExpander.cs`,
  `FilterTranslator.cs`/`FilterTranslator.Subquery.cs`), identity (`Identity/`), files (`Files/`), revisions (`Revisions/`),
  settings (`Settings/`), health checks (`Health/`), and the general-purpose `AddStruoXxx`
  DI-registration extension methods (`DependencyInjection/`: `AddStruoData`, `AddStruoFiles`,
  `AddStruoMetadata` (two overloads), `AddStruoInfrastructure`) — the four host-specific ones
  (`AddStruoAuth`, `AddStruoCors`, `AddStruoOidc`, `AddStruoGraphQl`) live in `src/Struo.Api` instead.
  References `Struo.Application` and `Struo.Domain`.
- **`src/Struo.Api`** — the ASP.NET Core host: controllers (`Controllers/`), the GraphQL schema
  (`GraphQl/`), the envelope/error-handling plumbing (`Http/`), authentication/CSRF/CORS wiring
  (`Auth/`), the host composition (`Hosting/`: `AddStruoCms()` registers services, `UseStruoCmsAsync()` builds
  the pipeline and runs the startup checks), and `Program.cs`, the fork-owned entry point that calls them. References `Struo.Application` and `Struo.Infrastructure`.
- **`frontend/`** — a separate pnpm workspace (Vue 3 + Pinia, Tailwind v4 + shadcn-vue), not part of
  the .NET solution dependency graph at all; it talks to `Struo.Api` only over REST/GraphQL HTTP calls.

The dependency direction above is a structural fact of the four `.csproj` files' `ProjectReference`
lists (checked directly: `Struo.Domain.csproj` has none at all; `Struo.Application.csproj` references
only `Struo.Domain`; `Struo.Infrastructure.csproj` references `Struo.Application` and `Struo.Domain`;
`Struo.Api.csproj` references `Struo.Application` and `Struo.Infrastructure`) — nothing scans or asserts
it automatically. The one edge that **is** guarded by an automated test is framework code never
referencing the sample content in `templates/*`: `tests/Struo.Tests.Template/TemplateInvariantsTests.cs`'s
`Host_project_has_no_project_reference_into_templates` reads `Struo.Api.csproj` directly and fails if any
`<ProjectReference>` line mentions `templates`; its sibling
`Shipped_appsettings_declares_no_content_assemblies` asserts the shipped `appsettings.json`'s
`Struo:ContentAssemblies` is empty. The blog sample is not a project: `templates/samples/blog/` holds
uncompiled files that `sample:install` copies into the host project's `Content/` and `Migrations/`
directories, and `No_test_project_has_a_project_reference_into_templates` fails if a test project references
`templates/`. Those two directories and `Program.cs` are the fork's own inside `src/Struo.Api`, and `struo.project.props` at the repository root is the fork's own project identity (set by `./struo project:init`); the
template tracks no file in the first two (a step of the CI `backend` job that runs only in the template
repository fails on one). `tests/Struo.Tests.SampleTemplate` compiles generated copies of the blog templates and
runs their migration and schema check; its project file is the only one that names `templates/`
(`Only_the_sample_template_test_project_names_templates_in_a_project_file`).
`tests/Struo.Tests.Fixtures` is a test-only content project (collections prefixed `fx`) with two
migrations; no host registers it. `tests/Struo.Tests.InvalidFixtures` holds collections the metadata
scan rejects, for the startup-failure tests.

The manual's chapter "Architecture" is the conceptual introduction to this layering.

### ORM coupling

"Database-replaceable" in this template means the SqlSugar *provider*, not the ORM.
`Database:DbType` maps 1:1 onto `SqlSugar.DbType` in `DbTypeMapper.Map`
(`src/Struo.Infrastructure/Persistence/DbTypeMapper.cs`) across five backends; PostgreSQL, SQL Server,
MySQL and MariaDB are verified and Oracle is not (`AGENTS.md`'s "Hard constraints" has the full
backend list and verification status). The
ORM itself is not swappable at the content-project level — every content entity (`using SqlSugar;`,
e.g. `templates/samples/blog/Content/Blog/Article.cs.template`) carries SqlSugar's own
`[SugarTable]`/`[SugarColumn]`/`[SugarIndex]`/`[Navigate]` attributes directly alongside StruoCMS's
`[CmsCollection]`/`[CmsField]`, and CodeFirst's DDL rules (`IsPrimaryKey`, `IsJson` (hook-widened),
`[ColumnShape]` — see the manual's chapters "Defining Collections" and "Field Types and Editors") are
SqlSugar semantics, not a StruoCMS abstraction over them. The sidecar `(fk, locale)` unique is the
exception, not SqlSugar semantics but a StruoCMS abstraction derived from `[CmsTranslations]`
metadata — see the next paragraph. Revisions and soft delete are a different kind of
SqlSugar coupling, not a DDL one: revisions need no extra column and `ISoftDeletable` is a
package-free marker interface, but the soft-delete floor itself is
`db.QueryFilter.AddTableFilter<ISoftDeletable>(e => e.DeletedAt == null)`, registered against the
SqlSugar client in `SqlSugarClientFactory.Create` (see the manual's chapter "Revisions and Soft
Delete", section "Soft delete: `ISoftDeletable`") — a SqlSugar API dependency, just not a DDL
attribute one.
`IItemRepository` (`src/Struo.Application/Query/IItemRepository.cs`, sole implementation
`SqlSugarItemRepository`) is an internal seam inside core, not an ORM-abstraction layer forks are
meant to reimplement to swap ORMs — an entity's SqlSugar attributes stay bound to SqlSugar
regardless of what implements that interface. Consequence: a SqlSugar major-version upgrade, or a
semantic change to an attribute like `[SugarIndex]`, lands directly on every fork's entity classes;
core does not absorb it. Two decisions are the exception: `IsJson` column widening (a `[CmsField]`
property of a structured type gets `IsJson` too) and the
translation sidecar's `(fk, locale)` unique are both derived inside `SqlSugarClientFactory`'s
`EntityService` hook rather than declared per entity, so core absorbs a change to either one on a
fork's behalf. That absorption leans on SqlSugar-internal surface — the hook sets
`EntityColumnInfo.UIndexGroupNameList`, not a documented public API. A SqlSugar upgrade that renames
the property is a compile error, caught immediately; the risk is a *reshape* that leaves the
property itself in place but changes what CodeFirst does with it, which would silently stop deriving
the unique with no build-time signal. `TranslationSidecarIndexPolicyTests`
(`tests/Struo.Tests/Persistence/`) exercises the hook end-to-end against a real `InitTables` run and
asserts the resulting index, so that kind of reshape fails the test suite instead of failing
silently. When bumping core, diff `Directory.Packages.props`'s `SqlSugarCore` version line against
the fork's previous checkout and read that release's changelog before merging.

## Metadata: the single source every other layer derives from

A **collection** is a plain C# class carrying `[CmsCollection]`
(`src/Struo.Domain/Metadata/Attributes/CmsCollectionAttribute.cs`) plus `[CmsField]` on its properties.
At DI-registration time, `MetadataScanner.Scan`
(`src/Struo.Infrastructure/Metadata/MetadataScanner.cs`) reflects over every scanned assembly and builds
one `CollectionMetadata` record per attributed class
(`src/Struo.Domain/Metadata/Models/CollectionMetadata.cs`). That record is the one thing the database
table, REST endpoints, GraphQL schema, and admin SPA form/list all derive from — there is no second
place to declare a route, a GraphQL type, or an admin screen. The scan is eager, happens once, and is
cached in a singleton — nothing about it re-runs per request. See the manual's chapter
"Defining Collections".

## Extension points

For each interface below: what it does, where it lives, its real implementation(s), and how it is
registered. `IMetadataProvider`, `IEntityRegistry`, `IEntityTypeCollector`, `IRelationshipGraph`,
`IItemUseCases`, `IItemRepository`, `IRelationExpander`, `ISearchProvider`, and `IItemChangeListener`
all exist under those exact names in `Struo.Application`.

### `IMetadataProvider`

`src/Struo.Application/Metadata/IMetadataProvider.cs`: `GetCollections()` / `GetCollection(name)` over
the scanned `CollectionMetadata` list. Implementation: `CachedMetadataProvider`
(`src/Struo.Infrastructure/Metadata/CachedMetadataProvider.cs`), a thin read-only wrapper around the
list `MetadataScanner.Scan` produced. Registered as a singleton, constructed directly (not via the
container) in `MetadataServiceCollectionExtensions.AddStruoMetadata`
(`src/Struo.Infrastructure/DependencyInjection/MetadataServiceCollectionExtensions.cs`):
`services.AddSingleton<IMetadataProvider>(new CachedMetadataProvider(collections))`. This is mostly a
consumed seam (GraphQL's `StruoTypeModule`, `ItemsController`, `SchemaController` all read from it) —
a fork extends what it returns by adding `[CmsCollection]` classes to a scanned assembly, not by
reimplementing the interface.

### `IEntityRegistry`

`src/Struo.Application/Metadata/IEntityRegistry.cs`, alongside the `EntityDescriptor` record (CLR
type, field→property map, id property name, eagerly-built property-accessor cache) it operates over.
`Get(collection)` resolves case-insensitively. Implementation:
`EntityRegistry` (`src/Struo.Infrastructure/Metadata/EntityRegistry.cs`), built from
`MetadataScanner.ScanDescriptors`. Registered as a singleton, same construction pattern:
`services.AddSingleton<IEntityRegistry>(new EntityRegistry(descriptors))`
(`MetadataServiceCollectionExtensions.cs`).

### `IEntityTypeCollector`

`src/Struo.Application/Metadata/IEntityTypeCollector.cs`: `CollectForInitTables()` returns every CLR
entity type that needs a database table — scanned collections, their translation sidecars, and M2M
junction types — unioned and de-duplicated against `FrameworkEntityTypes.All`
(`src/Struo.Infrastructure/Metadata/FrameworkEntityTypes.cs`, the eleven framework entity types:
Language, File, FileTranslation, MediaFolder, User, Role, Permission, UserRole,
Revision, SiteSettings, UserSession). Implementation: `EntityTypeCollector`
(`src/Struo.Infrastructure/Metadata/EntityTypeCollector.cs`). Registered as a singleton via the
container: `services.AddSingleton<IEntityTypeCollector, EntityTypeCollector>()`
(`MetadataServiceCollectionExtensions.cs`). Consumed by `StruoCmsStartupChecks`, which hands it to
`StartupMigrationGate` for the Development schema check, and by `make:migration`/`migrate:check` — the
"Migrations are the only schema source" invariant in `AGENTS.md`'s "Invariants" section has the full
rule, and the manual's chapter "Schema Management and Upgrades", section "Migrations are the only
schema source", the concepts.

### `IRelationshipGraph`

`src/Struo.Application/Metadata/IRelationshipGraph.cs`: `Relations(collection)`,
`Resolve(collection, relationName)`, `InboundRestrict(targetCollection)`, plus two default-interface
methods `InboundSetNull`/`InboundCascade` that default to an empty list (so an older implementer, e.g.
a test fake, still compiles). Implementation: `RelationshipGraph`
(`src/Struo.Infrastructure/Metadata/RelationshipGraph.cs`), which also implements a second interface,
`IM2MDescriptorSource`. Registered as a singleton, with the **same instance** bound to both interfaces
plus its own concrete type (`MetadataServiceCollectionExtensions.cs`):
```csharp
var graph = new RelationshipGraph(collections, collectionTypes);
services.AddSingleton<IRelationshipGraph>(graph);
services.AddSingleton<IM2MDescriptorSource>(graph);
services.AddSingleton(graph);
```

### `IItemUseCases`

`src/Struo.Application/Query/IItemUseCases.cs`: the item read/write surface the HTTP layer depends on —
`QueryAsync`, `GetAsync`, `CreateAsync`, `UpdateAsync`, `DeleteAsync`, `RestoreAsync`,
`ListRevisionsAsync`, `GetRevisionAsync`, `RevertAsync`. Nothing in `src/Struo.Api` names the concrete
`ItemService` (`ApiItemServiceBoundaryTests` fails otherwise): controllers inject this interface and
GraphQL reaches it through `IGraphQlDataSource`, whose shipped implementation
`ItemUseCasesGraphQlDataSource` forwards each call here. A replacement registered for `IItemUseCases`
therefore serves REST and GraphQL alike. Sole shipped
implementation: `ItemService` (`src/Struo.Application/Query/ItemService.cs`) — note this is one of the
few Application-layer classes with real business logic rather than a pure contract; it enforces RBAC
internally by calling `IPermissionService.CanRead`/`CanWrite`/`CanDelete` before each operation and
throwing `PermissionDeniedException` on denial. `QueryAsync` and `GetAsync` also require delete
permission when given `DeletedFilter.Only` or `With` (`DeletedAccessGuard`), and an implementation of
the interface must do the same. The sole shippable `IPermissionService` implementation,
`RbacPermissionService`, answers those calls by reading the resolved snapshot off
`ICurrentPermissions.Current` (`src/Struo.Application/Security/ICurrentPermissions.cs`), which only
exposes that read-only `Current` getter; writing a new snapshot goes through the separate
`ICurrentPermissionsWriter.Set`, and the only caller of it is `PermissionResolutionMiddleware`
(`src/Struo.Api/Auth/PermissionResolutionMiddleware.cs`), which every request the rate limiter
admits passes through except paths under `/health`: a request answered `429` and the health probes
never read the role store. `DataServiceCollectionExtensions.AddStruoData`
resolves both interfaces from the same factory-forwarded scoped `CurrentPermissions` instance, the same
pattern used for `IItemUseCases` below — otherwise the middleware's write and a controller's read would
land on two different objects. A fork that substitutes its own permissions holder must replace all
three registrations together (`CurrentPermissions`, `ICurrentPermissions`, `ICurrentPermissionsWriter`);
replacing only one or two leaves `PermissionResolutionMiddleware` writing into the framework's
`CurrentPermissions` while the fork's reader is resolved from a different instance and never sees the
write. Read enforcement is not confined to `ItemService` itself: a query that reaches into a related
collection is checked hop by hop, with the failure mode differing by path — `docs/ai/conventions.md`'s
"Input validation at boundaries" names the three mechanisms (`QueryValidator.DenyUnreadableHops`,
`DeepExpansionCoordinator.PruneUnreadable`, `TranslationOverlay`) and the
`Rbac:PublicReadCollections` consequence for an anonymous-read deployment. Registered scoped, with
`IItemUseCases` resolved from
the same `ItemService` instance in `DataServiceCollectionExtensions.AddStruoData`
(`src/Struo.Infrastructure/DependencyInjection/DataServiceCollectionExtensions.cs`):
```csharp
services.AddScoped<ItemService>();
services.AddScoped<IItemUseCases>(sp => sp.GetRequiredService<ItemService>());
```
`IGraphQlDataSource` (`src/Struo.Api/GraphQl/GraphQlDataSource.cs`) is GraphQL's own seam over it, the
one the resolvers and tests fake; it is registered scoped as `ItemUseCasesGraphQlDataSource`.

`ItemService` names no collection. Per-collection write rules are `IItemWriteInterceptor`
registrations (`src/Struo.Application/Query/Write/`) — `LanguageWriteInterceptor`,
`UserWriteInterceptor`, `FileWriteInterceptor`, `RoleWriteInterceptor` (a role purge also deletes
its permission rows), `UserRoleWriteInterceptor` and `PermissionWriteInterceptor` — added with `TryAddEnumerable` in
`AddStruoData`, so a fork's own interceptors run after them. `FileDeleteHandler` is the one
`ICollectionDeleteHandler`. `ItemService` takes both as trailing optional
`IEnumerable<…>` constructor parameters and creating in a collection with `Creatable = false` is
refused from metadata. The XML docs of `src/Struo.Application/Query/Write/IItemWriteInterceptor.cs` and
`src/Struo.Application/Query/Write/ICollectionDeleteHandler.cs` state when each hook runs, what a throw
rolls back, what runs after commit and the registration order. One rule they leave out: `MaxLength`
and the field validators run on the request body before `BeforeWriteAsync`, so a value a hook assigns
is not checked by them (only the scalar `Required` check runs after it).

### `IItemRepository`

`src/Struo.Application/Query/IItemRepository.cs`: the SqlSugar-facing data-access seam — query/get/
create/update/delete, soft-delete/restore, transaction scoping, batched `WHERE...IN` reads
(`QueryWhereInFilteredAsync` takes a `string? queryLocale` before its trailing `CancellationToken`,
so a translatable leaf inside its `extraFilter` resolves at that locale), M2M sync,
translation-sidecar load/sync, facet/aggregate computation, and a set of purge referential-integrity
primitives (`SetForeignKeyNullAsync`, `DeleteByPropertyAsync`, `CountTrashedWhereInAsync`,
`SetForeignKeyNullForTrashedAsync`, `IsForeignKeyNullable` and `QueryWhereInWithDeletedAsync`), plus
`GetByIdLockedAsync`, the locking read the self-reference cycle guard uses. Those seven members are
declared with default bodies that `throw new NotSupportedException(...)` rather than a silent no-op
— the interface's own comment explains why: a second implementation that forgot to override one of
them would otherwise silently orphan referential rows on purge, or read without the row lock,
exactly the defect classes the defaults exist to prevent. A wrapper around another `IItemRepository`
must forward all seven. `GetByIdLockedAsync` needs an open transaction and throws
`InvalidOperationException` without one.
`FacetAsync` and `AggregateAsync` (the facet-bucket and aggregate-value computation behind
the manual's chapter "Querying: Projection, Deep Expansion, Facets and Aggregates", sections
"Facet counting (`facets=`)" and "Aggregates (`aggregate[<op>]`)")
follow the identical default-throw pattern for the identical reason — a fork with its own
`IItemRepository` implementation that doesn't override them gets a clear `NotSupportedException` the
moment a caller requests `facets=`/`aggregate[<op>]=`, not a silently empty or wrong result. Sole
implementation: `SqlSugarItemRepository`
(`src/Struo.Infrastructure/Query/SqlSugarItemRepository.cs`). Registered scoped:
`services.AddScoped<IItemRepository, SqlSugarItemRepository>()`
(`src/Struo.Infrastructure/DependencyInjection/DataServiceCollectionExtensions.cs`). This is the
seam a fork would implement to point at a different storage engine, not a different ORM — see *ORM
coupling* above; the content entities' SqlSugar attributes stay regardless. Any replacement must
implement those seven explicitly. A purge throws when it reaches a missing one:
`SetForeignKeyNullAsync` for a SetNull relation, `DeleteByPropertyAsync` for many-to-many
junction rows and translation rows, and `CountTrashedWhereInAsync` for every `OnDelete.Restrict`
relation that points at the row (`SetForeignKeyNullForTrashedAsync` and `IsForeignKeyNullable` once
trashed rows reference it). `UpdateAsync` of a soft-deletable collection that is not an `AuditableEntity` guards
its UPDATE with `DeletedAt IS NULL` and reads zero affected rows as not found, so the MySQL/MariaDB
connection must keep the connector default of reporting matched rows (`UseAffectedRows=false`): an update
that changes no value must still count its row. The host enforces it: with `Database:DbType` `MySql` (MariaDB
included), `DatabaseAffectedRowsValidator` rejects a connection string that sets `UseAffectedRows=true`, at
startup and in any command that reads `DatabaseOptions`. `QueryWhereInWithDeletedAsync` is also what a revert uses to validate a
many-to-many target trashed since the snapshot. `QueryColumnWhereInAsync` and
`QueryColumnWhereInWithDeletedAsync` (the id-only reads of SetNull, Cascade and inbound many-to-many
handling) are not on that list: their default bodies read whole rows through `QueryEntityWhereInAsync` /
`QueryWhereInWithDeletedAsync` and project the column, so an implementation that does not override them
purges correctly, only without the one-column read. An update throws in a self-referencing collection without
`GetByIdLockedAsync`.

**M2M sync strategy — diff-and-patch, not delete-and-recreate.** `SyncManyToManyAsync` (implemented by
`ManyToManySync`, below) diffs the incoming `IReadOnlyList<JunctionLink>` against the junction rows
already on file for `parentId`: rows for targets absent from the incoming list are deleted, rows for
targets present only in the incoming list are inserted, and rows for targets present in both keep
their own primary key and are updated in-place rather than dropped and reinserted — a junction row's
id is therefore stable across a write that keeps its target linked. A `JunctionLink`
(`src/Struo.Application/Query/Write/JunctionLink.cs`) pairs a target id with an optional payload
dictionary (CLR property names → values); a `null` payload (`JunctionLink.Bare`) is membership-only
and leaves an existing row's payload untouched. An incoming duplicate target id is a caller bug
and fails loud (`BuildIncomingLinks` throws rather than silently deduplicating); a duplicate among
the *existing* rows for the same target — a legacy row already on file, not one this write
introduced — is handled instead: the lowest-primary-key row is kept and the rest are deleted,
with one warning logged naming the table and the count removed.

**Obligation for a fork implementing `IItemRepository` itself**: `SyncManyToManyAsync` receives an
`IReadOnlyList<JunctionLink>`, and a second implementation must apply each link's `Payload`
dictionary itself — skipping it makes junction-payload writes silently do nothing. A fork that only
calls through `SqlSugarItemRepository` is unaffected.

`SqlSugarItemRepository` is a facade: it keeps the `IItemRepository` members `QueryAsync`,
`GetByIdAsync`, `CreateAsync`, `UpdateAsync`, and `DeleteAsync` itself (plus the private helpers
`RunQueryAsync`, `GetByIdGenericAsync`, `CreateGenericAsync`, `UpdateGenericAsync`,
`DeleteGenericAsync`, and `CloneEntity` those methods use internally), and delegates every other
`IItemRepository` member to one of nine collaborators — `OrderByExpressionBuilder` and
`FilterTranslator` are also fields, but are used inline inside `QueryAsync`
(`orderByBuilder.BuildOrderBy(...)`, `filters.Translate(...)`) rather than delegated to — all eleven
in the same `Query/` folder. Each is initialized in a field initializer from the facade's
primary-constructor parameters rather than injected as its own dependency — only
`OrderByExpressionBuilder` is also registered scoped in DI. `ManyToManySync` and `TranslationStore`
each get their own `new TransactionRunner(db)` instance; `FacetQueries` gets one indirectly, via its
own separate `TranslationStore(db, new TransactionRunner(db))` instance. `WhereInQueries`,
`WhereInWindowQueries`, `FacetQueries`, and `AggregateQueries` each get their own
`new FilterTranslator(...)` rather than the facade's own `filters` field (a field initializer cannot
reference another instance field — CS0236); `WhereInWindowQueries` likewise gets its own
`new OrderByExpressionBuilder(...)`; none of these types holds state beyond its constructor arguments, so the extra instances behave
identically to sharing one:

- `OrderByExpressionBuilder` (`OrderByExpressionBuilder.cs`) — builds typed `OrderBy` sort-key lambdas (`OrderTerm`) for the
  query DSL, with no SQL text; the only collaborator registered as a scoped DI service. Not a delegation target —
  used inline in `QueryAsync`.
- `FilterTranslator` (`FilterTranslator.cs` + `FilterTranslator.Subquery.cs`) — translates the filter
  DSL into SqlSugar conditionals, pushing relation paths and `_some`/`_none` predicates down as SQL
  subqueries. Not a delegation target — used inline in `QueryAsync`; `WhereInQueries`, `WhereInWindowQueries`,
  `FacetQueries`, and `AggregateQueries` each hold their own separate instance (see above; the `FacetQueries`/
  `AggregateQueries` subsection below covers why).
- `TransactionRunner` (`TransactionRunner.cs`) — nesting-safe `InTransactionAsync` (both overloads).
- `WhereInQueries` (`WhereInQueries.cs`) — the batched `WHERE...IN` reads: `QueryWhereInAsync`,
  `QueryEntityWhereInAsync`, `QueryWhereInFilteredAsync`, `QueryWhereInWithDeletedAsync`,
  `QueryColumnWhereInAsync` / `QueryColumnWhereInWithDeletedAsync` (a typed one-column projection, no
  entity loaded) and
  `CountTrashedWhereInAsync` (a typed COUNT over trashed rows). A value list longer than
  `WhereInQueries.DefaultChunkSize` (900, below Oracle's 1000-expression IN limit) is split into chunks,
  one statement each; a `maxRows` cap is global across the chunks (no further chunk is read once it is
  met, so `RelationExpander`'s `MaxExpandRows + 1` overflow probe holds). The Restrict check reads
  through `QueryWhereInFilteredAsync` with `maxRows: 1`, since one referencing row decides it. The
  windowed single-parent fetch is not chunked: it sorts and pages across the whole set in SQL.
- `WhereInWindowQueries` (`WhereInWindowQueries.cs`) — `QueryWhereInWindowAsync`: one batched fetch of a
  to-many relation's rows for a single parent, with the nested filter, sort, offset and limit applied in
  SQL. It sorts through its own `OrderByExpressionBuilder`, and refuses a translatable sort with no
  locale with a `QueryException` (400).
- `SoftDeleteOps` (`SoftDeleteOps.cs`) — `SoftDeleteAsync`/`RestoreAsync`, the atomic
  `UPDATE ... WHERE deletedat IS [NOT] NULL` with the version bump.
- `PurgeOps` (`PurgeOps.cs`) — the purge referential-integrity primitives, `SetForeignKeyNullAsync`,
  `SetForeignKeyNullForTrashedAsync`, `DeleteByPropertyAsync` and `IsForeignKeyNullable`.
- `ManyToManySync` (`ManyToManySync.cs`) — `SyncManyToManyAsync`.
- `TranslationStore` (`TranslationStore.cs`) — the translation-sidecar seam: `LoadTranslationsAsync`,
  `InsertTranslationsAsync` (create), `SyncTranslationsAsync` (update).
- `FacetQueries` (`FacetQueries.cs` + `FacetQueries.Leaf.cs`) — `FacetAsync`; see the dedicated
  subsection below.
- `AggregateQueries` (`AggregateQueries.cs`) — `AggregateAsync`; see the dedicated subsection below.

`RepositoryHelpers` (`RepositoryHelpers.cs`) is a static helper class — `Descriptor`, `ConvertId` — used
by the facade and by `WhereInQueries`,
`SoftDeleteOps`, `PurgeOps`, `ManyToManySync`, `TranslationStore`, `FacetQueries`, and
`AggregateQueries`.

`GenericDispatcher<TDelegate>`/`BiGenericDispatcher<TDelegate>` (`GenericDispatcher.cs`) are the single
implementation of the "resolve a private open generic method, cache the closed open-instance delegate
per entity type" pattern the facade and the collaborators that dispatch by entity type
(`WhereInQueries`, `SoftDeleteOps`, `PurgeOps`, `ManyToManySync`, `TranslationStore`, `FacetQueries`)
use — `FacetQueries` also needs `BiGenericDispatcher` alongside the ordinary single-type
`GenericDispatcher`, for the same reason `FilterTranslator.Subquery.cs`'s own `ProjectDispatcher`
does (dispatching on two runtime types at once — here, entity type and the facet value's CLR type —
not just one), rather than being the only collaborator that needs it. `AggregateQueries` uses
`GenericDispatcher` alone (dispatch on entity type only, since its projection carries every requested
op/field in one row regardless of their individual value types). Not `TransactionRunner` (plain C#
generics) or `OrderByExpressionBuilder` (it builds expression trees from property names through
`SortExpressionFactory`, with no per-entity-type dispatch).

### `IRelationExpander`

`src/Struo.Application/Query/IRelationExpander.cs`: `ExpandAsync(...)` expands `deep` relations for a
page of parent entities via batched follow-up queries, returning a per-parent-id map of
`relationName -> (object?|list)`. Its doc comment states it is "Implemented in Infrastructure (where the
relationship-graph descriptors and junction CLR types live)" specifically so `Struo.Application` never
references SqlSugar internals. Implementation: `RelationExpander`
(`src/Struo.Infrastructure/Query/RelationExpander.cs`). Registered scoped:
`services.AddScoped<IRelationExpander, RelationExpander>()`
(`DataServiceCollectionExtensions.cs`).

`RelationExpander` reads each collection's primary key through `RelationshipGraph.IdProperty` (the
declared key, not a property called `Id`), at every nesting level. A to-many list with several parents is
windowed per parent in memory; a sort on a translatable field of the target reads the sidecar value at the
query locale, loaded for all fetched rows in one `LoadTranslationsAsync` call before windowing, with nulls
first when ascending. A one-to-many list breaks ties ascending by id in .NET; a many-to-many list keeps
its junction order. The one-parent SQL window breaks ties in the database's own id order, which equals
the .NET order on PostgreSQL, MySQL, MariaDB and SQLite and differs on SQL Server
(`docs/ai/decisions/guid-ordering-per-backend.md`). A sort on the wire field `id` reads the declared key
on both paths. Without a query locale a translatable sort is a 400 (`TranslatableSortGuard`) on both the
one-parent SQL window and the in-memory path.

### `FilterTranslator` (not a DI seam)

`src/Struo.Infrastructure/Query/FilterTranslator.cs` (own-collection leaves, logical composition,
the SqlSugar-adjacency-defect workarounds) and `FilterTranslator.Subquery.cs` (the actual subquery
construction) together turn a validated `FilterNode` tree into SqlSugar conditionals for one
queryable over `collection`:
`Translate(collection, filter, search, searchCandidates, searchableFields, queryLocale, rootDescriptor?)`
— the trailing descriptor is optional and lets a caller that already resolved the collection's
`EntityDescriptor` reuse it — reads the `FilterNode` tree (the grammar in the manual's chapter
"Querying: Filters, Sorting and Pagination", section
"Relation paths: per-segment vs. `_some` / `_none`", including `_some`/`_none`
relation quantifiers and `_junction`) and returns a `List<IConditionalModel>` — a dotted
(cross-relation) condition, a relation quantifier, and a translatable-field condition
(own-collection or reached across a hop) all become a nested `IN (SELECT …)` subquery
(`RelationPredicateFilter`/`ComparisonFilter` cases in `FilterTranslator.Subquery.cs`), never an
intermediate id set. When `searchCandidates` (an `IReadOnlyList<object>?` of ids already parsed to
the collection's primary-key CLR type — see "Search providers" below) is non-null,
`CandidateConditional` builds a typed `id IN (...)` condition from it and that **replaces** the
`LIKE` search group outright (`search` itself is not consulted in that branch); an empty candidate
list becomes `id IS NULL` instead of an empty `IN (...)`, portably matching nothing. Both render
through the same `ConditionalModelTranslator.ToCondition` path the query DSL's own comparison
operators use, which hands each value to `ValueConditions`: it parses the value to the column's CLR
type and renders the parsed value, and SqlSugar writes a number, boolean, Guid or date set into the
SQL as a **literal**, not a parameter — which is why a value is never passed on as the text a caller
wrote. A text set is the exception: it becomes one bound equality (or inequality) per value, in a
`ConditionalCollections` that is never empty. `SearchCandidateResolver` still parses the ids to the PK
type before they reach this translator.

`ValueConditions` (`src/Struo.Infrastructure/Query/ValueConditions.cs`) is the only file in `src/` that
names `ConditionalType.In`, `NotIn`, `Equal`, `Like`, `LikeLeft` or `LikeRight`
(`ValueConditionsConventionTests`).
`WhereInQueries`, `ManyToManySync`, `TranslationStore` and `PurgeOps` build their id conditions through
it as well, with the column's CLR type as the target, and a value that is not of that type is an
`InvalidOperationException`; a request value reaches them only after `ItemWriteSideSync` parsed it to
the target key type. The design and its limits are in
`docs/ai/decisions/query-values-are-parsed-and-bound.md`. `ParameterNames.EnsureDistinct` refuses a
condition list whose rendered parameter names repeat. Every condition this code builds is its own
instance, so a list repeats a name only when it names a column and a column made of it plus digits.
`Query:MaxInValues` (`QueryValidator`) bounds the list values of a request. `FilterTranslator` is
`internal`, not registered in DI at all —
`SqlSugarItemRepository` constructs it directly with
`new FilterTranslator(db, graph, metadata, registry, options)` (its own `filters` field, plus one
separate instance each for `WhereInQueries`, `WhereInWindowQueries`, `FacetQueries`, and
`AggregateQueries` — see the field-initializer note above) exactly the way it constructs its other
Query-folder collaborators. It also needs the graph parameter to actually be the **concrete**
`RelationshipGraph`, not just an `IRelationshipGraph` — relation-subquery construction reads
junction/reverse-FK descriptor information off the concrete type that an interface-level caller does
not expose, so it casts and throws `InvalidOperationException` if handed anything else (never
actually reachable in this codebase's own DI wiring, where `IRelationshipGraph` and
`RelationshipGraph` are always bound to the same singleton instance — see `IRelationshipGraph`
above). `FacetQueries` needs the same concrete cast, for the same reason (junction/reverse-FK
descriptors for its relation-name facet form) — see the next subsection.

### `FacetQueries` / `AggregateQueries` (not a DI seam)

`src/Struo.Infrastructure/Query/FacetQueries.cs` + `FacetQueries.Leaf.cs` and
`src/Struo.Infrastructure/Query/AggregateQueries.cs` back
`IItemRepository.FacetAsync`/`AggregateAsync` — the value/count-bucket and sum/min/max/avg/count
computation behind the manual's chapter "Querying: Projection, Deep Expansion, Facets and Aggregates",
sections "Facet counting (`facets=`)" and "Aggregates (`aggregate[<op>]`)". Both are `internal`,
constructed directly by `SqlSugarItemRepository` in a field initializer exactly like
`FilterTranslator` above, not registered in DI. `FacetQueries` additionally needs the **concrete**
`RelationshipGraph` (its `Graph` property casts `IRelationshipGraph` and throws
`InvalidOperationException` otherwise) — a facet on a relation name needs the same junction/reverse-FK
descriptor information `FilterTranslator`'s subquery construction does, to know whether to group by
the junction's target FK (M2M) or the child's own reverse FK (O2M).

Both hold to the same typed-API-only constraint the rest of the query layer does — no
`Select<T>(string)`/`GroupBy(string)`/`OrderBy(string)` or other string-accepting SqlSugar overload,
and no hand-assembled SQL text (`AGENTS.md`'s "Invariants" has the full raw-SQL exception list;
`docs/ai/conventions.md`'s "Input validation at boundaries" restates the typed-API-only rule for these
two collaborators specifically). A facet's SqlSugar call shape is `GroupBy(key)`
`.OrderBy(count, OrderByType.Desc).OrderBy(key)` `.Select(proj).Take(n)`, where `key`/`count`/`proj`
are runtime-built `Expression<Func<T, …>>` lambdas assembled by `ColumnSelectorFactory`'s facet-
specific factories (`BoxedSelector`, `CountSelector` — wrapping `SqlFunc.AggregateCount`/
`AggregateDistinctCount` — and `FacetProjection`, which projects into the generic `FacetRow<TValue>` a
facet's value type varies per field) from a runtime CLR `Type` plus a property name — never from a
string fed straight to GroupBy/OrderBy/Select themselves. `AggregateQueries`'s single-statement,
multi-field projection is the same idea one level up: `ColumnSelectorFactory.AggregateProjection`
builds one `Select(lambda)` whose members cover every requested op/field pair (chunked at
`AggregateRow.SlotCount`, 10, so a request within the default `Query:MaxAggregates` cap costs exactly
one statement), each member built from `SqlFunc.AggregateSum`/`Min`/`Max`/`Avg`/`Count` the same way.
The one place either collaborator's SQL is not entirely typed-API-composed is the same one every other
relation-crossing query in this layer uses: the "filtered root ids" a to-many facet's related/junction
side query needs are supplied through `SubQueryConditional.Wrap` over a plain `ToSql()` result — never
SqlSugar's typed `In(Expression, ISugarQueryable)` overload — for the same reason
`FilterTranslator.Subquery.cs`'s relation-quantifier pushdown uses the same wrapper;
`SubQueryConditional`'s own class comment has the parameter-renaming reason.

See the manual's chapters "Querying: Filters, Sorting and Pagination" and
"Querying: Projection, Deep Expansion, Facets and Aggregates" for the query DSL
these three query-layer seams (`IItemRepository`, `IRelationshipGraph`, `IRelationExpander`) — plus
the non-DI-registered `FilterTranslator`/`FacetQueries`/`AggregateQueries` above — jointly
implement.

### Identity seams (`IUserCredentialStore`, `IUserAccountStore`, `IPermissionGrantStore`, `IRolePermissionStore`, `IExternalUserStore`, `ISuperAdminDirectory`)

All six live in `src/Struo.Application/Security/`, all six are implemented by a `SqlSugar*` class in
`src/Struo.Infrastructure/Identity/`, and all six are registered scoped in
`ServiceCollectionExtensions.AddStruoInfrastructure`. They are deliberately narrow rather than one
identity god-interface, split by *consumer* rather than by table:

- **`IUserCredentialStore`** → `SqlSugarUserCredentialStore`. The authentication read path
  (`AuthService`, `BearerTokenAuthenticationHandler`) plus the self-service password change's
  proof-of-knowledge check. Its reason for existing is that it hands back password hashes, so it
  bypasses the generic projection to keep them off the normal read path — which is also why the
  by-id lookup lives here rather than on `IUserAccountStore`.
- **`IUserAccountStore`** → `SqlSugarUserAccountStore`. User-account administration: create, exists,
  profile and access-token-info projections, and the three credential mutations (set password,
  issue/revoke access token). Setting a password also clears the access token.
  Those three stamp `UpdatedAt`/`UpdatedBy` and increment `Version` themselves, because they are
  column-scoped `SetColumns` updates and therefore outside both `AuditAop` (which hooks only
  `InsertByObject`/`UpdateByObject`) and `SqlSugarItemRepository`'s version bump; `CreateAsync` is an
  ordinary `Insertable`, which `AuditAop` does stamp.
- **`IPermissionGrantStore`** → `SqlSugarPermissionGrantStore`. The RBAC *write* side — the admin
  permission matrix's read and atomic full-replace of a role's grants, and the deletion of a role's
  rows when the role is purged.
- **`IRolePermissionStore`** → `SqlSugarRolePermissionStore`. The RBAC *read* side, resolving a
  caller's effective permissions once per request. Kept separate from the write side above because it
  documents itself as bypassing permission gating on purpose: the query that resolves the gate must
  never itself be gated.
- **`IExternalUserStore`** → `SqlSugarExternalUserStore`. OIDC just-in-time provisioning by email.
  `ExternalLoginService` matches the local account by email on every sign-in and refuses an existing
  account in a super-admin role (asked of `SuperAdminGuard`) with `ExternalLoginFailure.SuperAdminNotAllowed`
  unless the provider sets `AllowSuperAdminSignIn`; a provisioned account has no role. An address taken from
  the `preferred_username` claim (no `email` claim) is never treated as verified.
- **`ISuperAdminDirectory`** → `SqlSugarSuperAdminDirectory`. Who counts as a super-admin, read straight
  from the tables like `IRolePermissionStore`: which of a set of users, emails or roles belong to a
  super-admin role (`Role.IsSuperAdmin`), and which active accounts do. Every method answers for a whole
  set in one query, so a list never costs a query per row.

`SuperAdminGuard` (`src/Struo.Application/Security/`, scoped) is the one place that applies the
super-admin rules: a caller who is not a super-admin gets `403` for a super-admin account or role, and
`EnsureActiveSuperAdminAsync` throws a conflict when no active super-admin would remain. The interceptors
for `user`, `role`, `userRole` and `permission` call it from the item write path (REST and GraphQL), the
last-member check inside the write transaction so it rolls back; `UsersController`, `RolesController` and
`LoginLocksController` call it for their own endpoints. `RbacCollections.GoverningCollection` maps the
hidden junctions to the grant of the collection that owns them (`userRole` to `user`, `permission` to
`role`), applied in `EffectivePermissions`, so every permission check agrees. `Role.IsSuperAdmin` is
`ReadOnly`, so no API path can set it.

`GrantCeiling` (`src/Struo.Application/Security/`, scoped) is the one place that limits what a caller who
is not a super-admin may grant: a read, write or delete flag is turned on for a collection only when the
caller's own `EffectivePermissions` hold that flag on it, checked per flag. A flag the grant already had on
may stay on, turning a flag off or removing a grant is always allowed, and a grant that moves to another
role or collection is a new grant whose every on-flag is checked. `RolesController.PutPermissions` and
`PermissionWriteInterceptor` call it, so the matrix endpoint, REST item writes and GraphQL agree; a breach
is a `PermissionDeniedException` (403) naming the collections, after the super-admin-role and public-role
refusals.

`RoleAssignmentCeiling` (same folder, scoped) applies the same rule to role membership: a caller who is not a
super-admin makes a user a member only of a role whose grants are all flags the caller holds (the public floor
counts as held; a role without grants is open). `UserRoleWriteInterceptor` checks a `userRole` row that is new or
moved to another role or user, and `UserWriteInterceptor` checks the roles in the `roles` of a `user` write that the
user does not already have; REST and GraphQL share both. Ending a membership is never refused.

Session revocation is a separate pair of seams, registered alongside the six above in the same
`AddStruoInfrastructure`
(`src/Struo.Infrastructure/DependencyInjection/ServiceCollectionExtensions.cs`): `IUserSessionStore`
→ `SqlSugarUserSessionStore` and `IUserSessionRevocationService` → `UserSessionRevocationService`
(both `src/Struo.Infrastructure/Identity/`). `IUserSessionStore` backs onto the `UserSession`
table (`UserSession.cs`, one row per live cookie ticket, indexed by `UserId`) — the index the ticket
cache itself has no way to scan, needed to find "every live session for user X".
`IUserSessionRevocationService.RevokeAllForUserAsync` clears a user's cache entries and
`UserSession` rows together, and is invoked on two triggers: password change and
`UserWriteInterceptor.AfterCommitAsync` on **both** DELETE operations (trash and purge) of a
`user` row — an item write interceptor rather than a controller so the GraphQL `deleteUser` mutation
is covered too (a super-admin promotion calls it only as cleanup, below). Logout is a narrower, single-ticket operation: `AuthController.Logout` calls
`HttpContext.SignOutAsync`, whose cookie middleware invokes
`DistributedCacheTicketStore.RemoveAsync` to remove just the signed-out cookie's cache entry and
index row, without touching `IUserSessionRevocationService`. A revocation failure after a committed
delete/password-change throws `SessionRevocationFailedException` rather than masking it as a normal
success. Between triggers, a still-live cookie is caught reactively: `AuthWiring`'s
`OnValidatePrincipal` re-checks `IUserCredentialStore`'s `IsActive` on every cookie request
(mirroring what `BearerTokenAuthenticationHandler` already does for bearer requests) and signs the
session out the moment a deactivated account's cookie is next presented.

A write that makes a user a member of a super-admin role they did not belong to ends that user's cookie
sessions through the **session generation**, not through the revocation service, and clears their API access
token. `User.SessionGeneration` is a
non-null integer column (default 0) with no `[CmsField]`, so no REST, GraphQL, revision or schema surface
reaches it, and the item repository leaves it out of entity updates (`ServerOwnedColumns`, which also lists
`AccessToken`, `AccessTokenCreatedAt` and `AccessTokenLastUsedAt`: only the account store, the credential store
and the promotion store write those, each with a typed column update, and inserts are unaffected). The cookie ticket
carries the generation read at sign-in as the `struo:session-generation` claim (`SessionGenerationClaim`; the
password login and the external login both write it, a ticket without the claim counts as 0), and
`OnValidatePrincipal` signs a session out when the claim differs from the generation it just read: the same
read as the `IsActive` check, no further query. `SuperAdminPromotionTracker` finds the promoted users
(`UserWriteInterceptor` for the `roles` of a `user` update, `UserRoleWriteInterceptor` for a `userRole` row
created or moved) and `ISuperAdminPromotionSessions.InvalidateAsync` increments their generation and nulls
`AccessToken`, `AccessTokenCreatedAt` and `AccessTokenLastUsedAt` in one typed update inside the write's
transaction, so a write that rolls back leaves them alone and a ticket built from a read before the promotion
is refused too. After the commit `CleanUpAsync` removes the stored tickets through
`IUserSessionRevocationService`; its failure is logged and never reaches the caller, because the generation
already ended those sessions. A user who already belonged keeps their sessions, and removing a membership
changes nothing. A bearer token carries no generation: the bearer handler looks the user up by token hash on
every request, so clearing the stored hash is what refuses the old token, and a token issued after the promotion
works.

`tests/Struo.Tests/Architecture/ControllerPersistenceBoundaryTests.cs` guards the boundary the identity
seams above exist to create: no file under `src/Struo.Api/Controllers/` may mention
`ISqlSugarClient`. The seams keep identity writes off a raw `ISqlSugarClient` call in a controller —
an identity store owns whatever audit/version stamping its own writes need, not a controller (see
`IUserAccountStore` above, whose credential mutations stamp `UpdatedAt`/`UpdatedBy`/`Version`
themselves because that path sits outside both `AuditAop` and `SqlSugarItemRepository`'s version
bump). Note the guard bans raw ORM access only: three controllers still depend on the concrete
`Struo.Infrastructure.Files.FileService` (aliased, so its `File` type doesn't collide with
`System.IO.File`), which is a service rather than an ORM handle.

### Search providers (`ISearchProvider`)

`src/Struo.Application/Search/ISearchProvider.cs`: one method,
`Task<SearchOutcome> SearchAsync(SearchRequest request, CancellationToken ct = default)`. This is a
seam core deliberately hands to a fork, the same class as `IFileStorage` below — not an internal
implementation detail like `IItemRepository` above. Default registration:
`services.TryAddScoped<ISearchProvider, NullSearchProvider>()` in
`DataServiceCollectionExtensions.AddStruoData`
(`src/Struo.Infrastructure/DependencyInjection/DataServiceCollectionExtensions.cs`) — `TryAddScoped` so
a fork's own registration, whether added before or after `AddStruoCms()` in `Program.cs`, wins over
the default. `NullSearchProvider.SearchAsync` always returns `SearchOutcome.NotHandled`, so with no
fork registration the built-in `LIKE` search (`FilterTranslator.SearchGroup`) runs unchanged.
`SearchRequest`/`SearchOutcome` (`src/Struo.Application/Search/`) are the request/response records:
`SearchRequest` carries `Collection`/`Term`/`Locale`/`SearchableFields`; `SearchOutcome` is either
`NotHandled` or `Candidates(ids)` (an `IReadOnlyList<string>` of root ids — empty is a handled
zero-hit search, not a fallback).

`ItemService`'s constructor takes `ISearchProvider? searchProvider = null` as an **optional
trailing-group** parameter (it and `IItemChangeNotifier? notifier = null` are the two optional
parameters at the end of the list) — the same rationale `SqlSugarItemRepository`'s `logger` parameter
documents: the existing test files that construct `ItemService` directly pass every other
(non-optional) constructor argument explicitly, and DI always injects the `AddStruoData`-registered
instance regardless, so `null` (direct construction) simply means "the built-in `LIKE` search only,"
identical to what the DI default (`NullSearchProvider`) also yields. `ItemService.QueryAsync` consults
the provider through `SearchCandidateResolver`
(`src/Struo.Application/Search/SearchCandidateResolver.cs`) exactly once per list request, only when
`Search` is non-blank, passing the collection's canonical `CollectionMetadata.Name` rather than the raw
route/argument string (so a differently-cased request still reaches the provider with the one
canonical name). `docs/ai/conventions.md`'s "Input validation at boundaries" has the full
trust-boundary rule — the PK-type restriction and the `InvalidOperationException`/500 outcome; two
facts specific to this seam: the cap against `StruoQueryOptions.MaxSearchCandidates` is checked on the
**raw** returned count, before deduplication, so a provider cannot sneak an over-cap response past it
with duplicate ids, and `SEARCH_UNAVAILABLE` is reserved for `SearchUnavailableException`, never this
path — this `InvalidOperationException` case is unmapped, so `StruoExceptionHandler.Map` logs it
server-side at `Error` like every other `INTERNAL_SERVER_ERROR` case (`SearchUnavailableException`
itself is logged separately, at `Warning`). The resolved ids are written onto `QueryModel.SearchCandidates`
(`src/Struo.Domain/Query/QueryModel.cs`), which the page query, every facet, and the aggregate all
share, so all three report against the same candidate set. `QueryValidator.Validate` clears any
inbound `SearchCandidates` on the way in (defence in depth — no parser sets it today), so
`SearchCandidateResolver` stays the field's only writer, which is what lets `FilterTranslator` trust
its contents as already-parsed PK-typed values rather than arbitrary caller input. See
the manual's chapter "Extension Points", section "Search provider: `ISearchProvider`", for the full
contract, composition rules, and a worked provider example.

### Change notifications (`IItemChangeListener` / `IItemChangeNotifier`)

The write-side notification seam lives split across two layers, for the same reason
`ItemChangeNotifier` states directly in its own doc comment. The contract —
`IItemChangeListener`, `IItemChangeNotifier`, `ItemChange`, `ItemChangeKind`, `ItemChangeSet` — is
declared in `src/Struo.Application/Changes/` with no logging dependency at all. The fan-out
implementation, `ItemChangeNotifier` (`src/Struo.Infrastructure/Changes/ItemChangeNotifier.cs`), lives
in `Struo.Infrastructure` instead of alongside the contract **because `Struo.Application` has no
logging dependency** — the notifier's per-listener isolation depends on `ILogger<T>` to record a
failing listener at `Error`, so it cannot live in the layer that declares the interface. It calls every
registered `IItemChangeListener` in registration order inside its own `try`/`catch`; a throwing listener
is logged (type name, batch size, a `GroupBy(Kind)` count summary) and the loop continues — the method
itself never throws, since callers have already committed and a listener failure must not turn a
successful write into an error response. Registered in
`DataServiceCollectionExtensions.AddStruoData`
(`src/Struo.Infrastructure/DependencyInjection/DataServiceCollectionExtensions.cs`):
```csharp
services.TryAddScoped<IItemChangeNotifier, ItemChangeNotifier>();
```
`TryAddScoped`, for the same reason `ISearchProvider` above uses it: a fork's own
`IItemChangeNotifier` wins whether it is registered before or after `AddStruoCms()`. Whatever
replaces it must keep the never-throw contract — a listener failure must not turn a committed write
into an error response. Listeners themselves are always additive, never replaced — a fork adds any
number with `services.AddScoped<IItemChangeListener, MyIndexer>()`, and with none registered
`ItemChangeNotifier.NotifyAsync` returns immediately on its `listeners.Count == 0` check.

Both write-side consumers take the notifier as a **trailing, optional** constructor parameter — the
same rationale `ISearchProvider` above documents: `ItemService(..., IItemChangeNotifier? notifier =
null)` and `FileService(..., IItemChangeNotifier? notifier = null)`, so existing direct-construction
test files keep compiling and `null` behaves identically to "no listener registered." Both call the
notifier only **after their write has committed**, always with `CancellationToken.None` (the write
already committed, so a disconnecting caller must not also skip notifying listeners). Every
`ItemService` path is commit → the applicable interceptors' `AfterCommitAsync` in registration order
(`LanguageWriteInterceptor` drops the language cache, `UserWriteInterceptor` clears the sessions of a deleted
user and, with `UserRoleWriteInterceptor`, those of a newly super-admin user) → notify. An
`AfterCommitAsync` that throws skips the remaining `AfterCommitAsync` hooks,
the notification still goes out, then the exception propagates. `AfterCommitAsync` runs for a trash or
restore whenever the row exists, with `ItemWriteContext.Changed` false when nothing changed, and for a
purge only when the row existed. On the delete-handler path (the `file` collection) the handler
notifies inside itself, so `AfterCommitAsync` follows its notification.
`FileService` bypasses `ItemService` entirely for every file operation, so it raises its own
notification per write rather than sharing `ItemService`'s call sites, immediately after each write
commits (`RestoreAsync` in particular has no `InTransactionAsync` wrapper of its own — it is a single
atomic `UPDATE`, and the notification follows straight after it):
`UploadAsync` → `Created`, `ReplaceContentAsync` → `Updated` (once, after the version-guarded update
commits; the old blob is deleted and the cached variants cleared afterwards, best-effort),
`TrashAsync` → `Trashed` (only when the atomic trash `UPDATE` affected a row), `RestoreAsync` → `Restored`
(same gate), `DeleteAsync` (purge) → the pipeline's whole change set (see below): `Purged` for the file
plus `Updated` for the `SetNull` children and junction parents.
`ItemService.DeleteAsync` hands the `file` collection to `FileDeleteHandler`, an
`ICollectionDeleteHandler` that calls `IFileLifecycle` (implemented by `FileService`), so the items
API, GraphQL and the media library share one delete path, Restrict guard included.

A purge's cascade is the one path that raises more than a single-item change, collected by
`ItemPurgePipeline.PurgeCoreAsync`'s `changes` parameter — one `ItemChangeSet`
(`src/Struo.Application/Changes/ItemChangeSet.cs`) instance threaded through every recursive call in the
cascade, so the whole tree reaches `ItemService.DeleteAsync`'s caller as one batch. Inside
`PurgeCoreAsync`: each row `DeleteAsync` actually removes (the target and every `OnDelete.Cascade`
descendant reached recursively through the same method) adds `Purged`. Each `OnDelete.SetNull` inbound
row is read via `CollectSetNullUpdatesAsync` — ids only, through `QueryColumnWhereInAsync` (the
soft-delete floor applies, so only **live** rows are read) — **before** `SetForeignKeyNullAsync` runs the actual `UPDATE`, and each
row found adds `Updated`; a trashed child is silently skipped. Each parent losing an inbound
many-to-many link is read the same way, via `CollectInboundM2MUpdatesAsync` — the parent ids are read
from the junction rows as one column before `DeleteByPropertyAsync` deletes them, then filtered to live
parents only through `QueryColumnWhereInAsync` — and adds `Updated` for each. A Cascade relation's child
ids are read the same way through `QueryColumnWhereInWithDeletedAsync`, with the soft-delete filter lifted. `ItemChangeSet.Add` deduplicates by `(collection, id)`
(`StringComparer.OrdinalIgnoreCase`), with `Purged` always overwriting any other kind already recorded
for that key — a row first reached earlier in the same cascade as a `SetNull` target, then purged later
in it, ends up in the batch once, as `Purged`.

### File storage backends (`IFileStorage`)

The extension point for file storage backends is `IFileStorage`
(`src/Struo.Application/Files/IFileStorage.cs`): `SaveAsync`, `OpenReadAsync`, `DeleteAsync`,
`SupportsPresignedUrls`, `GetPresignedUrlAsync`, `ListAsync` (every stored blob as a `StoredBlob`, streamed;
`files:sweep` reads it) and `Describe()` (a default interface method returning the type name; `LocalFileStorage`
and `S3FileStorage` return their target without credentials, and `files:sweep` prints it after `storage:`). Its doc comment states "Exactly one
implementation is resolved; a later registration replaces the core default." Two implementations ship: `LocalFileStorage` and `S3FileStorage`
(both `src/Struo.Infrastructure/Files/`). The active one is chosen at registration time in
`FileStorageServiceCollectionExtensions.AddStruoFiles`
(`src/Struo.Infrastructure/DependencyInjection/FileStorageServiceCollectionExtensions.cs`) by a
factory lambda keyed on `FileStorageOptions.Backend` (`"s3"` selects `S3FileStorage`, `"custom"` throws, anything
else — including the default — selects `LocalFileStorage`), registered with `TryAddSingleton` so a fork's own
`IFileStorage` wins whether it is registered before or after `AddStruoCms()`. `Backend=custom` skips the
local/s3 validation in `FileStorageOptions.Validate`; the fork registers its `IFileStorage` after
`AddStruoCms()`, and `StruoCmsStartupChecks.VerifyCustomFileStorage` resolves it at startup so a missing
registration fails with the factory's message naming `Struo:Files:Backend`. A third backend therefore needs
no change in the core. See the manual's chapter
"Files, Media, and Image Transforms".

### The GraphQL type module

The GraphQL schema's extension point is HotChocolate's own `ITypeModule`, implemented once by
`StruoTypeModule` (`src/Struo.Api/GraphQl/StruoTypeModule.cs`). It takes `IMetadataProvider`,
`IEntityRegistry` and `IM2MDescriptorSource` as constructor dependencies and, in `CreateTypesAsync`,
emits one object type + list wrapper + filter input + two root query fields (and, per-collection,
mutation fields) for every scanned collection, plus shared value types (`TagItem` and its input type,
`Translation`, the `DeletedFilter` enum, revision types, shared filter inputs, and shared facet
types). Registered in `GraphQlServiceCollectionExtensions.AddStruoGraphQlServer`, which
`AddStruoGraphQl` and `AddStruoCms()` call (`src/Struo.Api/GraphQl/GraphQlServiceCollectionExtensions.cs`):
```csharp
services.AddSingleton<StruoTypeModule>();
// ...
.AddGraphQLServer()
// ...
.AddTypeModule<StruoTypeModule>()
```
The comment above the singleton registration explains why it must be explicit: HotChocolate's
`AddTypeModule<T>()` resolves `T` via `GetRequiredService<T>()` against application services, not
schema-scoped activation. Because the schema is metadata-driven, a fork does not usually reimplement
`ITypeModule` — a new `[CmsCollection]` automatically gets a GraphQL type the next time the process
starts and rescans metadata. A fork adds its own types and root fields through
`StruoCmsBuilder.ConfigureGraphQl` (`src/Struo.Api/Hosting/StruoCmsBuilder.cs`): the actions receive
HotChocolate's `IRequestExecutorBuilder` and run after the core registration, so they can override core
settings, and fields they add to `Mutation` do not get `MutationAuthentication`. When a fork used the hook,
`RootFieldCollisionInterceptor` fails the schema build on a Query/Mutation field name contributed twice
(HotChocolate would silently merge them), and `StruoCmsGraphQlCheck` builds the schema during the startup
checks and rewrites HotChocolate's duplicate-type errors into the `GraphQL name collision` message. The
depth, cost, field-repetition and batch-size limits are `GraphQlOptions.MaxExecutionDepth/MaxFieldCost/MaxTypeCost/MaxFieldCycleDepth/MaxBatchSize`,
read at registration time by `GraphQlServiceCollectionExtensions.ResolveLimits`, which throws on a value
outside its range. The field-repetition rule replaces the HotChocolate default (the default is removed first;
a second rule would sit next to the default 3). Variable batching (an array under `variables`) is enabled:
HotChocolate sums the field and type cost over the variable sets, and `MaxBatchSize` (default 50, applied to
`GraphQLServerOptions.MaxBatchSize` in `MapStruoGraphQl`) bounds the sets per request; an array of operations
is not enabled. See the manual's chapter "GraphQL API".

### The frontend field-type registry

`frontend/src/lib/fieldTypes/registry.ts` — a `Record<FieldInterface, FieldTypeDef>` mapping every
`FieldInterface` value (`frontend/src/lib/fieldTypes/types.ts`) to a Vue component plus
`defaultValue`/`parse`/`serialize`/`listColumn` (and an optional `validate`) function. `FieldInput.vue`,
the dispatcher every generated item form renders, looks a field's component up via
`getFieldType(field.interface)` and forwards `id`/`field`/`modelValue`, plus `disabled` (computed as
`props.disabled === true || props.field.readOnly`, not the raw prop) — a new editor never needs
to know it is being rendered inside a generated form. `types.ts`'s own comment states the
`FieldInterface` union mirrors backend `Struo.Domain.Metadata.Enums.FieldInterface` in camelCase, and
that the mirroring is enforced rather than honour-system: `frontend/tests/schemaContract.test.ts` fails
when any interface the backend declares — not just one a core collection uses — is missing from
that union or from the registry (see `schema/README.md`). Two distinct extension motions:
- **Swap the editor for an existing interface** (e.g. give `Color` a real swatch picker) — edit only
  `registry.ts`'s entry for that interface; no backend change needed.
- **Add a genuinely new interface value** — requires the backend `FieldInterface` enum, `MetadataScanner`,
  and (if the value needs JSON/text column widening) `SqlSugarClientFactory`'s CodeFirst hook, in
  addition to `types.ts` and `registry.ts`. See `docs/ai/task-playbooks.md`,
  "Playbook 2: Add a field type", and the manual's chapter "Field Types and Editors".

### Admin action extensions

`frontend/src/extensions/index.ts` is owned by the fork and ships with an empty registry; core code
never edits it. It default-exports `defineExtensions({ listActions, rowActions, formActions })`
(`frontend/src/lib/extensions/`), three arrays of buttons: the list page header, each list row, and the
edit page header. The trash view and the create page show none.

An action has `id` (unique within its array), `collections` (the collection names it applies to),
`label` (a string, or per-locale text that carries `en`), an optional `icon` (required on a row action)
and exactly one of `dialog` (a lazy loader for a component) or `run(context)`. The context carries
`collection`, `canRead`, `canWrite`, `canDelete` and `refresh()`, plus `query` on the list page, `id` and
`row` on a row, `id` and `version` on the edit page. `query` is a `URLSearchParams` holding the filter,
sort and locale parameters the list request sends, without paging.

An action that downloads a file calls `apiClient.getFile(path)` (`@/api/apiClient`), which returns
`{ blob, fileName }`, and hands the result to `saveFile(file, fallbackName)` (`@/lib/saveFile`), which
opens the browser's download. An export action is
`run: async ({ query }) => saveFile(await apiClient.getFile(withQuery(apiPath('products', 'export'), query)), 'products.xlsx')`.
The button is busy until the promise settles, and a rejection is shown as an error toast.

`getFile` is for endpoints that answer with the file or an error status; a 204 is rejected as an
unexpected response. Do not use it for `/files/{id}/content`: with `Struo:Files:PresignedRedirect` on and
a storage that can sign URLs, that endpoint redirects to the storage, and the browser can block the
redirect through the storage's CORS rules or the admin's Content-Security-Policy (`connect-src`).

When the admin and the API are on different origins, the API exposes `Content-Disposition` and
`Retry-After` to the origins in `Struo:Cors:AllowedOrigins`, so `getFile` can read the file name and the
rate-limit wait.

- **Visibility**: without `visible`, a button shows only to users with write permission on the
  collection; `visible: () => true` shows it to everyone who can open the page. Visibility is not
  authorization: the endpoint an action calls must check permissions itself.
- **Edit page**: an action is disabled, with the hint "Save your changes first", while the form or the
  permission matrix has unsaved edits. The form is locked (Save, Delete, History, Enter) while an action
  or a refresh it started is running. A refresh that finishes after the user typed again keeps those
  edits and shows the conflict notice, which offers the server copy; a refresh whose item does not
  exist shows the not-found page.
- **Dialog**: the component receives the props `open` (always true) and `context`, and emits
  `update:open` with `false` to close. It is loaded on the first click and mounted anew on every opening.
- **Refresh**: an action that changed data calls `context.refresh()`; core never does. The context
  holds the values at the moment of the click, so after `refresh()` its `row` and `version` are
  unchanged. `refresh()` never rejects; a failed reload is shown by the page.
- **Validation**: `defineExtensions` throws on a duplicate id within an array, an empty `collections`,
  a row action without an icon, and an action with neither or both of `dialog` and `run`. In development
  an unknown collection name is reported as a toast and a console error.
- **Tests**: the frontend convention tests scan `frontend/src/extensions` like all other source, so a fork's API
  calls go through `apiClient` with paths built by `apiPath`. Core page tests run with an empty registry,
  so a fork's registrations do not break them. `tests/Struo.Tests.Template` guards that the template
  ships the empty registry; a fork deletes that guard with that project.
- The core dialogs, buttons and composables a fork's dialog imports have no compatibility promise.

For the steps, see `docs/ai/task-playbooks.md`, "Playbook 5: Change the admin SPA".

## Backend request flow (REST)

`ItemsController` (`src/Struo.Api/Controllers/ItemsController.cs`) is the one controller that serves
every collection generically — it depends on `IItemUseCases`, never on `ItemService` directly. A
read (`GetAsync`/`QueryAsync`) resolves the query through `QueryValidator` (whitelist/depth-cap
validation, `src/Struo.Application/Query/QueryValidator.cs`) — for `QueryAsync` only, immediately
after validation, `SearchCandidateResolver` asks the registered `ISearchProvider` once, and a
`Candidates` outcome is threaded onto `QueryModel.SearchCandidates` before the query proceeds (see
"Search providers" above) — `IItemRepository` (the actual SqlSugar query — a cross-relation filter
is pushed down into a subquery by `FilterTranslator` inside this step, not rewritten beforehand),
and `IRelationExpander` (deep-relation batching) before `ItemProjector`
(`src/Struo.Application/Query/Projection/ItemProjector.cs`) turns the result into the camelCase
dictionary the envelope serializes. A write (`CreateAsync`/`UpdateAsync`) goes through
`ItemDeserializer` (`src/Struo.Application/Query/Write/ItemDeserializer.cs`), which sanitizes
non-translatable RichText fields before required-field validation (`AGENTS.md`'s "Invariants" has
the full rule, including the per-locale path), and the `FieldValidatorRegistry`-driven
per-`FieldInterface` validators (`src/Struo.Application/Query/Write/FieldValidatorRegistry.cs`)
before `IItemRepository` commits inside a transaction (`InTransactionAsync`), after which
`IItemChangeNotifier` fans the write's `ItemChange`(s) out to every registered `IItemChangeListener`
(see "Change notifications" above). Every response — success or error — passes through
`EnvelopeResultFilter`/`StruoExceptionHandler` (`src/Struo.Api/Http/`) so the wire shape is uniform.
See the manual's chapters "Querying: Filters, Sorting and Pagination" and "REST API Conventions".

## Next steps

- `docs/ai/conventions.md` for naming, file organization, error handling, validation, configuration,
  and test conventions that apply across all of the above.
- `docs/ai/task-playbooks.md` for the five step-by-step recipes that put these extension points to use.
- The manual chapters named throughout this document, for full conceptual background; `AGENTS.md`,
  "Where to read more", says where the manual is.
