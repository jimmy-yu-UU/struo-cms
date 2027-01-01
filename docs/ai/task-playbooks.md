# Task Playbooks (for AI agents)

Long-form, step-by-step versions of the five recipes summarized in `AGENTS.md`. Each names the exact
files to touch, the shape of the code, the tests to add, and the gate to run. Background reading for
each is the manual chapter it names by title — read it before making the change if anything here is
unclear; `AGENTS.md`, "Where to read more", says where the manual is.

Gate vocabulary used below: the **four standing gates** are `dotnet build`, `dotnet test`, `pnpm test`
(from `frontend/`) and `pnpm build` (from `frontend/`) — the same four commands
`.github/workflows/ci.yml` runs on every push/PR.

The manual is written in its own repository. A change that alters behaviour the manual documents
ends with a manual fix list rather than an edit here: `AGENTS.md`, "Where to read more", says where
the manual is and what the list holds.

**Live-database verification** is a separate, additional step for any change to DB behavior —
`AGENTS.md`, "Verification", has the per-backend rule, the verified backends, the documented
divergences, and how to configure each backend's test connection. SQLite passing is not evidence of
correctness on another backend.

## Playbook 1: Add a collection

Background, the manual's chapters: "Defining Collections" (full checklist and rationale),
"Multilingual Content" (translatable fields), "Relations" (relations), "Revisions and Soft Delete"
(soft delete / revisions), "Roles and Permissions" (RBAC grants).

Adding a collection is purely additive to the fork's own content — the host project's `Content/` and
`Migrations/` directories, or a separate class library — and never touches the core code in `src/Struo.*`.

1. **Choose where the content lives.** The host project's `Content/` directory needs no wiring: the host
   assembly is scanned for collections and migrations. A separate content class library outside
   `src/Struo.*` is the alternative; it references `Struo.Domain` for the metadata attributes/enums, plus
   enough of SqlSugar (directly, or transitively via `Struo.Infrastructure`) for
   `[SugarTable]`/`[SugarColumn]`. The blog sample in `templates/samples/blog/`, installed by
   `./struo sample:install` into the host's `Content/Blog/` and `Migrations/`, is the worked example. Do
   not add collections to the rest of `src/Struo.*`: that is core.
2. **Write the entity**: inherit `Struo.Domain.Auditing.AuditableEntity`; override `Id` with
   `[SugarColumn(IsPrimaryKey = true)]` (the base class declares `Id` `abstract` specifically so a
   forgotten override is a compile error, not a runtime surprise); add
   `[SugarTable("your_table_name")]` (lower-case, plural, snake_case) and
   `[CmsCollection("Your Label", Icon = "...", Group = "...", DefaultDisplayField = nameof(SomeField))]`.
   `Icon` is a key of `ICON_MAP` in `frontend/src/lib/icons.ts` (`resolveIcon` also accepts a `pi pi-`
   prefixed form); an omitted or unknown key shows a generic file icon, so register a new key there for
   a custom icon.
3. **Add `[CmsField]`** to every property the API/admin form should expose (`Interface =
   FieldInterface.Xxx`, plus `Required`/`Searchable`/`Sortable`/`Sort`/`ReadOnly`/`Hidden`/
   `Translatable`/`MaxLength` as needed — `src/Struo.Domain/Metadata/Enums/FieldInterface.cs` lists
   the values and `src/Struo.Infrastructure/Metadata/InterfacePropertyTypes.cs` the property types
   each accepts), and `[CmsOptions(...)]` on any `Select`/`Radio`/`MultiSelect`/`CheckboxGroup`/`Tags`
   field. `Hidden` is a read-side exclusion only (see `AGENTS.md`'s
   "Invariants") — pair it with `ReadOnly` if the field must also be unwritable. Nothing rejects these
   choices at startup:
   - `Password` is write-only over REST: no read, query or revision returns or probes its value, and
     it is stored as sent, so nothing hashes it;
   - a `Required` field the admin form has no input for, which is a `Uuid` field that is not the key of
     a relation or of a junction collection, and a `Hidden` field of a non-nullable value type: a create from the admin fails unless
     an API client or a write interceptor supplies the value (`RequiredFieldAdminWarnings` logs one
     startup warning per field; `ReadOnly = true` with an initial value lets the server produce it);
   - `Divider` holds no value but is an ordinary column unless the property has
     `[SugarColumn(IsIgnore = true)]`;
   - `Json` is a `string` of raw JSON text in a long-text column, not a JSON column like the
     multi-value interfaces;
   - the admin SPA writes `Date` as `YYYY-MM-DDT00:00:00Z` and `Time` as `1970-01-01THH:mm:00Z`
     (`frontend/src/lib/dateFields.ts`), so only `DateTime` is an instant;
   - an interface whose `listColumn` is `null` in `frontend/src/lib/fieldTypes/registry.ts` is never a
     list column, and `Hidden`, `Divider` and `Password` fields are absent from the GraphQL schema
     (`SchemaTypeMapper`).
