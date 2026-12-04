# 12. REST API Conventions

Every REST endpoint shares a uniform response envelope, status-code mapping, error-code vocabulary, authentication model, and write contract. This chapter documents those conventions; see [Chapter 13: REST API Endpoint Reference](13-rest-endpoints.md) for the complete endpoint catalog.

## The response envelope

Every JSON response — success or failure — uses a consistent outer wrapper.

Success response:

```json
{ "success": true, "data": … }
```

Error response:

```json
{ "success": false, "error": { "code": "…", "message": "…", "details": …, "traceId": "…" } }
```

Optional properties appear only when relevant:

- **`meta`**: Present only on paginated list responses. Single-item reads, creates, and updates omit `meta` entirely (rather than sending `null`). When requested, `facets` and `aggregate` appear inside `meta` independently of each other.
- **`details`**: Present only in three cases:
  1. `VALIDATION` errors (model-binding or data-annotation failures).
  2. Three translation-related `BAD_USER_INPUT` errors (missing required translation, invalid translation value — wrong type, format violation, or exceeding `MaxLength` — and duplicate translation locale).
  3. File uploads exceeding the upload cap (`PAYLOAD_TOO_LARGE`, with one entry reporting the limit as `maxBytes`).
  Every other error code omits `details`.
- **`traceId`**: Included on every error response as a 32-character hexadecimal trace ID — the same id the server's request log and any error entry for that request record; the console and file sinks print it ahead of the message. Examples throughout this manual omit `traceId` for brevity.

### Consistency and default messages

All three response sources — standard controller results, framework-caught exceptions, and early rejections during validation or authorization (such as a missing CSRF header) — produce the exact same envelope shape:

- Responses already wrapped in the envelope pass through unchanged; paginated results gain `meta`; `201 Created` responses re-wrap the body while preserving the `Location` header; `204 No Content` responses always pass through with no body.
- Error responses without a custom controller message receive a status-based default: `400` (`Bad request.`), `401` (`Authentication required.`), `403` (`Forbidden.`), `404` (`Resource not found.`), `409` (`Conflict.`), and `An error occurred.` for all others. A controller-supplied message overrides the default.
- Unhandled exceptions and internal authentication failures are logged server-side and always return the fixed masked message `An internal error occurred.` to the client.

Here is a `201 Created` response with its full headers:

<!-- capture: ch12-create-tag-201 -->
```text
$ POST /api/items/tag
body:
{"name":"launch"}
HTTP/1.1 201 Created
Content-Type: application/json; charset=utf-8
Date: Mon, 23 Nov 2026 08:53:47 GMT
Server: Kestrel
Location: /api/items/tag/01a2079c-8257-72e8-8261-b4e0d17db394
Transfer-Encoding: chunked
X-Content-Type-Options: nosniff

{"success":true,"data":{"id":"01a2079c-8257-72e8-8261-b4e0d17db394","version":0,"name":"launch","createdAt":"2026-11-23T08:53:47.2237499Z","createdBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","updatedAt":"2026-11-23T08:53:47.2238284Z","updatedBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b"}}
HTTP_STATUS:201
```

Notice the relative `Location` header pointing at the created item, and that `id`, `version`, and `createdAt` are assigned server-side (example IDs are dataset-specific).

::: info Info: GraphQL does not use the REST envelope
`/graphql` is the sole exception and always returns native GraphQL responses (`data`/`errors`); see [Chapter 14: GraphQL API](14-graphql.md). Even requests blocked before reaching GraphQL (such as a missing CSRF header or authentication failure) keep this chapter's status, code, and message inside a GraphQL `errors` payload.
:::

## Status codes

Most reads and writes return `200 OK` with a JSON body, with these exceptions:

- **`201 Created`**: Used only on three endpoints — creating an item, creating a user, and uploading a file — each carrying a relative `Location` pointing to the created resource's read route.
- **`204 No Content`**: Used in six places — deleting an item, deleting a file, restoring a file, logging out, changing a password, and revoking an access token — always with an empty body.
- **Item vs. file restore**: Restoring a trashed item (`POST /api/items/{collection}/{id}/restore`) returns `200 OK` with the restored item body, whereas restoring a file returns `204 No Content`.

