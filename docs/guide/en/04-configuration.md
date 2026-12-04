# 4. Configuration Reference

Use this chapter whenever you need to look up a configuration key, check its default value, or verify whether an invalid setting blocks startup.

## Where settings come from

Configuration layers in the following order, with each later source overriding earlier ones:

`src/Struo.Api/appsettings.json` → `appsettings.{Environment}.json` → environment variables → command-line arguments

- **Sections omitted from defaults**: `Struo:Cors` and `GraphQl` do not appear in the shipped `appsettings.json`; `Query` appears with only `MaxOffset`. Add `Struo:Cors`, `GraphQl`, or the remaining `Query` keys when you need to customize them.
- **Environment variable overrides**: Override any key by replacing `:` with `__` (for example, `Database__ConnectionString`). The sole exception is the four `Testing` connection keys covered in the final section of this chapter.
- **Restart required**: Changing any setting requires restarting the application process to take effect.
- **Relative path resolution**: Any file or directory setting given as a relative path resolves against the application's content root rather than the process working directory—important when service managers like systemd launch the process from another directory. On Windows, drive-relative paths (such as `C:uploads` or `C:certs/key.pfx`) fail startup validation and name the offending key.
- **Type mismatches vs. validation rules**: Where a section notes that a key has "no additional validation rule", any correctly typed value is accepted as-is. Type mismatches (such as a misspelled `Database:DbType` or text in a numeric key) still fail—at startup for sections bound with `ValidateOnStart`, and on first read for most other sections.

::: warning Caution: Overriding array-valued settings
Setting only the first few elements of an array in a higher-precedence layer **does not shorten** an array already populated in a lower layer—unoverridden indices retain their lower-layer values. To shorten an array, edit the settings file directly. When overriding individual elements via environment variables, use index notation (for example, `Oidc__Providers__google__Scopes__0=openid`).

The default `appsettings.json` pre-populates five arrays:
- `Oidc:Providers:{id}:Scopes`
- `Struo:Files:ImageTransform:AllowedFormats`
- `Struo:Files:ImageTransform:SizeSteps`
- `Struo:Files:ImageTransform:TransformableContentTypes`
- `Struo:Files:AllowedContentTypes`

For the first four, even deleting the entire section restores their built-in defaults at startup.
:::

### Environment (`ASPNETCORE_ENVIRONMENT`)

| Key | Type | Default |
|---|---|---|
| `ASPNETCORE_ENVIRONMENT` | env var | `Production` when unset |

Both profiles in `launchSettings.json` set this variable to `Development`, so `./struo` in Chapter 3 (which runs `dotnet run` with the same launch profile) runs in Development by default.

Beyond choosing which `appsettings.{Environment}.json` file is loaded, `ASPNETCORE_ENVIRONMENT` gates the following behaviors:

- **Development only**: Default value of `GraphQl:ExposeSchema`, the Nitro browser IDE, and the startup schema check (the same check as `migrate:check`; startup fails on errors).
- **Development only by default**: `/scalar` and `/openapi/v1.json` (overridable via `OpenApi:Enabled`).
- **Every environment except Development by default**: Cookie `SecurePolicy` is `Always` (overridable via `Auth:Cookie:RequireSecure`).

::: details Advanced details: Docker Compose host-facing environment variables
The following eight variables configure host-side bindings in `docker-compose.yml` and are never passed into the API's own configuration:

- `STRUO_PG_PORT`, `STRUO_REDIS_PORT`, `STRUO_ADMIN_PORT`, `STRUO_API_PORT`
- `STRUO_MINIO_PORT`, `STRUO_MINIO_CONSOLE_PORT` (if you change `STRUO_MINIO_PORT`, update `Struo:Files:S3:Endpoint` to match)
- `STRUO_BIND_ADDRESS`: Host interface address every port binds to (default `127.0.0.1`).
- `STRUO_CLIENT_MAX_BODY_SIZE`: Upload request body limit for the admin image's nginx proxy (default `32m`; see [Chapter 20](20-deployment.md)).

Two other variables behave differently: `STRUO_ADMIN_EMAIL` and `STRUO_ADMIN_PASSWORD`. Compose forwards them to its `api` service as `Auth__BootstrapAdmin__Email` and `Auth__BootstrapAdmin__Password`, affecting only the Compose-managed API and not a locally run API. `STRUO_ADMIN_PASSWORD` has no default and is required (Compose refuses to start when it is empty); change `STRUO_ADMIN_EMAIL` from its default as well.
:::

## Database

| Key | Type | Default |
|---|---|---|
| `Database:DbType` | enum | `PostgreSQL` |
| `Database:ConnectionString` | string | see below |
| `Database:TablePrefix` | string (optional) | `struo_` |
| `Database:MigrateOnStartup` | bool | `false` |
| `Database:MigrationLockTimeoutSeconds` | integer (s) | `60` |
| `Database:MigrationCommandTimeoutSeconds` | integer (s) | `300` |
| `Database:ReadinessTimeoutSeconds` | integer (s) | `3` |
| `Database:CommandTimeoutSeconds` | integer (s) | `300` |
| `Database:UnavailableRetryAfterSeconds` | integer (s) | `5` |

Default value of `Database:ConnectionString` (shown flat rather than nested JSON):

```text
Database:ConnectionString = Host=localhost;Port=5432;Database=struo;Username=REPLACE_ME;Password=REPLACE_ME
```

- **`ConnectionString`**: Leaving this empty or omitted fails startup immediately rather than waiting for the first query. The API never creates tables directly; tables are created by the `migrate` command or at startup when `MigrateOnStartup` is `true` (see [Chapter 21: Schema Management and Upgrades](21-schema-and-upgrades.md)).
- **`TablePrefix`**: Prepended to the base names of the twelve framework tables (the eleven entities in `FrameworkEntityTypes.All` plus `schema_versions`). Lowercase letters, digits, and underscores only; must start with a letter; at most 16 characters; an empty string disables the prefix. Sample and fork collections are unaffected.
- **`MigrateOnStartup`**: With `false` (the default in every environment), the API refuses to start while the database has pending migrations, so the deployment runs `migrate` first. With `true`, the API applies pending migrations before it starts serving.
- **`MigrationLockTimeoutSeconds`**: Maximum seconds `migrate`, `migrate:baseline`, and `MigrateOnStartup` wait to acquire the migration lock before failing. Range `1`–`3600` (out-of-range values fail startup).
- **`MigrationCommandTimeoutSeconds`**: Timeout in seconds for each command issued by FluentMigrator's processor. Range `0`–`86400`, where `0` means no timeout (out-of-range values fail startup). Overrides any command timeout set in the connection string. Migrations that open their own commands through `Execute.WithConnection` must set their own timeout.
- **`ReadinessTimeoutSeconds`**: Maximum seconds `/health/ready` waits for the database before returning `503`. Range `1`–`60`. Keep this below your load balancer's probe timeout.
- **`CommandTimeoutSeconds`**: Maximum seconds a single request database command may run before the driver aborts it. Range `1`–`86400` (out-of-range values fail startup).
  - Applies to request commands only—`/health/ready` uses `ReadinessTimeoutSeconds` and migrations use `MigrationCommandTimeoutSeconds`.
  - When the database stops responding, a waiting request blocks for this duration plus a driver-specific margin; use the formula in [Chapter 20](20-deployment.md), not this key alone, when sizing proxy read timeouts.
