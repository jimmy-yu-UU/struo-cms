# 20. Deployment

Deploying the API (`Struo.Api`) and the admin SPA to production requires knowing which misconfigurations are silently ignored and which ones stop startup outright. The first half of this chapter covers the production checklist and fail-fast startup guards; the second half explains what each container image packages and what infrastructure responsibilities remain with the operator.

## Production checklist

Each item below highlights a setting that is easy to misconfigure, with consequences that are not always obvious. For the full definition of every key, see [Chapter 4: Configuration Reference](04-configuration.md); this section focuses on deployment impact.

### Run `migrate` before the new API goes live

`Database:MigrateOnStartup` defaults to `false`. While the database has pending migrations, the API refuses to start (see "What fails fast at startup" below). Your deployment pipeline should run `migrate` once before starting the new API — as a one-off job, an init container, or `docker run --rm … <image> migrate`. Alternatively, set `Database__MigrateOnStartup=true` to have the API apply migrations before serving traffic.

::: tip Recommended setup for multi-replica deployments
- **Run `migrate` once as a separate job**: With more than one replica, run `migrate` once before rolling out the API instead of enabling `MigrateOnStartup` on every replica. When `MigrateOnStartup` is enabled, Kestrel does not start listening until all migrations finish; if a migration runs for several minutes, an orchestrator's liveness probe can kill or restart the container mid-run, so running `migrate` as a standalone job is safer.
- **Behavior when multiple replicas set `MigrateOnStartup`**: Replicas queue on the migration lock so only one applies migrations; any replica waiting longer than `Database:MigrationLockTimeoutSeconds` fails to start. SQLite and Oracle take no lock, so ensure `migrate` runs in only one place.
- **PostgreSQL and MySQL/MariaDB lock scope**: PostgreSQL uses a session-level advisory lock, so a transaction-mode pooler (such as PgBouncer) can assign acquire and release to different server sessions — point `migrate` directly at the database rather than through the pooler. On MySQL and MariaDB, migration locks are scoped by lock name (which includes `TablePrefix`) across the whole server, so separate databases sharing a server and table prefix wait on each other when migrating at the same time.
:::

::: danger Migrations cannot be automatically rolled back
Migrations move forward only and there is no rollback command. Always back up the database before running `migrate`. Because Production does not run schema checks at startup, run `migrate:check` yourself after `migrate`. For details on migration commands and locking, see [Chapter 21: Schema Management and Upgrades](21-schema-and-upgrades.md).
:::

CLI commands read configuration files from the content root (the current working directory by default, or the path passed to `--contentRoot <directory>`). Run `migrate` from the directory containing `appsettings.json`, or pass `--contentRoot`. When the seed migration runs, the final line of output reports whether the bootstrap admin was created:

- `Bootstrap admin created: <email>.`
- `No bootstrap admin was created: Auth:BootstrapAdmin:Email is not set.` (followed by the directory from which configuration files were loaded)

### SQL Server: turn on `READ_COMMITTED_SNAPSHOT`

::: warning Prevent deadlocks on concurrent translated writes
A SQL Server database must have `READ_COMMITTED_SNAPSHOT` enabled. Without it, concurrent writes to different items in a collection with translations deadlock: each transaction's reads wait on another transaction's uncommitted rows, and SQL Server aborts one transaction in each deadlock cycle (involving two or more sessions) with error `1205`.
:::

Run this statement once before the API starts or during a maintenance window, with no other connections open to the database:

```sql
ALTER DATABASE [your_database] SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE;
```

- `WITH ROLLBACK IMMEDIATE` immediately rolls back all open transactions on the database.
- Azure SQL Database enables this setting by default.
- The API never modifies this setting itself. After the migration step, it reads the flag once and logs a warning naming `READ_COMMITTED_SNAPSHOT` and the statement above if it is off (startup still succeeds). No other database backend runs this check.

### Database connection: TLS, pool size, and secrets

Server certificate verification differs by database driver:

| Database | Production setting | Cert only (no host check) | Unverified / plaintext |
|---|---|---|---|
| PostgreSQL | `SSL Mode=VerifyFull` | `SSL Mode=VerifyCA` | `Require`, `Prefer` (default), `Disable` |
| SQL Server | `Encrypt=Mandatory;TrustServerCertificate=False` | — | `Encrypt=Optional`/`False`, `TrustServerCertificate=True` |
| MySQL / MariaDB | `SSL Mode=VerifyFull` | `SSL Mode=VerifyCA` | `Required`, `Preferred` (default), `None` |

- **PostgreSQL notes**:
  - When the server certificate is signed by a private CA or managed provider CA, add `Root Certificate=/path/to/ca.crt`.
  - `SSL Mode=Require` encrypts without validating the certificate (even if `Root Certificate` is set), leaving connections open to man-in-the-middle attacks. Omitting `SSL Mode` defaults to `Prefer`, which falls back to plaintext if the server does not offer TLS. `Disable` is plaintext — use it only on a private network when the server allows non-TLS connections.
  - If you do not use Kerberos, add `GSS Encryption Mode=Disable`. Otherwise the driver tries GSS encryption on every new physical connection, adding latency (the migration lock uses an unpooled connection, so every `migrate` run pays this penalty again).
- **SQL Server notes**: `Encrypt=Mandatory` (the driver default) paired with `TrustServerCertificate=False` encrypts and validates the certificate. `Encrypt=Strict` uses TDS 8.0, enforces the same validation, and ignores `TrustServerCertificate`.
- **MySQL / MariaDB notes**: Keep the driver's default `UseAffectedRows=false` (so the server reports matched rows rather than only changed rows); setting it to `true` causes no-op updates on versionless soft-deletable collections to be treated as not found.

::: danger Protect connection strings and verify server certificates
- Connection strings contain database credentials. Inject them via `Database__ConnectionString` or a secret manager — never bake them into container images or commit them to source control.
- In Production, startup logs a warning if a PostgreSQL, SQL Server, or MySQL/MariaDB connection string does not validate the server certificate. The warning names the setting and recommended value without printing the connection string, host, or credentials.
- Each API process opens up to `Maximum Pool Size` connections (Npgsql defaults to `100`). Keep `Maximum Pool Size × replica count` below the server's `max_connections`, leaving headroom for `migrate` jobs and operational tools.
:::

::: details Advanced details: Production TLS warning exemptions
The startup TLS warning is skipped when every host in the connection string is local: `localhost`, `127.0.0.1`, `::1`, a Unix socket, or (on SQL Server) `(local)`, `.`, and `(localdb)`. A SQL Server named-pipe or shared-memory source counts as local only when its host is one of those local hosts; a pipe to another machine traverses the network and still triggers the warning. Unparseable connection strings are skipped because the connection attempt itself reports the error. SQLite and Oracle are not checked.

The root `docker-compose.yml` triggers this warning because the database runs in another container on the same Docker network without TLS (the same local-dev trade-off as the passwordless Redis). Leave it as-is for the local stack, and enable certificate verification in real deployments.
:::

### Set the bootstrap password before the first `migrate`

`Auth:BootstrapAdmin:Password` seeds the initial administrator account only the **first** time the core seed migration runs; changing it later has no effect on an existing account. When `migrate` runs as a separate job, set `Auth__BootstrapAdmin__*` in that job's environment — the API container's environment plays no part in seeding.

