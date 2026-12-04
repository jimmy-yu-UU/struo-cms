# 22. Testing and CI

This repository organizes tests into multiple layers, each run with its own command. This chapter explains what each layer covers, which jobs CI runs, and what CI intentionally leaves out.

## Backend tests

Backend tests use xUnit across projects under `tests/`, executed together from the repository root with `dotnet test`:

- **`tests/Struo.Tests`**: Core unit and integration tests.
- **`tests/Struo.Tests.SampleTemplate`**: Compiles the template files in `templates/samples/blog/` at build time and runs the sample's migration and schema checks. If your fork deletes `templates/`, this project still builds with a single no-op test.
- **`tests/Struo.Tests.Template`**: Template-level repository guards (documentation conventions, template invariants, and CI/Docker/health conventions). Forks may delete this project (see [Chapter 25](25-after-forking.md)).
- **`tests/Struo.Tests.Fixtures`**: Test-only content project (see below).
- **`tests/Struo.Tests.InvalidFixtures`**: Test-only content project declaring invalid collections that metadata scanning rejects at startup.
- **`tests/Struo.Tests.Support`**: Shared helper class library (not a test project).

SQLite is the default backend: unit tests request databases from `TestBackend.CreateUnitDatabase()`, which, with no backend switch set, provisions an isolated temporary SQLite file deleted at the end of each test.

### The Support library

`Struo.Tests.Support` (namespace `Struo.Tests.Support`) provides the test host base `StruoApiFactory`, `TestBackend` and live-database helpers, `TestHostEnvironment`, and `StruoTestFramework` (which drops live database pools once the last test finishes).

Every test project that hosts the API or leases pooled live databases must configure two things:

1. **Register the test framework assembly attribute** (otherwise pools drop only at process exit, leaving databases behind):
   ```csharp
   [assembly: TestFramework("Struo.Tests.Support.StruoTestFramework", "Struo.Tests.Support")]
   ```
2. **Call `TestHostEnvironment.Pin` from a module initializer**, passing the content assemblies the project's hosts load (`ContentAssemblyEnvBootstrap` in `tests/Struo.Tests`).

::: info Test host isolation (`TestHostEnvironment.Pin` and user secrets)
- `Pin` uses environment variables — the only override applied early enough for `AddStruoCms` — to disable Redis and the two shipped OIDC providers (`microsoft` and `google`), isolating tests from local gitignored Development settings (providers added by your fork are untouched).
- Tests never load developer user secrets: `Pin` points `APPDATA` at a non-existent directory (inherited by child processes), and `StruoApiFactory` strips the user-secrets source during host creation. Custom hosts deriving directly from `WebApplicationFactory<Program>` should call `HostIsolation.RemoveUserSecrets` inside `ConfigureAppConfiguration`.
- In Development, `StruoApiFactory` loads the gitignored `appsettings.Development.json` from the API project directory if present; `ForkHost` (the test helper simulating a fork startup) loads the copy placed in the test output directory during build.
:::

`ApiFactory` in `tests/Struo.Tests` derives from `StruoApiFactory` and configures publicly readable collections; fork test projects follow the same pattern ([Chapter 25](25-after-forking.md)).

