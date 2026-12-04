# 13. REST API Endpoint Reference

This chapter lists every controller's endpoints, HTTP methods, permissions, and route-specific behaviors. See [Chapter 12: REST API Conventions](12-rest-conventions.md) for the shared response envelope, status codes, authentication, and CSRF rules.

## Permission legend and routing rules

The **Permission** column in the tables below uses five terms:

- **Anonymous**: No authentication or collection grant check.
- **Signed in**: Requires cookie or bearer authentication; no specific collection grant checked.
- **Read / Write / Delete**: Checks the caller's matching RBAC grant on the target collection. Write, delete, and restore actions additionally require authentication.
- **Super-admin**: Requires an authenticated super-admin regardless of delegated collection grants.
- **Write on `user`, or self**: Either a caller with write permission on `user` (a super-admin if targeting a super-admin account), or the user named in the path (self-service requires no admin privileges, but must prove the current password).

::: info Info: Route constraints and `?purge=` differences
- **Route constraints run first**: Item endpoints accept any `{id}` type, while all other endpoints constrain `{id}` to a GUID and revision `{n}` to an integer. A type mismatch fails routing altogether and returns a plain empty-body `404` outside the JSON error envelope. Collection names are case-insensitive.
- **`purge` parsing differs between items and files**: Item endpoints recognize only `?purge=true` (case-insensitive) and treat all other values as `false`. File endpoints bind `purge` as a strict boolean, so misspellings return `400 VALIDATION`.
:::

## Items (`api/items/{collection}`)

For full query semantics (filtering, sorting, projection, pagination, facets, and aggregates), see [Chapter 10](10-query-basics.md) and [Chapter 11](11-query-advanced.md).

| Method and path | Permission | Purpose |
|---|---|---|
| `GET api/items/{collection}` | Read | List items |
| `POST api/items/{collection}/query` | Read | List items via JSON body |
| `GET api/items/{collection}/{id}` | Read | Read a single item |
| `POST api/items/{collection}` | Write | Create a new item |
| `PUT api/items/{collection}/{id}` | Write | Update an item |
| `DELETE api/items/{collection}/{id}` | Delete | Trash or purge (per `?purge=`) |
| `POST api/items/{collection}/{id}/restore` | Delete | Restore from trash (`200` + item) |
| `GET api/items/{collection}/{id}/revisions` | Read | List revisions |
| `GET api/items/{collection}/{id}/revisions/{n}` | Read | Read one revision snapshot |
| `POST api/items/{collection}/{id}/revisions/{n}/revert` | Write | Revert to a given revision |

### Behavioral details

