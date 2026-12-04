# 16. Authentication and SSO

Callers prove their identity through password login, a session cookie, a bearer token, or an external OpenID Connect (OIDC) provider. For guidance on choosing cookies vs. bearer tokens and when the CSRF header is required, see [Chapter 12: REST API Conventions](12-rest-conventions.md). For what a caller can do once signed in, see [Chapter 17: Roles and Permissions](17-roles-and-permissions.md).

This chapter details how each credential is issued, stored, expired, rate-limited, and revoked.

## The first administrator

When the `struo_users` table is created and still empty, the core seed migration creates the initial administrator account: active, named `Administrator`, using the email and password configured under `Auth:BootstrapAdmin`. This runs exactly once — changing the configuration and restarting later has no effect on an existing database.

::: warning Caution: A strong bootstrap password is required
The template ships no default bootstrap password and never generates one automatically. You must set `Auth:BootstrapAdmin:Password` before seeding: it must satisfy the password policy below, and `admin` (in any letter case) is rejected. If the value is empty or weak when the seed runs, `migrate`, `migrate:preview`, and `Database:MigrateOnStartup` fail with an error naming `Auth__BootstrapAdmin__Password`. Once the seed has applied, you can safely remove this setting.
:::

Transcripts in this manual use a placeholder for the bootstrap password. The default email `admin@admin.com` is accepted, but change it for production deployments: in Production, the seed logs a warning when creating an account with that email, and every subsequent startup logs a warning as long as any active user still has it (see [Chapter 20: Deployment](20-deployment.md)).

The same seed creates the `admin` and `public` roles and adds the first administrator to `admin`; see [Chapter 17: Roles and Permissions](17-roles-and-permissions.md).

## Passwords and account management

### Hashing and login verification

StruoCMS uses a single password-hashing implementation: **Argon2id**, with fixed parameters (time cost 3, memory cost 65536 / 64 MiB, parallelism 1, hybrid addressing, 32-byte output), producing a self-contained PHC-encoded string. Salt and parameters are embedded in the hash; the `user` collection has no separate salt column.

- **Single-step login**: `POST /api/auth/login` verifies the submitted password against the stored hash and issues the session cookie in the same response — there is no separate token-exchange step.
- **Timing protection**: When an account does not exist, or exists with no local password (such as an OIDC-only account), the server still runs one full Argon2id verification against a dummy hash so failure timing cannot reveal whether an email is registered.
- **Collation vs. exact matching**: The database looks up the account using its collation (some backends treat accents, full-width characters, or invisible characters as equal). A matched row is accepted only when its stored email — trimmed and lowercased — matches the submitted value character for character; otherwise it is treated as nonexistent with the same response, verification cost, and throttle count so alternate spellings cannot sign in or bypass throttling. Duplicate checks during user creation or update compare by database collation, so collation-equal emails return `409`.
- **Login responses**:
  - Valid password on a deactivated account: `401` `ACCOUNT_INACTIVE`.
  - Wrong password or unknown account: `401` `UNAUTHORIZED` `Invalid credentials.` (deliberately indistinguishable).
  - Success: `200` `{ id }` (no other fields).

### Creating users

Users are created through the dedicated `POST /api/users` endpoint (requires a write grant on `user`):

- **Success**: Returns `201 Created` with `{ id, email, name }` and a `Location` header pointing to `/api/items/user/{id}` (there is no dedicated `GET /api/users/{id}`).
- **Generic create blocked**: `POST /api/items/user` always returns `400` so password hashing and policy enforcement always run through `/api/users`.
- **Validation**: The email is trimmed and lowercased first, then checked against the `Email` rule in [Chapter 6](06-field-types.md) (`400` `BAD_USER_INPUT` `Field 'email' must be a valid email address.`); an existing email returns `409` `CONFLICT` `Email already in use.`. Password length bounds and configuration keys are in the `Auth` section of [Chapter 4: Configuration Reference](04-configuration.md).
- **Email update difference**: Updating an email via `PUT /api/items/user/{id}` validates the value as sent before trimming or lowercasing, so `" A@b.co "` returns `400`.