4. **Opt into soft delete and/or revisions** if needed: implement `ISoftDeletable` on the class, and/or
   set `Revisions = true` on `[CmsCollection]`.
5. **Add relations** with `[CmsRelation]` + SqlSugar's `[Navigate]` if the collection references
   another one.
6. **Wire a content class library in** (content in the host project needs no wiring): add a
   `ProjectReference` from `src/Struo.Api/Struo.Api.csproj` to the library, and add its assembly name to
   `Struo:ContentAssemblies`. Put that setting in
   `src/Struo.Api/appsettings.Development.json` (gitignored, dev-only) or supply it via the
   `Struo__ContentAssemblies__0` environment variable — **not** in the shipped
   `src/Struo.Api/appsettings.json`. That file is the one
   `tests/Struo.Tests.Template/TemplateInvariantsTests.cs`'s
   `Shipped_appsettings_declares_no_content_assemblies` test asserts has an empty
   `Struo:ContentAssemblies`; editing it to wire in permanent content fails that test immediately, and
   contradicts the shipped posture `AGENTS.md`'s "Core vs. sample boundary" records
   (`Struo:ContentAssemblies` ships as `[]`). If a fork deliberately wants its content assembly wired
   into the shipped `appsettings.json` itself (e.g. it is replacing the template's "ships with zero
   collections" posture permanently), update or remove that test deliberately as part of the same
   change — don't leave it contradicting the new configuration.
7. **Create the table with a migration.** From the repository root run
   `./struo make:migration <Name> --entity <Type> --output <dir>
   [--namespace <Ns>]`, where `<dir>` is the `Migrations/` directory of the project that holds the entity (the host project's or the class library's), written relative to the repository root. The command reads the entity's metadata,
   writes a `Create.Table` migration and never overwrites a file. Review the generated file (column
   types, indexes). The migration creates the named type's table and, for an entity with translatable
   fields, its translation sidecar's table. A many-to-many junction table is not included: the command
   prints one line per junction type, and each needs its own run with `--entity <that type>`. Apply the
   migrations with `./struo migrate`. Start the API and confirm the admin SPA's sidebar
   shows the new collection under its configured `Group`.
8. **Grant RBAC** read/write/delete permissions for the collection to whichever roles need them — a
   brand-new collection has zero grants, so only a super-admin can use it until you add some.
9. **Deploy the migration with the code.** Production does not create tables itself: run `migrate` as a
   deployment step, or set `Database:MigrateOnStartup=true` where you want the host to apply it. With
   neither, the host refuses to start while the migration is pending. Later changes to the table's
   shape are further migrations (Playbook 4).
10. **Tests to add**: if the collection has any non-trivial behavior worth locking down (a relation, a
    computed default, an interaction with soft delete/revisions), add a test in your own test project, or, for framework-level behavior you are exercising rather than declaring, follow
    the pattern of `tests/Struo.Tests/Metadata/MetadataScannerTests.cs` /
    `tests/Struo.Tests/Api/ItemsEndpointTests.cs` for how the shipped suite verifies scanned metadata
    and generic CRUD behavior. Do not add your business collection's tests under `tests/Struo.Tests` —
    that project is the framework's own test suite.
11. **Gate**: `dotnet build && dotnet test` (the standing gates' backend pair). Add
    live-database verification before a production deploy, against whichever backend you are actually
    configured for — run `migrate` and `migrate:check` and confirm the new table has the
    columns/indexes/constraints you expect; a green SQLite run does not guarantee the same result on
    PostgreSQL or another backend.

## Playbook 2: Add a field type

Background: the manual's chapter "Field Types and Editors", section "Adding a custom field editor"
(the frontend-only variant of this playbook). The values are in
`src/Struo.Domain/Metadata/Enums/FieldInterface.cs`.

There are two distinct versions of "add a field type." Pick the one that matches what's actually needed:

**2a. Swap or add an editor for an EXISTING `FieldInterface` value** (e.g. give `Color` a real swatch
picker instead of a plain text input) — frontend-only, no backend change:

1. Write the new Vue component under `frontend/src/components/fields/` following the standard
   three-prop, one-event contract every field editor uses:
   ```ts
   defineProps<{ field: FieldMeta; modelValue: unknown; disabled?: boolean }>()
   defineEmits<{ (e: 'update:modelValue', v: unknown): void }>()
   ```
2. In `frontend/src/lib/fieldTypes/registry.ts`, point that interface's entry at the new component
   (keep its existing `defaultValue`/`parse`/`serialize`/`listColumn` unless the value shape itself is
   changing too).
3. **Tests to add**: a `*.test.ts` next to the new component if it has non-trivial logic, and update
   any existing test that asserts the old component was rendered for that interface.
4. **Gate**: `pnpm test && pnpm build` (the standing gates' frontend pair; this is frontend-only).

**2b. Add a genuinely new `FieldInterface` value** — touches the backend metadata
scan, the column mapping, the write-time validators, the GraphQL schema mapping, the frontend registry
and the committed schema snapshots:

1. Add the new member to `src/Struo.Domain/Metadata/Enums/FieldInterface.cs` (a fixed declaration
   order; add yours at the end unless you have a specific reason to group it near related interfaces —
   reordering existing members is a breaking change for any stored numeric-enum data, so append rather
   than insert unless you are certain nothing persists the numeric value).
2. Teach `MetadataScanner.BuildField` (`src/Struo.Infrastructure/Metadata/MetadataScanner.cs`) about
   any interface-specific validation the new value needs (e.g. requiring `[CmsOptions]`, restricting
   allowed CLR property types). The default `MaxLength` needs no rule of its own: a string field
   takes its column's width from `StringColumnWidth.Of`
   (`src/Struo.Infrastructure/Metadata/StringColumnWidth.cs`), which `SqlSugarClientFactory` also
   builds the column from.
3. Add the new member to `src/Struo.Api/GraphQl/SchemaTypeMapper.cs`'s `ScalarSdl` (and
   `WritableInputSdl` if the interface should be writable) switch expressions, choosing the GraphQL SDL
   type it maps to. **This step is easy to miss and fails loudly but unhelpfully if skipped**: both
   switches compile fine with the new member unhandled (there's a discard arm), but `ScalarSdl`'s
   discard arm throws at GraphQL schema-build time, which happens during host startup — so the failure
   surfaces as a misleading `ObjectDisposedException` on `IServiceProvider` (from
   `WebApplicationFactory` tearing down a host that never finished starting), not as an error naming
   `SchemaTypeMapper` or the new enum member at all. Name collisions between collections are a
   different case: `GraphQlNameValidator` checks them at startup and the failure's cause chain
   carries a `MetadataException` naming the collections and the names, though under
   `WebApplicationFactory` the same `ObjectDisposedException` masking applies. Its fixed-name lists are
   kept in step with the built schema by `GraphQlNameCollisionTests`; a new shared GraphQL type or
   root field goes into those lists.
4. If the value's CLR-side value is a structured aggregate (a `List<>`/`Dictionary<>`) that needs a
   JSON column, add it to `FieldInterfaceSets.JsonColumnInterfaces`
   (`src/Struo.Infrastructure/Metadata/FieldInterfaceSets.cs`). That one set is what
   `SqlSugarClientFactory` reads so SqlSugar (de)serializes it and the column gets `IsJson = true` + a
   widened `text`-shaped type together, and what `MetadataScanner` reads to refuse a translatable
   field of that interface. The `EntityService` hook also maps a `[CmsField]` property of a structured type
   (`StructuredType`) as a JSON column, which the scanner allows only on `JsonColumnInterfaces` and
   `Hidden`, and widens a *bare* `[SugarColumn(IsJson = true)]` on its own, so
   neither needs a hand-added `ColumnDataType`; the scanner rejects a `ColumnDataType` on a JSON
   column (`ColumnDeclarationCheck`). If instead it's a plain long
   string that needs widening, add it to `FieldInterfaceSets.ContentBearingInterfaces` in the same file.
5. If the value needs write-time structural validation beyond `Required` (like `MultiSelect`/`Tags`/
   `KeyValue`/`Files`/`Repeater` already have), add an `IFieldValidator` implementation under
   `src/Struo.Application/Query/Write/Validators/` and register it in `FieldValidatorRegistry.Phases`
   (`src/Struo.Application/Query/Write/FieldValidatorRegistry.cs`) — note the phase order is observable
   (it determines exception precedence when a body violates several fields at once), so add a new phase
   rather than silently reordering existing ones unless changing precedence is the actual intent.
6. Mirror the new value in `frontend/src/lib/fieldTypes/types.ts` (`FieldInterface` union AND
   `ALL_FIELD_INTERFACES`) and add its entry to `frontend/src/lib/fieldTypes/registry.ts` (component +
   `defaultValue`/`parse`/`serialize`/`listColumn`), following Playbook 2a for the component itself.
7. The committed `schema/interfaces.json` snapshot is now stale — **always**, because it pins every
   declared enum member regardless of use, which is what makes step 6 enforced rather than
   honour-system. If the new interface is additionally used by (or an existing field's `Interface`/other
   `[CmsField]`/`[CmsCollection]` attribute is changed to use) one of the seven core `[CmsCollection]`
   types, `schema/core-collections.json` is stale too, and so is `schema/core-graphql.graphql` when the
   GraphQL type of a core field changes. One command regenerates all of them; commit the result
   (bash shown; see `schema/README.md` for the PowerShell form, which needs an explicit unset
   afterward):
   ```bash
   UPDATE_SCHEMA_SNAPSHOT=1 dotnet test --filter CoreSchemaSnapshot
   ```
   Skipping this fails the `backend` CI job's `CoreSchemaSnapshotTests` with a diff against the stale
   snapshot (`schema/README.md` has the full contract).
8. **Tests to add**: the new member's row in `tests/Struo.Tests/Metadata/FieldInterfaceSetsTests.cs`
   (it fails until the row exists: membership in each set and the two GraphQL SDL results), a backend
   test alongside `tests/Struo.Tests/Metadata/MetadataScannerTests.cs` covering the new interface's
   scan-time validation, a persistence-level test if you touched
   `SqlSugarClientFactory` (follow the pattern of existing column-widening tests in
   `tests/Struo.Tests/Persistence/`), and a frontend `*.test.ts` for the new registry entry.
9. **Gate**: all four standing gates (`dotnet build && dotnet test`, `pnpm test && pnpm build`)
   — this change spans both stacks. Write a manual fix list for the new member: the chapter "Field
   Types and Editors", section "Interface overview", lists every `FieldInterface`. **Verify against the backend you are configured for** if you
   touched `SqlSugarClientFactory`'s column mapping — column mapping is precisely where backends
   diverge: a missing `[ColumnShape]` yields `timestamp without time zone` on PostgreSQL, and a
   text-bound `ConditionalType.Equal` against a `uuid`/`bigint` column throws `42883` there; neither
   reproduces on SQLite at all. That means a `STRUO_TEST_BACKEND` run on each backend you verify
   against (strongly recommended here).

**2c. Add a new `RelationInterface` value** — the same shape as 2b on a smaller surface: add the
member to `src/Struo.Domain/Metadata/Enums/RelationInterface.cs`, give it an entry in
`frontend/src/lib/relationInputKind.ts`'s map (absent members fall through to `'readonly'`, so the
relation renders read-only with no error), regenerate `schema/interfaces.json` with the same command as
step 7 above, and run `dotnet build && dotnet test` plus `pnpm test && pnpm build`.

## Playbook 3: Add an endpoint

Background, the manual's chapters: "REST API Conventions" (envelope, error codes, CSRF, status
conventions), "Authentication and SSO" (authentication schemes), "Roles and Permissions" (permission
checks).

1. **Add a controller** under `src/Struo.Api/Controllers/`, following the shipped pattern (e.g.
   `src/Struo.Api/Controllers/PingController.cs` for the minimal shape,
   `src/Struo.Api/Controllers/ItemsController.cs` for one with authentication and permission checks):
   ```csharp
   [ApiController]
   [Route("api/[controller]")]
   public sealed class YourController(/* constructor-injected dependencies */) : ControllerBase
   {
       [HttpGet]
       public IActionResult Get() => Ok(/* plain object or DTO */);
   }
   ```
   Make the action `async Task<IActionResult>` and take a `CancellationToken` only once the body
   actually awaits something — this repository builds with `TreatWarningsAsErrors`
   (`Directory.Build.props`), so an `async` method with no `await` is CS1998 and fails `dotnet build`.
   Return values via plain `Ok(...)`/`NotFound()`/`StatusCode(...)` for the common path —
   `EnvelopeResultFilter` wraps them into the standard envelope automatically. Only reach for
   `Struo.Api.Http.ApiResults.Fail(status, code, message)` when you need a specific error `code` the
   filter's default per-status message wouldn't produce.
2. **Authentication**: add `[Authorize(AuthenticationSchemes = AuthSchemes.CookieOrBearer)]`
   (`src/Struo.Api/Auth/AuthSchemes.cs`) to any action that must not be reachable anonymously. Note
   the established asymmetry in this codebase: `ItemsController`'s read actions (`List`/`Query`/`Get`)
   carry **no** `[Authorize]` attribute at all — permission is enforced inside `ItemService` via
   `IPermissionService`/`ICurrentPermissions` regardless of authentication scheme — while its write
   actions (`Create`/`Update`/`Delete`/`Restore`/`Revert`) do carry
   `[Authorize(AuthenticationSchemes = AuthSchemes.CookieOrBearer)]`. A bearer-only caller is still
   authenticated on these `[Authorize]`-free actions and on `/graphql`: `AuthSchemes.Adaptive` is
   registered as the DEFAULT scheme (`AuthWiring.cs`), and its `ForwardDefaultSelector` forwards to
   `AuthSchemes.Bearer` whenever the request carries an `Authorization: Bearer …` header
   (`AuthSchemes.HasBearerHeader`), so `ICurrentPermissions` sees the bearer identity even with no
   `[Authorize]` attribute in play. Decide deliberately, per new endpoint, whether it needs the same
   treatment or a plain `[Authorize]` (cookie scheme only).
3. **CSRF**: cookie-authenticated mutations need the caller to send the `X-Struo-CSRF` header
   (presence-only check, enforced by `CsrfProtectionMiddleware`,
   `src/Struo.Api/Auth/CsrfProtectionMiddleware.cs`) — this applies automatically to any action
   reached over the cookie scheme; bearer-authenticated requests are exempt (CSRF is a
   cookie-specific attack). Add no code for this — it is pipeline middleware — but document the
   header requirement for the endpoint's callers.
4. **Error mapping**: if the endpoint throws a new domain exception type that should surface a specific
   client-safe message/status, add it to `DomainErrorMap.Map` (and `StatusFor` if it needs a REST status
   other than the 500 fallback) in `src/Struo.Api/Http/DomainErrorMap.cs` — this is shared verbatim with
   GraphQL's error filter, so both protocols pick up the new mapping together. A fork's own error needs no
   arm: derive it from `StruoDomainException` (`src/Struo.Domain/StruoDomainException.cs`), whose code, 400 to
   499 status and message are returned as they are.
5. **Tests to add**: an integration test under `tests/Struo.Tests/Api/` using the `WebApplicationFactory`
   -based fixture in `tests/Struo.Tests/Support/ApiFactory.cs`, which derives from `StruoApiFactory` in `tests/Struo.Tests.Support/` (see `EndpointSmokeTests.cs` for the
   minimal shape of standing up the factory and asserting a 200 + envelope shape, or
   `RbacEnforcementTests.cs` for asserting a permission-gated action rejects the right way).
6. **Gate**: `dotnet build && dotnet test`.

## Playbook 4: Add a migration

Background: the manual's chapter "Schema Management and Upgrades", section "Writing a migration";
`AGENTS.md`'s "Migrations are the only schema source" invariant.

1. Write a new class in the `Migrations/` directory of the host project or content class library:
   `./struo make:migration <Name> --output <dir> [--namespace <Ns>]`
   writes the skeleton with a version of the form `yyyyMMddHHmm` that does not collide with a file
   already in `<dir>`; the command creates `<dir>` when it does not exist. The class derives from `StruoMigration`. One logical change per migration.
2. Express the change with FluentMigrator's portable calls (`Create.Table`, `Alter.Table`,
   `Create.Index`, `Insert.IntoTable`, …) and the type helpers: `AsString`, `AsGuid`, `AsInt64`, …,
   plus `AsShape(shape, Db)`, `AsJson(Db)`, `AsLongText(Db)` and `AsTimestamp(Db)` for the types that
   differ per backend. Branch on `StruoMigration.Db` (`if (Db == StruoDbType.MySql)`) only where a
   backend genuinely needs its own form; never use FluentMigrator's `IfDatabase("…")`, whose argument
   is an unchecked string: a typo makes it do nothing and the migration is still recorded as applied.
   Do not write SQL strings, and do not reference entity classes from a migration: a migration is a
   frozen snapshot of the schema at the time it was written. A change to a table that holds data is
   several steps, because a schema diff cannot infer intent:
   - rename a column with `Rename.Column`; dropping and re-adding it loses the data;
   - add `NOT NULL` to a populated table as nullable column, backfill, then alter to `NOT NULL`;
   - narrow a type by adding the new column, backfilling, switching over and dropping the original;
   - deduplicate existing rows before creating a unique index;
   - split or merge columns with a migration that moves the data; drop an unused column with its own
     `Delete.Column` migration.