- **Write-only response shaping**: Create, update, restore, and revert return the full item only if the caller also holds a **read** grant on the collection. A caller with only write (or delete for restore) permission receives `{ id, version }` (or `{ id }` if the collection has no `version`), with the same status code and `Location` header.
- **Duplicate keys and `version`**: Repeating an identical top-level JSON key returns `400 BAD_USER_INPUT` on create and update. Keys differing only in casing are treated as distinct JSON properties; for a field named twice in different casings, the last value wins (and for relation keys, every spelling must pass the read check in [Chapter 8](08-relations.md#what-a-link-write-requires)). For `version` format and duplicate rules, see [Chapter 12](12-rest-conventions.md) (`400 INVALID_VERSION`).
- **Authorization boundaries**:
  - Non-default `deleted=` modes require a delete grant on both single-item and list reads (unknown collections always return `404`).
  - Writing or deleting a fork junction marked `AdminOnly` requires a super-admin (delegated grants do not apply).
  - Built-in `user`, `role`, `permission`, and `userRole` are ordinary collections: the two hidden junctions inherit `user`/`role` grants, and writes touching a super-admin account/role or the `public` role are restricted to super-admins (see [Chapter 17](17-roles-and-permissions.md)).
- **Non-creatable collections (`Creatable = false`)**: Both `file` and `user` reject `POST api/items/{collection}` with `400 BAD_USER_INPUT` before validating the body (so even a duplicate email returns `400`, not `409`; see [Chapter 5](05-collections.md#cmscollection-options)). Use `POST api/files` to upload files and `POST api/users` to create users with passwords; reads, updates, and deletes still use the generic item routes.
  - GraphQL's `createFile` and `createUser` mutations return the same code and message (`200`) when input passes schema validation, or an uncoded request-level error on unknown input fields (see [Chapter 14](14-graphql.md)).
- **Revisions and trash**: See [Chapter 9](09-revisions-and-trash.md) for full details. Listing revisions on a collection with revisions disabled returns an empty array (not `404`); unknown IDs or trashed items without delete permission return `404`.

Below is a trash (`204`) followed by a restore (`200` with the restored item; IDs are dataset-specific):

<!-- capture: ch13-trash-and-restore -->
```text
$ DELETE /api/items/article/01a2079c-7f48-70b5-918e-8342d5dfebc0

HTTP_STATUS:204

$ POST /api/items/article/01a2079c-7f48-70b5-918e-8342d5dfebc0/restore
{"success":true,"data":{"id":"01a2079c-7f48-70b5-918e-8342d5dfebc0","version":2,"status":"draft","publishedAt":null,"heroImageId":null,"regions":[],"audiences":[],"keywords":[],"attributes":null,"meta":{},"gallery":[],"faqs":[],"createdAt":"2026-11-23T08:53:46.440681Z","createdBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","updatedAt":"2026-11-23T08:53:46.440782Z","updatedBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b"}}
HTTP_STATUS:200
```

## Files (`api/files`)

| Method and path | Permission | Purpose |
|---|---|---|
| `POST api/files` | Write | Upload a file (`201`) |
| `GET api/files/{id}` | Anonymous | Read file metadata |
| `GET api/files/{id}/content` | Anonymous | Stream file bytes (with transforms) |
| `DELETE api/files/{id}` | Delete | Delete file (trashed by default) |
| `POST api/files/{id}/restore` | Delete | Restore from trash (`204`) |

- **Upload (`POST`)**: Returns `201` with `Location` pointing to the created file and body `{ id, fileName, contentType, size, width, height, status, folderId }`. Malformed multipart requests fail with `400 BAD_USER_INPUT` — `Missing 'file' part.` if the `file` part is absent, or `Invalid 'folderId'.` if `folderId` is not a valid GUID.
- **Content and transforms (`GET .../content`)**: Streams bytes directly by default, or issues a `302` redirect under presigned storage. Accepts `width`, `height`, `format`, `fit`, and `quality`; if image transformation fails, the endpoint falls back to returning the original file rather than failing the request (full rules in Chapter 15).
- **Delete and restore**: Require a `file` delete grant and return `204` or `404`.

::: warning Caution: Visibility of published vs. unpublished files
`GET api/files/{id}` and `/content` do not check `file` collection read grants:
- **Published files** are always readable by anyone — even if a fork revokes public read permission on `file`.
- **Unpublished files** are readable only by signed-in callers holding a `file` write grant; everyone else receives `404` (never `403`).
:::

## Users (`api/users`)

| Method and path | Permission | Purpose |
|---|---|---|
| `POST api/users` | Write on `user` | Create a user (`201`) |
| `PUT api/users/{id}/password` | Write on `user`, or self | Change password (self proves current) |
| `POST api/users/{id}/access-token` | Write on `user` | Issue access token (shown once) |
| `GET api/users/{id}/access-token` | Read on `user` | Read token issue/last-use times |
| `DELETE api/users/{id}/access-token` | Write on `user` | Revoke access token |
| `GET api/users/{id}/effective-permissions` | Read on `user` (note) | Preview permissions (`?roles=`) |

> Note: Passing `?roles=` to `effective-permissions` requires write permission on `user`.

- **Creating users (`POST`)**: Returns `201` with `Location: api/items/user/{id}` and body `{ id, email, name }`. Rejects blank emails, weak passwords, and duplicate emails (`409 CONFLICT`). Listing, updating, and deleting users use the generic `user` collection; calling `POST api/items/user` fails with `400` (`Items cannot be created in collection 'user' through the generic items API.`).
- **Permissions and super-admin protection**: Missing grants return `403` (`Write permission on the user collection is required.` or `Read permission …`). Non-super-admins cannot reset a super-admin's password or issue/revoke their token (`403 Only a super-admin can …`).
- **Changing passwords (`PUT .../password`)**: The only rate-limited endpoint besides login (partitioned by the caller's user ID). Succeeding revokes the user's other sessions and access token; if revocation fails, returns `SESSION_REVOCATION_FAILED` rather than silently succeeding because the password change itself already committed.
- **Access tokens (`.../access-token`)**: Issued tokens display once (only a hash is stored); revoking returns `204` or `404`.
- **Effective permissions (`GET .../effective-permissions`)**: Without `?roles=`, requires only read on `user`. With `?roles=`, previews an unsaved role combination and requires write on `user` (`403 Write permission on the user collection is required.` for read-only callers). Passing an empty `?roles=` previews the `public` role's baseline (distinct from omitting the parameter); malformed or nonexistent role IDs are rejected.

## Roles (`api/roles`)

| Method and path | Permission | Purpose |
|---|---|---|
| `GET api/roles/{id}/permissions` | Read on `role` | Read the role's current grants |
| `PUT api/roles/{id}/permissions` | Write on `role` | Replace all grants (optional `?version=`) |

- **Reading and replacing grants**: `GET` returns `{ collection, canRead, canWrite, canDelete }` sorted by collection name. Missing roles (including roles deleted mid-save) return `404`. `PUT` replaces the **entire set** rather than merging: rows with all three flags false are not stored and are omitted from the response; non-array bodies, duplicate collections, and unknown collections are rejected (collection casing is normalized).
- **Concurrency (`?version=`)**: `PUT` accepts an optional `version` query parameter matching the role's `version` from `GET api/items/role/{id}`. Mismatches return `409 VERSION_CONFLICT` with no changes; non-integers or duplicate parameters return `400 INVALID_VERSION`; omitting it overwrites unchecked. Every successful save increments the role's `version` and returns the new value in `meta.version` (leaving `updatedAt` and `updatedBy` unchanged).
- **Role protections**:
  - Missing grants return `403` (`Read/Write permission on the role collection is required.`). Changing grants on a super-admin role or the `public` role requires a super-admin (`403 Only a super-admin can change the grants of a super-admin role.` / `… of the public role.`).
  - Roles are created via `POST api/items/role` (which ignores `isSuperAdmin`). Nobody can delete the `public` role (`409 CONFLICT`).

## Login locks (`api/login-locks`)

| Method and path | Permission | Purpose |
|---|---|---|
| `POST api/login-locks/query` | Read on `user` | Query lock status (up to 100 emails) |
| `DELETE api/login-locks?email=…` | Write on `user` | Clear login lock (`204`) |

`POST` accepts `{ "emails": [...] }` (1 to 100 non-blank addresses, max 255 characters each; invalid input returns `400 BAD_USER_INPUT`) and returns one entry per address in the exact order sent (duplicates appear twice):

<!-- capture: ch13-login-locks-query -->
```text
$ POST /api/login-locks/query
body:
{"emails":["admin@admin.com","nobody@example.com"]}
{"success":true,"data":[{"email":"admin@admin.com","locked":false,"retryAfterSeconds":0,"clearable":true},{"email":"nobody@example.com","locked":false,"retryAfterSeconds":0,"clearable":true}]}
HTTP_STATUS:200
```

- **Response fields and lookup**:
  - `locked` is `true` when per-account login attempts for the current window are exhausted, with `retryAfterSeconds` showing the remaining seconds (`0` when unlocked). `clearable` is `false` for a super-admin target when the caller is not a super-admin, and `true` otherwise.
  - Emails are trimmed and lowercased like login, while echoed verbatim in the response. Reading never counts as an attempt, looks up all accounts in one query, and checks the throttle once per distinct address (there is no single-address `GET`).
- **Clearing a lock (`DELETE`)**:
  - Missing, blank, or >255-character `email` returns `400`; cookie-authenticated `DELETE` requires `X-Struo-CSRF`.
  - Responses do not reveal account existence—unknown emails return the same shape on query and `204` on `DELETE`. The sole exception is a non-super-admin attempting to clear a lock on a super-admin account (active or inactive), which returns `403` (`Only a super-admin can clear the lock on a super-admin account.`) without clearing the lock.
  - Each `DELETE` logs one `Information` line with caller and target user IDs (or notes no account exists); a refusal logs a `Warning` line. See [Chapter 16](16-authentication.md) and [Chapter 17](17-roles-and-permissions.md).

::: warning Caution: Emails in reverse-proxy access logs
`POST api/login-locks/query` keeps emails in the request body, out of URL logs. However, `DELETE api/login-locks?email=…` passes the email in the query string. Although the API itself never logs the email (it logs user IDs only), upstream reverse-proxy access logs will record the URL unless operators filter the `login-locks` path.
:::

## Languages (`api/languages`)

| Method and path | Permission | Purpose |
|---|---|---|
| `GET api/languages` | Signed in | List enabled languages |

Returns an array of `{ code, name, isDefault }`.

## Settings (`api/settings`)

| Method and path | Permission | Purpose |
|---|---|---|
| `PUT api/settings/branding` | Super-admin | Update brand name and logo |

Accepts `{ brandName, logoFileId? }` and returns `{ brandName, brandLogoUrl }`. Rejects blank or >100-character brand names and missing or unpublished logo files. There is no matching `GET` here—read settings back via `GET api/config`.

Saving clears the settings cache immediately on the instance handling the request so its next `GET api/config` reflects the change without waiting for the 30-second TTL (other replicas refresh once their 30-second TTL expires).

## Schema (`api/schema`)

| Method and path | Permission | Purpose |
|---|---|---|
| `GET api/schema` | Signed in | List full schema for all collections |
| `GET api/schema/{collection}` | Signed in | Read one collection schema (`404` if unknown) |

`Hidden` fields are excluded from both responses. Each collection includes a `creatable` flag (`false` when `[CmsCollection(Creatable = false)]` is set), which controls whether the admin UI displays a New button.

## Auth (`api/auth`)

| Method and path | Permission | Purpose |
|---|---|---|
| `POST api/auth/login` | Anonymous | Log in and set session cookie |
| `POST api/auth/logout` | Signed in | Log out (`204`) |
| `GET api/auth/me` | Signed in | Read current identity and permissions |
| `GET api/auth/login/oidc/{provider}` | Anonymous | Redirect to the OIDC provider |

- **Login (`POST api/auth/login`)**: Accepts `{ email, password }`, returning `200` with `{ id }` and a session cookie on success, or `401` on failure. Protected by two independent throttles: per-account (enabled by default, checked before verifying the password) and per-IP (disabled by default). Both return the same status, code, and message, differing only in `Retry-After`.
- **Logout (`POST api/auth/logout`)**: Calling `GET api/auth/me` immediately after logout returns `401` without waiting for cookie expiry.
- **OIDC redirect (`GET api/auth/login/oidc/{provider}`)**: Accepts a provider ID from `Oidc:Providers`, returning `404` if unknown/disabled or `302` to the provider when enabled. `?returnUrl=` is preserved only if it is a site-relative path or an absolute URL whose origin is listed in `Struo:Cors:AllowedOrigins`; otherwise `Oidc:ReturnUrlDefault` is used (OIDC callback details are in [Chapter 16](16-authentication.md)).

A login followed by `me`:

<!-- capture: ch13-login-and-me -->
```text
$ POST /api/auth/login
body:
{"email":"admin@admin.com","password":"<your-admin-password>"}
HTTP/1.1 200 OK
Content-Type: application/json; charset=utf-8
Date: Mon, 23 Nov 2026 08:53:47 GMT
Server: Kestrel
Cache-Control: no-cache,no-store
Expires: Thu, 01 Jan 1970 00:00:00 GMT
Pragma: no-cache
Set-Cookie: struo.session=…; path=/; samesite=lax; httponly
Transfer-Encoding: chunked
X-Content-Type-Options: nosniff

{"success":true,"data":{"id":"01a2079c-556b-7ef5-8f54-b890ea6ae21b"}}
HTTP_STATUS:200

$ GET /api/auth/me
{"success":true,"data":{"id":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","email":"admin@admin.com","name":"Administrator","isSuperAdmin":true,"permissions":{}}}
HTTP_STATUS:200
```

This capture comes from a host without `Secure` cookies required; when `Secure` is required, the cookie is named `__Host-struo.session` with the `secure` flag. For super-admins, `me` returns an empty `permissions` object because all grants are implied.

## Config (`api/config`)

| Method and path | Permission | Purpose |
|---|---|---|
| `GET api/config` | Anonymous | Read public settings (30s cache) |

- Returns `{ oidcProviders, brandName, brandLogoUrl, passwordMinLength }` (cached in memory per instance for 30 seconds). `oidcProviders` lists `{ id, displayName, icon }` in button order for enabled providers (`icon` is `null` if unset).
- **Immediate eviction on logo change**: Any committed change to the configured logo file (trashed, permanently deleted, restored, edited, or swapped) immediately evicts the cached config on the instance handling that request; the response falls back to the configuration default logo only when the file is not `published` or does not exist, keeping the anonymous login page free of broken URLs (other replicas refresh after the 30-second TTL).

## Ping (`api/ping`)

| Method and path | Permission | Purpose |
|---|---|---|
| `GET api/Ping` | Anonymous | Health probe (`{ status, service, utc }`) |

The route template `api/[controller]` yields `api/Ping`, matched case-insensitively (`api/ping` matches identically).

## GraphQL, OpenAPI and health checks

The host mounts several non-controller routes at startup:

| Route | Permission / gate | Purpose |
|---|---|---|
| `POST /graphql` | Queries anon; mutations signed in | GraphQL entry point |
| `GET /graphql?sdl` | `GraphQl:ExposeSchema` | Current SDL (Dev only by default) |
| `GET /health/live` | Anonymous | Plain-text liveness probe |
| `GET /health/ready` | Anonymous | Plain-text readiness probe |
| `GET /openapi/v1.json`, `/scalar` | `OpenApi:Enabled` | OpenAPI & Scalar (Dev only by default) |

::: info Info: Non-envelope routes and gating
`/health/live` and `/health/ready` return plain text (e.g., `Healthy`) outside the JSON envelope. See [Chapter 14: GraphQL API](14-graphql.md) for GraphQL, and [Chapter 3](03-getting-started.md) and [Chapter 4](04-configuration.md) for `OpenApi:Enabled` gating rules.
:::

## What's next

With all REST endpoints cataloged, [Chapter 14: GraphQL API](14-graphql.md) shows how the same query and write model is exposed over GraphQL.