All other status codes map directly to the error codes below.

## Error codes

REST and GraphQL share a single error-code vocabulary with identical semantics across both protocols:

| Code | HTTP | When |
|---|---|---|
| `BAD_USER_INPUT` | 400 | Invalid query parameter or write payload |
| `VALIDATION` | 400 | Model-binding or data-annotation failure |
| `INVALID_VERSION` | 400 | Invalid or duplicate `version` on update/revert |
| `INVALID_CURRENT_PASSWORD` | 400 | Wrong current password on self-service change |
| `NO_LOCAL_PASSWORD` | 400 | External OIDC account has no local password |
| `UNAUTHORIZED` | 401 | Missing/invalid credentials; unauthenticated denial |
| `ACCOUNT_INACTIVE` | 401 | Password matches, but account is deactivated |
| `FORBIDDEN` | 403 | Authenticated but unauthorized; missing CSRF header |
| `NOT_FOUND` | 404 | Unknown collection, missing resource, or plain 404 |
| `CONFLICT` | 409 | Conflict other than version mismatch (see below) |
| `VERSION_CONFLICT` | 409 | Optimistic-concurrency `version` mismatch |
| `LAST_SUPER_ADMIN` | 409 | Write would leave no active super-admin account |
| `PAYLOAD_TOO_LARGE` | 413 | File upload or JSON body exceeds size cap |
| `TOO_MANY_REQUESTS` | 429 | Rate limit hit on login or password change |
| `INTERNAL_SERVER_ERROR` | 500 | Unclassified exception (message always masked) |
| `SESSION_REVOCATION_FAILED` | 500 | Revoking other sessions failed after write |
| `DATABASE_UNAVAILABLE` | 503 | Database cannot currently serve the request |
| `SEARCH_UNAVAILABLE` | 503 | Registered search provider failed to respond |
| `IMAGE_TRANSFORM_BUSY` | 503 | No image-transform slot freed before timeout |

### Notes on specific error codes

- **`CONFLICT` (including database deadlocks)**: Covers relation-blocked deletes, duplicate user emails, unique-key violations, and general 409s. When the database selects a request as a deadlock victim, it also returns `409` with the fixed message `The request lost a database deadlock.` (PostgreSQL `40P01`, MySQL/MariaDB `1213`, SQL Server `1205`, and MariaDB `1020`; lock wait timeouts are not included).
- **`LAST_SUPER_ADMIN`**: Prevents removing the last active account from a super-admin role via deactivation, deletion, or role removal (see [Chapter 17](17-roles-and-permissions.md)). Exposed as a dedicated `409` code so clients can display a clear explanation.
- **`TOO_MANY_REQUESTS`**: Written directly by three throttles bypassing the standard mapping: per-account login throttling, per-IP login throttling, and password-change throttling.
- **`DATABASE_UNAVAILABLE`**: Always returns `The database is temporarily unavailable.` (driver details are logged server-side at Warning) with a `Retry-After` header set to `Database:UnavailableRetryAfterSeconds` (default `5`); the API does not retry automatically:
  - Returned on all backends when a connection cannot be opened (server down, connection refused, connection limit reached, credentials refused), a connection drops mid-command, or the driver flags a transient error.
  - Commands hitting `Database:CommandTimeoutSeconds` return `503` on PostgreSQL and `500` on MySQL, MariaDB, and SQL Server (see [Chapter 20](20-deployment.md) for per-database details).
  - Missing tables/columns and database permission denials return `500`; unique-key violations and deadlocks return `409`.
- **`SESSION_REVOCATION_FAILED`**: Indicates the password change or user deletion itself **succeeded**, but revoking the user's remaining sessions failed (some old sessions may still be active). Uses HTTP `500` with its own distinct code and message.
- **`SEARCH_UNAVAILABLE`**: Always returns `Search is temporarily unavailable.`; provider details are logged at Warning (as is the `503` request log line).
- **`IMAGE_TRANSFORM_BUSY`**: Returned by `GET /api/files/{id}/content` when no transform slot becomes available within `Struo:Files:ImageTransform:QueueTimeoutSeconds`, with a matching `Retry-After` header (see [Chapter 15](15-files-and-media.md)).