3. Resolve a framework table's physical name through `FrameworkTable("<logical>")` (it applies
   `Database:TablePrefix`); a fork's own tables carry no prefix. Use
   `AsShape(ColumnShape.TimestampWithTimeZone, Db)` only for a property declared
   `[ColumnShape(ColumnShape.TimestampWithTimeZone)]`; a plain `DateTime` property uses
   `AsTimestamp(Db)`. Store UTC.
4. **Never edit a migration that may already be applied anywhere.** Applied versions are recorded in
   `{TablePrefix}schema_versions` by version number, so an edited file is silently not re-run. Add a
   new migration instead. Migrations are forward-only; a rollback is a further migration.
5. Preview with `migrate:preview` (prints the pending DDL), apply with `migrate`, and inspect with
   `migrate:status`. `migrate:check` then compares the live schema with the entity metadata and exits 1
   on any error, so a migration that drifted from the entity is caught.
6. **Tests to add**: a migration is code, so apply it in a test against SQLite the way the shipped
   suite does (`tests/Struo.Tests/Migrations/`), and call `SchemaChecker.Check` from your own tests
   (from an `async` test method) and assert it reports no errors.
7. **Gate**: `dotnet build && dotnet test` first. The SQLite suite may accept or reject your DDL
   differently from the backend you actually run, so also apply the migration with `migrate` to a
   disposable instance of that backend and run `migrate:check` against it. A green SQLite or
   PostgreSQL run does not transfer to another backend.