In the admin UI, callers with write access on `user` see a **New** button on the user list that calls this endpoint. The dialog collects email, optional display name, and password twice (no roles); after creation, it opens the new user's form where roles can be assigned.

### Changing and resetting passwords

Password updates use `PUT /api/users/{id}/password`:

- **Self-service change**: The only identity write requiring no collection grant. Requires `currentPassword`.
  - Wrong current password: `400` `INVALID_CURRENT_PASSWORD`.
  - Account created via OIDC with no local password: blocked before checking `currentPassword` with `400` `NO_LOCAL_PASSWORD`.
- **Admin reset**: Requires write on `user` (otherwise `403` `Write permission on the user collection is required.`). Does not require `currentPassword` and can set a local password on an OIDC-only account. Resetting a super-admin's password requires the caller to be a super-admin (otherwise `403` `Only a super-admin can reset the password of a super-admin account.`).
- **Policy failure**: Returns `400` with a field-level message.

The admin SPA exposes this in two places: any signed-in user can change their own password from the account menu in the app shell, while callers with write on `user` see a reset action on the user form (ordinary roles typically lack read on `user` and never reach that form).

::: info Info: Per-actor rate limiting on password changes
`PUT /api/users/{id}/password` has its own rate limit partitioned by the **acting caller's user id** — not the target user or client IP. An administrator resetting multiple accounts spends their own quota and never locks out target users. See the `RateLimiting` section in [Chapter 4](04-configuration.md).
:::

## Login and the session cookie

### Cookie attributes and cross-origin constraints

Any request without an `Authorization: Bearer …` header authenticates via session cookie:

- **Name and flags**: Defaults to `__Host-struo.session` when always `Secure`, or `struo.session` otherwise (customizable via `Auth:Cookie:Name`), with `HttpOnly` and `SameSite=Lax`.
- **`Secure` policy**: Follows `Auth:Cookie:RequireSecure`. When unset, it is `Always` in every environment except Development, where it follows the request scheme.
- **OIDC cookies**: OIDC correlation and nonce cookies are separate and use `SameSite=None; Secure` to support cross-site `form_post` callbacks from identity providers.

::: danger Security Warning: CORS and same-site domain constraints
Configuring any origin in `Struo:Cors:AllowedOrigins` forces the session cookie's `Secure` policy to `Always`, requiring HTTPS on both the admin SPA and the API.

Because `SameSite` remains `Lax`, cross-origin deployments work **only** when the admin SPA and API share a registrable domain as sibling subdomains (such as `admin.example.com` and `api.example.com`). Different registrable domains are not supported: browsers treat requests between them as cross-site and withhold `SameSite=Lax` cookies.
:::

### Server-side session storage and request validation

The cookie holds only an opaque key; actual session state lives in a distributed cache:

- Setting `Redis:ConnectionString` stores sessions in Redis, preserving them across restarts and sharing them across replicas. Leaving it unset falls back to an in-process cache, which clears on restart and is isolated per replica (see `Redis` in [Chapter 4](04-configuration.md)).
- The cookie, cache entry, and session index row all share one **8-hour sliding window** so they cannot drift apart.

Every cookie-authenticated request re-verifies that the account still exists and is active. If either check fails, the cookie handler denies the request, signs the caller out, and deletes the session from the cache before any MVC action runs (standard `401` `Authentication required.` and `403` `Forbidden.` responses from the authentication handler are also emitted here; collection authorization denials come from the permission layer with messages such as `Read not permitted.` or `Write not permitted.`).

The default authentication scheme is a **forwarding scheme**:

- **Default routing**: Requests carrying `Authorization: Bearer …` route to bearer authentication while all others route to cookies, so scheme-less endpoints (reads, `/graphql`, file downloads) recognize bearer callers automatically.
- **Invalid bearer tokens never fall back to cookies**: On scheme-less endpoints, an invalid or revoked bearer token degrades to anonymous even if a valid cookie is also present.
- **Authenticated write endpoints**: Validate and merge both schemes (see [Chapter 12: REST API Conventions](12-rest-conventions.md)).