`PAYLOAD_TOO_LARGE`, `SEARCH_UNAVAILABLE`, and `INTERNAL_SERVER_ERROR` do not occur under normal operation (only on oversized payloads, external search outages, or unhandled faults).

::: warning Caution: Retry safety on write deadlocks (`409`) and `503`
- **Deadlock inside the write transaction**: Nothing was written; retrying the request is safe.
- **Deadlock during post-commit work (e.g., a write interceptor's `AfterCommitAsync`)**: The write **already committed** — inspect state before retrying.
- **`503 DATABASE_UNAVAILABLE` on a write**: The connection may have dropped mid-commit, or post-commit interceptor work may have failed. Verify whether the write took effect before sending it again.
:::

### JSON body size

Every JSON endpoint (all JSON REST endpoints and `POST /graphql`) is capped at `Api:MaxJsonBodyBytes` (default 4 MB; see [Chapter 4](04-configuration.md)). Multipart file uploads are governed separately by `Struo:Files:MaxUploadBytes`.

| Failure case | HTTP | Error code and message |
|---|---|---|
| Exceeds `Api:MaxJsonBodyBytes` | `413` | `PAYLOAD_TOO_LARGE`: `Request body is too large.` |
| Stalled client times out reading | `408` | `BAD_USER_INPUT`: `The request body could not be read.` |
| Malformed framing or chunk size | `400` | `BAD_USER_INPUT`: `The request body could not be read.` |
| Complete body with invalid JSON | `400` | `VALIDATION` (parser details in `details`) |

- **Cutoff timing and hidden cap**: Requests with `Content-Length` over the cap are rejected before reading; chunked bodies abort once they cross the cap. JSON `413` responses omit the limit number (only multipart uploads exceeding `Struo:Files:MaxUploadBytes` report `maxBytes` inside `details`).
- **Transport errors and GraphQL format**: `408`/`400` unreadable-body failures log a Warning; `/graphql` returns the same HTTP status codes (`413`, `408`, or `400`) inside a GraphQL error payload (see [Chapter 14](14-graphql.md#error-shapes)).

### Custom error codes {#your-own-error-codes}

Forks can expose custom client-facing errors by subclassing `StruoDomainException` (in `Struo.Domain`) with an error code, HTTP status, and message:

```csharp
using Struo.Domain;

public sealed class QuotaExceededException(string message)
    : StruoDomainException("ACME_QUOTA_EXCEEDED", 429, message);
```

Throw it from any controller, minimal-API endpoint, or GraphQL resolver. REST responds with that status and the standard error envelope; GraphQL attaches the same code and message to the GraphQL error (resolver errors return HTTP `200`; pre-resolver failures are covered in [Chapter 14](14-graphql.md)). Follow three rules:

1. **Keep internal details out of `message`**: The text goes verbatim to clients — never include hostnames, internal IDs, or SQL.
2. **Status must be `400`–`499`**: Other status codes or blank error codes throw upon construction. Server faults are not domain errors (unhandled exceptions mask to `INTERNAL_SERVER_ERROR`). Reserve `401` strictly for lost sessions, as the admin UI logs the user out on any `401`.
3. **Prefix custom codes** (e.g., `ACME_`) so they cannot collide with built-in CMS codes like `NOT_FOUND` or `CONFLICT` (uniqueness is not enforced automatically).

## Validation error `details`

`details` appears on `VALIDATION` errors triggered by model binding or data annotations before an action runs. Each entry represents **one validation failure** (not one field — a field violating two rules produces two entries with the same `field`). When ASP.NET Core provides no message, it falls back to `Invalid value.`.

<!-- capture: ch12-users-validation-400 -->
```text
$ POST /api/users
body:
{"password":"whatever123"}
{
  "success": false,
  "error": {
    "code": "VALIDATION",
    "message": "One or more validation errors occurred.",
    "details": [
      {
        "field": "Email",
        "message": "The Email field is required."
      }
    ]
  }
}
HTTP_STATUS:400
```

Above, omitting required `Email` is caught before the action runs. By contrast, application-layer business rules return `BAD_USER_INPUT` without `details` (apart from the three translation errors below):

<!-- capture: ch12-users-short-password-400 -->
```text
$ POST /api/users
body:
{"email":"nobody@example.com","password":"short"}
{"success":false,"error":{"code":"BAD_USER_INPUT","message":"Password must be at least 8 characters."}}
HTTP_STATUS:400
```

### Translation errors and partial-update validation

The three translation errors — missing required translation, invalid translation value (wrong type, format violation, or exceeding `MaxLength`), and duplicate locale — return `400 BAD_USER_INPUT` with a `details` array where every entry carries a `locale` key (present exclusively on these three errors; exposed under `extensions.details` in GraphQL). See [Chapter 7](07-i18n.md#default-locale-and-write-rules) for full rules:

```json
{"success":false,"error":{"code":"BAD_USER_INPUT","message":"Required translation field 'title' is missing for locale 'zh-TW'.","details":[{"field":"title","message":"Required translation field 'title' is missing for locale 'zh-TW'.","locale":"zh-TW"}]}}
```

- **Partial updates and required fields**: An update may omit a required field (including a required list or map) to keep its existing value, but explicitly sending `null`, blank, `[]`, or `{}` still fails validation on the merged item. Creates have no existing row to merge and always require full values.
- **Translatable update validation order**: Required checks run per locale on the stored row merged with submitted fields. On update, field-level checks (such as length caps) run *before* the merged required check, so violating both reports the field-level error first (whereas create checks required fields first).
- **Parsing error messages**: Field-attributable errors read `Field 'weight' has an invalid value.`; unattributable parse failures fall back to `Request body could not be parsed.`; non-object top-level bodies fail immediately with `Request body must be a JSON object.`.

## Authentication: cookie or bearer

Callers authenticate via either a **session cookie** set by the login endpoint or a **bearer token** in `Authorization: Bearer <token>` (SSO and password rules are covered in the authentication chapter).

- **Endpoints not requiring sign-in** (reads, `/graphql`, `GET /api/files/{id}`, `/content`): Whenever `Authorization` starts with `Bearer `, the request uses bearer authentication exclusively. An invalid or malformed bearer token drops directly to anonymous rather than falling back to a session cookie — preventing a silent identity swap when a token fails. The cookie is inspected only when no `Bearer ` header is present.
- **Write endpoints requiring sign-in**: Accept either cookie or bearer; both are validated and merged into the caller's identity.

Issuing a token, reading with it, and revoking it immediately:

<!-- capture: ch12-token-flow -->
```text
$ POST /api/users/01a2079c-556b-7ef5-8f54-b890ea6ae21b/access-token
{"success":true,"data":{"token":"<token>"}}
HTTP_STATUS:200

$ GET /api/items/article?limit=1 (Authorization: Bearer <token>)
{"success":true,"data":[{"id":"01a2079c-7f48-70b5-918e-8342d5dfebc0","version":0,"status":"draft","publishedAt":null,"heroImageId":null,"regions":[],"audiences":[],"keywords":[],"attributes":null,"meta":{},"gallery":[],"faqs":[],"createdAt":"2026-11-23T08:53:46.440681Z","createdBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","updatedAt":"2026-11-23T08:53:46.440782Z","updatedBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","translations":{"en":{"title":"Draft piece","body":null,"seoTitle":null,"seoMetaDescription":null,"seoOgImageId":null,"seoOgImage":null}}}],"meta":{"total":3,"limit":1,"offset":0}}
HTTP_STATUS:200

$ DELETE /api/users/01a2079c-556b-7ef5-8f54-b890ea6ae21b/access-token

HTTP_STATUS:204

$ GET /api/items/article?limit=1 (Authorization: Bearer <revoked token>)
{"success":false,"error":{"code":"UNAUTHORIZED","message":"Read not permitted."}}
HTTP_STATUS:401
```

A token is revealed once upon issuance (only its hash is stored thereafter) and stops working immediately upon revocation.

## CSRF: `X-Struo-CSRF`

Every unsafe HTTP method (anything other than `GET`, `HEAD`, `OPTIONS`, or `TRACE`) authenticated by a **session cookie** must include an `X-Struo-CSRF` header. The server checks only for presence, ignoring the header's value.

- **Exemptions**: Requests carrying a bearer header or carrying no session cookie (such as login) are exempt. The bearer exemption is evaluated first, so requests sending both bearer and cookie remain exempt.
- **All unsafe paths covered**: Applies to every path, including `POST /api/items/{collection}/query` and `POST /graphql` (for both queries and mutations) — the check inspects the HTTP method, not whether the request mutates data.

Omitting the header returns `403`:

<!-- capture: ch12-query-no-csrf-403 -->
```text
$ POST /api/items/article/query (no CSRF header)
body:
{}
{"success":false,"error":{"code":"FORBIDDEN","message":"Missing required \u0027X-Struo-CSRF\u0027 header."}}
HTTP_STATUS:403
```

::: danger Security Warning: Do not relax CORS to untrusted origins
`X-Struo-CSRF` defends against CSRF by relying on browser rules: cross-site pages cannot attach custom headers to credentialed requests unless the server's CORS policy allows that origin. StruoCMS ships with CORS closed to unknown origins by default; relaxing CORS to untrusted origins undermines CSRF protection.
:::

## Optimistic concurrency: `version`

Collections deriving from `AuditableEntity` include an integer `version` column (collections implementing only `IAuditable` do not; see [Chapter 11](11-query-advanced.md)). Read and list responses return `version`; sending it back in an update compares against the current stored value and rejects mismatches:

<!-- capture: ch12-put-version-conflict-409 -->
```text
$ PUT /api/items/article/01a2079c-7ee6-749b-95b0-b8a92cfca896
body:
{"status":"published","version":0}
{"success":false,"error":{"code":"VERSION_CONFLICT","message":"The record was modified by someone else since you loaded it. Reload and try again."}}
HTTP_STATUS:409
```

::: tip Tip: Omitting `version` falls back to last-write-wins
Leaving `version` out of an update body (or passing JSON `null`) makes the server compare against the version it just read, overwriting concurrent edits. Clients requiring conflict protection should always send the `version` they loaded and handle `409 VERSION_CONFLICT` by reloading.
:::

Validation and edge-case rules for `version`:

- **Accepted formats**: Must be a 64-bit integer JSON literal (no fraction or exponent) or an integer string such as `"3"` (optional sign, no surrounding whitespace). Invalid values — `1.5`, `3.0`, `1e3`, `"abc"`, `" 3"`, `true`, objects, arrays, or out-of-64-bit numbers — fail the entire update with `400 INVALID_VERSION` without writing.
- **Case-insensitivity and duplicates**: Matched case-insensitively (`Version` and `VERSION` both map to `version`). Supplying it under two different casings returns `400 INVALID_VERSION`; repeating the exact same key name returns `400 BAD_USER_INPUT`.
- **Read-only column**: Ignored on collections without a `version` column, never read on create, and never directly assignable — it is strictly a concurrency precondition.
- **Reverts**: Reverting strips the snapshot's old `version` before applying so snapshots do not self-conflict (see [Chapter 9](09-revisions-and-trash.md)). To guard a revert against concurrent edits, pass `?version=` in the query string (absent means last-write-wins; empty, `abc`, `1.5`, `1e2`, `null`, out-of-64-bit, or repeated values fail with `400 INVALID_VERSION`).

## What a `POST`/`PUT` body can set

Creates and updates bind only declared writable fields and many-to-one foreign keys; all other keys are silently dropped without error — including `id`, `version`, read-only fields, and system-managed fields (even if also a many-to-one foreign key). Callers cannot choose an item's `id`. Read-only fields persist the class property's default on create and keep their stored value on update (see [Chapter 6](06-field-types.md)).

- **Partial `PUT` semantics**: Updates overwrite only keys actually present in the body (case-insensitively), covering own fields and many-to-one foreign keys, so omitted fields stay untouched.
- **Translations and many-to-many relations**: `translations` and many-to-many relations are read separately from the raw body and applied inside the same transaction.
- **`Json` fields**: Accept any valid raw JSON text.
- **Server-side `RichText` sanitization**: Non-translatable `RichText` fields are sanitized server-side before validation (translatable ones are sanitized per locale during sync); both `MaxLength` and storage operate on the sanitized HTML.
- **Dedicated upload endpoint for `file`**: Creating items via `POST /api/items/file` is always rejected (use the file upload endpoint in [Chapter 15](15-files-and-media.md)); reading, updating, and deleting `file` items follow standard item rules.

Common body errors:

<!-- capture: ch12-put-published-at-empty-400 -->
```text
{"success":false,"error":{"code":"BAD_USER_INPUT","message":"Field 'publishedAt' has an invalid value."}}
HTTP_STATUS:400
```

The error above results from `{"publishedAt":""}`. Non-object top-level bodies (e.g., `[]`) return `Request body must be a JSON object.`, and sending `{"name":null}` to a required field returns `Field 'name' is required.`. Calling generic create on `file` returns:

<!-- capture: ch12-post-file-collection-400 -->
```text
{"success":false,"error":{"code":"BAD_USER_INPUT","message":"Items cannot be created in collection 'file' through the generic items API."}}
HTTP_STATUS:400
```

### The many-to-many write shape

Bare IDs, payload-carrying objects, mixed-array deduplication (objects take precedence over bare IDs), and junction write grants are covered in [Chapter 8: Relations](08-relations.md). Here is a `PUT` combining a bare ID and a payload object:

<!-- capture: ch12-put-tags-mixed-200 -->
```text
$ PUT /api/items/article/01a2079c-7ee6-749b-95b0-b8a92cfca896
body:
{"tags":["01a2079c-7ed1-7d66-b800-7ed99f652340",{"id":"01a2079c-7eda-7db8-be61-b1683556f728","note":"editor pick"}]}
{"success":true,"data":{"id":"01a2079c-7ee6-749b-95b0-b8a92cfca896","version":2,"status":"published","publishedAt":"2026-03-01T00:00:00Z","heroImageId":null,"regions":[],"audiences":[],"keywords":[],"attributes":null,"meta":{},"gallery":[],"faqs":[],"createdAt":"2026-11-23T08:53:46.343476Z","createdBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","updatedAt":"2026-11-23T08:53:47.338987Z","updatedBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b"}}
HTTP_STATUS:200
```

`data` returns the updated item (`version` increments from 1 to 2): the first tag remains linked with its existing note `hero` untouched, while the second tag is newly linked with `note: "editor pick"`. Keys not declared as relation payload (including junction foreign keys and structural columns) are ignored.

Validation and permission rules for many-to-many writes:

**Payload field errors** name both the relation and target ID so multi-link forms can highlight the offending row:

<!-- capture: ch12-put-tag-note-too-long-400 -->
```text
{"success":false,"error":{"code":"BAD_USER_INPUT","message":"Relation 'tags', target '01a2079c-7eda-7db8-be61-b1683556f728': Field 'note' exceeds maximum length 200."}}
HTTP_STATUS:400
```

**Invalid element shapes or ID types** (sending an object to a relation without declared payload, or including booleans, arrays, `null`, non-integers, or wrong key types) produce a single generic message without pinpointing individual elements:

<!-- capture: ch12-put-tags-invalid-ids-400 -->
```text
{"success":false,"error":{"code":"BAD_USER_INPUT","message":"One or more ids in 'tags' are not valid."}}
HTTP_STATUS:400
```

Additional validation and permission checks:

- **Missing `id` in payload object**: Sending an object without an `id` key to a payload-bearing relation fails before binding payload fields with `Each object in '<relation>' must carry an 'id'.`.
- **Target read grant and existence**: Naming a relation on write requires a read grant on the target collection, checked before inspecting any IDs (see [Chapter 8](08-relations.md#what-a-link-write-requires)). Every target ID must exist, or the request fails with `One or more ids in '<relation>' do not exist in '<target>'.` — except on revert, which also accepts trashed targets because they may have been live when the snapshot was taken (see [Chapter 9](09-revisions-and-trash.md)).

## What's next

With shared conventions established, proceed to [Chapter 13: REST API Endpoint Reference](13-rest-endpoints.md) for the complete controller-by-controller route listing.
