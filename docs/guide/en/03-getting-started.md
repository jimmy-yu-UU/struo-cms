# 3. Getting Started

This chapter walks you through starting the StruoCMS API and admin SPA and signing in with the seeded administrator account. You can either bring up the entire stack with a single Docker Compose command, or run only PostgreSQL and Redis in Docker while running the API and admin UI locally.

## Prerequisites

Running the full stack via Docker Compose requires only **Docker (with Compose)**. To run the API and admin SPA directly on your machine, you will also need:

- **.NET SDK 10.0.x**
- **Node.js 24** (the version used in CI)
- **pnpm 10.x** (managed automatically by corepack via the `packageManager` field—no manual version pin required)
- **Docker with Compose** (or your own PostgreSQL and Redis instances, updating the connection strings in step 2 accordingly)

## Option 1: Start the whole stack with Docker Compose

This is the fastest way to spin up StruoCMS for development and testing.

```bash
cp .env.example .env   # Edit .env to set STRUO_ADMIN_PASSWORD (and change STRUO_ADMIN_EMAIL)
docker compose up -d --build
```

This command builds the API and admin images and starts four services: `postgres`, `redis`, `api`, and `admin`. On first startup, the API runs database migrations and seeds the bootstrap administrator account. You must set `STRUO_ADMIN_PASSWORD` in `.env` first; Compose refuses to start if it is empty.

Wait for the services to report ready:

```bash
docker compose ps
```

`postgres`, `redis`, and `api` must read `healthy`; `admin` defines no health check, so `Up` is expected. Alternatively, run `docker compose up -d --build --wait` to return only once every service is ready.

Open `http://localhost:8080` and sign in with `STRUO_ADMIN_EMAIL` (`admin@admin.com` unless changed) and `STRUO_ADMIN_PASSWORD`. The API itself listens at `http://localhost:8081`.

### Operational notes

- **Host port overrides**: Default host ports are `8080` (admin), `8081` (API), `5432` (PostgreSQL), and `6379` (Redis). If any port is already taken, override `STRUO_ADMIN_PORT`, `STRUO_API_PORT`, `STRUO_PG_PORT`, or `STRUO_REDIS_PORT` in `.env`. Only the host-side bindings change; containers still reach one another by service name.
- **One-time admin seeding**: The bootstrap admin account is seeded only once, on an empty database. To choose your own credentials, set `STRUO_ADMIN_EMAIL` and `STRUO_ADMIN_PASSWORD` in `.env` before the first start. The password must satisfy the password policy and may not be `admin`. Both this account and the container database credentials are for local development only.
- **Keeping or wiping data**:
  - **Database and uploads**: `docker compose down` removes containers while keeping the database and upload volumes; `docker compose down -v` deletes the volumes as well so the next start begins from an empty database.
  - **Redis and sessions**: Redis has no named volume in Compose, so `down` followed by `up` clears active sessions (requiring a fresh login), whereas restarting only the API (`docker compose restart api`) preserves your session.

::: warning Caution: Network binding and `Secure` cookies
- **Bound to `127.0.0.1` by default**: Ports accept local connections only. Setting `STRUO_BIND_ADDRESS=0.0.0.0` exposes the services to the network along with the fixed development passwords and password-less Redis instance.
- **Production mode and HTTPS**: The `api` service runs in the `Production` environment, so session cookies carry the `Secure` attribute. Browsers treat `http://localhost` as a secure context, so local login works; accessing the admin UI over any other hostname requires HTTPS in front.
:::

## Option 2: Run the API and admin SPA locally

For active development or custom setups, the six steps below use Compose only for PostgreSQL and Redis while running the API and admin UI on your machine.

### 1. Start PostgreSQL and Redis

::: info Info
Docker Compose evaluates the entire `docker-compose.yml` on every command. Even though `api` is not started in this step, `STRUO_ADMIN_PASSWORD` must still be set to a non-empty value in `.env` or your environment, or the command fails. Any non-empty value suffices here; you set the actual admin password in step 2.
:::