### Session rotation on login

- **Fresh key every time**: Every login (`POST /api/auth/login` and OIDC callbacks) generates a brand-new session key. Any incoming session cookie is stripped before the cookie handler sees it so an existing key is never renewed under a new identity.
- **Prior session revoked on success**: After a successful login, the session presented by the request (both cache ticket and index row) is revoked (skipped if the cookie cannot be unprotected or has no key). Signing into another account in the same browser automatically ends the prior account's session.
- **Preserved on failure**: On any failed login (wrong password, `429` throttle, mid-login password race, or refused OIDC callback), the presented session remains valid and the response neither sets nor clears the session cookie.

::: details Advanced details: Mid-login race check and best-effort renewal
- **Post-write consistency check**: After a password login writes its session, it re-reads the user row to confirm the account still exists, is active, and has the exact same password hash verified moments earlier. If not (a password change, deletion, or deactivation occurred in flight), the newly created session (cache ticket and index row) is immediately revoked, no session cookie is returned, the login fails with `401` `UNAUTHORIZED` `Invalid credentials.`, and the attempt stays counted by the login throttle. Only the active flag and password hash are compared; edits to other user fields do not interfere. OIDC logins verify no password and skip this check.
- **Best-effort sliding renewal**: Once a session passes half of its sliding window, an incoming request extends its expiry. Renewal is best-effort: if the cache fails during renewal, one warning naming the ticket key is logged, the request completes normally, and the session keeps its current expiry until the next request retries.
:::

## Logout and revocation

Because session state lives server-side, revocation takes effect immediately: `POST /api/auth/logout` signs out the cookie scheme, deletes the session from the cache, and clears the browser cookie. Logout revokes **only the cookie session** — a bearer token held by the same account stays active (a bearer-only call to logout returns `204` and keeps the token valid).

### The session index table and bulk revocation

Distributed caches cannot enumerate keys, so StruoCMS maintains `struo_user_sessions` to map users to their active session keys. It is not a collection exposed through the items API, and rows are hard-deleted. Stale index rows are pruned on that user's next login rather than by a background sweep.

Two events trigger full session revocation for a user:

1. **Password change**: Immediately lists the user's keys from the index, deletes each from the cache, and deletes only those listed index rows (preserving index rows written concurrently so a later revocation can still find them). A failure during revocation does **not** roll back the password change; instead it returns `SESSION_REVOCATION_FAILED` so the caller knows live sessions may remain.
2. **User deletion**: Users cannot be soft-deleted, so every deletion is a permanent purge that triggers the same revocation at the service layer (covering GraphQL delete mutations as well).

### Admin UI login, logout, and expiry behavior

Clicking **Log out** in the admin UI always navigates to the login page, even with unsaved form edits. If the server cannot confirm sign-out, the login page displays a notice; a `401` counts as success because no session remained. If a signed-in request receives `401`, the admin drops unsaved edits, redirects to the login page with a "session expired" notice, and returns to the original page after sign-in.

If sign-in succeeds but the follow-up session check (`GET /api/auth/me`) returns `401` because the session was not kept on the next request, the login page keeps the form usable and displays a dedicated error listing the likely causes:

- The browser did not accept the session cookie (for example, opening the page over plain HTTP with a `Secure` cookie, or a cross-site `SameSite` restriction).
- Multiple API instances do not share a single DataProtection key ring.

## Bearer tokens

A bearer token is a long-lived credential issued per user (at most one active token per user):