- **`UnavailableRetryAfterSeconds`**: Value in seconds for the `Retry-After` header on `503` `DATABASE_UNAVAILABLE` responses ([Chapter 12](12-rest-conventions.md)). Range `1`–`3600` (out-of-range values fail startup).

::: warning Caution: Do not change `TablePrefix` on an existing database
Changing `TablePrefix` against a database that already contains framework tables leaves no tables and no migration history under the new prefix. Running `migrate` creates and seeds a brand-new empty set of framework tables under the new names while ignoring existing tables; with `MigrateOnStartup=false`, startup refuses with pending migrations. To rename the prefix, rename all existing framework tables (including the version table) first.
:::

::: info Unused legacy keys
The API ignores `Database:MigrationsPath` and `Database:AutoSyncSchema`. If either remains in configuration, startup logs a warning for each:

```text
[07:39:45 WRN]  The configuration key Database:MigrationsPath is not used: migrations are code in the scanned assemblies and are applied with the 'migrate' command. <s:Struo.Startup>
```
:::

::: details Advanced details: Startup validation and database initialization order
Settings bound with `ValidateOnStart` are checked before the database phase runs: an invalid setting stops the host before any database connection is opened, and `MigrateOnStartup` applies nothing. CLI commands skip full host validation and validate only the settings they consume.