## Playbook 5: Change the admin SPA

Background: the manual's chapter "Admin Customization", sections "Ask whether metadata is enough" and
"The `frontend/src` map".

Before touching `frontend/src` at all: confirm the requirement is not already satisfiable by declaring
metadata (Playbooks 1/2). Adding a `[CmsCollection]`/`[CmsField]` alone produces a full sidebar entry,
schema-driven list, and generated create/edit form with zero Vue code — the admin SPA never hardcodes a
collection's fields, columns, or labels; everything comes from `GET /api/schema`. Reach into
`frontend/src` only for: a field editor experience none of the shipped interfaces provide (Playbook
2a), branding/theming beyond a name and logo, admin-UI language (i18n), or a workflow that doesn't fit
the generic list/form pattern at all (a dashboard widget, a bespoke wizard).

1. **Locate the right directory** in `frontend/src`: `api/` (thin REST wrappers), `assets/`
   (`tokens.css` and `theme.css` — the whole look), `components/` (`ItemForm.vue` at the top level,
   everything else a subdirectory by purpose, including the vendored `ui/`), `composables/`, `i18n/` +
   `locales/`, `layouts/`, `lib/` (framework-free helpers, including `fieldTypes/`), `router/`,
   `stores/` (Pinia), `theme/`, `types/`, `views/` (one component per route).