- **Issuing and storage**: Callers with write on `user` issue tokens via `POST /api/users/{id}/access-token` (only a super-admin may issue one for a super-admin account). The raw token is 256 bits of random data, base64url-encoded without padding, returned once at issue time; only its uppercase hexadecimal SHA-256 digest is stored.
- **Lifetime**: Tokens **never expire automatically**. A token remains valid until explicitly revoked (`DELETE /api/users/{id}/access-token`), the user's password is changed (by owner or administrator), or a newly issued token overwrites the hash column (invalidating the replaced token immediately).
- **Active check and last-used tracking**: Every bearer-authenticated request re-checks the account's active flag. The `lastUsedAt` timestamp is updated at most once per minute per token so busy integrations do not trigger a database write on every call.
- **Inspecting status**: Callers with read on `user` can call `GET /api/users/{id}/access-token` to retrieve `{ hasToken, createdAt, lastUsedAt }` (UTC timestamps; both `null` if no token exists, `lastUsedAt` `null` if unused). Neither the token nor its hash is ever returned. Because of the one-minute write throttle, `lastUsedAt` is suited for identifying unused tokens rather than real-time activity auditing.
- **Scope**: Bearer tokens work on every endpoint — including scheme-less read endpoints — using the user's role grants and requiring no CSRF header (see [Chapter 12](12-rest-conventions.md)).

In the admin UI, the user form includes an **API access token** section: callers with write on `user` see **Generate** (or **Regenerate**) and **Revoke** buttons (disabled for super-admin targets unless the caller is a super-admin), while read-only callers view status only. The raw token appears once in a dialog with a copy button; regenerating and revoking both require confirmation.

::: tip Tip: Best practice for automation
Because bearer tokens do not expire on their own, create a dedicated service account with a least-privilege role for each automation instead of issuing tokens for personal or super-admin accounts. A leaked token stays confined to that role's grants, and revoking it disrupts no one's interactive sign-in.
:::

Here is a full flow issuing a token for `editor@example.com`, reading with it, revoking it, and attempting a read afterward:

<!-- capture: ch16-token-flow -->
```text
$ POST /api/users/01a2079c-80bd-75ec-8985-2edb2034f245/access-token
{"success":true,"data":{"token":"<token>"}}
HTTP_STATUS:200

$ GET /api/items/article?limit=1 (Authorization: Bearer <token>, no cookie)
{"success":true,"data":[{"id":"01a2079c-7f48-70b5-918e-8342d5dfebc0","version":2,"status":"draft","publishedAt":null,"heroImageId":null,"regions":[],"audiences":[],"keywords":[],"attributes":null,"meta":{},"gallery":[],"faqs":[],"createdAt":"2026-11-23T08:53:46.440681Z","createdBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","updatedAt":"2026-11-23T08:53:46.440782Z","updatedBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","translations":{"en":{"title":"Draft piece","body":null,"seoTitle":null,"seoMetaDescription":null,"seoOgImageId":null,"seoOgImage":null}}}],"meta":{"total":3,"limit":1,"offset":0}}
HTTP_STATUS:200

$ DELETE /api/users/01a2079c-80bd-75ec-8985-2edb2034f245/access-token

HTTP_STATUS:204

$ GET /api/items/article?limit=1 (Authorization: Bearer <token>, no cookie)
{"success":false,"error":{"code":"UNAUTHORIZED","message":"Read not permitted."}}
HTTP_STATUS:401
```