Unit tests build tables with CodeFirst, so keep any unique group index names on fork test entities within 63 characters ([Chapter 21, "Backend differences"](21-schema-and-upgrades.md#backend-differences)).

### Tests against live backends

Four connection settings enable live tests per backend: `Testing:PostgresConnection`, `Testing:SqlServerConnection`, `Testing:MySqlConnection`, and `Testing:MariaDbConnection`. Each checks its dedicated environment variable first (such as `STRUO_TEST_PG_CONNECTION`) before falling back to configuration files. These four keys do not use `Section__Key` overrides and are read directly by the tests' own `ConfigurationBuilder` (see the `Testing` section of [Chapter 4: Configuration Reference](04-configuration.md)).

Each configured backend runs the following suites (unconfigured backends report every live test as skipped with the required env var/key in the skip reason):

- **Migration live tests** (such as `CoreMigrationsLiveTests`): Apply core migrations and verify with `SchemaChecker`.
- **`LiveRepositoryTests`**: Runs on every configured backend regardless of `STRUO_TEST_BACKEND`.
- **`PostgresOnlyTests`**: Assertions specific to PostgreSQL.
- **`TestDatabaseLiveTests`**: Verifies test database creation and cleanup itself.

::: warning Live test database naming and permissions
Tests accept only connection strings whose database name contains `test` (case-insensitive) to avoid accidentally targeting a real database. The configured database must already exist, and the login must have permissions to create and drop databases on the server (suites like `LiveRepositoryTests` create and drop temporary databases).
:::

::: tip PostgreSQL live test connection tips
- Include `GSS Encryption Mode=Disable` so new connections do not stall trying GSS and trip tight timeouts (such as migration lock tests).
- Because the test process redirects `APPDATA` to a non-existent path (see [The Support library](#the-support-library)), Npgsql on Windows cannot locate `pgpass.conf` or certificates under `%APPDATA%\postgresql\`. Supply the password inline or pass explicit `Passfile`, `SSL Certificate`, `SSL Key`, and `Root Certificate` keys in the connection string.
- `PgTestConnectionString.DisablePooling` disables Npgsql pooling to isolate socket interruptions observed only under the test host (not a known production issue).
:::

### Running the full suite against a live backend

Set `STRUO_TEST_BACKEND` to run the entire suite against `Sqlite` (default), `PostgreSQL`, `SqlServer`, `MySql`, or `MariaDb` (case-insensitive). An unknown value or a missing connection string fails the entire run immediately with instructions:

```bash
STRUO_TEST_BACKEND=MySql dotnet test
```

Switching moves both categories of test databases:

- **API test hosts** (`ApiFactory` and the CORS host): Each creates a dedicated database and drops it when finished.
- **Unit tests**: Lease empty databases from a per-backend pool (created lazily on first read, named `<name>_unit_<seq>_<runId>`); returning a lease drops all its tables.
- **MySQL/MariaDB charset and strict mode**: Test databases are created with `utf8mb4`; keep MySQL's default strict `sql_mode` so length and charset defects are caught instead of silently truncated.
- **SQLite-only tests**: Tests meaningful only on SQLite carry `[SqliteOnlyFact]` or `[SqliteOnlyTheory]` and skip on live backends with a `SQLite-only:` reason.

Pooled databases are dropped when the run finishes. A crashed or killed run can leave databases behind; on MySQL and MariaDB, a test database whose drop failed while a connection was still open also survives until that connection closes. After a live run, this drops the databases other runs left on the selected backend:

```bash
STRUO_TEST_BACKEND=<backend> STRUO_TEST_DROP_LEFTOVERS=1 dotnet test --filter "FullyQualifiedName~Drop_leftover_databases_on_request"
```

::: warning Do not run cleanup concurrently with other suites
This command force-drops databases left by other runs on the selected backend. Never run it while another test suite is active on the same server.
:::

### Test-only fixtures for core tests

`tests/Struo.Tests.Fixtures` is a dedicated content project built exclusively for core tests, exercising every shape the framework supports:

- An article (`fxArticle`) with translation sidecar, revisions, and soft delete
- Tags (`fxTag`) linked via a payload-carrying junction table
- A self-referencing category tree
- A stash with `Hidden` fields holding a list, array, dictionary, and custom class
- A glossary whose translation sidecar declares a `Hidden` list field
- Two plain classes (a `Repeater` child type and the stash custom class)

It includes two migrations and is pinned as the content assembly for `tests/Struo.Tests` via `ContentAssemblyEnvBootstrap`. Its `fx`-prefixed collections and `fx_*` tables are never registered by shipped hosts and cannot collide with your own collections. Core tests never reference `templates/` (enforced by `tests/Struo.Tests.Template`), so removing the sample leaves `tests/` untouched (see [Chapter 23: Blog Sample Walkthrough](23-sample-walkthrough.md)).

### Rule-enforcing contract tests

Several tests guard architectural invariants rather than individual features:

- **`SqliteTestDatabaseUsageTests`**: Ensures every unit test requests its database through `TestBackend.CreateUnitDatabase()` so backend switching works everywhere, rejecting direct `SqliteTestDatabase` references outside `Struo.Tests.Support` and each project's top-level `Support/` folder.
- **`CodeCitationConventionTests`** (`tests/Struo.Tests.Template`): Ensures citations in docs and code reference constructs, never line numbers.
- **`TemplateInvariantsTests.Host_project_has_no_project_reference_into_templates`** (`tests/Struo.Tests.Template`): Guarantees `Struo.Api` has no project reference into `templates/`. Installing the blog sample does not break this or any other guard test, and committing the installed files into your fork leaves both tests and CI unaffected.
- **`OptionsValidationTests`**: Runs real startup to verify invalid config (missing connection string, `Query:MaxLimit` = `0`, enabled OIDC without `ClientId`) fails immediately at startup rather than on the first request.
- **`CoreSchemaSnapshotTests`**: Pins the core schema to committed snapshots (see "The schema contract" below).

### Test doubles for search and change listeners

The test suite ships doubles for both fork extension interfaces ([Chapter 18: Extension Points](18-extension-points.md)):

- **`ScriptedSearchProvider`**: Feeds a scripted `SearchOutcome` into `ISearchProvider` while recording every received `SearchRequest`.
- **`RecordingItemChangeListener`**: Records every `OnChangedAsync` invocation with an optional scripted callback.

## Admin SPA tests

Frontend tests use Vitest; run all commands below from `frontend/`:

- **Configuration**: Defined in `frontend/vite.config.ts` (`jsdom` environment, `globals`/`restoreMocks`/`clearMocks` enabled, `setupFiles` pointing to `vitest.setup.ts`).
- **File layout**: Component and `lib/` `*.test.ts` files sit alongside their source files; cross-cutting guard tests live under `frontend/tests/`, and locale tests live under `frontend/src/locales/`.

Four guard tests enforce key frontend invariants:

- **`frontend/tests/iconCoverage.test.ts`**: Scans `frontend/src/` and confirms every `pi-` icon token maps to a key in `ICON_MAP`.
- **`frontend/src/locales/locales.test.ts`**: Confirms `zh-TW` and `en` locale catalogs have identical key sets.
- **`frontend/tests/coreLabels.test.ts`**: Compares the `core` locale namespace against `schema/core-collections.json` so every core collection, field, relation, option, and group matches the server's English label in `en` and has a translation in `zh-TW`.
- **`frontend/tests/schemaContract.test.ts`**: Feeds the JSON snapshots under `schema/` directly into the real field-interface registry to verify frontend/backend parity (see "The schema contract" below).

::: warning Unit tests do not run TypeScript type checking
`pnpm test` runs Vitest only. Type checking happens during `pnpm build` (`vue-tsc -b && vite build`) — passing unit tests alone does not guarantee valid types.
:::

## End-to-end tests

End-to-end tests use Playwright (`frontend/playwright.config.ts`, `workers: 1`) split into two projects:

- **`core` (`pnpm e2e`)**: Runs specs in `./e2e` with `testIgnore: '**/e2e/sample/**'`, targeting a setup with no content collections enabled.
- **`sample` (`pnpm e2e:sample`)**: Runs specs in `./e2e/sample` (9 spec files, 16 tests via `--list`), requiring `./struo sample:install`, `./struo migrate`, and a running host ([Chapter 23](23-sample-walkthrough.md)). Registered only while `e2e/sample/` exists; deleting `e2e/sample/` leaves `core` alone.
- **`pnpm e2e:all`**: Runs both projects.

Environment modes:

- **Local dev mode (`E2E_BASE_URL` unset)**: `use.baseURL` defaults to `http://localhost:5173`. The `webServer` block starts only the Vite dev server (`pnpm dev`, `reuseExistingServer: true`) — an API and migrated database (with the bootstrap admin seeded) must already be running.
- **Deployed stack mode (`E2E_BASE_URL` set)**: Skips starting a dev server; `E2E_API` must share the same host so auth cookies apply across browser and API calls. See `frontend/e2e/README.md` for prerequisites and credential overrides.

With the API and database running, execute unit tests, build, and core E2E locally in one command:

```
cd frontend && pnpm test && pnpm build && pnpm e2e
```

## The schema contract

The admin SPA reads two committed JSON snapshots: `schema/core-collections.json` (wire format of the seven framework collections from `GET /api/schema`) and `schema/interfaces.json` (every declared field-interface and relation-interface member). A third file, `schema/core-graphql.graphql`, holds the framework GraphQL SDL.

- **Backend**: `CoreSchemaSnapshotTests` verifies all three snapshots against code (`CoreGraphQlSchema_MatchesCommittedSnapshot` covers the GraphQL SDL, which no frontend test reads).
- **Frontend**: `schemaContract.test.ts` feeds both JSON files into the real registry and field-type resolution logic instead of duplicating expectations.

Both sides run automatically inside `dotnet test` and `pnpm test`. After changing the core schema, regenerate snapshots with one of the following (full rules in `schema/README.md`):

```bash
UPDATE_SCHEMA_SNAPSHOT=1 dotnet test --filter CoreSchemaSnapshot
```

```powershell
$env:UPDATE_SCHEMA_SNAPSHOT = 1
dotnet test --filter CoreSchemaSnapshot
Remove-Item Env:UPDATE_SCHEMA_SNAPSHOT
```

::: warning Clear the variable in PowerShell immediately
Always run `Remove-Item Env:UPDATE_SCHEMA_SNAPSHOT` after updating snapshots in PowerShell. Otherwise the variable stays set for the rest of your terminal session, silently rewriting snapshots on every `dotnet test` instead of verifying them.
:::

## The manual's own gate

Running `pnpm build` in `docs/` executes four sequential checks; failure in any stage fails the build:

1. `vitepress build`: Builds the site and validates every chapter link.
2. `check-rendered-chapters.mjs`: Verifies every chapter rendered non-empty content.
3. `check-table-width.mjs`: Rejects tables wider than four columns or cells exceeding display width 60 (CJK characters count as 2).
4. `capture/capture.mjs --check`: Verifies offline that all captured request/response blocks have intact markers and are byte-identical between `en` and `zh-TW`.

Running `pnpm test` in `docs/` executes the guard scripts' own unit tests (`node --test "scripts/**/*.test.mjs"`). CI runs this step, though it is not counted as a standing gate.

## What CI runs

`.github/workflows/ci.yml` defines seven jobs. `backend`, `frontend`, `docs`, `docker`, and `e2e` run on every push to `main`, every pull request, and manual dispatch; `sonar-backend` and `sonar-frontend` trigger on the same events with extra conditions.

| Job | Working directory | Key checks |
|---|---|---|
| `backend` | Repo root | Release build + `dotnet test` (SQLite only; live skipped) |
| `frontend` | `frontend/` | Frozen install, `pnpm test`, `pnpm build` (with `vue-tsc`) |
| `docs` | `docs/` | Frozen install, script `pnpm test`, 4-part `pnpm build` |
| `docker` | Repo root | Build images, Trivy scan, container & Compose smoke tests |
| `e2e` | `frontend/` | Compose stack with random password + `pnpm e2e` on `:8080` |
| `sonar-backend` | Repo root | Collect coverage and upload to SonarQube Cloud |
| `sonar-frontend` | `frontend/` | Generate LCOV coverage and upload to SonarQube Cloud |

Exact commands and steps for each job:

- **`backend`**: Runs `dotnet restore`, `dotnet build --no-restore --configuration Release`, and `dotnet test --no-build --configuration Release --verbosity normal` (with no `STRUO_TEST_*` or `STRUO_TEST_BACKEND` set, so only SQLite runs). In the template repository only (skipped in forks), its final two steps verify that the host's `Content/` and `Migrations/` directories stay empty, then run `./struo sample:install`, build the host, and execute `migrate`, `migrate:status`, and `migrate:check`.
- **`frontend`**: Runs `pnpm install --frozen-lockfile --ignore-scripts`, `pnpm test`, and `pnpm build` (`vue-tsc -b && vite build`, which runs TypeScript type checking during the build step).
- **`docs`**: Runs `pnpm install --frozen-lockfile --ignore-scripts`, `pnpm test`, and the four-part `pnpm build`.
- **`docker`** (requires no secrets — works on fork PRs and Dependabot updates):
  - Builds and tags `struo-api:ci` and `struo-admin:ci` (distinct from the local `:local` convention in [Chapter 20](20-deployment.md)).
  - Runs `migrate` on the API image with SQLite (`Data Source=/app/App_Data/struo-ci.db` on named volume `struo-ci-data`), starts the API on that volume, and polls `/health/ready`.
  - Starts the admin SPA image and polls `/` for an `assets/index-` fragment to verify built assets serve through nginx.
  - Scans both images with Trivy, failing on any `HIGH` or `CRITICAL` vulnerability with an upstream fix (unfixed CVEs are ignored).
  - Runs `docker compose up --wait`, verifying `/health/ready` on port `8081`, `assets/index-` on port `8080`, and an anonymous `/api/config` call through nginx; prints `docker compose logs` on failure and always tears down with `docker compose down --volumes`.
- **`e2e`** (independent of `docker` and requires no secrets):
  - Installs frontend dependencies and Playwright Chromium, then launches `docker compose up --wait` with a random `STRUO_ADMIN_PASSWORD`.
  - Runs `pnpm e2e` (`core` project, list + HTML reporters, traces kept on failure) with `E2E_BASE_URL` and `E2E_API` both set to `http://localhost:8080` (sharing origin and cookies through admin nginx) and `E2E_PASSWORD` set to that same password.
  - On failure, prints `docker compose ps`/`logs` and uploads `playwright-report/` and `test-results/` artifacts (nothing uploaded on pass); always cleans up with `docker compose down --volumes`.

::: details Advanced details: Trivy SARIF upload and SonarQube Cloud jobs
- **Trivy SARIF upload**: The blocking vulnerability scan runs everywhere, while SARIF upload to the Security tab (code scanning) runs only on public-repository pushes and same-repo pull requests (private repos skip upload to avoid failing without GitHub Advanced Security; private repos with code scanning enabled can drop `github.event.repository.private` from `sarif-gate`).
- **`sonar-backend` and `sonar-frontend`**: Require the `SONAR_TOKEN` secret and repository variables `SONAR_ORGANIZATION`, `SONAR_BACKEND_PROJECT_KEY`, and `SONAR_FRONTEND_PROJECT_KEY`. Skipped when `SONAR_ORGANIZATION` is unset, on Dependabot PRs, or on pull requests from external forks.
  - `sonar-backend` restores `dotnet-sonarscanner` and `dotnet-coverage` from `.config/dotnet-tools.json`, runs `begin`, builds, wraps `dotnet test` in `dotnet dotnet-coverage collect` to emit `coverage.xml`, and finishes with `end`.
  - `sonar-frontend` runs `pnpm install --frozen-lockfile --ignore-scripts`, `pnpm vitest run --coverage --coverage.reporter=lcov`, and uploads via `sonarqube-scan-action` (pinned by commit SHA, updated by Dependabot).
:::

## The five standing gates

The five standard gates to run before pushing changes:

- `dotnet build`
- `dotnet test`
- `pnpm test` in `frontend/`
- `pnpm build` in `frontend/`
- `pnpm build` in `docs/`

Run the gates for whichever stack your change touches; if a change spans more than one of backend, admin SPA, or manual, run all five before pushing. While `docs/`'s `pnpm test`, `docker`, `e2e`, `sonar-backend`, and `sonar-frontend` run in CI, they are not counted as standing gates.

## What CI deliberately does not run

- **`pnpm e2e:sample` and `pnpm e2e:all`**: CI runs only the `core` project (`pnpm e2e`) because the `sample` project requires running `./struo sample:install` and `./struo migrate` first, whereas the shipped template contains no sample code (the `backend` job verifies sample installation, host build, and migration checks in its final step, which runs in the template repository only). Run `pnpm e2e:sample` locally before merging changes that affect sample UI flows.
- **Live database tests**: CI sets no `STRUO_TEST_*` connections, so all live backend tests report as skipped.
- **Dedicated schema-contract job**: Unnecessary because both sides already execute inside `backend` (`dotnet test`) and `frontend` (`pnpm test`).

## What's next

With testing and CI covered, continue to [Chapter 23: Blog Sample Walkthrough](23-sample-walkthrough.md) to inspect how the blog sample demonstrates each core mechanism file by file.