2. **Theming**: edit `frontend/src/assets/tokens.css` for the shadcn semantic custom properties
   (`--background`/`--primary`/`--radius`/…, on the `.app-dark` toggle class) that every vendored `ui/`
   component and Tailwind utility reads, and `frontend/src/assets/theme.css` for the unlayered global
   layer (page/surface/foreground and status/shadow/overlay/font custom properties, `html`/`body`
   resets, the theme-transition rule, `.app-breadcrumb`) first-party scoped CSS reads.
   **`frontend/src/components/ui/` is vendored, read-only output — never edit it and never `:deep()`
   into it**; a re-theme changes a token layer or a wrapper component outside `ui/`. See
   the manual's chapter "Admin Customization", section "Restyling a vendored `ui/` component", for
   how to override a component's style without losing a specificity fight. Avoid `!important`.
3. **i18n**: add the same key to every catalog in the `frontend/src/locales/index.ts` registry
   (`en.ts`, `zh-TW.ts`) under the right namespace (`common`, `nav`, `dashboard`, `collectionList`,
   `itemForm`, `media`, `revisions`, `rbac`, `settings`, `fields`, ...) — the i18n
   fallback locale is the build's default catalog (`en`, or `VITE_DEFAULT_UI_LOCALE`), so a key missing
   only from a non-default catalog degrades gracefully but one missing from the default catalog does not.