The error examples in this manual omit `traceId`, which every error response includes; see [Chapter 12](12-rest-conventions.md#the-response-envelope).

Because no session cookie is attached, the revoked token degrades to anonymous in the final request, and since `article` does not grant anonymous read in this environment, the API responds `401` (see [Chapter 17: Roles and Permissions](17-roles-and-permissions.md)).

## Login rate limiting

Every anonymous password login runs a full Argon2id verification regardless of outcome, so unchecked brute-force attempts double as a CPU-exhaustion attack. Three independent layers defend the endpoint — none replaces the others:

| Layer | Config key | Default | Partition & behavior |
|---|---|---|---|
| Per-account throttle | `RateLimiting:LoginAccount` | On | Email hash; fixed window; counted before Argon2id |
| Concurrency cap | `RateLimiting:LoginConcurrency` | On | Process-wide; 4 running + 32 queued |
| Per-IP throttle | `RateLimiting:Login` | Off | Client IP; login endpoint only |

### How each layer behaves

1. **Per-account throttle (`RateLimiting:LoginAccount`)**:
   - Partitions by a hash of the submitted email (never plaintext) and increments **before** Argon2id runs, preventing parallel bursts from slipping past the limit and avoiding CPU cost on blocked attempts.
   - Uses a fixed window (not sliding): repeated attempts do not extend the lock duration; a successful login resets the count.
   - Unknown emails, wrong passwords, and deactivated accounts all count identically, returning the same `429` so the throttle cannot leak account existence.
   - Shared across replicas when `Redis:ConnectionString` is set (returning 5xx if Redis is unreachable); counted independently in memory per replica without Redis.
   - **Inspecting and clearing locks (API)**: Locks expire automatically at window end. Callers with read on `user` can query locked accounts via `POST api/login-locks/query`, and callers with write on `user` can clear a lock early via `DELETE api/login-locks?email=…` without changing the password (see [Chapter 13](13-rest-endpoints.md)). **Only a super-admin can clear a lock on a super-admin account** (others receive `403`, and queries report `clearable: false`).
   - **Admin UI "Login lock" column**: The user list shows disabled **Not locked** when clear, or a live `m:ss` (or `h:mm:ss` at one hour+) countdown showing **Unlock (m:ss)** (with confirmation) if clearable, or disabled **Locked (m:ss)** with an explanatory tooltip otherwise; the list automatically re-queries when a lock expires.

2. **Process-wide concurrency cap (`RateLimiting:LoginConcurrency`)**:
   - Caps simultaneous Argon2id verifications (4 active, 32 queued by default; excess requests receive `429` with `Retry-After`) to protect CPU and memory.
   - Uses a single process-wide partition to shed load: during a password-login flood, legitimate password logins may also receive `429` until traffic subsides (SSO sign-in is unaffected). Mitigate floods upstream at your reverse proxy or WAF, enable `RateLimiting:Login` with properly configured `ForwardedHeaders` when client IPs are trustworthy, and tune `PermitLimit` and `QueueLimit` to match machine capacity (see [Chapter 4](04-configuration.md) and [Chapter 20](20-deployment.md)).

3. **Per-IP throttle (`RateLimiting:Login`)**:
   - Disabled by default and scoped strictly to the login endpoint (logout, `me`, and OIDC challenges are unaffected). See `RateLimiting` in [Chapter 4](04-configuration.md) for why it defaults off and when to enable it.

::: warning Caution: Account lockout trade-off
Because every attempt counts toward the email's quota, anyone who knows an account's email can lock it out of password login until the fixed window expires. This is an intentional trade-off; SSO sign-in remains unaffected.
:::

All three layers return identical `429` responses (`TOO_MANY_REQUESTS` with `Retry-After`) so callers cannot distinguish them. The transcript below sends ten failed logins in a row against the never-used email `$TW`; the eleventh trips the throttle, and the response shown is one more request sent after that:

<!-- capture: ch16-login-429-after-lock -->
```text
$ POST /api/auth/login (-i, the attempt after the first 429)
body:
{"email":"$TW","password":"nope"}
HTTP/1.1 429 Too Many Requests
Content-Type: application/json; charset=utf-8
Date: Mon, 23 Nov 2026 08:53:50 GMT
Server: Kestrel
Retry-After: 898
Transfer-Encoding: chunked
X-Content-Type-Options: nosniff

{"success":false,"error":{"code":"TOO_MANY_REQUESTS","message":"Too many login attempts. Please try again later."}}
HTTP_STATUS:429
```

Only `$TW` is locked: within the same run, a valid login for a different account succeeds immediately because the partition key is the account rather than the client IP.

## Recovering a locked account

When the locked account is your only super-admin, waiting out a few-minute lock is still an outage. Three ways open it sooner:

1. **Have another super-admin clear it**: Using the admin UI or `DELETE api/login-locks` as described above. A caller who only holds write on `user` cannot unlock a super-admin account.
2. **Sign in via SSO**: If an OIDC provider is enabled, use it (for a super-admin account, that provider must have `AllowSuperAdminSignIn` enabled) — per-account throttling applies only to password login.
3. **Run `auth:unlock` on the server**: The recovery path when nobody can sign in.

<!-- capture: ch16-cli-unlock-cleared -->
```text
$ dotnet Struo.Api.dll auth:unlock --email Admin@Example.com
auth:unlock: cleared the login lock for the given account, if it had one.
```

Command behavior:

- Loads the same configuration as the API, so `Redis:ConnectionString` must match the running API (see [Chapter 21](21-schema-and-upgrades.md) for how CLI commands locate configuration).
- Trims and lowercases `--email` just like login. Missing, blank, or over-long (> 255 characters) values print `Usage: auth:unlock --email <email>` and exit `2`.
- Never echoes the email back. It says "if it had one" because it does not disclose whether the account exists or was locked (the REST endpoint behaves identically, aside from refusing non-super-admins targeting a super-admin with `403`).
- If `RateLimiting:LoginAccount` is disabled, it says so and exits `0`. If the reset fails (for example, Redis is unreachable), it prints only the error type — never the connection string — and exits `1`.

Without Redis, login counts live in each API process's memory and cannot be reached by a separate CLI command, which reports this and exits `1` so scripts do not mistake it for success:

<!-- capture: ch16-cli-unlock-no-redis -->
```text
$ dotnet Struo.Api.dll auth:unlock --email Admin@Example.com
auth:unlock: no Redis is configured, so the login attempt count lives in the memory of the API process, which this command cannot reach. Restart the API to clear every login lock.
```

Restarting the API clears the in-memory attempt counts for all accounts, locked or not.

## OIDC external login

Each external identity provider is configured under `Oidc:Providers:{id}` (see the `Oidc` section of [Chapter 4: Configuration Reference](04-configuration.md)). Disabled providers register no authentication scheme, and `GET /api/auth/login/oidc/{provider}` returns `404` for unknown or disabled ids. Single-provider keys placed directly under `Oidc` (such as `Oidc:Authority`) are ignored and logged in a startup warning listing the keys found.

Anonymous `GET /api/config` returns `oidcProviders`, an array of `{ id, displayName, icon }` sorted by `Order` ascending then `id` (never containing secrets). The login page renders one full-width "Sign in with {displayName}" button per entry, or hides SSO completely when the array is empty.

### Flow and callback paths

- Uses the **authorization code flow with PKCE**. Provider tokens are never stored; claim names stay in short form, supplemented by a call to the userinfo endpoint.
- **Callback paths**: The shipped `microsoft` entry uses `/signin-oidc`, the shipped `google` entry uses `/signin-oidc-google`, and entries without an explicit `CallbackPath` default to `/signin-oidc-{id}`. No two enabled providers may share a path.
- **Sign-out callbacks**: Derived as `/signout-callback-oidc-{id}`. No endpoint serves `/signout-oidc-{id}` (the API returns `404` without ending any session, and nginx in the admin image routes it to the SPA) — do not register a front-channel logout URL with your provider.
- **Account picker**: `Prompt` defaults to `select_account`; see [Chapter 4](04-configuration.md) for other values or omitting `prompt`.

### Button icons

`Icon` takes a token name, **never a URL**. The admin UI maps tokens to inline SVG components in `frontend/src/lib/ssoIcons.ts` (`microsoft` and `google` are built-in, matched case-insensitively; empty or unknown tokens display a generic key icon). To add a custom brand icon in a fork, add a lowercase entry to the `ICONS` table in that file, set the provider's `Icon` to that key, and rebuild the admin SPA.

### Provider setup

- **Microsoft Entra**: Use the single-tenant authority `https://login.microsoftonline.com/<tenant-id>/v2.0` and set `AllowedTenantId` to the same tenant id. In the app registration, add a Web redirect URI combining your admin origin with the callback path (`https://cms.example.com/signin-oidc` for the shipped `microsoft` entry, or `/signin-oidc-<id>` for custom ids/paths).
- **Google**: Create a Web application OAuth client in the Google Cloud console with `https://cms.example.com/signin-oidc-google` as an authorized redirect URI. Set `Authority` to `https://accounts.google.com`, supply `ClientSecret` via environment variables or user-secrets, leave `AllowedTenantId` blank, and keep `RequireEmailVerified` enabled. **Set `AllowedEmailDomains` to your company domain before enabling Google** so arbitrary Google accounts cannot sign in and receive a roleless local account (an empty list fails startup; see the security warning below).
- **Other OpenID Connect providers**: Add an entry with any `[a-z0-9-]` id, configure `Authority`, `ClientId`, `ClientSecret`, and `DisplayName`, and register `https://cms.example.com/signin-oidc-<id>`. Because accounts link by email, enable `RequireEmailVerified` or pin `AllowedEmailDomains` if the provider can issue tokens with unverified emails — otherwise someone controlling a matching unverified address can take over an existing account (leaving all three guards off logs a startup warning; see the security warning below).

### Redirect URIs and reverse proxies

Register the origin users open the admin at plus the provider's callback path (for example, `https://cms.example.com/signin-oidc-google`, or `http://localhost:8080/signin-oidc-google` in Docker Compose). Plain `http` redirect URIs work only on `localhost` — Entra rejects non-localhost `http` URIs and OIDC correlation cookies carry `Secure` — so all other origins require `https`. Register `/signout-callback-oidc-{id}` the same way if used.

- **Local development (`pnpm dev`)**: Register `http://localhost:5173/signin-oidc` (Entra), `http://localhost:5173/signin-oidc-google` (Google), and `http://localhost:5173/signout-callback-oidc-{id}` if needed. Vite forwards these paths while preserving the browser `Host`; open `http://localhost:5173`, not `http://127.0.0.1:5173`, so the generated URI matches.
- **Proxy forwarding**: Both the admin image's nginx and Vite forward `/signin-oidc-{id}` and `/signout-callback-oidc-{id}` alongside `/api/`. A custom `CallbackPath` under `/api/` (such as `/api/signin-oidc-acme`) works automatically; any other custom path requires an extra `location` block in `frontend/nginx/default.conf.template` or in your own proxy.
- **Public HTTPS and `ForwardedHeaders`** (the API builds redirect URIs from incoming scheme and host):
  - **Front proxy header**: When TLS terminates in front of the admin container, configure the front proxy to **overwrite** (not append) `X-Forwarded-Proto: https` (nginx forwards an incoming header unchanged and falls back to its own scheme only when absent).
  - **API trusted proxy scope**: Enable `ForwardedHeaders` on the API trusting only the nginx container's IP or a dedicated network—never trust a whole shared Docker subnet or publish the API port (see [Chapter 20](20-deployment.md)), or the API will either ignore the header or trust forged values.

### Identity resolution and security guards

Requested scopes come from the provider's `Scopes` setting (defaulting to `openid`, `email`, and `profile`; blank or empty arrays fall back to this default). Claims read are `email` (falling back to the long email claim URI, then `preferred_username`), `name` (with long-form fallback), `iss`, `tid`, and `email_verified`. `email_verified` applies only to the `email` claim; an address read from `preferred_username` is never treated as verified.

A validated external identity never signs in directly: it is resolved into a local user and exchanged for the same local session cookie that password login issues. Resolution checks the following in order, failing immediately if any check fails:

1. **Tenant match**: Matches `AllowedTenantId` case-insensitively (blank skips the check; leaving a placeholder on an enabled provider fails startup).
2. **Email verification**: When `RequireEmailVerified` is enabled (off by default), a missing or unparseable claim—or an email taken only from `preferred_username`—counts as unverified.
3. **Usable email**: Required unconditionally as the sole matching key.
4. **Allowed domain**: When `AllowedEmailDomains` is non-empty, the email domain must match (empty means unrestricted).
5. **Active local account**: A matched deactivated account is never reactivated by external sign-in.
6. **Super-admin external sign-in guard**: If the matched existing account is a super-admin, sign-in is rejected (`external_login_SuperAdminNotAllowed`) unless that provider sets `AllowSuperAdminSignIn = true`.

Account lookup is case-insensitive, followed by a strict character-for-character comparison after trimming and lowercasing both emails; a mismatch fails with `external_login_AccountMismatch` without linking or creating an account. When no local user matches, **just-in-time (JIT) provisioning** creates an active local account with **no roles** (holding only the `public` grant floor — see [Chapter 17](17-roles-and-permissions.md)) and no local password (`400` `NO_LOCAL_PASSWORD` on password change).

::: warning Caution: Scope of the super-admin external sign-in guard
- **Checked at sign-in only**: Already-issued sessions remain valid until they expire or are revoked, and an account compromised through external sign-in while it was not a super-admin is not covered if it is promoted later.
- **External-only super-admins**: A super-admin account with no local password that relies on OIDC must have `Oidc__Providers__<id>__AllowSuperAdminSignIn=true` enabled on its provider (or have a local password set) in order to sign in.
:::

::: danger Security Warning: Email-based account linking and startup refusals
Linking accounts by email equality is a deliberate trade-off: without tenant or domain guards layered on top, someone presenting a matching email from an unrestricted provider could take over an existing password account. See the `Oidc` section of [Chapter 4](04-configuration.md) for production hardening.

Two unsafe configurations are refused outright at startup (single-tenant authorities and disabled providers are unaffected), and an unrestricted enabled provider logs a warning:
1. **Entra multi-tenant authority without guards**: An enabled provider whose `Authority` path contains `common`, `organizations`, `consumers`, or the consumers tenant GUID fails startup unless `AllowedTenantId` or `AllowedEmailDomains` is non-blank (error names both keys). Pinning a multi-tenant authority with `AllowedEmailDomains` alone starts with a warning naming the provider, because domain filtering does not bind the provider to a single tenant.
2. **Google without domain allowlist**: An enabled provider targeting `https://accounts.google.com` (any case, optional trailing slash) fails startup unless `AllowedEmailDomains` is non-empty (error names the key).
3. **Unrestricted enabled provider**: If an enabled provider has `RequireEmailVerified` off, `AllowedTenantId` unset, and `AllowedEmailDomains` empty, the host still starts but logs a warning.
:::

### Error codes and `returnUrl`

Failed external logins redirect to `/login?error=<code>`, where the admin login page shows a localized error and strips the query parameter. The redirect origin comes from the approved `returnUrl` (when CORS origins are configured), else an absolute `Oidc:ReturnUrlDefault`, else relative `/login`. Codes come from a fixed set and never expose exception details:

| Code | Cause |
|---|---|
| `external_login_failed` | Provider or callback failure |
| `external_login_denied` | User declined at the provider |
| `external_login_NoEmail` | Identity has no usable email |
| `external_login_EmailNotVerified` | Unverified email with `RequireEmailVerified` on |
| `external_login_DomainNotAllowed` | Email domain not in `AllowedEmailDomains` |
| `external_login_TenantNotAllowed` | Tenant does not match `AllowedTenantId` |
| `external_login_Inactive` | Matched local account is deactivated |
| `external_login_SuperAdminNotAllowed` | Provider disallows super-admin sign-in |
| `external_login_AccountMismatch` | Stored email spelling differs from identity |

For `external_login_SuperAdminNotAllowed`, the login page displays: "External sign-in is not enabled for this account. Use the password sign-in or contact an administrator." Any unlisted value — as well as `external_login_AccountMismatch`, which has no dedicated message in the admin UI — renders the generic error message.

`GET /api/auth/login/oidc/{provider}` accepts an optional `returnUrl`, honored only if it is a site-relative path or an absolute URL whose origin is listed in `Struo:Cors:AllowedOrigins`; otherwise it falls back to `Oidc:ReturnUrlDefault` (when the API base URL is on a different origin, the SPA sends its own full URL). Logout returns `204 No Content` and never redirects.

## What's next

With authentication covered, continue to [Chapter 17: Roles and Permissions](17-roles-and-permissions.md) to learn how RBAC grants are computed and enforced.