::: warning Bootstrap password rules and default email warnings
- The template ships no bootstrap password and never generates one. Creating the account requires a non-empty password that satisfies `Auth:Password` and is not `admin`.
- When the seed is about to run and `Auth:BootstrapAdmin:Email` is set, an empty or weak password causes `migrate`, `migrate:preview`, and `Database:MigrateOnStartup` startup to fail with an error naming `Auth__BootstrapAdmin__Password`.
- Clearing `Auth:BootstrapAdmin:Email` skips seeding the admin account and skips the password check. An already-seeded database is never refused, and you can remove the password value once the account exists.
- Change the default email `admin@admin.com` as well. In Production, two warnings flag it: one when the seed creates an account with `admin@admin.com`, and one on every startup while any active user holds that address (including accounts created earlier). Both name the address and never print passwords. Update the email in the admin UI, or create another administrator and deactivate this account.
- The root Compose file reads `STRUO_ADMIN_PASSWORD` and refuses to start without it.
:::

### Login rate limiting: account layer on, IP layer depends on topology

- **Account-layer throttling (`RateLimiting:LoginAccount`)**: Enabled by default; blocks brute-force attempts against an individual account on its own.
- **IP-layer throttling (`RateLimiting:Login`)**: Off by default. Because it buckets by `Connection.RemoteIpAddress`, every client appears to come from the proxy's IP behind an untrusted reverse proxy; even with `ForwardedHeaders` configured correctly, an entire office behind one outbound NAT shares a single bucket.
- **Process concurrency cap (`RateLimiting:LoginConcurrency`)**: A CPU-protection guard that sheds load. During a password-login flood, legitimate password logins may also receive `429` (SSO is unaffected). Use a reverse proxy or WAF rate limit in front to stop floods before they reach the API, and tune `PermitLimit` and `QueueLimit` to your hardware.

See the "Login rate limiting" section of [Chapter 16: Authentication and SSO](16-authentication.md) for how each layer behaves.

### Behind a reverse proxy, enable `ForwardedHeaders`

Unless `ForwardedHeaders:Enabled` is `true`, the API ignores `X-Forwarded-For`, `X-Forwarded-Proto`, and `X-Forwarded-Host`. Leaving it disabled behind a reverse proxy causes two immediate problems:

- `Connection.RemoteIpAddress` stays on the proxy's own IP, breaking IP-based login rate limiting and anything else that relies on the client address.
- When TLS terminates at the proxy, the request scheme stays `http`, causing OIDC to build `http` redirect URIs that providers reject.

Configuration steps:

1. Set `ForwardedHeaders__Enabled=true`.
2. Add the proxy to `ForwardedHeaders__KnownProxies__0` (IP address) or `ForwardedHeaders__KnownNetworks__0` (CIDR range). Enabling the flag with both lists empty, or with a malformed entry, stops startup and names the offending key. Keep the flag off when nothing sits in front of the API.
3. `ForwardedHeaders:ForwardLimit` is the number of proxies between the client and the API (default `1`). With a load balancer in front of nginx in front of the API there are two, so set `ForwardedHeaders__ForwardLimit=2`, and make sure every proxy in the chain is listed in `KnownProxies` or `KnownNetworks`. Otherwise the API stops at the first untrusted address and treats it as the client IP, collapsing per-IP rate limiting into a single bucket.

::: danger Prevent header spoofing and overly broad network trust
- **Do not trust shared Docker networks or publish the API port**: When the admin image sits in front of the API, the API's proxy is that nginx container. List its specific IP or place both containers on a dedicated network and trust that dedicated range. Never trust a shared Docker network range — it includes the bridge gateway, meaning traffic hitting a published API port arrives through that gateway and can forge `X-Forwarded-*`. Do not publish the API port when it sits behind nginx.
- **When the admin nginx faces clients directly (no TLS proxy in front)**:
  - **Default behavior and risk**: The image's nginx forwards whatever `X-Forwarded-Proto` an upstream proxy sent, falling back to `$scheme` only when none arrives. If clients connect directly to this nginx, they can forge `X-Forwarded-Proto: https`.
  - **Recommended edit**: Edit `frontend/nginx/default.conf.template` and replace `$struo_forwarded_proto` with `$scheme` in all four `proxy_set_header X-Forwarded-Proto` lines so the container can stay safely in `KnownProxies`/`KnownNetworks`.
  - **Without that edit**: Do not trust the container; the API will then ignore `X-Forwarded-For` as well and see the nginx container IP for every client, causing `RateLimiting:Login` to share one bucket across everyone.
:::

### `Redis:ConnectionString`: required for multiple replicas or surviving restarts

When left empty, session state (the ticket backing an authentication cookie and `RateLimiting:LoginAccount` counters) falls back to an in-process memory cache. This works only for a single replica where losing all active sessions on restart is acceptable.

For multiple replicas or persistent sessions across restarts, configure `Redis:ConnectionString`:

- **Shared sessions and login throttling**: With Redis enabled, login-attempt counts use a single atomic Redis counter shared across replicas (while Redis is unreachable, logins fail with `5xx`). Without Redis, each process counts attempts under a per-account lock before verifying the password — accurate on a single replica, but replicas cannot see each other's attempts.
- **Shared DataProtection key ring**: Redis also stores the DataProtection key ring (see "DataProtection keys" below).

::: danger Require a password, TLS, and a private network for Redis
Once enabled, Redis holds every session ticket and the DataProtection key ring. Anyone able to reach an unauthenticated Redis instance can take over all active sessions. Always include a password in `Redis:ConnectionString`, enable TLS whenever Redis is off-host, and isolate Redis to the API's private network.