4. **A new view/component**: follow the existing `views/` pattern (one component per route, registered
   in `frontend/src/router/index.ts` as a `() => import()` lazy loader — routed views are code-split,
   and `frontend/tests/codeSplitting.test.ts` enforces it — gated by `frontend/src/router/guard.ts` if
   it needs authentication/permission checks).
5. **Tests to add**: a `*.test.ts` next to any new `lib/` helper or non-trivial component logic
   (Vitest). If the change affects a user-facing flow end-to-end, add or update a Playwright spec under
   `frontend/e2e/` (`core` project — never `e2e/sample/**` unless the change is specific to the Blog
   sample). A new field-type component also needs its own `frontend/src/lib/fieldTypes/registry.ts`
   entry (see Playbook 2a) — `frontend/tests/schemaContract.test.ts` checks the backend's declared
   interface enums directly, so *every* declared `FieldInterface` needs a registry entry whether or not
   a collection uses it yet, and one without an entry fails that test rather than silently rendering
   read-only.
6. **A button on the list or edit page** goes in `frontend/src/extensions/index.ts`, never in a view
   (`docs/ai/architecture.md`, "Admin action extensions"). A button that must not reach every writer
   sets `visible`, and the endpoint it calls must check permissions itself. For example:

   ```ts
   export default defineExtensions({
     listActions: [{
       id: 'import', collections: ['products'], label: { en: 'Import', 'zh-TW': '匯入' },
       dialog: () => import('./ImportProductsDialog.vue'),
     }],
   })
   ```

   The dialog takes the props `open` and `context`, emits `update:open` with `false` to close, and calls
   `context.refresh()` after it changed data. Test the dialog or `run` function with
   Vitest next to it; it needs no registry, and its requests use `apiClient` with `apiPath`.
