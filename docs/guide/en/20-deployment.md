# 20. Deployment

Deploying the API project (`Struo.Api`) and the admin SPA to production means knowing which
misconfigured settings are silently ignored and which ones make startup fail outright; the second
half of this chapter covers what each of the two container images packages, and what each leaves
for the operator to do.

## Production checklist

Each item below is a setting that's easy to get wrong, with a consequence that isn't obvious. The
full meaning of each key is in [Chapter 4: Configuration Reference](04-configuration.md); this
section covers only the deployment consequence.

### Run `migrate` before the new API goes live

`Database:MigrateOnStartup` defaults to `false`: while the database has pending migrations, the API
refuses to start (see "What fails fast at startup" below). The deployment therefore runs `migrate`
once before the new API starts — as a one-off job, an init container, or
`docker run --rm … <image> migrate`. Alternatively, set `Database__MigrateOnStartup=true` and the
API applies them itself before it starts serving.

When several replicas all have `MigrateOnStartup` set, they queue on the migration lock and only one
applies; a replica that waits longer than `Database:MigrationLockTimeoutSeconds` fails to start.
SQLite and Oracle take no lock, so make sure `migrate` runs in one place only.

With more than one replica, run `migrate` once as its own job and roll the API out after it
finishes, instead of setting `MigrateOnStartup` on every replica. On PostgreSQL the lock is a
session-level advisory lock, and a pooler in transaction mode (PgBouncer, for example) can hand the
acquire and the release to different server sessions. Point the `migrate` step at the database
directly, not through the pooler.

The command-line commands read the configuration files from the content root, which is the current
working directory unless `--contentRoot <directory>` says otherwise. Run `migrate` from the
directory that holds `appsettings.json`, or add `--contentRoot` with that directory. The run of
`migrate` that applies the seed migration ends with a line that says whether the admin was
created: `Bootstrap admin created: <email>.`, or
`No bootstrap admin was created: Auth:BootstrapAdmin:Email is not set.` followed by the directory
the configuration files were read from.

Migrations only go forward and there is no rollback command, so back up the database first.
Production does not run the schema check at startup; run `migrate:check` yourself after `migrate`.
The commands and the lock are covered in
[Chapter 21: Schema Management and Upgrades](21-schema-and-upgrades.md).

### SQL Server: turn on `READ_COMMITTED_SNAPSHOT`

A SQL Server database needs `READ_COMMITTED_SNAPSHOT` on. Without it, concurrent writes to different
items of a collection that has translations deadlock: each transaction's reads wait on the other
transactions' uncommitted rows, and SQL Server aborts one transaction of each deadlock cycle, which
involves two or more sessions, with error 1205. Run this once,
with no other connection open to the database:

```sql
ALTER DATABASE [your_database] SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE;
```

`WITH ROLLBACK IMMEDIATE` rolls back every open transaction on the database, so run it before the
API starts or in a maintenance window. Azure SQL Database has the setting on by default.

The API never changes the setting itself. After the migration step it reads the flag once and, when
it is off, logs one warning that names `READ_COMMITTED_SNAPSHOT` and the statement above. The
warning does not stop startup, and no other backend runs the check.

### The database connection: TLS, pool size, secrets

On PostgreSQL, set `SSL Mode=VerifyFull` in production: the driver encrypts the connection and
validates the server's certificate and host name. When the certificate comes from a private CA or
from the hosting provider's own CA, add `Root Certificate=/path/to/ca.crt`. `VerifyCA` validates the
certificate without checking the host name. In Production, startup warns, as described below, when
`SSL Mode` is neither `VerifyCA` nor `VerifyFull`; `VerifyFull` is the value to use.

`SSL Mode=Require` only encrypts. It does not validate the certificate, so it does not stop a
man-in-the-middle. Setting `Root Certificate` does not change that. `SSL Mode=Disable` is
plaintext; use it only on a private network, and only when the server accepts non-TLS connections.

When `SSL Mode` is not set, it defaults to `Prefer`: if the server offers TLS, the connection is
encrypted but the certificate is not validated; if the server does not offer TLS, the connection
falls back to plaintext.

Without Kerberos, `GSS Encryption Mode=Disable` is recommended. Otherwise the driver tries GSS
encryption first on every new physical connection, which adds latency. The migration lock's
connection is unpooled, so each `migrate` run pays it again.