Startup logs warnings for three misconfigurations (never printing the connection string, host, or password):
- **Missing password in Production**: Logs a warning in Production when `Redis:ConnectionString` has no password.
- **Plaintext off-host Redis in Production**: Logs a warning in Production when Redis is not on the local host and `ssl=true` is absent (expected in the local Compose stack's `redis:6379`).
- **URI-style connection string**: Logs a warning in **every environment** when `Redis:ConnectionString` is written as `redis://` or `rediss://`, which the Redis client cannot use; write `host:port,ssl=true` for TLS (or `host:port` for plaintext).
:::

### `Struo:Files:Backend`: multiple replicas require `s3`

The default `local` backend writes uploads to each replica's local disk under `Struo:Files:Local:RootPath` (default `App_Data/uploads`), which works only for a single replica.

::: warning Multi-replica storage and single-replica persistence
- **Use `s3` for more than one replica**: The API cannot detect how many replicas are running. With `local` on multiple replicas, each upload exists only on the replica that handled it and fails on all others.
- **Startup validation for `s3` and `PresignTtlSeconds`**: Setting `s3` requires real values for all four keys (`Endpoint`, `Bucket`, `AccessKey`, `SecretKey`) — leaving any blank or set to `REPLACE_ME` stops startup, and `Endpoint` must be an absolute `http`/`https` URI with no credentials. `PresignTtlSeconds` must be between `1` and `604800` seconds (checked for both `s3` and `custom`).
- **Mount a persistent volume for single-replica `local`**: Mount a named volume at `/app/App_Data`. Although the image declares it as a `VOLUME`, omitting a mount creates an anonymous volume tied to that container; replacing the container via `docker run` provisions a fresh empty anonymous volume while leaving uploaded files behind on the replaced container's volume.
:::

Note that the image-transform cache does not follow the files backend — see "Variant caching" in [Chapter 15](15-files-and-media.md). Deployments storing sensitive files should also choose an appropriate `Struo:Files:DefaultStatus` (see [Chapter 15](15-files-and-media.md)).

### S3-compatible storage: `ChecksumMode` and `UseChunkEncoding`

Some S3-compatible providers do not fully support the AWS SDK's default checksum or streaming-signature behavior. Two independent settings control this (see [Chapter 15](15-files-and-media.md) for failure symptoms):

- **`Struo:Files:S3:ChecksumMode`** (default `WhenRequired`): Sends request checksums and validates response checksums only when an operation requires them, preventing upload failures on services that reject default checksums. Use `WhenSupported` if your provider explicitly supports checksums across all operations. Any other value fails startup when `Backend` is `s3`.
- **`Struo:Files:S3:UseChunkEncoding`** (default `true`): Signs uploads as `aws-chunked` streams. Set to `false` for services that reject chunked uploads so the client signs the whole payload's SHA-256 instead.

### Set `AllowedHosts`

The template leaves `AllowedHosts` unset, which allows ASP.NET Core host filtering to accept any `Host` header. In production, restrict it to your public host names separated by `;` (for example, `AllowedHosts=cms.example.com`). The admin image's nginx forwards the client's `Host` header, so list the public domain name.

::: warning `Host` headers on health probes
Requests with unlisted hosts receive `400`, including health probes addressing the API by Pod IP or an internal name. Include `localhost` if you rely on the API image's built-in `HEALTHCHECK`, and configure orchestrator probes to send an allowed `Host` header.
:::

### Cookies are sent only over HTTPS

Outside Development, authentication cookies carry the `Secure` attribute and are sent back only over HTTPS (`Auth:Cookie:RequireSecure` can override this; set it to `false` only on hosts with no TLS in front). The sole exception is `http://localhost`, which browsers treat as a secure context — this is how the local Compose stack at the end of this chapter works without TLS. See [Chapter 16](16-authentication.md) for the security policy rules and extra requirements when CORS is enabled.

::: warning Missing TLS termination causes a login loop
Sending plain HTTP traffic without terminating TLS first makes the login response appear to succeed (with `Set-Cookie`), but the browser omits the cookie on subsequent requests, trapping users in a repeated login loop.
:::

### Scalar/OpenAPI and GraphQL schema routes are off outside Development

- `GET /scalar` and `/openapi/v1.json` are registered only in Development unless `OpenApi:Enabled` is `true`; in Production these routes do not exist.
- GraphQL schema exposure is controlled separately by `GraphQl:ExposeSchema` (default `null`), which likewise enables it only in Development. See [Chapter 14: GraphQL API](14-graphql.md).

### Lock down the OIDC security checks

Under `Oidc:Providers:{id}`, provider-specific checks guard external logins:

- **`AllowedTenantId`**: The shipped `microsoft` entry carries `REPLACE_TENANT_ID` and `REPLACE_ME` placeholders; enabling it without replacing them fails startup.
- **`AllowedEmailDomains`**: Defaults to an empty list (unrestricted). Because Google has no tenant to pin, the shipped `google` entry enables `RequireEmailVerified` and requires a non-empty `AllowedEmailDomains` — enabling Google with an empty list fails startup.
- **`RequireEmailVerified`**: Defaults to `false` (not required).
- **`AllowSuperAdminSignIn`**: Defaults to `false`. Existing super-admin accounts cannot sign in through external providers unless you explicitly set this to `true` on that provider ([Chapter 16](16-authentication.md)).

::: warning Lock down every applicable OIDC check in production
Both `RequireEmailVerified` and `AllowedEmailDomains` permit by default, and an enabled provider with `RequireEmailVerified` off, `AllowedTenantId` unset, and `AllowedEmailDomains` empty logs a startup warning. For every enabled OIDC provider in production, pin all applicable checks (tenant where supported, plus both email checks); otherwise email equality is the only remaining gate. See [Chapter 16](16-authentication.md) for the exact evaluation order.
:::

### Security response headers: the API sends only `nosniff`

The API sends one security response header — `X-Content-Type-Options: nosniff` — across all responses, including errors, CORS preflights, and bare 404s. Other security headers (`Strict-Transport-Security`, `X-Frame-Options` / CSP `frame-ancestors`, `Referrer-Policy`) belong on the reverse proxy. `frontend/nginx/default.conf.template` provides a working reference implementation, though nginx itself is optional.

## What fails fast at startup

`Program.cs` wraps the entire startup sequence in a top-level `try`/`catch`/`finally`. Any unhandled exception is logged with `Log.Fatal` and exits with `Environment.ExitCode = 1`. Without this, the process could exit with code `0`, causing orchestrators to treat a crash as a clean shutdown without restarting or alerting.

Startup aborts before accepting traffic in the following cases:

1. **Options validation (`ValidateOnStart`, throwing `OptionsValidationException`)**: `Database`, `Struo:Files`, `Oidc`, `Query`, `Auth:Password`, and CORS origins are validated at startup. Missing `Database:ConnectionString`, an enabled `Oidc:Providers:{id}` without `ClientId`, leftover `REPLACE_ME`/`REPLACE_TENANT_ID` placeholders on S3 or enabled OIDC providers, a non-absolute `S3:Endpoint`, an out-of-range `PresignTtlSeconds`, an invalid `AllowedOrigins` entry, or an out-of-range `Query:MaxLimit` aborts startup immediately.
2. **Pending migrations**: When `Database:MigrateOnStartup` is `false` and migrations remain pending, startup fails and names the required command and setting key. For example, starting the API image against an empty SQLite database:

```
…
[03:59:46 FTL]  StruoCMS host terminated unexpectedly <s:>
System.InvalidOperationException: 7 migration(s) pending, the lowest is 202610080000; run the 'migrate' command, or set Database:MigrateOnStartup to true.
…
```

3. **Non-`utf8mb4` defaults on MySQL/MariaDB**: With `Database:MigrateOnStartup=true` on MySQL or MariaDB, if the database or any existing framework table does not default to `utf8mb4`, startup stops before applying anything and lists the exact statements to fix it (see [Chapter 21](21-schema-and-upgrades.md#what-startup-checks)). Example on MySQL 8.4 against an empty `latin1` database:

```
…
[15:56:45 FTL]  StruoCMS host terminated unexpectedly <s:>
Struo.Infrastructure.Migrations.MigrationFailedException: migrations on MySQL and MariaDB need utf8mb4 as the default character set of the database and the framework tables, and the items below do not have it, so nothing was applied or changed.
Database `struo` has the default character set latin1.
Run these statements, then run 'migrate' again:
ALTER DATABASE `struo` CHARACTER SET utf8mb4;
Convert tables of your own that do not default to utf8mb4 with ALTER TABLE ... CONVERT TO CHARACTER SET utf8mb4;
'migrate:check' lists their columns.
…
```

4. **Misconfigured DataProtection certificates**: `DataProtection:RequireKeyProtection=true` without `DataProtection:Certificate:Path`, a missing or unreadable PFX file, or setting `Certificate:Previous` without `Certificate:Path`.

::: info Process culture is pinned to invariant
At the start of execution, the host pins the process-wide default culture to `InvariantCulture`, so operators do not need to pin `LANG` or `DOTNET_SYSTEM_GLOBALIZATION_*`. This guarantees query-filter literal rendering and SqlSugar's literal re-parsing always agree.
:::

## Logging

The host registers the built-in Console and File sinks based on `Struo:Logging`; log levels and additional sinks come from `Serilog:*`.

| Key | Values | Default |
|---|---|---|
| `Struo:Logging:ConsoleEnabled` | `true`, `false` | `true` |
| `Struo:Logging:ConsoleFormat` | `Text`, `Json` | `Text` |
| `Struo:Logging:FileEnabled` | `true`, `false` | `true` |
| `Struo:Logging:FileSizeLimitBytes` | `1048576`–`10737418240` | `1073741824` |
| `Struo:Logging:RetainedFileCountLimit` | `2`–`3650` | `31` |

- **`Text` format**: Writes one human-readable line per event with the trace id prefixed before the message.
- **`Json` format**: Writes one compact JSON object per event (`@t` timestamp, `@m` rendered message, `@l` level omitted for `Information`, `@tr` trace id when present), ready for log collectors without custom regex parsing.
- **`ConsoleFormat` validation**: Format matching is case-insensitive; any unknown value (including undefined numbers like `5`) stops startup.
- **`FileEnabled` and rolling retention**: When enabled, writes daily rolling files to `logs/struo-.log` (`struo-YYYYMMDD.log`) under the application's content root with multi-process shared read/write access. When a file reaches `FileSizeLimitBytes` (default 1 GiB), Serilog rolls within the same day to `struo-YYYYMMDD_001.log` and so on. `RetainedFileCountLimit` (default `31`) counts total retained files, including both the current day's file and size-rolled files. When disabled, no file sink is added and no `logs/` directory is created.

::: tip Recommended logging for container platforms
Container platforms typically harvest stdout, so production deployments usually prefer JSON console output with file logging disabled:

```
Struo__Logging__ConsoleFormat=Json
Struo__Logging__FileEnabled=false
```
:::

- **Custom sinks**: Entries under `Serilog:WriteTo` are added on top of the built-in sinks. To customize paths or templates, disable the corresponding built-in sink and define your own under `Serilog:WriteTo`. An entry without `Name` (for example, setting only `Serilog__WriteTo__0__Args__path`) fails startup with `The configuration value in Serilog:WriteTo:<n>:Name has no 'Name' element`.
- **Reloading and DI enrichers**: Logging is configured once at startup; changing `Serilog:*` or `Struo:Logging:*` requires a process restart (`appsettings.json` file watching does not reload them). `UseSerilog` reads both `IConfiguration` and the DI container, so enrichers registered in DI take effect automatically.

## The two container images

### Building the images

Two independent Dockerfiles build the stack: the root `Dockerfile` builds the API, and `frontend/Dockerfile` builds the admin SPA. Local builds and CI's `docker` job run the same two commands (tagged `:local` locally and `:ci` in CI):

```
docker build --tag struo-api:local .
docker build --tag struo-admin:local frontend
```

The root `docker-compose.yml` uses both Dockerfiles to launch a local evaluation stack, not a production deployment template (see "The local Compose stack" below).

- **API build context**: Must be the repository root, not `src/Struo.Api/`. Because a fork's content project is pulled in via `ProjectReference`, the build needs every referenced project plus root `Directory.Build.props`/`Directory.Packages.props`.
- **`.dockerignore` exclusions**: In addition to `frontend/`, `docs/`, and standard build outputs, the root `.dockerignore` excludes `appsettings.Production.json` and `*.db`, `*.db-shm`, and `*.db-wal` files — `appsettings.Production.json` is not baked into the image, so supply secrets such as the bootstrap admin password via `Auth__BootstrapAdmin__Password` or a secret manager (other environment files such as `appsettings.Staging.json` are unaffected).
- **Target architecture**: The build stage publishes a framework-dependent output for `linux-x64` or `linux-arm64` (taken from `TARGETARCH`, falling back to `uname -m`; other architectures stop with an error), working with both BuildKit and the classic builder (`DOCKER_BUILDKIT=0`). The base image provides the .NET runtime, and only the target platform's native libraries (SQLite and libvips) are placed beside the assemblies in `/app` — there are no Windows, macOS, or other CPU binaries and no `/app/runtimes/` directory.
- **Native library verification**: The runtime stage verifies every native library in `/app` resolves against the base image, failing the build immediately on mismatches (such as a musl base image or wrong architecture).

### The API image

The API image listens on port `8080` and runs as the non-root user `app`.

- **Entrypoint and migrations**: The entrypoint is `dotnet Struo.Api.dll` and applies no migrations by default. Run `docker run --rm … struo-api:local migrate` for migrations, or set `Database__MigrateOnStartup=true`. Because the entrypoint uses a relative path relying on `/app` as the working directory, overriding `--workdir` requires running `dotnet /app/Struo.Api.dll` with `--contentRoot /app`.
- **Owned directories and volumes**: User `app` owns three writable directories, so named volumes mounted on any of them work immediately:
  - `/app/App_Data`: Uploads and image-transform cache for the local files backend (the only path also declared as a `VOLUME`, receiving an anonymous volume when unmounted).
  - `/app/logs`: Serilog File sink output.
  - `/home/app/.aspnet/DataProtection-Keys`: Local DataProtection key ring directory.
- **Built-in `HEALTHCHECK`**: Calls `/health/live` on `localhost` every 30 seconds (5s timeout, 30s start period, 3 retries). Reads the port from `ASPNETCORE_HTTP_PORTS` (first entry of a `;`-separated list, defaulting to `8080`) and ignores `ASPNETCORE_URLS`. Note that this checks liveness only — not `/health/ready` — so a healthy status in `docker ps`/`docker inspect` confirms only that the process responds, not that the database or cache is reachable.

### Minimum environment variables to start the API image

These five variables govern whether the image starts and how it runs (see [Chapter 4](04-configuration.md) for all other keys):

- **`Database__DbType`**: Backend dialect (`PostgreSQL`, `Sqlite`, `MySql`, `SqlServer`, `Oracle`).
- **`Database__ConnectionString`**: Required. The image default contains a `REPLACE_ME` PostgreSQL placeholder and cannot be used as-is.
- **`Database__MigrateOnStartup`** (optional): Defaults to `false` (run `migrate` separately); set to `true` to apply migrations at startup.
- **`Redis__ConnectionString`**: Empty selects single-replica mode (in-process cache and container-local key ring, not shared across replicas).
- **`Struo__Files__Backend`**: Defaults to `local` (writes to `/app/App_Data`, single-replica only); multiple replicas require `s3` plus the four `Struo__Files__S3__*` keys.

The image does not set `ASPNETCORE_ENVIRONMENT`, so it defaults to ASP.NET Core's `Production` environment (enabling `Secure` cookie requirements and production startup warnings).

### DataProtection keys

The DataProtection key ring signs and encrypts authentication cookies and antiforgery tokens. Storage depends on whether Redis is configured:

- **With `Redis:ConnectionString` set**: The key ring is stored in Redis under the `DataProtection-Keys` key and shared by every replica, so requests can hit any replica and container replacements sign nobody out (the local directory is unused). Redis must be reachable until the key ring loads; if Redis is down at startup, sign-ins fail and existing sessions cannot unprotect their cookies (appearing signed out) until Redis returns.
- **Without Redis**: Keys stay in `/home/app/.aspnet/DataProtection-Keys` inside the container (not declared as a volume). Without mounting a volume, replacing the container invalidates every cookie and antiforgery token; with multiple replicas, each holds a separate key ring and cross-replica requests fail validation. For a single replica, mounting a volume at this path persists keys across rebuilds; for multiple replicas, configure Redis.
- **Application scoping (`DataProtection:ApplicationName`)**: Defaults to `StruoCMS`. All replicas of one deployment must share the same value; separate deployments sharing one Redis instance must use distinct names (or separate Redis databases) so they do not read each other's keys. Changing this name signs all users out once.

#### Encrypting the key ring with a certificate

Without a certificate, keys are stored unencrypted at rest in Redis or on disk. In Production, setting `Redis:ConnectionString` with an empty `DataProtection:Certificate:Path` logs a startup warning (naming only the keys, never the connection string).

Configure `DataProtection:Certificate:Path` and `DataProtection:Certificate:Password` with a PFX file and password to encrypt every key before writing (in both Redis and local directory modes). Setting `DataProtection:RequireKeyProtection=true` fails startup in every environment if no certificate is configured. Inject the password via `DataProtection__Certificate__Password` or a secret manager, and mount the PFX file read-only.

::: danger Encryption scope and key-leak response
- Certificate encryption defends against **read-only exposure** (such as leaked Redis backups or snapshots). It does **not** defend against an attacker with write access to Redis, who can add an unencrypted key of their own (accepted without any certificate) or forge session tickets directly. Redis password authentication and network isolation remain mandatory.
- Enabling a certificate leaves existing plaintext keys in the key ring until they expire (90 days by default). After a suspected leak, delete the `DataProtection-Keys` Redis key (or key-ring files) as well so everyone signs in again.
- Removing `DataProtection:Certificate:Path` after keys have been encrypted makes those keys unreadable, signing everyone out.
:::

::: tip Rotating the certificate
1. Set `DataProtection:Certificate:Path` and `Password` to the new certificate, and move the outgoing pair to `DataProtection:Certificate:Previous:0:Path` and `:Password`.
2. Deploy all replicas with this configuration. New keys encrypt with the new certificate while `Previous` lets every replica decrypt existing keys.
3. Keep the outgoing entry in `Previous` for at least **90 days plus the longest session lifetime (8 hours)**. Keys live 90 days by default, and the active key at switch time stays encrypted under the outgoing certificate until expiration. Removing it early does not stop the host, but sessions protected by those keys are rejected and users must sign in again.
:::

::: details Advanced details: Decryptor assembly version pinning and custom key protection
Every encrypted key records the decryptor type `Struo.Api.Auth.CertificateKeyDecryptor` from the `Struo.Api` assembly, whose `AssemblyVersion` is pinned to `1.0.0.0`. Forks must keep the assembly name, class name, namespace, and the `AssemblyVersion` line in `src/Struo.Api/Struo.Api.csproj` unchanged; otherwise stored keys cannot be read and everyone is signed out. The product version (`Version` in `Directory.Build.props`, which also sets the file version) can change normally.

Forks using an alternative key-protection mechanism should follow [Chapter 18: Extension Points](18-extension-points.md).
:::

### The admin SPA image

The admin image listens on port `8080`, runs nginx as the non-root user `nginx`, and serves Vite's production build. Unlike the API image, it has no `HEALTHCHECK` because there are no downstream dependencies to check — probe `/` directly.

- **Exposed ports**: Image metadata lists both `80` (inherited from the base image, nothing listening) and `8080`. Explicitly specify `8080` in proxies or orchestrators that inspect image metadata.
- **Build-time SPA variables**: `VITE_API_BASE_URL` and `VITE_DEFAULT_UI_LOCALE` are baked into the bundle at build time. `vite build` in production mode reads `frontend/.env.production` if present (`frontend/.dockerignore` keeps it while excluding `.env`/`.env.local`/`.env.*.local`). The repo ships only `frontend/.env.example`, and changing these values requires rebuilding the image. To serve the SPA on a different origin from the API, see [Chapter 19: Admin Customization](19-admin-customization.md) and "Hosting the admin SPA on a static host" below.
- **Caching**: `/assets/` returns `Cache-Control: public, max-age=31536000, immutable` (content-hashed Vite filenames); `index.html` and all other files (`theme-init.js`, `favicon.svg`, etc.) return `Cache-Control: no-cache`.
- **Third-party licenses**: Bundle licenses are copied from `frontend/THIRD-PARTY-NOTICES.md` to `/usr/share/licenses/struo-admin/THIRD-PARTY-NOTICES.md` outside the web root (not served by nginx). The build fails if the source file is missing, so keep it in your fork or remove that line from `frontend/Dockerfile`.

#### Reverse-proxy routing and `API_UPSTREAM`

`API_UPSTREAM` (default `http://api:8080`) must be written as `scheme://host:port` with **no path or trailing slash**. Because `proxy_pass` uses an nginx variable (allowing the container to start before the API is up), any path segment in the variable replaces the request URI instead of prepending to it.

The image forwards the paths below to the API and serves everything else from its static files:

| Path | Target | Note |
|---|---|---|
| `/api/*` | API | Every HTTP method |
| `/graphql`, `/graphql/schema`, `/graphql/schema.graphql` | API | Endpoint and schema routes |
| `/signin-oidc`, `/signin-oidc-{id}` | API | OIDC sign-in callback |
| `/signout-callback-oidc`, `/signout-callback-oidc-{id}` | API | OIDC sign-out callback |
| Any other path | SPA files | Returns `index.html` if no file matches |

- The `/graphql` paths match case-insensitively (matching API routing), preserve query strings, and include trailing-slash variants `/graphql/` and `/graphql/schema/`. Schema routes, `GET /graphql?sdl`, and introspection follow `GraphQl:ExposeSchema` ([Chapter 14](14-graphql.md)); when disabled, the image returns the API's response (`404` for schema routes, error for introspection). Other paths starting with `/graphql` serve the SPA.
- The GraphQL IDE served under `/graphql/` in Development does not work through this image because its assets are not forwarded — open it on the API port directly.
- Forwarded requests pass the client's `Host` header (including port) as both `Host` and `X-Forwarded-Host` so the API sees the browser's actual origin. A custom OIDC `CallbackPath` outside `/api/` requires its own `location` block in the nginx template (see [Chapter 16](16-authentication.md) for registering redirect URIs).

#### Security headers and CSP

- **Always sent**: `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, and `Referrer-Policy: strict-origin-when-cross-origin`. The API's own `nosniff` is hidden on forwarded responses so the header appears only once.
- **HSTS (`HSTS_VALUE`)**: Defaults to empty (nginx omits `add_header` when empty). Set it in production (for example, `max-age=31536000`) once every reachable request has TLS terminated here or upstream, since the API itself does not send HSTS.
- **CSP and Permissions-Policy**: The image sends a `Content-Security-Policy` and a `Permissions-Policy` on every response:

```
Content-Security-Policy: default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline';
  img-src 'self' data: blob: ${CSP_IMG_EXTRA}; connect-src 'self' ${CSP_CONNECT_EXTRA};
  frame-ancestors 'none'; base-uri 'self'; form-action 'self'; object-src 'none'
Permissions-Policy: camera=(), microphone=(), geolocation=(), payment=(), usb=()
```

Scripts load only from the image itself (theme initialization runs from `theme-init.js`, not an inline script), framing and plugins are disallowed, and forms/`<base>` are locked to same-origin. Responses forwarded from the API receive `Content-Security-Policy: default-src 'none'; frame-ancestors 'none'; sandbox` instead (dropping any CSP sent by the API).

- **`CSP_IMG_EXTRA` and `CSP_CONNECT_EXTRA`** (empty by default): Space-separated lists of extra origins (such as `https://cdn.example.com`) appended to `img-src` and `connect-src`.
  - Set `CSP_IMG_EXTRA` when images load from another origin — for example, a CDN, presigned bucket URLs when `Struo:Files:PresignedRedirect` is `true`, or an external `Branding:LogoUrl`.
  - Set `CSP_CONNECT_EXTRA` when the browser calls another origin (such as an API on a different host baked into `VITE_API_BASE_URL`). Blocked requests appear as `Content-Security-Policy` violations in the browser console.

#### Request body limits and timeouts

Request body sizes are enforced in both the API and nginx:

| Request | Default limit | Configured by |
|---|---|---|
| Upload `POST /api/files` (API) | `MaxUploadBytes` + 64 KiB | `Struo:Files:MaxUploadBytes` |
| JSON bodies and `/graphql` (API) | 4 MiB | `Api:MaxJsonBodyBytes` |
| Other request bodies (API) | 30,000,000 bytes | Server default |
| Upload via admin image (nginx) | `32m` | `CLIENT_MAX_BODY_SIZE` |
| Other requests via image (nginx) | `32m` | Fixed in template |

::: warning Raise upload limits together and size container `/tmp`
- **`CLIENT_MAX_BODY_SIZE`** uses nginx size syntax (`32m`, `128m`) and applies only to `POST /api/files` (all other paths stay at `32m`). An empty or invalid value (such as `32MB`) prevents nginx from starting with `[emerg] "client_max_body_size" directive invalid value`. Compose forwards it from `STRUO_CLIENT_MAX_BODY_SIZE` (default `32m`).
- **Adjust both limits together**: The API upload endpoint accepts `Struo:Files:MaxUploadBytes` plus 64 KiB for multipart framing, returning a JSON error envelope (`413`, `PAYLOAD_TOO_LARGE`, limit in `error.details[0].maxBytes`; see [Chapter 15](15-files-and-media.md)) when exceeded. Bodies over the nginx limit never reach the API and receive nginx's HTML `413` page. For `Struo__Files__MaxUploadBytes=104857600` (100 MiB), set `CLIENT_MAX_BODY_SIZE=128m`. Raising only the API key lets a 31,000,000-byte upload pass while a 40,000,000-byte upload hits nginx's `413` page; raising only `CLIENT_MAX_BODY_SIZE` lets larger payloads reach the API, which enforces its own key.
- **Size `/tmp` accordingly**: nginx buffers incoming bodies into `/tmp/client_temp` before forwarding. On the upload path, nginx buffers up to `CLIENT_MAX_BODY_SIZE` for any caller (authenticated or not) before the API can return `401`, `403`, or `413`. Size container `/tmp` to match your upload limit.
:::

::: details Advanced details: Slow request bodies through nginx vs. direct to API
Because nginx buffers the entire request body before forwarding, the API's slow-body `408` ([Chapter 12](12-rest-conventions.md)) does not occur through the admin image:

- If a client declares `Content-Length` and stops sending, nginx closes the connection after 60 seconds (its default `client_body_timeout`, unchanged by the template) without a status line or body, logging `408` only in its access log.
- If the body keeps trickling in with pauses under 60 seconds, nginx accepts it and forwards it once complete.
- Sent directly to the API, the same slow requests get `408` (`BAD_USER_INPUT`) within roughly ten seconds from the API's minimum data rate.
:::

#### DNS resolver (`NGINX_RESOLVER`)

- **Docker networks**: `NGINX_RESOLVER` defaults to `127.0.0.11` (Docker's embedded DNS, 5-second timeout), which works only on a **user-defined Docker network**. On the default bridge network, every `/api/*` request fails with `502` after the resolver times out.
- **Kubernetes**: Set it to cluster DNS — for example, `NGINX_RESOLVER=kube-dns.kube-system.svc.cluster.local` — because nothing listens on `127.0.0.11` inside a pod. nginx's `resolver` does not apply pod search domains, so `API_UPSTREAM` must be a fully qualified service name such as `http://api.<namespace>.svc.cluster.local:8080`.

### Responsibilities outside the images

The container images only run the applications. Terminating TLS, configuring `ForwardedHeaders` for upstream proxies, restart policies, horizontal scaling, secret injection, and wiring `/health/live` and `/health/ready` into orchestrator probes are all handled by your deployment infrastructure.

### Hosting the admin SPA on a static host

Because the admin SPA builds to static files, you can deploy it on a static hosting service (such as Cloudflare Pages) and run the API separately.

::: warning Same registrable domain and root path required
- **Root path only**: Subpath deployments (such as `https://example.com/cms/`) are not supported — host the admin SPA at the root of its domain (such as `https://admin.example.com/`).
- **Supported**: The admin and API share the same registrable domain and differ only by subdomain (for example, `https://admin.example.com` and `https://api.example.com`). Both origins belong to one site, so browsers send the `SameSite=Lax` session cookie on SPA requests.
- **Not supported**: Separate registrable domains (for example, the admin on `*.pages.dev` and the API on `example.com`). Requests become cross-site, browsers withhold the `SameSite=Lax` cookie, sign-in fails, and media loaded via `<img>` (including thumbnails) breaks. Attach a custom domain under the same registrable domain as the API.
:::

Setup steps:

1. **Set the build-time API URL**: Build the SPA with `VITE_API_BASE_URL=https://api.example.com/api` (API routes live under `/api`, so include it; see [Chapter 19: Admin Customization](19-admin-customization.md)).
2. **Allow the admin origin in CORS**: Set `Struo:Cors:AllowedOrigins` on the API to the admin's exact origin, such as `["https://admin.example.com"]` (scheme, host, and non-default port only; trailing slashes, paths, wildcards, or explicit default ports fail startup). Setting this forces `Secure` cookies, so both sides must use HTTPS ([Chapter 4: Configuration Reference](04-configuration.md)).
3. **Register OIDC redirect URIs on the API domain**: Register `https://api.example.com` plus the provider's `CallbackPath` (default `/signin-oidc-{id}`, e.g. `https://api.example.com/signin-oidc-google`). The admin domain needs no registration ([Chapter 16](16-authentication.md)).
4. **SSO `returnUrl`**: Single sign-in accepts the admin's full URL as `returnUrl` whenever its origin appears in `Struo:Cors:AllowedOrigins`. The SPA sends this automatically when the API is on another origin, and failed sign-ins redirect back to the admin's `/login`.

Static hosts do not add the nginx image's security headers automatically, so configure them yourself. Here is a Cloudflare Pages `_headers` example (place in the build output root; with Vite, files in `public/` are copied there):

```text
# _headers
/*
  X-Content-Type-Options: nosniff
  X-Frame-Options: DENY
  Referrer-Policy: strict-origin-when-cross-origin
  Strict-Transport-Security: max-age=31536000
  Content-Security-Policy: default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob: https://api.example.com; connect-src 'self' https://api.example.com; frame-ancestors 'none'; base-uri 'self'; form-action 'self'; object-src 'none'
  Permissions-Policy: camera=(), microphone=(), geolocation=(), payment=(), usb=()
/assets/*
  Cache-Control: public, max-age=31536000, immutable
```

- These values match the nginx image template except that CSP `img-src` and `connect-src` include the API origin. Replace `https://api.example.com` with your API origin, and add any CDN or `Struo:Files:PresignedRedirect` bucket origins to `img-src`. Enable HSTS only once both domains strictly serve HTTPS.
- Files outside `/assets/` (HTML, `theme-init.js`, and SPA routes) receive `public, max-age=0, must-revalidate` by default on Cloudflare Pages, matching the image's `no-cache` behavior. On other hosts, verify that HTML is never cached long-term.
- Because the SPA uses client-side routing, direct navigation to paths like `/collections/posts` must return `index.html`. On Cloudflare Pages, omitting `404.html` from the build output enables this; on other hosts, enable their single-page-app fallback setting.

### Verifying both images together

The five commands below create a user-defined network and named volume, run `migrate` against a SQLite database in that volume, and launch both containers together for smoke testing (not a recommended production topology; see "The local Compose stack" below for a full local stack with PostgreSQL and Redis):

```
docker network create struo-verify
docker volume create struo-verify-data
docker run --rm --volume struo-verify-data:/app/App_Data --env Database__DbType=Sqlite --env 'Database__ConnectionString=Data Source=/app/App_Data/struo.db' --env 'Auth__BootstrapAdmin__Password=<your-admin-password>' struo-api:local migrate
docker run --detach --name api --network struo-verify --volume struo-verify-data:/app/App_Data --env Database__DbType=Sqlite --env 'Database__ConnectionString=Data Source=/app/App_Data/struo.db' struo-api:local
docker run --detach --name admin --network struo-verify --publish 8081:8080 struo-admin:local
```

- The third command applies all 7 core migrations (from `202610080000  CreateCoreSchema` through `202612030000  AddFileStorageKeyIndex`) and finishes with `Bootstrap admin created: admin@admin.com.`
- Omitting the bootstrap password fails the seed migration with `Auth__BootstrapAdmin__Password is required`. Skipping `migrate` causes `api` to exit with the pending-migrations message shown in "What fails fast at startup".
- The admin container's default `API_UPSTREAM=http://api:8080` resolves because both containers share the user-defined network and the API container is named `api`. To reach a database running on the Docker host, use `host.docker.internal` (built-in on Docker Desktop; on Linux add `--add-host=host.docker.internal:host-gateway` to `docker run`).

## Health probes

- **`/health/live` (Liveness)**: Runs no checks (`Predicate = _ => false`); confirms only that the process is accepting requests. Configure your liveness probe to restart the container or pod if this stops responding.
- **`/health/ready` (Readiness)**: Runs two `ready`-tagged checks — the database check reads one row from `struo_languages`, and the cache check writes and reads back a value through `IDistributedCache` (Redis or in-process cache). Wait for both to pass before routing traffic.
  - The database check does not wait for the driver's connect timeout: if the database fails to respond within `Database:ReadinessTimeoutSeconds` (default `3`, range `1`–`60`), `/health/ready` returns `503`. The query uses the same command timeout, so a down database or missing `struo_languages` table returns `503` on the first probe.
  - Concurrent readiness requests share a single in-flight database probe; if a probe hangs past four times `ReadinessTimeoutSeconds`, it is abandoned and the next check starts a fresh one.

See [Chapter 3: Getting Started](03-getting-started.md) for usage. An anonymous request to `/health/live` returns the response below (and `/health/ready` returns the exact same status, headers, and body when healthy):

```
$ curl -i http://localhost:5221/health/live
HTTP/1.1 200 OK
Content-Type: text/plain
Date: Thu, 17 Sep 2026 03:24:31 GMT
Server: Kestrel
Cache-Control: no-store, no-cache
Expires: Thu, 01 Jan 1970 00:00:00 GMT
Pragma: no-cache
Transfer-Encoding: chunked
X-Content-Type-Options: nosniff

Healthy
```

## When the database is unavailable

When the database cannot serve a request, REST endpoints return `503` with error code `DATABASE_UNAVAILABLE` and a `Retry-After` header ([Chapter 12](12-rest-conventions.md)); `/graphql` returns the same status. Each occurrence logs a `Warning` (`The database is unavailable` with the driver error) and logs the request line at `Warning` level as well. `/health/ready` reports database health through its own check without `Retry-After` and logs its request line at `Error` level.

::: warning Configure alerts for `503` / `DATABASE_UNAVAILABLE`
Alerts that count only HTTP `500` responses or `Error`-level log lines will miss a database outage. Make sure your alerts also track `503` responses with `DATABASE_UNAVAILABLE` or the `Warning` message `The database is unavailable`.
:::

Which failures map to `503` varies by backend because classification relies in part on whether the driver marks an error as transient. Measured through the API on PostgreSQL 17, MySQL 8.4, MariaDB 11.8, and SQL Server 2025:

| Situation | PostgreSQL | MySQL / MariaDB | SQL Server |
|---|---|---|---|
| Server stopped or refusing connections | 503 | 503 | 503 |
| Server connection limit reached | 503 | 503 | 503 |
| Session ended by server mid-command | 503 | 503 | 503 |
| First request after server restart | 503 | 200 | 200 |
| Command hits `CommandTimeoutSeconds` | 503 | 500 | 500 |
| Frozen server (pooled connection) | 503 | 503 | 500 |
| Frozen server (new connection) | 503 | 503 | 503 |
| Missing table/column, denied permission | 500 | 500 | 500 |
| Unique-key violation, deadlock | 409 | 409 | 409 |

- **First request after restart**: The PostgreSQL driver hands out a pooled connection already closed by the server, so the first request after a restart (or after idle-session termination) returns `503` and subsequent requests return `200`. The other drivers replace dead connections automatically.
- **Timeout classification**: Only PostgreSQL's driver marks its command timeout as transient. On MySQL and MariaDB, a server-aborted row-lock wait (error `1205`) is marked transient (`503`), whereas a command timeout returns `500`.
- **Mid-command termination**: A session terminated by the server during one request does not affect subsequent requests — follow-up requests return `200` on all four databases.
- **Concurrent update vs. trash**: On a versionless soft-deletable collection, an update racing with a just-committed trash returns not found (`404`); on MariaDB with `innodb_snapshot_isolation` enabled, the same race returns a retryable `409`.

::: details Advanced details: Frozen-server margins, pool lifetimes, and SQLite behavior
- **Frozen server (stops responding without closing TCP connections, e.g., paused container or network partition)**:
  - Requests on a pooled connection block for `Database:CommandTimeoutSeconds` plus a driver-specific margin: on PostgreSQL, twice the connection string's connect timeout (30s at the 15s default), or once (15s) when the connection string sets `GSS Encryption Mode=Disable` (recommended in this chapter) or `SSL Mode=Disable`; on SQL Server, a fixed 5 seconds regardless of connect timeout.
  - Requests opening a new connection wait for the connect timeout (`Timeout` on PostgreSQL, `Connect Timeout` on SQL Server; 15s default). On MySQL and MariaDB, every request takes this path.
  - At the default `Database:CommandTimeoutSeconds` of `300`, blocked requests can hang for minutes. Lowering it shortens outage hangs but also aborts legitimately slow commands ([Chapter 4](04-configuration.md)).
- **PostgreSQL pool lifecycle**: The pool holds an open connection immediately after API startup, so the first request uses a pooled connection. Idle pooled connections close after `Connection Idle Lifetime` (300s default); the next request after that pause opens a new connection.
- **SQL Server pool blocking period**: After a failed connection attempt, the SQL Server driver fails new attempts immediately for ~5 seconds, so `503` responses may continue briefly after recovery. Adding `Pool Blocking Period=NeverBlock` to the connection string forces immediate retries.
- **SQLite**: An unopenable database file returns `503`. A database locked by another process returns `500` once the command timeout elapses.
:::

## Redeploying with tabs still open

After redeploying the admin SPA, any already-open browser tab still runs an older `index.html` pointing at chunk filenames that are absent in the new release. The SPA detects these chunk-404 errors and reloads the page automatically, using a one-shot `sessionStorage` flag to prevent reload loops. A genuinely missing chunk surfaces as an error instead of reloading indefinitely.

## Backups

- **Database**: Aside from uploaded files, the database is the authoritative source for all data. StruoCMS provides no built-in backup tool — use your database's native backup utilities (`pg_dump`, managed snapshots, PITR, etc.). Because migrations have no rollback command, always back up before running `migrate`.
- **Uploaded files**: Stored outside the database and backed up according to `Struo:Files:Backend` — `local` backs up `Local:RootPath`, `s3` relies on bucket versioning or replication, and `custom` backs up wherever your implementation writes. Backing up only the database silently misses all uploaded media.
- **Redis needs no backup**: Redis (or the in-process fallback) stores only transient state — session tickets, login-attempt counters, and session-revocation records. Losing it merely requires users to sign in again and resets login counters.
- **Migrations and configuration**: Your fork's migration classes, `appsettings.*`, and environment/secret-manager settings are standard source and deployment artifacts; back them up with the rest of your deployment pipeline.

## Removing orphaned blobs

A blob is orphaned when no `files` row references its storage key (for example, if a storage-layer error left bytes behind during a purge). `files:sweep` scans whichever backend `Struo:Files:Backend` selects and removes orphans on request:

```text
$ dotnet run --project src/Struo.Api -- files:sweep
storage:  local, root /srv/struo/uploads
database: PostgreSQL, database struo
orphan 2026/10/00000000000000000000000000000001.png
1 of 4 eligible blobs (25%) are orphans; 1 younger than 24 hour(s) skipped. Dry run: nothing was deleted; pass --apply to delete.
```

::: warning Check both targets before `--apply`
The command acts on whatever storage and database your active configuration points at, including an `appsettings.Development.json` or forgotten environment variables. Always verify the first two lines (`storage:` and `database:`) before passing `--apply`. Custom storage prints its own description; credentials and connection strings are never printed.
:::

A relative `Local:RootPath` resolves against the application's content root. If your deployment's content root differs from its working directory and uses a relative path, confirm the active directory from the host's `Content root path:` startup log and the `storage: local, root <absolute path>` line printed by `files:sweep`.

Without `--apply`, the command runs in dry-run mode: it lists one `orphan <key>` line per blob plus a summary and deletes nothing. Review the output, then re-run with `--apply` to delete.

| Option | Meaning |
|---|---|
| `--apply` | Delete the orphans; omitted means dry run |
| `--force` | Allow `--apply` when over 50% of blobs are orphans |
| `--min-age-hours N` | Skip blobs newer than `N` hours (default `24`) |

- `N` must be an integer from `0` to `87600`. The grace period protects in-flight uploads that have written their blob but not yet inserted their database row.
- Any blob referenced by a `files` row — including soft-deleted rows in the trash — is not an orphan; purge the row first. Blobs whose storage reports no modification time are treated as young and never deleted.

::: details Advanced details: 50% safeguard, key matching, streaming, and exit codes
- **50% safeguard**: If more than 50% of eligible blobs (matching key shape and older than the grace period) are orphans, `--apply` refuses to delete and exits with `3` (printing counts and both targets). High ratios usually indicate a misconfigured storage or database target. Verify both and add `--force` to proceed; dry runs display the same ratio and note when `--force` will be required.
- **Key shape and streaming**: Only keys matching `{yyyy}/{MM}/{32 hex digits}{extension}` are inspected, leaving variant caches and unrelated files untouched. Listing is streamed (`ListObjectsV2` pagination on S3; lazy traversal on local disk) and database lookups run in batches so large stores stay memory-bounded. `--apply` without `--force` lists storage twice (first to check the safeguard ratio, then to delete).
- **Configuration and exit codes**: Reads the API's configuration just like migration commands, so storage and database settings must be present. Exit codes: `0` success, `1` failure (unreachable store/database or a failed delete; remaining deletes still attempt), `2` usage error, `3` blocked by the 50% safeguard.
:::

## The local Compose stack

`docker compose up -d --build` launches `postgres`, `redis`, `api`, and `admin` using the two Dockerfiles above (see [Chapter 3: Getting Started](03-getting-started.md) to start and sign in).

This stack exists for quick local evaluation and feature testing — **it is not a production deployment template**. `api` runs in `Production` mode with `Database__MigrateOnStartup=true`. Build your production deployment from the checklist earlier in this chapter.

::: danger Never expose default local Compose credentials on untrusted networks
- PostgreSQL uses a fixed development password and Redis has no password. All ports bind to `127.0.0.1` by default so only the local machine can reach them. Setting `STRUO_BIND_ADDRESS=0.0.0.0` exposes all ports — along with the fixed dev password and unauthenticated Redis — across all network interfaces. Do this only on a trusted network.
- `api` publishes `STRUO_API_PORT` (default `8081`) solely for local debugging. If you change `STRUO_BIND_ADDRESS` off loopback, remove the `ports` block from `api` in `docker-compose.yml` and route API requests through the admin nginx at `/api/` as advised in the checklist.
:::

- **Health endpoints**: `/health/live` and `/health/ready` live on the API port (`http://localhost:8081/health/live` by default, configurable via `STRUO_API_PORT`). Hitting `/health/...` on the admin port returns the SPA because nginx forwards only the paths listed earlier. Compose adds a 5-second health check on `api` (reading the port from `ASPNETCORE_HTTP_PORTS` just like the API image) so `docker compose up --wait` does not wait for the image's 30-second interval.
- **Redis and ephemeral key ring**: Because `Redis__ConnectionString` is set, the DataProtection key ring lives unencrypted in the `redis` service (the mounted `struo-dpkeys` volume is unused). The `redis` service has no volume, so recreating it drops the key ring and all active sessions.
- **Expected startup warnings**: `api` logs three Redis warnings (unprotected keys, no Redis password, off-host Redis without TLS) and the database TLS warning on every start — expected behavior for this quick-start stack.

### Local S3-compatible storage (MinIO)

The `minio` and `createbuckets` services sit under `profiles: ["s3"]`, so a plain `docker compose up -d` neither pulls them nor waits on their health checks.

The Compose `api` service stays on the `local` backend; MinIO is intended for running your own API instance with `Struo:Files:Backend` set to `s3`. Because Compose parses the full file on every command, set `STRUO_ADMIN_PASSWORD` in `.env` or the environment first, then start MinIO alongside the dependencies:

```
docker compose --profile s3 up -d postgres redis minio createbuckets
```

- `createbuckets` is a one-shot job that creates the `struo-media` bucket and exits with code `0` (`docker compose ps` hides exited containers; use `docker compose ps -a` to see `Exited (0)`).
- Ports are controlled by `STRUO_MINIO_PORT` (default `9000`, API) and `STRUO_MINIO_CONSOLE_PORT` (default `9001`, console). If you change `STRUO_MINIO_PORT`, update `Struo:Files:S3:Endpoint` in `appsettings.Development.json` to match.

## What's next

With deployment covered, move on to [Chapter 21: Schema Management and Upgrades](21-schema-and-upgrades.md) to see how migrations create and evolve the database schema and how core schema updates flow into your fork.
