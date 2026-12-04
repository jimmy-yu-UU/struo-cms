# 17. Roles and Permissions

Once a caller is authenticated, this chapter explains what it can do on each collection, how effective permissions are calculated, and how roles are managed via the API and admin UI. See [Chapter 16: Authentication and SSO](16-authentication.md) for how callers prove their identity.

## The RBAC tables

The RBAC model rests on three primary collections: users, roles, and per-collection permission grants.

| Collection | Table | Contents |
|---|---|---|
| `user` | `struo_users` | Email, password hash, active flag, token hash, roles |
| `role` | `struo_roles` | Role name, `isSuperAdmin` flag, description |
| `permission` | `struo_permissions` | One row per role-collection grant |

- On `user`, both `password` and `accessToken` are declared `Hidden` and `ReadOnly`, so their hashes never appear in query projections and cannot be written directly by callers.
- A user's roles form a `TagSelect` many-to-many relation to `role`, backed by a fourth hidden junction table `userRole` (`struo_user_roles`) that is invisible to callers.
- Each `permission` row pairs a role with a collection and carries exactly three flags: `canRead`, `canWrite`, and `canDelete`. There is no fourth flag and no separate "read unpublished content" flag.
- `role.isSuperAdmin` is not a per-collection grant — it is a global short-circuit across the entire permission check chain.

## How effective permissions are computed

Because a single user can hold multiple roles simultaneously, effective permissions are recomputed on **every request**:

1. **Middleware execution**: `PermissionResolutionMiddleware` runs after authentication on every route except `/health` (so health probes still respond even when permission storage is unavailable). The request pipeline order is: authentication → authorization → CSRF → rate limiting → permission resolution → controller — so requests rejected with `429` never read role permissions.
2. **Unconditional `public` union**: The middleware always unions the caller's assigned roles with the `public` role's grants — whether the caller is anonymous, holds no roles, or holds several. This prevents signing in from reducing access compared to an anonymous visitor. The union query reads directly from the database, bypassing ordinary projections and permission gates.
3. **OR folding across roles**: `PermissionResolver.Resolve` folds grants per collection (case-insensitive collection names) using logical **OR**: if any held role sets a flag to `true`, the effective flag is `true`.
4. **Short-circuit and safe defaults**: If any held role has `isSuperAdmin = true`, all three flags short-circuit to `true` for every collection without consulting grant rows. Any collection with no matching grant row defaults to all three flags `false`.
5. **Per-request caching**: The resolved permissions are cached for the lifetime of the request and shared by the controller and all downstream checks.

## Read, write, and delete grants

The three flags map directly to the permission column in [Chapter 13: REST API Endpoint Reference](13-rest-endpoints.md):

- **`canRead`**: Listing, single-item `GET`, revision listing and reads, GraphQL reads, and list facets/aggregates. Viewing revision history of a trashed item also requires `canDelete` (see [Chapter 9](09-revisions-and-trash.md)).
- **`canWrite`**: Generic create, update, and revision revert, plus file upload.
- **`canDelete`**: Generic delete (trash or purge) and restore, plus file delete and restore.

Additional rules and exceptions:

- **Querying trash**: Requesting a non-default `deleted=` mode requires `canDelete`, not `canRead` (see [Chapter 9: Revisions and Soft Delete](09-revisions-and-trash.md)).
- **Unpublished files**: There is no separate "read unpublished" grant. Draft files are the one exception — reading a draft file requires both being signed in and holding `canWrite` on `file`; otherwise the API returns `404` (see [Chapter 15: Files, Media, and Image Transforms](15-files-and-media.md)).
- **Read grant on many-to-one foreign-key queries**: Filtering, sorting, or aggregating on a many-to-one foreign key requires `canRead` on the target collection, otherwise `403` (`Read not permitted on '<target>'.`); foreign keys that are also declared as visible fields or that target the same collection are exempt (see [Chapter 10](10-query-basics.md)).
- **Read grant on linked targets**: Creating or updating an item with a relation link also requires `canRead` on the linked target collection (see [Chapter 8](08-relations.md#what-a-link-write-requires)).
- **Write-only responses**: A write grant does not imply read. Without `canRead`, an item write response returns only `id` and `version`, in both REST ([Chapter 13](13-rest-endpoints.md)) and GraphQL ([Chapter 14](14-graphql.md)).

## `AdminOnly` collections

A collection can declare `[CmsCollection("Vault", AdminOnly = true)]` (see [Chapter 5: Defining Collections](05-collections.md)). None of the built-in collections (`user`, `role`, `permission`, `userRole`) declare it; they follow the standard rules in the next section.

`AdminOnly` restricts **writes only**: create, update, delete, restore, and revert on the generic CRUD path require the caller to be a super-admin, regardless of any `canWrite` or `canDelete` grants. Reads are unaffected and follow ordinary `canRead`.

Every write checks ordinary collection grants first, followed immediately by the super-admin check:

- Missing write grant: `Write not permitted.` (create, update, revert).
- Missing delete grant: `Delete not permitted.` (delete, restore).
- Holds the collection grant, but is not a super-admin: `Writes to '{collection}' require a super-admin.`.

## Users and roles are ordinary collections

`user` and `role` each have a row in the permission matrix and can be granted read, write, or delete to ordinary roles. `permission` and `userRole` are hidden junctions with no grants or matrix rows of their own: they inherit the grants of their owning collection (`read` follows `read`; both `write` and `delete` follow `write`). Any grant stored directly under `permission` or `userRole` is ignored.

Identity administration grants map as follows:

| Action | Required grant |
|---|---|
| Assign roles to a user (Roles field or `userRole`) | Write on `user` + read on `role` |
| Change role permissions (endpoint or `permission`) | Write on `role` |
| Create users, reset passwords, manage tokens | Write on `user` |
| View token status or effective permissions | Read on `user` |
| Delete a user or role | `canDelete` on that collection |
| Change your own password | None |

User creation uses `POST /api/users` and bulk permission updates use `PUT /api/roles/{id}/permissions`. When writing `permission` rows through the generic items API, the collection name must be a known collection (otherwise `400`) and is saved in its canonical casing; if the caller is not allowed to modify the target role, `403` is returned first.

### The super-admin role

- **`isSuperAdmin` is always read-only**: Super-admin is a system role, and `role.isSuperAdmin` is read-only for every caller, super-admins included — requests containing it are accepted and the field is silently ignored like any read-only field.
- **Origin and scope**: The seeded `admin` role is a super-admin role; roles created via the API never are, so becoming a super-admin means joining an existing super-admin role. Any role carrying the flag from any migration or seed retains it and is treated identically.
- **External SSO blocked by default**: Existing super-admin accounts cannot sign in via external OIDC providers unless that provider explicitly sets `AllowSuperAdminSignIn = true` (see [Chapter 16](16-authentication.md)).

### Operations restricted to super-admins

A caller who is not a super-admin — even with grants on `user` or `role` — receives `403` `FORBIDDEN` (with a message starting `Only a super-admin can`) when targeting a super-admin account (a member of any super-admin role), a super-admin role, or the `public` role:

- Updating, deactivating, deleting, restoring, or reverting a super-admin account.
- Resetting its password, issuing or revoking its access token, or clearing its login lock.
- Updating, restoring, or reverting a super-admin role or the `public` role, or writing permission grants for either.
- Adding or removing membership in a super-admin role via any path (Roles field, `userRole` row, or GraphQL).
- Creating a role named `public` or renaming a role to `public` (ignoring case and surrounding whitespace), which would hijack the universal permission floor.

Reads remain ordinary: read on `user` still allows inspecting a super-admin account's token status and effective permissions.

### Invariants enforced for every caller

Two invariants live in the shared application layer covering item endpoints, `users`/`roles` controllers, and GraphQL — applying to super-admins as well:

1. **System roles cannot be deleted**: Neither a super-admin role nor the seeded `public` role (located by name, just like the permission floor) can be trashed or purged by anyone, returning `409` `CONFLICT` (`A super-admin role cannot be deleted.` or `The public role cannot be deleted.`). Non-super-admins hit the `403` check first.
2. **At least one active super-admin must remain**: Removing the last active account from a super-admin role, deactivating it, or deleting it fails with `409` `LAST_SUPER_ADMIN` (`At least one active account must remain in a super-admin role.`) and writes nothing. GraphQL returns the same code in `extensions.code` with HTTP status `200` (see [Chapter 14](14-graphql.md#error-shapes)).

::: details Advanced details: Transactional locking, concurrency, and anti-bypass checks
- **In-transaction re-check**: When a non-super-admin writes a user, the application layer verifies the post-write state inside the transaction and rolls back with `403` if super-admin membership changed, regardless of request body shape.
- **Row-level locking**: Membership checks and the last-active-super-admin count run inside the transaction after locking the super-admin role rows, reading the latest state so two super-admins deactivating each other simultaneously cannot both succeed.
- **Duplicate JSON properties rejected**: Request bodies that specify the same top-level property twice on item create or update are rejected with `400` `BAD_USER_INPUT` (see [Chapter 13](13-rest-endpoints.md)), preventing different parsing stages from reading different values to bypass authorization checks.
:::

::: danger Security Warning: What write grants on `user` or `role` delegate
A caller with write on `user` and read on `role` can assign any ordinary role to any ordinary account. A caller with write on `role` can grant any ordinary role any permission — including write on `user` and `role`. Assign these grants only to trusted administrators. Super-admin roles and their members remain out of reach.
:::

## Public read

The core seed migration `SeedCoreData` creates the `admin` and `public` roles on the first `migrate` (or `MigrateOnStartup`) and adds the bootstrap administrator to `admin` when configured.

`Rbac:PublicReadCollections` defines the initial collections granted `canRead = true` on `public`. This key is applied **once** during the seed migration; changing it and restarting or re-running `migrate` has no retroactive effect on an existing database (see [Chapter 4: Configuration Reference](04-configuration.md)).

::: info Info: `public` write grants
Even if an administrator grants `public` write access on a collection, that grant applies **only to signed-in callers** — every GraphQL mutation and REST write endpoint rejects anonymous requests.
:::

## `Hidden` fields and permissions

Field-level `Hidden` (see [Chapter 6: Field Types and Editors](06-field-types.md)) is separate from collection-level `AdminOnly`. A `Hidden` field is **excluded from the query DSL allowlist** completely: beyond being omitted from projections, attempting to `filter` or `sort` on it is rejected as an unknown field, and the core-computed list of searchable fields (used by built-in search and passed as a hint to external search providers) excludes it too. Without this exclusion, an attacker could infer hidden values character by character using filters combined with pagination's `meta.total`.

::: danger Security Warning: `Hidden` is not a write guard
REST write-path field merging **does not check `Hidden`**. Only the system-field and `ReadOnly` check prevents callers from writing values (which is why built-in `password` and `accessToken` set both `Hidden` and `ReadOnly`).

To protect a sensitive field on your own collection, **pair `Hidden` with `ReadOnly`**. With `Hidden` alone, a caller who knows the field name can still write values over REST (even though reads are blocked); adding `ReadOnly` causes submitted values to be silently discarded instead of written.
:::

## What a permission failure looks like

Permission failures return only two HTTP status codes: `401` when the request is unauthenticated, and `403` when authenticated but missing the required grant, using the standard error envelope from [Chapter 12: REST API Conventions](12-rest-conventions.md).

Here is `editor@example.com` (whose role grants only read on `article`) attempting to update an article:

<!-- capture: ch17-put-article-editor-403 -->
```text
$ PUT /api/items/article/01a2079c-7ee6-749b-95b0-b8a92cfca896
body:
{"status":"draft"}
{"success":false,"error":{"code":"FORBIDDEN","message":"Write not permitted."}}
HTTP_STATUS:403
pretty:
{
  "success": false,
  "error": {
    "code": "FORBIDDEN",
    "message": "Write not permitted."
  }
}
```

The error examples in this manual omit `traceId`, which every error response includes; see [Chapter 12](12-rest-conventions.md#the-response-envelope).

The same caller reading a collection it has no grant on (such as `tag`) also receives `403` (`Read not permitted.`), whereas sending the same request anonymously returns `401` — distinguishing whether this specific request passed authentication.

## Previewing effective permissions

Before saving role changes, the admin user form calls `GET /api/users/{id}/effective-permissions` to preview what permissions a role selection will grant. It executes the exact same two-stage resolution (`public` union + OR fold) as real requests.

- **Permissions**:
  - Without `?roles=` (previewing stored roles): requires read on `user` (otherwise `403` `FORBIDDEN`, `Read permission on the user collection is required.`).
  - With `?roles=` (previewing an unsaved role selection): requires write on `user` (otherwise `403`, `Write permission on the user collection is required.`).
- **`roles=` parameter behavior**:
  - Omitted: evaluates the roles currently stored on the user.
  - Present but empty (`?roles=`): evaluates an empty hypothetical role set (still unioned with `public`). The endpoint inspects the raw query string to distinguish omitted from empty.
  - One or more role ids: evaluates that hypothetical role set (still unioned with `public`).
- **Error responses**:
  - Missing user id: `404` `User not found.` (checked before resolving roles).
  - Unknown role id: `400` `Unknown role ids: …`; invalid GUID syntax: `400` `Malformed role id: {value}`.
- **Response shape**: Super-admins always return `isSuperAdmin: true` with an empty `permissions: {}` object (matching `GET /api/auth/me`). Non-super-admins list only collections with at least one `true` flag.

Below is `editor@example.com` queried first for stored roles, then with a hypothetical super-admin role swapped in:

<!-- capture: ch17-effective-permissions -->
```text
$ GET /api/users/01a2079c-80bd-75ec-8985-2edb2034f245/effective-permissions
{"success":true,"data":{"isSuperAdmin":false,"permissions":{"article":{"read":true,"write":false,"delete":false}}}}
HTTP_STATUS:200
pretty:
{
  "success": true,
  "data": {
    "isSuperAdmin": false,
    "permissions": {
      "article": {
        "read": true,
        "write": false,
        "delete": false
      }
    }
  }
}

$ GET /api/users/01a2079c-80bd-75ec-8985-2edb2034f245/effective-permissions?roles=01a2079c-5569-7f33-a314-67717a393680
{"success":true,"data":{"isSuperAdmin":true,"permissions":{}}}
HTTP_STATUS:200
pretty:
{
  "success": true,
  "data": {
    "isSuperAdmin": true,
    "permissions": {}
  }
}
```

Swapping in a role carrying `isSuperAdmin` switches the preview straight to the super-admin shape without modifying the user's stored roles.

## Managing roles in the admin UI

The admin UI hides the `permission` and `userRole` junctions and provides a **role permission matrix** instead:

- **Viewing and editing**: Read on `role` displays the matrix; write on `role` allows toggling `canRead`, `canWrite`, and `canDelete` per collection and saving the entire grant set at once. On the user form, the effective-permissions preview panel updates live as roles are selected (callers without read on `role` do not see the Roles selector and see effective permissions for the user's stored roles instead).
- **Optimistic concurrency**: The role form and permission matrix share the role's `version`, incrementing it on any save. If another user saved the role in between, the UI displays its standard conflict notice; **Reload latest** refreshes fields and grants while discarding unsaved ticks, whereas saving again overwrites with the current screen state.
- **UI guards**:
  - **For non-super-admins**: Forms and actions (Delete, password reset, access tokens) on super-admin accounts/roles and the `public` role are disabled with an explanation, and the Roles selector excludes super-admin roles.
  - **For everyone**: The **Super Admin** checkbox is read-only, Delete is disabled on super-admin roles and `public`, and a super-admin role's matrix displays read-only full access.

Saving role permissions calls `PUT /api/roles/{id}/permissions`, performing an atomic full overwrite in one transaction (see [Chapter 13](13-rest-endpoints.md)). Rows where all three flags are `false` are not stored (effectively removing the grant), and changes take effect immediately on the next request with no restart required. Rejection cases:

- Non-array JSON body: `400`
- Unknown role id: `404`
- Duplicate collection entries: `400`, `Duplicate collection entries: …`
- Blank or unknown collection name: `400`, `Unknown collections: …`
- `version` query parameter mismatch: `409`, `VERSION_CONFLICT`
- Non-integer or duplicate `version`: `400`, `INVALID_VERSION`

## What's next

With roles and permissions covered, proceed to [Chapter 18: Extension Points](18-extension-points.md) to explore the backend seams the framework exposes for forks to customize.