On SQL Server, `Encrypt=Mandatory` (the driver's default) with `TrustServerCertificate=False` encrypts
the connection and validates the certificate. `Encrypt=Strict` does the same over TDS 8.0 and ignores
`TrustServerCertificate`. `Encrypt=Optional`, `Encrypt=False` and `TrustServerCertificate=True` do not
validate it.

On MySQL and MariaDB, set `SSL Mode=VerifyFull`, or `VerifyCA` to validate the certificate without
checking the host name; `Required` and `Preferred` do not validate it, and `None` is plaintext. When
`SSL Mode` is not set, it defaults to `Preferred`.

In Production, startup logs one warning when a PostgreSQL, SQL Server or MySQL/MariaDB connection
string does not validate the server's certificate, as defined above. The warning names the setting
and the value to use, and never prints the connection string, a host or a credential. It is skipped
when every host is local: `localhost`, `127.0.0.1`, `::1`, a Unix socket, or on SQL Server also
`(local)`, `.` and `(localdb)`. A SQL Server named-pipe or shared-memory source is local when its
host is one of those local hosts; a pipe to another machine travels over the network and still
warns. A connection string that does not parse is skipped, because the connection itself reports it.
SQLite and Oracle are not checked.

The root `docker-compose.yml` triggers this warning: the database is another container on the same
Docker network and the connection string sets no TLS, which is the same trade-off as the Redis
without a password. Leave it for the local stack and set a validating mode for a real deployment.

Each API process opens up to `Maximum Pool Size` connections (Npgsql defaults to 100). Multiply it by
the number of replicas, and keep the result under the server's `max_connections` with room left for
the `migrate` job and your own tools.

The connection string holds the database password. Inject it through the environment
(`Database__ConnectionString`) or a secret manager rather than a file in the image or the
repository.

### Set the bootstrap password before the first `migrate`

`Auth:BootstrapAdmin:Password` seeds the account the first time the core seed migration runs;
changing this value afterward has no effect on the account that already exists. When `migrate` runs
as a separate job, `Auth__BootstrapAdmin__*` belongs in that job's environment; the API's own
environment plays no part in seeding.

The template ships no bootstrap password and never generates one. Creating the account requires a
password; it must satisfy `Auth:Password` and may not be `admin`.

When the seed runs, `Auth:BootstrapAdmin:Email` is set, and the password is empty or weak,
`migrate`, `migrate:preview` and a `Database:MigrateOnStartup` start refuse with an error naming
`Auth__BootstrapAdmin__Password`. Clearing the email seeds no admin account, so the password is not
checked. A database that is already seeded is never refused, and the value can be removed once the
account exists.

Change the default email `admin@admin.com` as well. The Compose file reads `STRUO_ADMIN_PASSWORD` and
refuses to start without it.

In Production, two warnings point at the default email. The seed logs one when it creates the
bootstrap admin with `admin@admin.com`. Every start logs one when an active user has that email,
which covers an account created earlier. Both name the address and never print a password. Change
the account's email in the admin UI, or create another administrator and deactivate this account.

### Login rate limiting: account layer on, IP layer depends on topology

Account-layer throttling (`RateLimiting:LoginAccount`) is on by default and blocks brute-force
attempts against a single account on its own; IP-layer throttling (`RateLimiting:Login`) is off by
default, because it buckets by `Connection.RemoteIpAddress`: behind a reverse proxy that isn't
trusted through `ForwardedHeaders`, every client appears to come from the proxy's own address, and
an office sharing one outbound NAT ends up in the same bucket even when the proxy is configured
correctly.

The process-wide cap (`RateLimiting:LoginConcurrency`) is a CPU guard that sheds load: during a
flood of password logins it also turns legitimate ones away with `429`, and SSO is unaffected. A
rate limit at the reverse proxy or WAF in front is what keeps the flood from reaching it; tune
`PermitLimit` and `QueueLimit` to the machine.

How each layer behaves is covered in the "Login rate limiting" section of
[Chapter 16: Authentication and SSO](16-authentication.md).

### Behind a reverse proxy, enable `ForwardedHeaders`

The API ignores `X-Forwarded-For`, `X-Forwarded-Proto` and `X-Forwarded-Host` unless
`ForwardedHeaders:Enabled` is `true`. Behind a reverse proxy that leaves
`Connection.RemoteIpAddress` at the proxy's own address, and the request scheme at `http` when TLS
ends at the proxy. That breaks the login IP rate limit above and anything else that relies on the
client's address, and it makes OIDC build an `http` redirect URI the provider rejects.

Set `ForwardedHeaders__Enabled=true` and list the proxy in `ForwardedHeaders__KnownProxies__0`
(an address) or `ForwardedHeaders__KnownNetworks__0` (a CIDR range).
Only requests from those sources are trusted; with the flag on and both lists empty, or with a
malformed entry, the host refuses to start and names the key. Leave it off when nothing sits in
front of the API.

With the admin image in front of the API, the API's proxy is the nginx container: list that
container's own address, or put the two on a dedicated network and list that network's range. Do not
trust a whole shared Docker network range: it includes the bridge gateway, and a request to the API's
published port arrives through that gateway, so it could forge `X-Forwarded-*`. When the API sits
behind nginx, do not publish its port at all.

`ForwardedHeaders:ForwardLimit` is the number of proxies between the client and the API, and it
defaults to `1`.

With a load balancer in front of nginx in front of the API there are two, so set
`ForwardedHeaders__ForwardLimit=2`. At `1` the API takes the load balancer's address for the client,
and the per-IP login limiter puts every client in one bucket.

Every proxy in the chain has to be trusted: `KnownProxies` or `KnownNetworks` must cover the load
balancer's address as well as the nginx container's, or the API stops at the first address it does
not trust and takes that address for the client.

The image's nginx sends a single `X-Forwarded-Proto`. It passes on the value a proxy in front of it
sent and falls back to its own scheme only when none arrives. That suits a TLS-terminating proxy in
front of it, which should overwrite any incoming value rather than append to it. When this nginx is
the edge that clients connect to, a client could send that header itself and have it passed through.
In that case set the header from the connection's own scheme in
`frontend/nginx/default.conf.template`: replace `$struo_forwarded_proto` in the two
`proxy_set_header X-Forwarded-Proto` lines with `$scheme`.

When the admin container is reached directly, with no TLS-terminating proxy in front of it, make the
`$scheme` change above. The container can then stay listed in `ForwardedHeaders__KnownProxies__0` or
`ForwardedHeaders__KnownNetworks__0`, because its nginx forwards only its own connection's scheme.
Without that change, do not list it: its nginx passes on whatever `X-Forwarded-Proto` a client sent,
so a client could claim `https` for its own requests. The API then ignores `X-Forwarded-For` as well
and sees the nginx container's address for every client, so the per-IP login limit
(`RateLimiting:Login`, when enabled) is shared by all clients.

### `Redis:ConnectionString`: required for more than one replica or to survive a restart

Left empty, session state — the ticket a cookie maps to, and the `RateLimiting:LoginAccount`
counters — all falls back to an in-process cache. With a single replica, and no concern about
losing every session on restart, leaving it empty is fine; with more than one replica, or a need
for sessions to survive a process restart, it has to be set.

Without it, every restart forces every user to log in again, and multiple replicas each keep their
own copy — the same user hitting a different replica looks like they were never logged in. With
Redis set, the login-attempt counter is one atomic Redis counter shared by every replica, and a
login fails with a 5xx error while Redis is unreachable. Without Redis, each process keeps its own
counter and counts every attempt under a per-account lock before the password is verified, so one
replica never undercounts, but replicas do not see each other's attempts.

With Redis set, it also holds the DataProtection key ring; see "DataProtection keys" below.

Redis then holds every session ticket and the key ring, so it needs a password in the connection
string and must not be reachable from outside the network the API runs in. Anyone who can connect to
a Redis without a password can take over every session. In Production, startup logs one warning when
`Redis:ConnectionString` carries no password; the warning names the key and never prints the
connection string.

### `Struo:Files:Backend`: more than one replica needs `s3`

The default `local` writes uploaded files to this replica's own disk, under
`Struo:Files:Local:RootPath`, which defaults to `App_Data/uploads`. It only suits a single replica.
With more than one replica you must use `s3`; otherwise each replica holds its own set of uploaded
files: a file exists only on the replica that received the upload, and a request that lands on
another replica cannot read it.

With a single replica on `local`, mount a persistent volume on `/app/App_Data`. The image declares it
as a `VOLUME`, but without a mount you get an anonymous volume that stays with the container: replace
the container with a new `docker run` and the new one gets a different, empty anonymous volume, while
the files stay behind on the old container's volume.

`s3` needs all four of `Endpoint`, `Bucket`, `AccessKey` and `SecretKey`; with any one missing, the
API fails to start. The API cannot tell how many replicas it runs in, so it does not check this for
you. The image-transform cache does not follow the files backend; see "Variant caching" in
[Chapter 15](15-files-and-media.md).

A deployment that stores sensitive files should also decide `Struo:Files:DefaultStatus`; the
trade-off is in [Chapter 15](15-files-and-media.md).

### S3-compatible storage: `ChecksumMode` and `UseChunkEncoding`

`Struo:Files:S3:ChecksumMode` governs checksums and defaults to `WhenRequired`: the S3 client adds a
checksum to a request, and checks one on a response, only where the operation demands it. Some services
reject the checksums a client sends by default, and uploads then fail. If your service documents
support for them, `WhenSupported` turns them on for every operation that can carry one. Any other value
stops startup when `Struo:Files:Backend` is `s3`.

`Struo:Files:S3:UseChunkEncoding` governs the streaming signature and defaults to `true`: an upload is
signed as an `aws-chunked` stream. Set `false` for a service that does not accept chunked uploads, and
the upload is signed with the SHA-256 of the whole payload. The two keys are independent. Chapter 15
covers the symptoms.

### Set `AllowedHosts`

The template does not set `AllowedHosts`, and without it ASP.NET Core's host filtering accepts any
`Host` header. In production set it to your host name or names, for example
`AllowedHosts=cms.example.com`, with several names separated by `;`. The admin image's nginx
forwards the client's `Host` header, so list the public name.

A request whose host is not listed gets a 400. That includes probes that address the API by pod IP
or another name: list `localhost` for the image's own `HEALTHCHECK`, and have an orchestrator probe
send an allowed `Host` header.

### Cookies come back only over HTTPS

Outside Development, the authentication cookie is only sent back on requests over HTTPS
(`Auth:Cookie:RequireSecure` overrides this; set it to `false` only for a host with no TLS in front);
sending traffic in without terminating TLS first makes the login response look normal (it comes
back with `Set-Cookie`), but the browser never attaches the cookie again afterward, and the caller
ends up stuck in a "logged in, yet asked to log in again" loop. How the security policy decides
this, and what extra rules apply once CORS is enabled, are in [Chapter 16](16-authentication.md).

The one exception is `http://localhost`: browsers treat it as a secure context and send the cookie
back, which is how the local Compose stack at the end of this chapter logs in without TLS.

### Scalar/OpenAPI are off outside Development

`GET /scalar` and `/openapi/v1.json` are only registered in Development unless `OpenApi:Enabled`
is `true`; at Production startup, these two routes don't exist at all.

The neighboring GraphQL schema-exposure route is controlled separately by
`GraphQl:ExposeSchema`, whose default value of `null` likewise only opens it in Development — the
mechanism is covered in [Chapter 14: GraphQL API](14-graphql.md).

### The three OIDC checks need pinning down

The three checks are set per provider, under `Oidc:Providers:{id}`. In the shipped file the
`microsoft` entry's `AllowedTenantId` is a placeholder string that matches no tenant; until it's
replaced with a real tenant, external login through it fails for everyone. The `google` entry has no
tenant to pin and ships with `RequireEmailVerified` on, but it needs `AllowedEmailDomains` before it can
be enabled: an enabled Google provider with an empty list fails startup.

`RequireEmailVerified` (not required by default) and `AllowedEmailDomains` (an empty list by
default, meaning unrestricted) are both checks that permit by default. In production, pin every check
that applies to each enabled provider (a tenant where the provider has one, plus those two), or the
only remaining gate is email equality. The order these checks run in is covered in [Chapter 16](16-authentication.md).

### Security response headers: the API only sends nosniff

The API project itself sends exactly one security response header,
`X-Content-Type-Options: nosniff`, covering error responses, CORS preflights, and bare 404s alike.

`Strict-Transport-Security`, `X-Frame-Options`/CSP's `frame-ancestors`, and `Referrer-Policy`
aren't its responsibility — they're left to the reverse proxy.
`frontend/nginx/default.conf.template` is a usable reference implementation, not a rule that
nginx is mandatory.

## What fails fast at startup

`Program.cs` wraps the entire startup sequence at the top level in a single `try`/`catch`/`finally`:
any exception thrown anywhere in it is logged with `Log.Fatal`, and `Environment.ExitCode` is set
to `1` before the process ends. Without this step, the process would exit with code `0`, leading an
orchestrator to mistake it for a successful start — it would neither restart nor alert.

The five settings groups `Database`, `Struo:Files`, `Oidc`, `Query`, and `Auth:Password` are all
bound with `ValidateOnStart`: a missing `Database:ConnectionString`, an enabled `Oidc:Providers:{id}` without a
`ClientId`, or a `Query:MaxLimit` outside its range all throw an `OptionsValidationException` and
fail startup before the application ever starts accepting requests.

A database with pending migrations while `MigrateOnStartup` is `false` is another example of this
same fail-fast mechanism. Here is the API image starting against an empty SQLite database:

```
…
[03:59:46 FTL]  StruoCMS host terminated unexpectedly <s:>
System.InvalidOperationException: 6 migration(s) pending, the lowest is 202610080000; run the 'migrate' command, or set Database:MigrateOnStartup to true.
…
```

The process then exits with code `1`; the stack trace that follows is omitted here. The message
itself names the command to run and the setting key.

On MySQL and MariaDB, a database or framework table whose default character set is not utf8mb4 fails
startup the same way when `Database:MigrateOnStartup` is `true`, before any migration is applied.
The message names the database and each table it found and the statements that convert them; see
[Chapter 21](21-schema-and-upgrades.md#what-startup-checks). This is the output of the API
starting on MySQL 8.4 with `Database:MigrateOnStartup` set to `true` against an empty database
whose default character set is latin1:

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

The process exits with code `1` here too, and the stack trace is omitted.

`DataProtection` fails the same way when `DataProtection:RequireKeyProtection` is `true` without a
`DataProtection:Certificate:Path`, when a configured certificate file is missing or cannot be
opened, or when `Certificate:Previous` is set without `Certificate:Path`.

One more thing that has nothing to do with configuration, but is decided just as early at the top
of startup: the process pins its whole default culture to invariant from the start, so the
operator doesn't need to separately pin `LANG` or `DOTNET_SYSTEM_GLOBALIZATION_*`. SqlSugar
re-parses the literal values rendered by query filters using that same culture, and the two have to
agree.

## Logging

The host adds the Console and File sinks itself, from `Struo:Logging`. Levels and any further sink
come from `Serilog:*`.

| Key | Values | Default |
|---|---|---|
| `Struo:Logging:ConsoleEnabled` | `true`, `false` | `true` |
| `Struo:Logging:ConsoleFormat` | `Text`, `Json` | `Text` |
| `Struo:Logging:FileEnabled` | `true`, `false` | `true` |

`Text` prints one readable line per event, with the trace id before the message. `Json` prints one
compact JSON object per event (`@t` timestamp, `@m` rendered message, `@l` level when not
Information, `@tr` trace id, when there is one), which a log collector parses without a pattern. The
format is matched ignoring case, and any other value, an undefined number such as `5` included,
stops startup. `ConsoleEnabled` off adds no Console sink. With `FileEnabled` on, a File sink writes
`logs/struo-.log`, rolling by date and allowing shared read/write access from multiple processes at
once, with filenames shaped like `struo-YYYYMMDD.log`, one file per day. With it off, no file sink
is added and no `logs/` directory is created.

A container platform collects standard output, so a Production deployment usually wants JSON on the
Console and no file. Two environment variables do it:

```
Struo__Logging__ConsoleFormat=Json
Struo__Logging__FileEnabled=false
```

A sink listed under `Serilog:WriteTo` loads on top of the two built-in ones, and the built-in ones
keep following `Struo:Logging`. The keys cover format and on/off only: a path or template of your
own means turning the built-in sink off and adding yours under `Serilog:WriteTo`. An entry under
`Serilog:WriteTo` with no `Name`, for example only `Serilog__WriteTo__0__Args__path`, fails startup
with `The configuration value in Serilog:WriteTo:<n>:Name has no 'Name' element`; one with a `Name`
adds a sink.

The configuration is built once at startup; changing `Serilog:*` or `Struo:Logging:*` needs a
process restart to take effect, and `appsettings.json`'s file-watching doesn't make them live.
`UseSerilog` reads both `IConfiguration` and the DI container, so an enricher registered through DI
is picked up and takes effect too.

## The two container images

### Build

Two Dockerfiles each produce an independent image: the root `Dockerfile` builds the API,
`frontend/Dockerfile` builds the admin SPA. The root `docker-compose.yml` uses both Dockerfiles to
start a full stack for seeing the result quickly and trying features out, not a deployment
template — see "The local Compose stack" at the end of this chapter. A local build and CI's `docker`
job run the same two commands, except a local build conventionally tags `:local` while CI tags `:ci`:

```
docker build --tag struo-api:local .
docker build --tag struo-admin:local frontend
```

The API image needs to read the entire repository, not just `src/Struo.Api/`: a fork's content
project is pulled in through a `ProjectReference`, so the build needs every project that reference
can reach, plus the root `Directory.Build.props`/`Directory.Packages.props`. The root
`.dockerignore` keeps `frontend/`, `docs/`, and ordinary build artifacts out.

The build stage publishes for the platform the build targets, `linux-x64` or `linux-arm64`, and
stops with an error on any other. The architecture comes from the builder's `TARGETARCH`, or from
`uname -m` when the builder sets none. The output is framework-dependent: it needs the .NET runtime,
which the base image provides, and carries only that platform's native files, SQLite and libvips,
next to the assemblies in `/app`. The image holds no Windows or macOS binaries, none for another
CPU, and no `/app/runtimes/` directory. It runs on the platform the build targets, the host's
unless `--platform` says otherwise. The runtime stage checks that every native library in `/app`
resolves on the base image and stops the build with a message when one does not, as with a musl
base image or a mismatched architecture. The build works with BuildKit and with the classic
builder (`DOCKER_BUILDKIT=0`).

### The API image

The image listens on `8080` and runs as the non-root user `app`. It applies no migrations when it
starts: the entry point is `dotnet Struo.Api.dll`, so `docker run --rm … struo-api:local migrate`
runs `migrate` against the database. Otherwise, set `Database__MigrateOnStartup=true`. The entry
point is a relative path: it finds the assembly and the configuration files through the image's
working directory, `/app`. With another working directory (`--workdir`), run
`dotnet /app/Struo.Api.dll` by its absolute path and add `--contentRoot /app`.

`app` owns three directories: `/app/App_Data` (uploaded content and the image-transform cache for
the local files backend), `/app/logs` (Serilog's File sink) and
`/home/app/.aspnet/DataProtection-Keys` (the key ring, see "DataProtection keys" below). A named
volume mounted on any of them starts writable.

Only `/app/App_Data` is also declared as a `VOLUME`, so even a `docker run` with no
`--mount`/`-v` at all still gets an anonymous volume here.

`HEALTHCHECK` hits `/health/live` on `localhost` every 30 seconds (5-second timeout, a 30-second
start period, 3 retries). It takes the port from `ASPNETCORE_HTTP_PORTS` (the first entry of a
`;`-separated list, 8080 when unset) and does not read `ASPNETCORE_URLS`, so set the port through
`ASPNETCORE_HTTP_PORTS`. That's liveness, not `/health/ready`. The health status
`docker ps`/`docker inspect` shows therefore means only "the process is still responding," not that
the database or cache is reachable.

### What it takes to start this image

The five environment variables below decide whether this image can start, and how it behaves once
it has; the full meaning of every other setting key is in [Chapter 4](04-configuration.md).

- `Database__DbType` — which backend to use (`PostgreSQL`, `Sqlite`, `MySql`, `SqlServer`,
  `Oracle`).
- `Database__ConnectionString` — required; the image's default value is a PostgreSQL connection
  string with a `REPLACE_ME` placeholder, and it can't be used as-is.
- `Database__MigrateOnStartup` (optional) — unset means `false`, and the deployment runs
  `migrate` separately; set to `true`, the API applies migrations itself when it starts.
- `Redis__ConnectionString` — leaving it empty means a single replica with an in-process cache
  and a key ring in the container, neither of which is shared between replicas.
- `Struo__Files__Backend` — defaults to `local`, writing into `/app/App_Data` (inside the
  declared volume), which only suits a single replica; more than one replica must use `s3`, which
  also needs the matching four `Struo__Files__S3__*` keys.

This image doesn't set `ASPNETCORE_ENVIRONMENT`; left unset, it falls back to the ASP.NET Core
framework default of `Production`. That decides the authentication cookie's security policy — see
the production checklist above.

### DataProtection keys

The DataProtection key ring (it signs and encrypts the authentication cookie and antiforgery
tokens) is written inside the container at `/home/app/.aspnet/DataProtection-Keys`; this image
neither declares it as a volume nor mounts it.

With `Redis:ConnectionString` set, the key ring is stored in Redis under the key
`DataProtection-Keys` instead, and every replica reads the same keys. A request can then land on any
replica, and replacing a container signs nobody out. The directory above is not used in that case.
Until the key ring has loaded, the API needs Redis to be reachable: a Redis outage at startup fails
sign-ins, and existing sessions too, because their cookies cannot be unprotected and signed-in users
are treated as signed out, until it comes back.

`DataProtection:ApplicationName` (default `StruoCMS`) names the key ring's scope. Every replica of
one deployment must use the same value. Separate deployments that share one Redis must each use a
different name, or a different Redis database, so they do not read each other's keys. Changing the
name signs every user out once.

Without Redis, the keys stay in the container's key directory. Not persisting it has two
consequences: replacing the container invalidates every authentication cookie and antiforgery token,
and with more than one replica each keeps its own key ring, so a request that lands on a different
replica from the one that issued it fails cookie validation or antiforgery outright. With a single
replica, mounting this path as a volume is enough for the keys to survive rebuilding the container;
with several replicas, set `Redis:ConnectionString`.

Without a certificate the keys are not encrypted at rest: the Redis key or the key-ring directory holds
directly readable key material that needs the same protection as any other secret. In Production, when
`Redis:ConnectionString` is set and `DataProtection:Certificate:Path` is empty, startup logs one
warning saying so; the warning names the keys and never prints the connection string.

#### Encrypting the key ring with a certificate

`DataProtection:Certificate:Path` and `DataProtection:Certificate:Password` name a PFX file and its
password. With the path set, every key is encrypted with that certificate before it is written, in
Redis and in the key-ring directory alike, and `RequireKeyProtection=true` stops startup in every
environment when no certificate is configured. Keep the password out of committed files: use
`DataProtection__Certificate__Password` or your secret store, and mount the PFX file read-only into
the container.

The encryption protects against someone who can read the key ring, such as a leaked Redis backup or
snapshot. It does not protect against someone who can write to Redis: they can add a key of their own
(an unencrypted key is accepted without any certificate) and write session tickets directly. Redis
access control, a password and a private network, is still required.

Turning on a certificate leaves the plaintext keys already in the key ring there until they expire,
90 days by default. After a suspected leak, also delete the `DataProtection-Keys` Redis key (or the
key-ring files); everyone signs in again once.

Removing `DataProtection:Certificate:Path` after keys were encrypted makes those keys unreadable, and
everyone is signed out.

With a certificate set, every encrypted key records the decryptor type
`Struo.Api.Auth.CertificateKeyDecryptor` from the `Struo.Api` assembly, whose `AssemblyVersion` is
fixed at `1.0.0.0`. A fork keeps the assembly name, that class's name and namespace, and the
`AssemblyVersion` line in `src/Struo.Api/Struo.Api.csproj` unchanged; otherwise the stored keys can no
longer be read and everyone is signed out. The product version (`Version` in `Directory.Build.props`,
which also drives the file version) changes as usual.

To replace the certificate:

1. Set `DataProtection:Certificate:Path` and `Password` to the new certificate, and move the old pair
   into `DataProtection:Certificate:Previous:0:Path` and `:Password`.
2. Deploy every replica with that configuration. New keys are encrypted with the new certificate; keys
   already in the key ring stay encrypted with the old one, and `Previous` is what lets every replica
   still read them.
3. Keep the old entry in `Previous` for at least 90 days after the switch, plus the longest session
   lifetime (8 hours). Keys live 90 days by default, and the key that is current when you switch
   stays encrypted under the old certificate until it expires. Removing the entry earlier does not
   stop the host, but the sessions those keys protected are rejected and the users sign in again.

A fork that protects the keys some other way follows [Chapter 18](18-extension-points.md).

### The admin SPA image

The image listens on `8080` and runs nginx as the non-root user `nginx`, serving Vite's production
build. Unlike the API image, there's no `HEALTHCHECK` here: there's no downstream dependency to probe,
so probing means hitting `/` directly.

The image metadata lists ports `80` and `8080`; the `80` comes from the base image and nothing
listens on it. A proxy or orchestrator that takes the port from the image metadata needs `8080`
given explicitly.

The SPA's API address and default admin-UI language (`VITE_API_BASE_URL`, `VITE_DEFAULT_UI_LOCALE`)
are baked into the image at build time: `vite build` in production mode reads
`frontend/.env.production` if one is present, and `frontend/.dockerignore` deliberately doesn't
exclude such a file from the build context — only the developer's own
`.env`/`.env.local`/`.env.*.local`. The repository itself carries no `.env.production`, only the
tracked `frontend/.env.example`. Changing these values only takes effect after rebuilding the image.

`API_UPSTREAM` (defaulting to `http://api:8080`) has to be written as `scheme://host:port`, with no
path or trailing slash: `proxy_pass` takes an nginx variable rather than a literal value, which lets
the container start even before the API is up, at the cost that any path segment in the variable
replaces the request's URI instead of being prepended to it.

`HSTS_VALUE` defaults to an empty string, and nginx sends no header at all for an `add_header`
whose value is empty; it should only be set once every reachable request has TLS terminated here or
by an upstream proxy. Set it in production, for example `max-age=31536000`: the API sends no HSTS
header itself, and TLS may end at a proxy in front of this image.

The image forwards these paths to the API and answers every other path from its own files:

| Path | Goes to | Note |
|---|---|---|
| `/api/*` | API | Every method |
| `/graphql`, `/graphql/schema`, `/graphql/schema.graphql` | API | Endpoint and schema routes |
| `/signin-oidc`, `/signin-oidc-{id}` | API | OIDC sign-in callback |
| `/signout-callback-oidc`, `/signout-callback-oidc-{id}` | API | OIDC sign-out callback |
| Any other path | SPA files | `index.html` for a path that is no file |

The `/graphql` paths match in any letter case, as the API's routing does, and carry the query
string; `/graphql/` and `/graphql/schema/` with a trailing slash are forwarded too. The schema
routes and `GET /graphql?sdl` answer only while `GraphQl:ExposeSchema` is on, and introspection
follows the same setting (see [Chapter 14](14-graphql.md)); with it off the image returns what the
API returns,
`404` for the schema routes and an error for introspection. Any other path that starts with
`/graphql` gets the SPA page. The GraphQL IDE the API serves under `/graphql/` in Development does
not work through the image, because its assets are not forwarded; open it on the API's own port.

Forwarded requests carry the client's `Host` header (with its port) as `Host` and
`X-Forwarded-Host`, so the API sees the origin the browser used. The callback paths are the OIDC
redirect targets; a custom `CallbackPath` outside `/api/` needs its own `location` block in the
template. Chapter 16 covers registering the redirect URI.

Regardless of how `HSTS_VALUE` is set, the three headers `X-Content-Type-Options: nosniff`,
`X-Frame-Options: DENY`, and `Referrer-Policy: strict-origin-when-cross-origin` are always sent;
the API's own `nosniff` is stripped from the responses the image forwards to the API, so this header
appears only once.

The image also sends a `Content-Security-Policy` and a `Permissions-Policy` on every response:

```
Content-Security-Policy: default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline';
  img-src 'self' data: blob: ${CSP_IMG_EXTRA}; connect-src 'self' ${CSP_CONNECT_EXTRA};
  frame-ancestors 'none'; base-uri 'self'; form-action 'self'; object-src 'none'
Permissions-Policy: camera=(), microphone=(), geolocation=(), payment=(), usb=()
```

Scripts load only from the image itself (the theme bootstrap is the file `theme-init.js`, not an inline
script), the page cannot be framed, and `<form>` posts, `<base>` and plugins are locked to the same
origin or off. Responses forwarded to the API (the paths in the table above) carry
`Content-Security-Policy: default-src 'none'; frame-ancestors 'none'; sandbox` instead, and any
policy the API itself sends there is dropped.

`CSP_IMG_EXTRA` and `CSP_CONNECT_EXTRA` default to empty. Each takes space-separated origins
(`https://cdn.example.com`) that are appended to `img-src` and `connect-src`. Set `CSP_IMG_EXTRA` when
images load from another origin, for example a CDN in front of storage, or a bucket's presigned URL
when `Struo:Files:PresignedRedirect` is `true` and the browser fetches the file from the bucket
directly, or when `Branding:LogoUrl` is an absolute URL on another host. Set `CSP_CONNECT_EXTRA`
when the browser calls another origin, for example an API built into
the image with `VITE_API_BASE_URL` pointing at a different host. A blocked request shows up as a
`Content-Security-Policy` violation in the browser console.

Caching rules: `/assets/` sends
`public, max-age=31536000, immutable` (Vite's filenames carry a content hash); `index.html` and every
other file, such as `theme-init.js` and `favicon.svg`, send `Cache-Control: no-cache`.

The image carries the licenses of the third-party packages in its bundle at
`/usr/share/licenses/struo-admin/THIRD-PARTY-NOTICES.md`, outside the web root, so nginx does not
serve it. The build copies `frontend/THIRD-PARTY-NOTICES.md` there and fails when the file is
missing, so a fork keeps the file or removes the line from `frontend/Dockerfile`.

A request body is capped in more than one place:

| Request | Limit | Set by |
|---|---|---|
| Upload, `POST /api/files` (API) | `MaxUploadBytes` plus 64 KiB | `Struo:Files:MaxUploadBytes` |
| JSON bodies and `/graphql` (API) | 4 MiB | `Api:MaxJsonBodyBytes` |
| Any other request body (API) | 30,000,000 bytes | The server's default |
| Upload through the admin image (nginx) | `32m` | `CLIENT_MAX_BODY_SIZE` |
| Any other request through the image (nginx) | `32m` | Fixed in the template |

`CLIENT_MAX_BODY_SIZE` is an nginx size (`32m`, `128m`). It applies to the upload path
`POST /api/files` only; every other path, `/graphql` and the rest of `/api/` included, keeps the
fixed `32m`. nginx stores a request body in a temporary file under `/tmp/client_temp` in the
container before it forwards the request, so on the upload path it stores a body of up to
`CLIENT_MAX_BODY_SIZE` for any caller, signed in or not, before the API can answer with a `401`,
`403` or `413`. Size the container's `/tmp` for the limit you set. The Compose file passes it
through from `STRUO_CLIENT_MAX_BODY_SIZE` (default `32m`). nginx refuses to start when the value is
empty or is not an nginx size: `32MB` stops it with `[emerg] "client_max_body_size" directive
invalid value`.

On the upload endpoint the API accepts a request body of `Struo:Files:MaxUploadBytes` plus 64 KiB
for the multipart framing around the file. An upload over the key gets the API's JSON error
envelope, `413` with `PAYLOAD_TOO_LARGE` and the limit in `error.details[0].maxBytes` (see
[Chapter 15](15-files-and-media.md)). A body over the nginx limit never reaches the API: nginx
answers `413` with its own HTML page.

Raise the two together. With `Struo__Files__MaxUploadBytes=104857600` (100 MiB), set
`CLIENT_MAX_BODY_SIZE=128m`, which leaves room for the multipart framing. Raising only the API key
leaves the image at `32m`: an upload of 31,000,000 bytes goes through, one of 40,000,000 bytes gets
the nginx page. Raising only `CLIENT_MAX_BODY_SIZE` lets a larger upload reach the API, which
refuses a file over its own key.

Through the image, nginx receives the whole request body before it passes the request on, so the
`408` the API answers when a body arrives too slowly (see [Chapter 12](12-rest-conventions.md))
does not occur on this path. When a caller declares a `Content-Length` and stops sending, nginx
closes the connection after 60 seconds without a status line or a body, and writes `408` to its own
access log only; 60 seconds is the default of nginx's `client_body_timeout`, which the template
leaves alone. A body that keeps arriving in small pieces less than 60 seconds apart is not cut off:
nginx hands it to the API once it is complete. Sent straight to the API, the same requests get `408`
with `BAD_USER_INPUT` within about ten seconds, from the API's minimum data rate.

`NGINX_RESOLVER` (defaulting to `127.0.0.11`, Docker's built-in DNS, with a 5-second timeout) only
means anything on a user-defined Docker network; on the default bridge network, every `/api/*`
request gets a 502 after the resolution times out. On Kubernetes, set it to the cluster DNS, for
example `NGINX_RESOLVER=kube-dns.kube-system.svc.cluster.local`; `127.0.0.11` is Docker's and
nothing listens there in a pod. nginx's `resolver` does not apply the pod's search domains, so
`API_UPSTREAM` must use a fully qualified service name, for example
`http://api.<namespace>.svc.cluster.local:8080`.

For deploying the SPA on a different origin from the API, how to set `VITE_API_BASE_URL` and
when the setting takes effect are in [Chapter 19: Admin Customization](19-admin-customization.md);
building this image means putting the value in a `frontend/.env.production` you add and commit
yourself — a developer's own `frontend/.env` never makes it into the image. Serving the SPA from a
static host instead of this image is covered in "Hosting the admin SPA on a static host" below.

### What's left to do outside the image

The image is only responsible for getting the application running. Terminating TLS, configuring
`ForwardedHeaders` for a proxy in front of the API, restart policy, horizontal scaling, secret injection, and wiring
`/health/live` and `/health/ready` into the orchestrator's own probes are all yours to set up.

### Hosting the admin SPA on a static host

The admin SPA is a set of static files. You can serve it from a static hosting service instead of
the image above, and deploy the API somewhere else.

**What is supported**: the admin and the API sit under the same registrable domain and differ only in
the subdomain, for example `https://admin.example.com` and `https://api.example.com`. Both origins
are in one site, so the session cookie's `SameSite=Lax` is sent on the SPA's requests.

Different registrable domains are not supported: for example the admin on a `*.pages.dev` address the
hosting service gave you, and the API on `example.com`. The SPA's requests to the API are then
cross-site, so the browser does not send the `SameSite=Lax` session cookie: login fails, and media
loaded through `<img>`, thumbnails included, stops working. Give the admin a custom domain under the
same registrable domain as the API instead.

The steps:

1. Build the admin with `VITE_API_BASE_URL=https://api.example.com/api`. The API's routes sit under
   `/api`, so the value includes it. It is a build-time variable; see
   [Chapter 19: Admin Customization](19-admin-customization.md).
2. Set `Struo:Cors:AllowedOrigins` on the API to the admin's origin, for example
   `["https://admin.example.com"]`. Write each entry as an exact origin: scheme, host, and a port only
   when it is not the default. An entry with a trailing slash, a path or a wildcard matches no origin.
   With the key set the cookie is always `Secure`, so both sides must run over HTTPS; see
   [Chapter 4: Configuration Reference](04-configuration.md).
3. Register the OIDC redirect URI on the API's domain: `https://api.example.com` plus the provider's
   callback path, which is its `CallbackPath`, or `/signin-oidc-{id}` when the entry has none (for
   example `https://api.example.com/signin-oidc-google`). The admin's domain needs no registration.
   Details are in [Chapter 16](16-authentication.md).
4. The `returnUrl` of a single sign-in can be the admin's full URL, as long as its origin is in
   `Struo:Cors:AllowedOrigins`. The SPA sends it that way by itself when the API is on another origin
   than the page, and a failed sign-in returns to the admin's `/login`.

A static host does not send the headers the nginx image sends, so you have to add them. The example
below is a `_headers` file for Cloudflare Pages (other services have their own way). Put it in the
build output's root (with Vite, a file in `public/` is copied there):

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

The values equal the image's nginx template, except that the CSP's `img-src` and `connect-src` add
the API's origin. Replace `https://api.example.com` with your API's origin. If images also come from
another origin (a CDN, the presigned URL of `Struo:Files:PresignedRedirect`), add it to `img-src`
too. Send HSTS only once both domains are certain to use HTTPS only.

Files outside `/assets/` (the HTML, `theme-init.js`, and every SPA route) get no `Cache-Control` from
this file. Cloudflare Pages sends `public, max-age=0, must-revalidate` by default, which revalidates
them on every request as the image's `no-cache` does. On another host, make sure the HTML is never
cached long-term.

The SPA uses client-side routing, so opening a URL such as `/collections/posts` directly must return
`index.html`. On Cloudflare Pages that is what happens when the build output has no `404.html`; other
services have their own single-page-app setting.

### Verifying both images together

The five commands below create a user-defined network and a volume, run `migrate` against a SQLite
database in that volume, and then start two containers that can see each other; this is a
verification step, not a recommended production topology. The local Compose stack at the end of
this chapter starts both images together with PostgreSQL and Redis:

```
docker network create struo-verify
docker volume create struo-verify-data
docker run --rm --volume struo-verify-data:/app/App_Data --env Database__DbType=Sqlite --env 'Database__ConnectionString=Data Source=/app/App_Data/struo.db' --env 'Auth__BootstrapAdmin__Password=<your-admin-password>' struo-api:local migrate
docker run --detach --name api --network struo-verify --volume struo-verify-data:/app/App_Data --env Database__DbType=Sqlite --env 'Database__ConnectionString=Data Source=/app/App_Data/struo.db' struo-api:local
docker run --detach --name admin --network struo-verify --publish 8081:8080 struo-admin:local
```

The third command ends by printing `Applied 202610080000  CreateCoreSchema`,
`Applied 202610080001  SeedCoreData`, `Applied 202611030000  AddLanguageCodeUniqueIndex`,
`Applied 202611040000  CreateRoleCapabilities`, `Applied 202611060000  DropRoleCapabilities`,
`Applied 202611170000  ConvertStringColumnsToUtf8Mb4` and
`Bootstrap admin created: admin@admin.com.`
Without the bootstrap password the seed migration fails with `Auth__BootstrapAdmin__Password is required`.
Without the `migrate` step, the `api` container exits with the message shown in
"What fails fast at startup" above.

The admin container's default `API_UPSTREAM=http://api:8080` resolves because both containers sit
on this same user-defined network, and the API container is named `api`. If the API container
needs to reach a database on the Docker host, use `host.docker.internal`. That name works out of
the box only on Docker Desktop; on Linux, add `--add-host=host.docker.internal:host-gateway` to
`docker run`.

## Health probes

`/health/live` runs no checks at all (`Predicate = _ => false`); it only confirms the process is
still accepting requests. A liveness probe should restart the container or pod when this route stops
responding.

`/health/ready` runs two checks tagged `ready`: the database check makes an actual round trip to
the database by reading one row of the `struo_languages` table, and the cache check writes to
and reads back from the configured `IDistributedCache` (Redis or the in-process cache); a readiness
probe should wait until both are reachable before routing traffic in.

The database check does not wait for the driver's connect timeout. When the database has not
answered within `Database:ReadinessTimeoutSeconds` (default `3`, range 1 to 60), `/health/ready`
answers 503. The query's command timeout is the same value, and a database that is down or has no
`struo_languages` table answers 503 on the first call.

How to hit both routes is already covered in [Chapter 3: Getting Started](03-getting-started.md);
below is the full response to an anonymous request:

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

`/health/ready` returns exactly the same thing when it passes: `200`, body `Healthy`, the same set
of headers; the difference is that it only responds this way once both checks succeed.

## When the database is unavailable

A request the database cannot serve answers `503` with the code `DATABASE_UNAVAILABLE` and a
`Retry-After` header ([Chapter 12](12-rest-conventions.md)); `/graphql` answers the same status.
Each one writes a Warning, `The database is unavailable`, with the driver's own error, and its
request log line is a Warning as well. `/health/ready` reports the database through its own check,
sends no `Retry-After`, and its request log line is an Error.

Which failures count differs by database, because part of the decision is the driver's own mark of
an error as transient. Measured through the API on PostgreSQL 17, MySQL 8.4, MariaDB 11.8 and
SQL Server 2025:

| Situation | PostgreSQL | MySQL, MariaDB | SQL Server |
|---|---|---|---|
| Server stopped or refusing connections | 503 | 503 | 503 |
| Connection limit of the server reached | 503 | 503 | 503 |
| Session ended by the server during a command | 503 | 503 | 503 |
| First request after a restart | 503 | 200 | 200 |
| Command reaches `Database:CommandTimeoutSeconds` | 503 | 500 | 500 |
| Frozen server, request on a pooled connection | 503 | 503 | 500 |
| Frozen server, request on a new connection | 503 | 503 | 503 |
| Missing table or column, refused permission | 500 | 500 | 500 |
| Unique-key violation, deadlock | 409 | 409 | 409 |

PostgreSQL's driver hands a request a pooled connection the server has already ended, so the first
request after a restart answers `503` and the ones after it `200`. The same happens after the
server drops idle sessions. The other drivers replace such a connection themselves.

Only PostgreSQL's driver marks its own command timeout as transient. On MySQL and MariaDB, a
row-lock wait the server itself gives up on (error 1205) carries that mark and answers `503`; the
command timeout does not.

A frozen server is one that stops answering without closing its connections: a paused container, a
network partition. A request on a pooled connection is held for the command timeout plus the
driver's own margin. On PostgreSQL the margin is twice the connect timeout of the connection string,
30 seconds at the default of 15; with `GSS Encryption Mode=Disable`, which the production
checklist recommends, it is the connect timeout once. On SQL Server it is 5 seconds whatever the
connect timeout is. A request that needs a new connection waits for that connect timeout
(`Timeout` in a PostgreSQL connection string, `Connect Timeout` in a SQL Server one), 15 seconds by
default; on MySQL and MariaDB every request takes that path.

With `Database:CommandTimeoutSeconds` at its default of `300`, requests are held for minutes. A
lower value shortens that, and also ends any command that runs longer for a good reason
([Chapter 4](04-configuration.md)).

On PostgreSQL the pool holds a connection as soon as the API has started, so the first request
after a start is a request on a pooled connection. The driver closes a pooled connection that has
been idle for `Connection Idle Lifetime`, 300 seconds by default; the request after such a pause
needs a new connection.

On SQL Server, the driver fails new connection attempts at once for about five seconds after a
failed one, so requests can answer `503` for a few seconds after the server is back.
`Pool Blocking Period=NeverBlock` in the connection string makes it try each time.

On SQLite, a database file that cannot be opened answers `503`. A database locked by another
process answers `500` when the command timeout passes.

A session the server ends during one request does not affect the next: the requests after it
answer `200` on all four databases.

An alert that counts `500` responses does not see an outage of the database, and neither does one
that counts Error-level log lines. Count `503` with `DATABASE_UNAVAILABLE`, or the Warning
`The database is unavailable`, as well.

## Redeploying with tabs still open

After the admin SPA redeploys, a tab still open from before is running an `index.html` that still
requests chunk filenames missing from the new version;
the admin SPA recovers from this chunk-404 by reloading the page,
guarding against an infinite loop with a `sessionStorage` flag that's used only once. A chunk
that's genuinely missing turns into an error, rather than an endless reload.

## Backups

- **Database** — apart from uploaded files, the database is the authoritative source for every
  other piece of data; back it up with your backend's own tools, such as PostgreSQL's `pg_dump`, or
  a managed service's snapshots and PITR. StruoCMS provides no backup mechanism of its own.
  Migrations have no rollback command, so back up before every `migrate`.
- **Uploaded files** — stored outside the database; where to back them up depends on
  `Struo:Files:Backend`: `local` mode means backing up the `Local:RootPath` directory, `s3` mode
  relies on the S3-compatible bucket's own versioning or replication, and `custom` means backing up wherever your
  storage writes; backing up only the database
  silently misses every uploaded file.
- **Redis needs none** — Redis (or its in-process substitute) holds only short-lived state: the
  ticket behind a cookie session, account login-attempt counters, and session revocation records.
  Losing it only forces every logged-in user to log in again and resets the login counters; it
  isn't an authoritative source and needs no separate backup.
- **Migrations and configuration** — the fork's own migration classes, `appsettings.*`, and the
  values in environment variables or a secret manager are ordinary source or deployment-pipeline
  artifacts; back them up along with the rest of the deployment.

## Removing orphaned blobs

A blob is orphaned when no `files` row points at its storage key, for example after a storage-layer
failure left bytes behind a purge. `files:sweep` finds them in whichever backend `Struo:Files:Backend`
selects and removes them on request:

```text
$ dotnet run --project src/Struo.Api -- files:sweep
storage:  local, root /srv/struo/uploads
database: PostgreSQL, database struo
orphan 2026/10/00000000000000000000000000000001.png
1 of 4 eligible blobs (25%) are orphans; 1 younger than 24 hour(s) skipped. Dry run: nothing was deleted; pass --apply to delete.
```

::: warning Check both targets before `--apply`
The command acts on whatever storage and database the configuration points at, including an
`appsettings.Development.json` or environment variables you forgot were set. Read the first two
lines, `storage:` and `database:`, and confirm they are the pair you mean to clean. A relative
`Local:RootPath` resolves against the directory you run the command from, and the `storage:` line
shows the full path it resolved to. With a custom storage, the line is that storage's own description.
:::

The command always starts by printing those two lines: the storage backend with its target (the local
root path, or the S3 bucket and the service host) and the database provider and database name.
Credentials and connection strings are never printed.

Without `--apply` the command is a dry run: it prints one `orphan <key>` line per blob and a summary,
and deletes nothing. Review the list, then run it again with `--apply` to delete.

| Option | Meaning |
|---|---|
| `--apply` | Delete the orphans; without it nothing is deleted |
| `--force` | Let `--apply` delete when over half the blobs are orphans |
| `--min-age-hours N` | Skip blobs newer than `N` hours (default `24`) |

`N` is a whole number from `0` to `87600`. The grace period protects an upload that has stored its
blob but not yet written its row. A blob that any `files` row references is never an orphan, and that
includes rows in the trash. Purge the row first and the blob becomes an orphan. A blob whose storage
reports no modification time counts as young and is never deleted.

As a safeguard, `--apply` refuses to delete when more than 50% of the eligible blobs (key-shaped and
older than the grace period) are orphans. That ratio usually means the configuration points at the
wrong storage or database, not that half the library is garbage. The refusal prints the counts and
the targets and exits with `3`; after checking both, add `--force` to delete anyway. The dry run
shows the same ratio and says when `--apply` would need `--force`.

Only keys shaped like `{yyyy}/{MM}/{32 hex digits}{extension}` are considered, so a variant cache or
any other file that shares the storage root is left alone. The listing is streamed (S3 pages through
`ListObjectsV2`; the local backend walks the root lazily) and the database lookup runs in batches, so
a large store does not have to fit in memory. `--apply` without `--force` lists the storage twice: once
to count for the safeguard, once to delete.

Like the migration commands, it reads the API's configuration, so the S3 or local settings and the
connection string must be in place. Exit code `0` is success, `1` a failure (an unreachable store or
database, or a delete that failed; the other deletes still run), `2` a usage error, `3` a refusal by
the 50% safeguard.

## The local Compose stack

`docker compose up -d --build` uses the two Dockerfiles above to start four services: `postgres`,
`redis`, `api` and `admin`; [Chapter 3: Getting Started](03-getting-started.md) covers starting it
and logging in. It exists to see the result quickly and to try features out; it is not a deployment
template. `api` runs as Production and applies migrations itself on every start
(`Database__MigrateOnStartup`). How to deploy, and what to change for your environment, is your
decision; assemble your own deployment along the checklist earlier in this chapter.

The PostgreSQL password is a fixed dev value and Redis has no password. Every port is published on
`127.0.0.1` by default, so only this machine reaches the database, Redis, the API and the admin.
`STRUO_BIND_ADDRESS` sets the address they bind to; `0.0.0.0` publishes the ports on all network
interfaces, so other machines on the network can reach them, and the fixed dev passwords and the
password-less Redis go with them. Do that only on a network you trust.

The `api` service logs both Redis warnings (no key protection, no Redis password) and the database TLS
warning on every start; this is expected for the quick-start stack.

The `api` service publishes its port (`STRUO_API_PORT`, default 8081) for local debugging only. When you
move `STRUO_BIND_ADDRESS` off loopback, remove the `api` `ports` mapping from `docker-compose.yml` as
well: reach the API through the admin's nginx at `/api/`, as the checklist above advises, instead of
publishing it.

The health endpoints are on the API port: `/health/live` and `/health/ready`, by default
`http://localhost:8081/health/live` (`STRUO_API_PORT` changes it). The admin's nginx forwards only
the paths listed in "The admin SPA image", so `/health/...` on the admin port returns the SPA page.
Compose gives `api` its own health check every 5 seconds, so `docker compose up --wait` doesn't
wait out the image's default 30-second interval. Both the image's health check and Compose's probe
read the port from `ASPNETCORE_HTTP_PORTS` (8080 when unset; the first entry when it is a
`;`-separated list).

This stack sets `Redis__ConnectionString`, so the DataProtection key ring is stored in its `redis`
service, unencrypted, and the `struo-dpkeys` volume mounted for the file location goes unused. The
`redis` service has no volume: recreating it drops the key ring, and with it every session. That's
fine for development and testing; in production, give Redis a password and protect the keys as the
"DataProtection keys" section above describes.

### An S3-compatible store

The `minio` and `createbuckets` services in `docker-compose.yml` both sit under `profiles: ["s3"]`;
a plain `docker compose up -d` neither pulls these two images nor waits on their health checks.

The `api` service Compose starts keeps the `local` files backend, so MinIO is for an API you run
yourself with `Struo:Files:Backend` set to `s3`. Compose reads the whole file for every command,
so `STRUO_ADMIN_PASSWORD` must be set in `.env` or the environment first. Start MinIO next to the
dependencies with:

```
docker compose --profile s3 up -d postgres redis minio createbuckets
```

`createbuckets` is one-shot: it creates the bucket `struo-media` at startup and then exits, with
exit code `0`. `docker compose ps` filters it out by default; `docker compose ps -a` is what shows
it as `Exited (0)`.

The ports are decided by `STRUO_MINIO_PORT` (defaulting to 9000, the API) and
`STRUO_MINIO_CONSOLE_PORT` (defaulting to 9001, the console); changing `STRUO_MINIO_PORT` means
updating `Struo:Files:S3:Endpoint` in `appsettings.Development.json` to match.

## What's next

That's deployment covered; how migrations create and change the database schema, and how the core's
schema changes reach your fork, is in
[Chapter 21: Schema Management and Upgrades](21-schema-and-upgrades.md).