7. **Gate**: `pnpm test && pnpm build` (the standing gates' frontend pair; `pnpm build` runs
   `vue-tsc -b`, which is CI's only enforcement of the SPA's TypeScript types). A change that alters what
   the chapter "Admin Customization" describes also needs a manual fix list. Run `pnpm e2e` (the `core` Playwright project) as a further check
   for any change touching a critical flow; `pnpm e2e:sample` runs the sample specs and needs the Blog
   sample installed (`./struo sample:install`) and migrated first. Locally, E2E needs a live API and database reachable at the dev proxy
   target; it is not one of the standing gates. A change to page layout, dialogs or the shell also needs
   `pnpm e2e:layout`, which mocks the API and checks the pages and dialogs its scenarios open at every width, and a
   change to the Playwright specs needs `pnpm e2e:typecheck` (`core` and `layout`; `e2e/sample` is not included). CI's `e2e` job runs the `core` project in Chromium against
   the Compose stack, its `layout` job runs the layout suite against the admin image alone, and the `sample` project is
   not run by CI.

## Next steps

- `AGENTS.md` for the condensed version of these five playbooks and the invariants they must respect.
- `docs/ai/architecture.md` for the extension points these playbooks put to use.
- `docs/ai/conventions.md` for the naming/error-handling/validation/test conventions each playbook
  should follow.