```bash
docker compose up -d postgres redis
```

Confirm both containers pass their health checks:

```bash
docker compose ps
```

Both services must show `healthy`—`running` alone is not enough.

The containers use development credentials (`struo`/`struo`/`struo`), which match the example configuration file in step 2. If the default host ports (`5432` / `6379`) conflict with local services, override `STRUO_PG_PORT` and `STRUO_REDIS_PORT` in `.env` as described under Option 1, and update `Port=` in step 2's connection string to match.

### 2. Configure the API

```bash
cp src/Struo.Api/appsettings.Development.json.example src/Struo.Api/appsettings.Development.json
```

Open the copied file, set `Auth:BootstrapAdmin:Password` (the seed in step 3 refuses to run without it), and replace the default `Auth:BootstrapAdmin:Email` (`admin@admin.com`). All other settings—including the database connection string and `Redis:ConnectionString`—already match step 1's container defaults. `appsettings.Development.json` is listed in `.gitignore` and will not be committed.

Any configuration key can be overridden via an environment variable by replacing `:` with `__` (for example, `Database__ConnectionString`). The only exceptions are the four test-only `Testing:*Connection` keys, which read their dedicated `STRUO_TEST_*_CONNECTION` environment variables instead (see [Chapter 4](04-configuration.md)).

### 3. Create the tables and seed data

```bash
./struo migrate
```

Run this from the repository root (on Windows cmd and PowerShell, use `.\struo migrate`). `migrate` applies pending migrations in order: creating the framework tables, then seeding languages, the `admin` and `public` roles, and the bootstrap admin account. Output starts with FluentMigrator's step-by-step logs, followed by one `Applied` line per migration, and ends with a summary line indicating whether the bootstrap admin was created (exit code `0`):

```text
$ ./struo migrate
[21:38:33 INF]  Beginning Transaction <s:FluentMigrator.Runner.Processors.Postgres.Postgres15_0Processor>
[21:38:33 INF]  Rolling back transaction <s:FluentMigrator.Runner.Processors.Postgres.Postgres15_0Processor>
[21:38:33 INF]  VersionMigration migrating <s:FluentMigrator.Runner.MigrationRunner>
[21:38:33 INF]  Beginning Transaction <s:FluentMigrator.Runner.Processors.Postgres.Postgres15_0Processor>
…
[21:38:33 INF]  Committing Transaction <s:FluentMigrator.Runner.Processors.Postgres.Postgres15_0Processor>
[21:38:33 INF]  202612030000: AddFileStorageKeyIndex migrated <s:FluentMigrator.Runner.MigrationRunner>
[21:38:33 INF]  => 0.0048869s <s:FluentMigrator.Runner.MigrationRunner>
Applied 202610080000  CreateCoreSchema
Applied 202610080001  SeedCoreData
Applied 202611030000  AddLanguageCodeUniqueIndex
Applied 202611040000  CreateRoleCapabilities
Applied 202611060000  DropRoleCapabilities
Applied 202611170000  ConvertStringColumnsToUtf8Mb4
Applied 202612030000  AddFileStorageKeyIndex
Bootstrap admin created: admin@example.com.
```

::: warning Caution: Do not skip this step
The copied settings file sets `Database:MigrateOnStartup` to `false`, so the API refuses to start while migrations are pending. You can set it to `true` if you prefer automatic migration on startup. See [Chapter 21: Schema Management and Upgrades](21-schema-and-upgrades.md) for all six CLI commands and startup checks.
:::

If the Compose stack from Option 1 already initialized the shared PostgreSQL volume, `migrate` simply prints `Nothing to migrate.`.

### 4. Run the API

```bash
./struo
```

Running `./struo` (`.\struo` on Windows) with no arguments starts the host using the `http` profile, listening on `http://localhost:5221` with `ASPNETCORE_ENVIRONMENT` set to `Development`.

A successful startup logs:

```text
[07:39:11 INF]  Now listening on: http://localhost:5221 <s:Microsoft.Hosting.Lifetime>
[07:39:11 INF]  Application started. Press Ctrl+C to shut down. <s:Microsoft.Hosting.Lifetime>
[07:39:11 INF]  Hosting environment: Development <s:Microsoft.Hosting.Lifetime>
…
```

- With `MigrateOnStartup` set to `false`, no database migration output precedes these lines.
- With `MigrateOnStartup` set to `true`, FluentMigrator logs and one `Applied migration <version> <name>.` line per migration appear first; the run that applies the seed migration also logs whether the bootstrap admin was created.

If startup fails, a `Fatal` log entry is printed and the process exits with code `1`. Skipping step 3 produces output like this (stack trace omitted):

```text
[07:38:36 FTL]  StruoCMS host terminated unexpectedly <s:>
System.InvalidOperationException: 6 migration(s) pending, the lowest is 202610080000; run the 'migrate' command, or set Database:MigrateOnStartup to true.
…
```

In a second terminal, confirm the API responds:

```bash
curl -s -w "\nHTTP_STATUS:%{http_code}\n" http://localhost:5221/api/ping
```

```text
{"success":true,"data":{"status":"ok","service":"StruoCMS","utc":"2026-11-20T07:39:12.1993283Z"}}
HTTP_STATUS:200
```

### 5. Run the admin SPA

In the same second terminal, start the Vite dev server:

```bash
cd frontend
pnpm install
pnpm dev
```

A successful start prints:

```text
…
  VITE v8.3.2  ready in 299 ms

  ➜  Local:   http://127.0.0.1:5173/
```

The banner prints `127.0.0.1` (the dev server binds to IPv4), and `http://localhost:5173` reaches the same server.

The dev server proxies `/api` to `http://localhost:5221`, so the browser sees the admin SPA and API as the same origin and Development requires no separate CORS configuration.

::: tip Testing external login (OIDC) locally
The dev server also proxies OIDC callback and sign-out paths for every provider. To test external login locally, register `http://localhost:5173` plus the provider's callback path—`/signin-oidc` for Entra and `/signin-oidc-google` for Google (see [Chapter 16](16-authentication.md)).
:::

### 6. First login

Open `http://localhost:5173` and sign in with the admin email (default `admin@admin.com`) and password you set in step 2 (environment variables `Auth__BootstrapAdmin__Email` and `Auth__BootstrapAdmin__Password`). This account is seeded once on an empty database during step 3; after seeding, credentials can only be changed inside the admin UI.

## What you'll see

After signing in, the sidebar displays only the System group and no content collections—this is expected; see [Chapter 1: What StruoCMS Is](01-what-is-struocms.md) for details.

### Health check endpoints

Two health endpoints are exposed on the API's own port (`http://localhost:5221` locally, `http://localhost:8081` under Compose; hitting the admin port `8080` returns the SPA page instead):

- **`/health/live`**: Returns `200` whenever the application process is alive, without running dependency checks.
- **`/health/ready`**: Returns `200` only when both the database and cache checks pass.

::: warning Caution: Cache check behavior on `/health/ready`
When `Redis:ConnectionString` is not configured, the cache check falls back to the in-memory cache and still passes. A `200` response here is therefore not proof by itself that Redis is reachable.
:::

### OpenAPI and Scalar docs

Interactive API documentation lives at `/scalar` and the raw OpenAPI specification at `/openapi/v1.json`. Both routes are mapped in the `Development` environment only by default; every other environment (including `Production`) returns `404` unless `OpenApi:Enabled` is set to `true`.

::: danger Security Warning: OpenAPI routes are unauthenticated
Both `/scalar` and `/openapi/v1.json` publish the entire API specification without authentication. If you enable them outside `Development`, place your own authentication layer in front of them.
:::

## What's next

With the server running, you are ready to define your first content collection in [Chapter 5: Defining Collections](05-collections.md). For a complete catalog of every setting, default, and validation rule, read [Chapter 4: Configuration Reference](04-configuration.md) first.