Database initialization runs in this order:
1. Log a warning for each unused legacy key (`Database:MigrationsPath`, `Database:AutoSyncSchema`) present.
2. If `MigrateOnStartup` is `true`, acquire the lock and apply pending migrations; if `false`, verify the database and refuse startup if framework tables exist without a version table or if migrations are pending.
3. In Development, run the schema check and refuse startup on errors.
4. When `DbType` is `SqlServer`, check whether `READ_COMMITTED_SNAPSHOT` is enabled and log a warning if it is off (required for SQL Server; see [Chapter 20: Deployment](20-deployment.md#sql-server-turn-on-read-committed-snapshot)).
:::

## Struo:ContentAssemblies

| Key | Type | Default |
|---|---|---|
| `Struo:ContentAssemblies` | string array | `[]` |

Content classes placed directly in `Content/` inside `src/Struo.Api` are scanned automatically with the host assembly and do not need this setting; you only need it when content models live in a separate class library (such as `Acme.Content`). Every assembly name listed must resolve via `Assembly.Load` (meaning `Struo.Api` normally references it directly). An unresolvable name fails startup immediately rather than being skipped.

For every scanned assembly—content assemblies, framework assemblies, and the host—any type that fails to load (for example, due to a missing dependency) also fails startup, reporting the assembly name, failed type count, and loader errors so a `[CmsCollection]` type is never silently dropped.

::: warning Caution: Read timing
This key is read directly from `builder.Configuration` before `builder.Build()` runs, bypassing `IOptions<T>`. It sees all standard configuration sources installed at startup, but any custom configuration provider registered after `CreateBuilder` is invisible to it without producing an error.
:::

## Struo:Files

| Key | Type | Default |
|---|---|---|
| `Struo:Files:Backend` | string | `"local"` |
| `Struo:Files:MaxUploadBytes` | long (bytes) | `26214400` |
| `Struo:Files:AllowedContentTypes` | string array | `[]` in code; shipped file lists 18 |
| `Struo:Files:DefaultStatus` | string | `"published"` |
| `Struo:Files:PresignedRedirect` | bool | `false` |

`Backend`, `DefaultStatus`, `MaxUploadBytes`, `AllowedContentTypes`, and the applicable keys of the chosen storage backend are validated at startup. `PresignedRedirect` and `ImageTransform` keys not listed as validated under [ImageTransform](#imagetransform) have no additional validation rule.

- **`Backend`**: Accepts `local`, `s3`, or `custom`; any unrecognized value fails startup. With `custom`, core creates no built-in storage and skips validating `Local` and `S3` connection keys (only the shared `S3:PresignTtlSeconds` key is checked); your fork must register `IFileStorage` ([Chapter 15](15-files-and-media.md)) or startup fails.
- **`MaxUploadBytes`**: Must be between `1` and `9223372036854710271` (the largest value leaving room for 64 KiB of multipart framing); out-of-range values fail startup naming the key and range. Enforces both the declared length and actual bytes read, so clients lying about `Content-Length` remain capped.
- **`AllowedContentTypes`**:
  - Empty (`[]`) means no MIME restriction and passes startup; the default `appsettings.json` pre-populates 18 MIME types. Comparison is case-insensitive.
  - Startup checks every entry and rejects forms that could never match an upload: entries with parameters (such as `text/plain; charset=utf-8`), leading or trailing whitespace, unparseable values, and media ranges (such as `image/*`).
  - Every error names the configuration key, environment variable name, and offending entry; entries with parameters or whitespace suggest the bare form (`Use '…'`), while unparseable values and media ranges note that wildcards and lists are not supported.
- **`DefaultStatus`**: Initial status assigned to newly uploaded files: `"published"` or `"draft"` (any other value fails startup naming `Struo:Files:DefaultStatus`). Published files are readable by anyone with the id; drafts are readable only by signed-in callers holding the `file` write grant, and editors can toggle status afterwards ([Chapter 15](15-files-and-media.md)). When set to `draft`, a logo uploaded from Settings must be published before saving (otherwise saving returns `400`), and anonymous pages or read-only media library users receive `404`.
- **`PresignedRedirect`**: When `true`, downloads respond with a `302` redirect to a storage-presigned URL; default `false` streams bytes through the API, fitting topologies where browsers cannot reach storage directly.

Request body limits vary by request type:

| Request | Limit | Controlled by |
|---|---|---|
| Upload (`POST /api/files`) | `MaxUploadBytes` + 64 KiB | `Struo:Files:MaxUploadBytes` |
| JSON & `POST /graphql` | 4 MiB | `Api:MaxJsonBodyBytes` |
| Other request bodies | 30,000,000 bytes | Server default |

::: tip Tip
The admin container's nginx proxy enforces its own upload cap (`CLIENT_MAX_BODY_SIZE`). Increase it alongside `MaxUploadBytes`—see [Chapter 20](20-deployment.md).
:::

### Local

| Key | Type | Default |
|---|---|---|
| `Struo:Files:Local:RootPath` | string | `"App_Data/uploads"` |

When `Backend="local"`, `RootPath` is the only Local field validated at startup. Relative paths follow the content-root rule under "Where settings come from", and Windows drive-relative paths fail startup validation.

### S3

| Key | Type | Default |
|---|---|---|
| `Struo:Files:S3:Endpoint` | string (optional) | `"REPLACE_ME"` |
| `Struo:Files:S3:Bucket` | string (optional) | `"REPLACE_ME"` |
| `Struo:Files:S3:AccessKey` | string (optional) | `"REPLACE_ME"` |
| `Struo:Files:S3:SecretKey` | string (optional) | `"REPLACE_ME"` |
| `Struo:Files:S3:Region` | string | `"us-east-1"` |
| `Struo:Files:S3:ForcePathStyle` | bool | `true` |
| `Struo:Files:S3:PresignTtlSeconds` | integer (s) | `300` |
| `Struo:Files:S3:ChecksumMode` | enum string | `"WhenRequired"` |
| `Struo:Files:S3:UseChunkEncoding` | bool | `true` |

- **Required keys and endpoint validation**: When `Backend="s3"`, `Endpoint`, `Bucket`, `AccessKey`, and `SecretKey` must all be set to real values—leaving any blank or still set to the shipped `"REPLACE_ME"` placeholder fails startup. `Endpoint` must be an absolute `http` or `https` URI with no leading or trailing whitespace and no embedded credentials (put credentials in `AccessKey` and `SecretKey`). `Region` and `ForcePathStyle` do not block startup.
- **`PresignTtlSeconds`**: Lifetime in seconds for presigned URLs, valid from `1` to `604800` (7 days). Checked at startup for both `s3` and `custom` backends because `custom` storage backends also use this key for presigned URL lifetimes.
- **`ChecksumMode`**: Controls when the S3 client attaches request checksums and validates response checksums—`"WhenRequired"` (only when demanded by the operation) or `"WhenSupported"` (for every operation supporting checksums). Any other value fails startup when `Backend="s3"`.
- **`UseChunkEncoding`**: Controls upload signing independently of `ChecksumMode`. `true` signs uploads as an `aws-chunked` stream (one signature per chunk); `false` signs the full payload with SHA-256 without chunk framing. Set `false` for S3-compatible providers that reject chunked uploads.

### ImageTransform

| Key | Type & range | Default |
|---|---|---|
| `Struo:Files:ImageTransform:Enabled` | bool | `true` |
| `Struo:Files:ImageTransform:MaxWidth` | integer (px, `>= 1`) | `4096` |
| `Struo:Files:ImageTransform:MaxHeight` | integer (px, `>= 1`) | `4096` |
| `Struo:Files:ImageTransform:AllowedFormats` | string array | see below |
| `Struo:Files:ImageTransform:DefaultQuality` | integer (`1`–`100`) | `82` |
| `Struo:Files:ImageTransform:CachePath` | string | `"App_Data/image-cache"` |
| `Struo:Files:ImageTransform:SizeSteps` | integer array (all `> 0`) | see below |
| `Struo:Files:ImageTransform:TransformableContentTypes` | string array | see below |
| `Struo:Files:ImageTransform:MaxConcurrentTransforms` | integer (`>= 2`) | `2` |
| `Struo:Files:ImageTransform:QueueTimeoutSeconds` | integer (s, `>= 0`) | `10` |
| `Struo:Files:ImageTransform:CacheMaxBytes` | long (bytes) | `2147483648` |
| `Struo:Files:ImageTransform:MaxSourcePixels` | integer (`>= 1`) | `50000000` |

Every key with a range above and every entry in `SizeSteps` is validated at startup; out-of-range values stop startup and name the offending key. Default value of `AllowedFormats` (shown flat rather than nested JSON):

```text
Struo:Files:ImageTransform:AllowedFormats = ["webp", "jpeg", "png", "avif"]
```

- **When transforms run**: A transform occurs only when `Enabled=true`, the caller requests a width, height, or format, and the file's MIME type is listed in `TransformableContentTypes`; otherwise the original bytes are streamed. Leaving `AllowedFormats` empty or deleting it restores the built-in four formats at startup (you cannot configure "no format allowed"), and the list is checked only when the caller explicitly passes `format`. Use `Enabled=false` to disable transforms altogether.
- **Cache path (`CachePath`)**:
  - **Resolution and validation**: Relative paths resolve against the application's content root and Windows drive-relative paths fail startup validation (see "Where settings come from"). See "Variant caching" in [Chapter 15](15-files-and-media.md) for layout, permanent-delete cleanup, and startup tidy-up.
  - **Sharing and deletion scope**: Files and directories of other shapes are untouched, while any directory named like a canonical lowercase GUID (a file id) belongs to the cache and is deleted in full when that file is permanently deleted. Sharing `CachePath` with other files is safe as long as nothing else uses GUID-named directories.

The remaining keys bound per-caller compute and disk usage:

- **`SizeSteps`**: Allowed output widths and heights. Defaults to `[64, 128, 256, 320, 480, 640, 768, 1024, 1280, 1600, 1920, 2560, 3840, 4096]`. Requested dimensions snap up to the next step; values beyond the highest step clamp to the last step (`MaxWidth`/`MaxHeight` still cap output). Fewer steps mean fewer cached variants; leaving it empty restores the default.
- **`TransformableContentTypes`**: Source MIME types eligible for transformation. Defaults to `image/jpeg`, `image/png`, `image/webp`, `image/avif`, and `image/gif`. Other images (including SVG) are always served as original bytes even when transform parameters are supplied.
- **`MaxConcurrentTransforms` and `QueueTimeoutSeconds`**: `MaxConcurrentTransforms` caps simultaneous transforms across all requests. Anonymous requests may occupy at most total minus one slots, reserving at least one slot for authenticated requests (session cookie or bearer token). Requests finding no eligible slot wait up to `QueueTimeoutSeconds` (`0` disables waiting) before receiving `503` `IMAGE_TRANSFORM_BUSY` with a `Retry-After` header.
- **`CacheMaxBytes`**: Disk budget for cached variants. When a write exceeds the cap, least-recently-read variants are evicted until usage drops to 90% of the cap so subsequent writes do not immediately re-sweep. `0` or less removes the cap. Only variants count toward the cap (temp files excluded). Failed deletions are logged and never fail the request.
- **`MaxSourcePixels`**: Maximum source image pixels (`width × height`) eligible for decoding. Dimensions are read from the file header without full decoding (GIF uses the canvas size required by its frames; AVIF uses the largest declared image size). Larger sources—or files with unreadable headers—are served as original bytes.

## Struo:Cors

| Key | Type | Default |
|---|---|---|
| `Struo:Cors:AllowedOrigins` | string array | `[]` |

When left empty (`[]`), startup succeeds, `UseCors` is never invoked, and responses include no CORS headers; keep it empty for same-origin deployments (such as the Vite dev proxy or serving the admin SPA and API from the same domain).

::: warning Caution: HTTPS and `SameSite=Lax` requirements
Configuring even one origin forces `SecurePolicy=Always` on the session cookie (`SameSite` remains `Lax`) and opens CORS to those origins with `AllowCredentials`, any header, and any HTTP method.

- **HTTPS required on both ends**: `Secure` cookies are sent only over HTTPS; otherwise authentication silently breaks.
- **Sibling subdomains only**: Because `SameSite` remains `Lax`, only sibling subdomains of the same registrable domain are supported (for example, `https://admin.example.com` with `https://api.example.com`). Hosting the SPA and API on different registrable domains is unsupported because browsers treat requests as cross-site and omit the cookie.
:::

Write each entry as an exact origin (for example, `https://admin.example.com`). Entries compare in lowercase with non-ASCII hosts converted to punycode, matching ASP.NET Core's CORS policy comparison rules. Any invalid entry fails startup—naming the entry's index and environment variable (such as `Struo__Cors__AllowedOrigins__0`) without echoing the configured value:

- A bare `*` or wildcard subdomain (such as `https://*.example.com`)
- Blank entries, a missing scheme, or a scheme other than `http` or `https`
- Paths, trailing slashes, queries, fragments (`#`), or userinfo (`@`)
- An explicit default port for its scheme (`https://admin.example.com:443` or `http://admin.example.com:80`), an empty port, or a port with leading zeros (such as `:08080`)

The same list governs accepted absolute `returnUrl` values during OIDC sign-in ([Chapter 16](16-authentication.md)); static SPA hosting is covered in [Chapter 20](20-deployment.md).

## Api

| Key | Type | Default |
|---|---|---|
| `Api:MaxJsonBodyBytes` | integer (bytes) | `4194304` (4 MB) |

Caps the request body size for every JSON REST endpoint and `POST /graphql`. Larger bodies receive `413` with error code `PAYLOAD_TOO_LARGE` ([Chapter 12](12-rest-conventions.md)). Must be greater than `0` or startup fails.

File uploads are not JSON and are governed by `Struo:Files:MaxUploadBytes`, so raising this key is never needed for large uploads.

## Query

| Key | Type | Default |
|---|---|---|
| `Query:MaxLimit` | integer | `100` |
| `Query:MaxOffset` | integer | `100000` |
| `Query:DefaultLimit` | integer | `25` |
| `Query:MaxFilterConditions` | integer | `50` |
| `Query:MaxRelationDepth` | integer | `6` |
| `Query:MaxSortFields` | integer | `5` |
| `Query:MaxDeepRelations` | integer | `20` |
| `Query:MaxExpandRows` | integer | `1000` |
| `Query:MaxFacets` | integer | `10` |
| `Query:MaxFacetValues` | integer | `50` |
| `Query:MaxAggregates` | integer | `10` |
| `Query:MaxSearchCandidates` | integer | `1000` |
| `Query:MaxInValues` | integer | `500` |
| `Query:MaxRelationLinks` | integer | `1000` |

All fourteen keys are bound with `ValidateOnStart`: thirteen carry `[Range(1, int.MaxValue)]` and `MaxInValues` carries `[Range(1, 900)]`. Additionally, `DefaultLimit` must not exceed `MaxLimit` (violating this fails startup and names both keys). Any out-of-range value blocks startup immediately; unknown key names (typos) are silently ignored.

### Runtime behavior of query limits

- **`MaxLimit` and `DefaultLimit`**: A `limit` above `MaxLimit` is silently clamped rather than rejected; omitting `limit` or passing a non-positive value falls back to `DefaultLimit`.
- **`MaxOffset`**: Caps `offset` on both top-level and nested `deep` lists across REST, `POST .../query`, and GraphQL. Equal to `MaxOffset` succeeds; higher values fail with `400` (REST / `POST .../query`) or `200` + `BAD_USER_INPUT` (GraphQL), naming the cap and suggesting filters to narrow results.
- **`MaxFilterConditions`**: Exceeding the cap rejects the query before execution and names the limit. In REST, one shared budget covers the root `filter` and every nested `deep` filter; in GraphQL, each collection query field in an operation gets its own budget.
- **`MaxInValues`**:
  - Counts every value across all `_in` and `_nin` predicates (comma-separated elements in query strings; array items in JSON). Shared across root `filter`, relation predicates, and nested `deep` filters in REST; tracked per collection query field in GraphQL.
  - Exceeding it prevents execution and returns `400` (REST) or `200` + `BAD_USER_INPUT` (GraphQL), naming both the limit and key.
  - Because text `_in`/`_nin` binds one parameter per value, the `900` ceiling stays under SQLite's 1,000 expression-depth limit and SQL Server's 2,100-parameter command cap.
- **`MaxFacets`, `MaxAggregates`, `MaxSortFields`, and `MaxDeepRelations`**: Exceeding any cap rejects the query before execution and names the limit. `MaxSortFields` counts top-level `sort` and each nested list's `sort` independently; `MaxDeepRelations` counts every relation node across a request's `deep` tree.
- **`MaxRelationDepth`**: Counts relation hops in a path; neither the terminal field nor the `_junction` pseudo-segment counts toward it.
- **`MaxExpandRows`**: Caps the rows one relation fetch may read while expanding a page via `deep`. Reading more rows fails with `400` naming the relation—results are never truncated. The sole exception is expanding a single parent through a one-to-many relation with a nested `limit`, where the database applies the window directly.
- **`MaxRelationLinks`**: Caps the number of ids accepted for a single many-to-many relation in one write (REST and GraphQL). Longer arrays write nothing and return `400` (REST) or `200` + `BAD_USER_INPUT` (GraphQL), naming the relation and key. Reverting a revision is exempt because snapshots are system-stored data.
- **`MaxSearchCandidates`**: Never truncates results; exceeding it is treated as an `ISearchProvider` violation and throws a `500` exception.

## Auth

| Key | Type | Default |
|---|---|---|
| `Auth:BootstrapAdmin:Email` | string | `"admin@admin.com"` |
| `Auth:BootstrapAdmin:Password` | string | `""` |
| `Auth:Password:MinLength` | integer | `8` |
| `Auth:Password:MaxLength` | integer | `128` |
| `Auth:Cookie:RequireSecure` | bool (optional) | none (env-dependent) |
| `Auth:Cookie:Name` | string (optional) | none (`Secure`-dependent) |

### Bootstrap admin account

`Auth:BootstrapAdmin:Email` and `Auth:BootstrapAdmin:Password` are applied once by the core seed migration (`SeedCoreData`) on an empty database and are never backfilled onto existing databases. These two keys have no options class—the seed migration reads them directly from configuration as strings, so the environment executing `migrate` must supply them.

- The template ships with an empty password; nothing is auto-generated or logged. The default email `admin@admin.com` works, though you should replace it.
- The password must satisfy `Auth:Password` and may not be `admin` (case-insensitive).
- If the password is empty or weak when seeding runs, `migrate`, `migrate:preview`, and `Database:MigrateOnStartup` refuse with an error naming `Auth__BootstrapAdmin__Password`.
- Once seeding completes, the password setting is unused and can be removed.

### Password policy

`Auth:Password:MinLength` and `Auth:Password:MaxLength` share the same validation logic on `POST /api/users` and `PUT /api/users/{id}/password`. Startup validates `MinLength >= 1 && MinLength <= MaxLength` and fails if reversed. Only `MinLength` is exposed to the admin SPA via `GET /api/config`.

### Session cookie settings

- **`Auth:Cookie:RequireSecure`**: Controls whether the session cookie is always marked `Secure`. When unset, every environment except Development uses `Always` while Development follows the request scheme; `true` forces `Secure` everywhere; `false` permits plain HTTP (for example, a non-TLS staging host). Configuring any `Struo:Cors:AllowedOrigins` entry forces `Secure` regardless of this key.
- **`Auth:Cookie:Name`**: Sets the session cookie name; CSRF protection and session rotation automatically follow it. When blank, environments where the cookie is always `Secure` (non-Development defaults, configured CORS origins, or `RequireSecure=true`) use `__Host-struo.session`; all other environments use `struo.session`.

::: warning Caution: Cookie name and prefix startup validation
Startup fails—naming `Auth:Cookie:Name`—if the name contains invalid cookie token characters (only letters, digits, and ``! # $ % & ' * + - . ^ _ ` | ~`` are valid), if a `__Secure-` or `__Host-` prefix is combined with a cookie that is not always `Secure`, or if a `__Host-` prefix is paired with a `Domain` or a `Path` other than `/`. StruoCMS sets neither `Domain` nor a non-`/` `Path`. See [Chapter 25](25-after-forking.md) for the `__Host-` prefix notes.
:::

## OpenApi

| Key | Type | Default |
|---|---|---|
| `OpenApi:Enabled` | bool (optional) | none (env-dependent) |

When unset, `/openapi/v1.json` and `/scalar` exist only in Development; all other environments (including Production) return `404`. `true` enables them everywhere; `false` disables them everywhere.

::: danger Security Warning
Both `/openapi/v1.json` and `/scalar` publish the entire API specification without authentication. Place your own authentication layer in front of them before enabling them outside Development.
:::

## Rbac

| Key | Type | Default |
|---|---|---|
| `Rbac:PublicReadCollections` | string array | `[]` |

::: info Info
This setting is applied once when the core seed migration runs. Changing it and restarting does not retroactively grant public read permissions on an existing database—either configure it before the initial `migrate`, or grant access afterwards through the admin UI or API.
:::

## GraphQl

| Key | Type & range | Default | Purpose |
|---|---|---|---|
| `GraphQl:ExposeSchema` | bool (optional) | env-dependent | Expose introspection & SDL |
| `GraphQl:MaxExecutionDepth` | integer (`>= 1`) | `12` | Max selection nesting depth |
| `GraphQl:MaxFieldCost` | number (`> 0`) | `150` | Max cumulative field cost |
| `GraphQl:MaxTypeCost` | number (`> 0`) | `150` | Max cumulative type cost |
| `GraphQl:MaxFieldCycleDepth` | integer (`1`–`65535`) | `3` | Max repeats of a field per path |
| `GraphQl:MaxBatchSize` | integer (`1`–`1024`) | `50` | Max variable sets per request |

- **`ExposeSchema`**: When unset, defaults to open in Development only and closed in all other environments (including Production). Controls schema discovery (introspection and `GET /graphql?sdl`) without affecting `POST /graphql`. The built-in Nitro browser IDE checks Development independently and is not controlled by this key.
- **Validation and binding**: Any out-of-range value on the five cap keys fails startup and names the key. These five keys are read from configuration only—mutating `GraphQlOptions` in code has no effect.
- **Tuning cost caps**: Default cost caps are calibrated against the core schema alone; raise them if your fork introduces heavier queries (see [Chapter 14: GraphQL API](14-graphql.md#depth-caps)).

## ForwardedHeaders

| Key | Type | Default |
|---|---|---|
| `ForwardedHeaders:Enabled` | bool | `false` |
| `ForwardedHeaders:KnownProxies` | string array (IP) | `[]` |
| `ForwardedHeaders:KnownNetworks` | string array (CIDR) | `[]` |
| `ForwardedHeaders:ForwardLimit` | integer (`>= 1`) | `1` |

Disabled by default, ignoring `X-Forwarded-For`, `X-Forwarded-Proto`, and `X-Forwarded-Host` so the API observes the direct TCP connection's address, scheme, and host. Enable when sitting behind a reverse proxy and the API must know the real client—per-IP login throttling buckets by client IP, and OIDC constructs redirect URIs from scheme and host.

This middleware runs ahead of request logging, authentication, session rotation, and rate limiting, honoring `ForwardLimit` proxy hops. Supply arrays via indexed environment variables (for example, `ForwardedHeaders__KnownNetworks__0=172.16.0.0/12`).

- **`ForwardLimit`**: Number of proxy hops between the client and the API. Default `1` fits a single reverse proxy. With a load balancer in front of nginx in front of the API, set `2` and list both proxies—at `1`, the API would treat the load balancer's IP as the client.

::: warning Caution: Startup validation when `Enabled=true`
When enabled, only requests whose TCP source appears in `KnownProxies` (single IP) or falls within `KnownNetworks` (CIDR range, e.g., `172.16.0.0/12`) are trusted; forwarded headers from all other sources are ignored.

Startup fails—naming the offending key (e.g., `ForwardedHeaders:KnownNetworks:0`)—if:
- Both `KnownProxies` and `KnownNetworks` are empty.
- Any entry is not a valid IP address or CIDR range.
- `ForwardLimit` is less than `1`.

When `Enabled=false`, the two lists are not read.
:::

## RateLimiting

| Key | Type | Default |
|---|---|---|
| `RateLimiting:Login:Enabled` | bool | `false` |
| `RateLimiting:Login:PermitLimit` | integer | `5` |
| `RateLimiting:Login:WindowSeconds` | integer (s) | `60` |
| `RateLimiting:LoginAccount:Enabled` | bool | `true` |
| `RateLimiting:LoginAccount:PermitLimit` | integer | `10` |
| `RateLimiting:LoginAccount:WindowSeconds` | integer (s) | `900` |
| `RateLimiting:LoginConcurrency:Enabled` | bool | `true` |
| `RateLimiting:LoginConcurrency:PermitLimit` | integer | `4` |
| `RateLimiting:LoginConcurrency:QueueLimit` | integer | `32` |
| `RateLimiting:Password:Enabled` | bool | `true` |
| `RateLimiting:Password:PermitLimit` | integer | `5` |
| `RateLimiting:Password:WindowSeconds` | integer (s) | `60` |

::: warning Caution: Numeric ranges are always validated at startup
All eight numeric keys are validated at startup regardless of whether their policy is enabled; out-of-range values stop startup and report the full key and allowed range. There is no "unlimited" numeric value—disable a limiter via `Enabled=false`.

- `Login`, `LoginAccount`, `Password`: `PermitLimit` `1`–`1000000`, `WindowSeconds` `1`–`86400`.
- `LoginConcurrency`: `PermitLimit` `1`–`1000`, `QueueLimit` `0`–`10000`.
:::

When `Login:*`, `LoginConcurrency:*`, or `Password:*` blocks a request, the middleware returns `429` with a policy-named message and a `Retry-After` header. `LoginAccount` returns a fixed `429` directly from the login endpoint.

### Policy breakdown

- **`Login:*` (per-IP fixed window)**: Protects `POST /api/auth/login` by client IP. Disabled by default because admin users frequently share an outbound office IP, which can lock out an entire office even with `ForwardedHeaders` configured correctly. If enabling behind a reverse proxy, also configure `ForwardedHeaders:Enabled` and trusted proxies so all clients do not share the proxy's bucket. State lives in process memory per replica; place cross-replica IP rate limits in an upstream gateway or WAF.
- **`LoginAccount:*` (per-email throttle)**: Buckets by the submitted email and increments **before** verifying the password, ensuring blocked requests never spend Argon2id compute and concurrent guesses cannot slip past the cap; successful sign-in clears the counter. Non-existent accounts, wrong passwords, and disabled accounts all count equally and return the same `429` to prevent account enumeration. The 900-second window targets sustained password spraying against a single account.
  - With `Redis:ConnectionString` set, each account uses a shared atomic Redis counter across replicas; if Redis is unreachable, login fails with `5xx` rather than bypassing the throttle.
  - Without Redis, counters live in the in-process distributed cache, serialized by a per-account lock inside each replica.
- **`LoginConcurrency:*` (concurrent password-check cap)**: Caps simultaneous Argon2id verifications per process—`PermitLimit` active, up to `QueueLimit` queued, overflow rejected with `429`. Bounds CPU and memory regardless of source IPs or targeted accounts, enforced independently per replica.
- **`Password:*` (password change throttle)**: Protects `PUT /api/users/{id}/password`, bucketed by the caller's own user id (falling back to IP only if no user id exists, which does not occur in practice because login is required). A super-admin performing bulk password resets spends their own quota rather than locking out target users.

::: info Deliberate trade-off on `LoginAccount`
Because every login attempt increments the counter, anyone who knows an account's email can exhaust its quota and temporarily block password sign-in for the remainder of the window. This is a deliberate trade-off; SSO sign-in is unaffected.
:::

## Branding

| Key | Type | Default |
|---|---|---|
| `Branding:Name` | string | `"StruoCMS"` |
| `Branding:LogoUrl` | string (optional) | none |

Brand name and logo are normally edited in the admin UI rather than config files. These keys serve only as fallbacks when `struo_site_settings` has no saved value yet: `GET /api/config` evaluates each field independently and falls back here only when unset (or when the configured logo file has been taken down).

## Localization

| Key | Type | Default |
|---|---|---|
| `Localization:Languages` | array (`Code`, `Name`) | `en`, `zh-TW` |
| `Localization:DefaultLanguage` | string | `en` |

This section is strictly the **seed source** for `struo_languages`: when the core seed migration runs (`migrate` or `MigrateOnStartup`), each entry is inserted in list order (`sort` ascending, `enabled` true, and `isDefault` set on the entry matching `DefaultLanguage`).

- The seed runs once and is not applied when adopting an existing database via `migrate:baseline`; manage languages afterwards in the admin UI under **System › Language**.
- **Startup validation**: Requires at least one language, each `Code` matching `[A-Za-z0-9_-]{1,35}` and unique case-insensitively, non-blank `Name`, and `DefaultLanguage` present in the list—any violation stops startup.
- Environment variables and `appsettings.{Environment}.json` merge arrays by index, allowing edits or appends (`Localization__Languages__2__Code=ja`) but not removals; to drop a language, edit the fork-owned `appsettings.json` directly.

## Redis

| Key | Type | Default |
|---|---|---|
| `Redis:ConnectionString` | string (optional) | `""` |

When empty (or omitted so it resolves to `null`), StruoCMS falls back to an in-memory distributed cache and all sessions are lost on process restart—suitable only for brief local testing. Always configure Redis when running multiple replicas or when sessions must persist across restarts.

This key also determines where `RateLimiting:LoginAccount` stores counters: in-memory per process when empty, or directly in Redis when configured.

## DataProtection

| Key | Type | Default |
|---|---|---|
| `DataProtection:ApplicationName` | string (non-blank) | `"StruoCMS"` |
| `DataProtection:RequireKeyProtection` | bool | `false` |
| `DataProtection:Certificate:Path` | string (PFX path) | empty |
| `DataProtection:Certificate:Password` | string | empty |
| `DataProtection:Certificate:Previous` | list (`Path`/`Password`) | empty |

DataProtection keys sign and encrypt authentication cookies, antiforgery tokens, and OpenID Connect correlation cookies. When `Redis:ConnectionString` is configured, the key ring is stored in Redis under `DataProtection-Keys` so every replica shares the same keys; without Redis, it stays in the default local file location.

- **`ApplicationName`**: Applies with or without Redis. Replicas sharing a key ring must use the same value; a blank value stops startup; changing it signs every user out once.
- **`Certificate:Path`**: Points to a PFX certificate that encrypts every key stored in the key ring (whether in Redis or on disk). Relative paths in `Certificate:Path` and `Previous:*:Path` follow the content-root rule, and Windows drive-relative paths fail startup validation. A missing or unreadable file stops startup and names the file (never the password).
- **`Certificate:Password`**: Leave empty if the PFX has none; otherwise inject it via `DataProtection__Certificate__Password` or a secret store—never commit it.
- **`Certificate:Previous`**: Lists retired certificates (`Path` and `Password`) used only to decrypt keys written under them; new keys are always encrypted with `Certificate:Path`. Setting `Previous` without `Certificate:Path` stops startup. See [Chapter 20](20-deployment.md) for certificate rotation.
- **`RequireKeyProtection`**: Setting this to `true` stops startup in every environment whenever `Certificate:Path` is empty.

## Oidc

External single sign-on is configured per identity provider. `Oidc:ReturnUrlDefault` applies globally, while each provider lives under `Oidc:Providers:{id}`. Provider ids appear in URLs and therefore allow only lowercase letters, digits, and hyphens (`[a-z0-9-]`): `microsoft`, `google`, and `acme-sso` are valid; `Google` and `acme_sso` are not.

| Key | Type | Default |
|---|---|---|
| `Oidc:ReturnUrlDefault` | string | `"/"` |
| `Oidc:Providers:{id}:Enabled` | bool | `false` |
| `Oidc:Providers:{id}:DisplayName` | string | none |
| `Oidc:Providers:{id}:Icon` | string | none |
| `Oidc:Providers:{id}:Order` | integer | `0` |
| `Oidc:Providers:{id}:Authority` | string | none |
| `Oidc:Providers:{id}:ClientId` | string | none |
| `Oidc:Providers:{id}:ClientSecret` | string | none |
| `Oidc:Providers:{id}:CallbackPath` | string | `"/signin-oidc-{id}"` |
| `Oidc:Providers:{id}:Scopes` | string array | `["openid", "email", "profile"]` |
| `Oidc:Providers:{id}:Prompt` | string (optional) | `"select_account"` |
| `Oidc:Providers:{id}:RequireEmailVerified` | bool | `false` |
| `Oidc:Providers:{id}:AllowedTenantId` | string | none |
| `Oidc:Providers:{id}:AllowedEmailDomains` | string array | `[]` |
| `Oidc:Providers:{id}:AllowSuperAdminSignIn` | bool | `false` |

The table defaults describe behavior when a key is omitted. The shipped `appsettings.json` includes two disabled placeholder entries (`microsoft` and `google`):

```json
"Oidc": {
  "ReturnUrlDefault": "/",
  "Providers": {
    "microsoft": {
      "Enabled": false,
      "DisplayName": "Microsoft 365",
      "Icon": "microsoft",
      "Order": 1,
      "Authority": "https://login.microsoftonline.com/REPLACE_TENANT_ID/v2.0",
      "ClientId": "REPLACE_ME",
      "CallbackPath": "/signin-oidc",
      "AllowedTenantId": "REPLACE_TENANT_ID"
    },
    "google": {
      "Enabled": false,
      "DisplayName": "Google",
      "Icon": "google",
      "Order": 2,
      "Authority": "https://accounts.google.com",
      "ClientId": "REPLACE_ME",
      "CallbackPath": "/signin-oidc-google",
      "RequireEmailVerified": true
    }
  }
}
```

Keys matching their defaults (`Scopes`, `Prompt`, `AllowedEmailDomains`, `AllowSuperAdminSignIn`, `microsoft`'s `RequireEmailVerified`, and `google`'s `AllowedTenantId`) are present in the file and omitted above for brevity.

### Startup validation rules

Disabled providers are not validated, allowing placeholder entries to stay in `appsettings.json`. However, an invalid provider `id` fails startup regardless of `Enabled`. Requesting `/api/auth/login/oidc/{provider}` for a disabled or absent provider returns `404` (not a configuration error).

Enabled providers fail startup—naming the offending key—if any of the following rules are violated:

- `DisplayName`, `Authority`, `ClientId`, and `ClientSecret` are all required; across those four keys and `AllowedTenantId`, any value equal to `REPLACE_ME` or containing `REPLACE_TENANT_ID` fails startup.
- If `AllowedTenantId` is non-empty, it must not be whitespace only; `AllowedEmailDomains` must not contain blank entries.
- When set, `CallbackPath` must start with `/`.
- `Prompt` must be empty or a valid OIDC prompt value (see details below).
- Multi-tenant Entra `Authority` values (`common`, `organizations`, `consumers`, or the consumers tenant GUID) require `AllowedTenantId` or `AllowedEmailDomains`.
- Google `Authority` (`https://accounts.google.com`) requires a non-empty `AllowedEmailDomains` (Google has no tenant to pin, so an empty list would admit any Google account).
- Enabled providers may not share a path, and no custom `CallbackPath` may collide with any provider's non-configurable sign-out path (`/signout-callback-oidc-{id}`).

If an enabled provider leaves `RequireEmailVerified` off, `AllowedTenantId` unset, and `AllowedEmailDomains` empty, the host still starts but logs a startup warning.

`Oidc:ReturnUrlDefault` is checked whether or not any provider is enabled: it must be a site-relative path starting with `/`, or an absolute URL whose origin is listed in `Struo:Cors:AllowedOrigins`. Any other value fails startup with an error naming the key (without CORS, only a relative path is valid).

::: danger Security Warning: Account linking and `ClientSecret` handling
**Preventing account takeover**: On a user's first external sign-in, StruoCMS matches an existing local password account by email only after `AllowedTenantId`, `RequireEmailVerified`, and `AllowedEmailDomains` all pass. Loosening these checks allows anyone with a matching email at that provider to take over a local account:
- `RequireEmailVerified` and `AllowedEmailDomains` default to permissive; a blank `AllowedTenantId` skips tenant verification. The shipped `google` entry turns `RequireEmailVerified` on, but you still must fill in `AllowedEmailDomains`.
- Existing super-admin accounts cannot sign in through an external provider by default; set `AllowSuperAdminSignIn=true` on a provider only if you intentionally want that provider to sign super-admins in ([Chapter 16](16-authentication.md)).
- In Production, explicitly pin every check that applies to each enabled provider rather than relying on defaults.

**Secret handling**: `ClientSecret` is deliberately omitted from `appsettings.json` and must never be committed. Supply it via `Oidc__Providers__<id>__ClientSecret` (e.g., `Oidc__Providers__google__ClientSecret`), user-secrets (`dotnet user-secrets set "Oidc:Providers:google:ClientSecret" <value> --project src/Struo.Api`), or a gitignored `appsettings.Development.json`. Other provider keys follow the same override convention (for example, `Oidc__Providers__google__Enabled=true`).
:::

::: details Advanced details: `DisplayName`, `Icon`, `Order`, `Prompt`, and `CallbackPath`
- **`DisplayName`, `Icon`, and `Order`**: `DisplayName` sets the sign-in button label; `Icon` maps to an admin UI glyph (built-in tokens and extensions in [Chapter 16](16-authentication.md)). Buttons sort by `Order` ascending, then by `id` (since configuration does not preserve file key order).
- **`Prompt`**: Forwarded verbatim as the authorization request's `prompt` parameter. `select_account` (default) always opens the account picker so users are not signed in silently; `login` forces re-authentication; `consent` re-prompts for consent; `none` shows no UI and fails if not already signed in. Multiple values can be space-separated (e.g., `login consent`). An empty string `""` omits `prompt` (provider decides); JSON `null` keeps the default. Invalid values fail startup when enabled, naming `Oidc:Providers:<id>:Prompt`.
- **`CallbackPath`**: The path the identity provider redirects back to. Shipped entries explicitly use `/signin-oidc` (`microsoft`) and `/signin-oidc-google` (`google`); omitted entries default to `/signin-oidc-{id}`. Each provider requires a unique path so the first handler does not capture all callbacks. Register the admin origin plus this path as the redirect URI with your provider; see [Chapter 16](16-authentication.md) for reverse-proxy setup.
:::

## Serilog

| Key | Type | Default |
|---|---|---|
| `Serilog:MinimumLevel:Default` | string | `"Information"` |
| `Serilog:MinimumLevel:Override` | map | `{"Microsoft.AspNetCore":"Warning"}` |
| `Serilog:WriteTo` | array | none |
| `Struo:Logging:ConsoleEnabled` | bool | `true` |
| `Struo:Logging:ConsoleFormat` | string | `"Text"` |
| `Struo:Logging:FileEnabled` | bool | `true` |
| `Struo:Logging:FileSizeLimitBytes` | long (bytes) | `1073741824` |
| `Struo:Logging:RetainedFileCountLimit` | integer | `31` |

- **Built-in sinks**: Configured in code from `Struo:Logging`—a console sink (`Text` or `Json` format) and a file sink (`logs/struo-.log`, `shared: true`), toggled via `ConsoleEnabled` and `FileEnabled`. The built-in `logs` directory resolves against the application's content root. Sinks listed under `Serilog:WriteTo` load in addition to them. See [Chapter 20](20-deployment.md) for Production settings.
- **File size and retention**: Beyond daily rolling (`struo-YYYYMMDD.log`), when a file reaches `FileSizeLimitBytes`, Serilog rolls to a new file within the same day (such as `struo-YYYYMMDD_001.log`). `RetainedFileCountLimit` caps the total number of retained files, counting both the current day's file and size-rolled files. Both keys are validated at startup even when `FileEnabled=false`: `FileSizeLimitBytes` must be between `1048576` (1 MiB) and `10737418240` (10 GiB), and `RetainedFileCountLimit` must be between `2` and `3650`.
- **Trace ID correlation**: Both built-in sinks output the request's trace id—prefixed in `Text` format and emitted as `@tr` in `Json` format when present. It matches `traceId` in error responses so caller reports map directly to log lines ([Chapter 12](12-rest-conventions.md)).
- **Lifecycle**: `Serilog:*` is parsed directly by Serilog's configuration reader with no custom options class. Both loggers are built once at startup, so changing levels or `Struo:Logging` keys requires restarting the process; the earliest startup lines (before the host logger builds) write to the console only.

## Testing

| Key | Overriding environment variable |
|---|---|
| `Testing:PostgresConnection` | `STRUO_TEST_PG_CONNECTION` |
| `Testing:SqlServerConnection` | `STRUO_TEST_SQLSERVER_CONNECTION` |
| `Testing:MySqlConnection` | `STRUO_TEST_MYSQL_CONNECTION` |
| `Testing:MariaDbConnection` | `STRUO_TEST_MARIADB_CONNECTION` |

All four keys default to `""`. The running API never reads this section; only the test project's own `ConfigurationBuilder` reads it—checking the table's environment variable first, then `appsettings.json` and `appsettings.Development.json`.

::: warning Caution: `__` override convention does not apply
These four keys are the only configuration keys that do not honor the `:` → `__` environment variable rule—setting `Testing__PostgresConnection` has no effect. Always use the `STRUO_TEST_*_CONNECTION` variables listed above.
:::

- **Enabling live tests**: Each connection activates that backend's live suites (migration tests, `LiveRepositoryTests`, `TestDatabaseLiveTests`, plus `PostgresOnlyTests` on PostgreSQL). The referenced database must include `test` in its name, must already exist, and the login must have permission to create and drop databases.
- **When unset**: Live tests for that backend are reported as skipped, naming the missing variable in the skip reason. SQLite tests are unaffected and continue to run.
- **Selecting the test backend (`STRUO_TEST_BACKEND`)**: Accepts `Sqlite` (default), `PostgreSQL`, `SqlServer`, `MySql`, or `MariaDb`. Choosing a live backend moves API test hosts and unit test databases onto it; if that backend's connection is unset, the entire test run fails rather than passing silently. See [Chapter 22: Testing and CI](22-testing.md) for test layers.

## What's next

With configuration ready, head to [Chapter 5: Defining Collections](05-collections.md) to define your first content collection.
