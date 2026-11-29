# 17. Roles and Permissions

Once a caller is authenticated, this chapter covers what it can do on a given collection, how the
system computes that answer, and where to change it.
[Chapter 16: Authentication and SSO](16-authentication.md) covers how a caller proves who it is.

## The RBAC tables

The RBAC data model rests on three collections: the users themselves, roles, and per-collection
grants.

| Collection | Table | Content |
|---|---|---|
| `user` | `struo_users` | Email, password hash, active flag, access-token hash, roles |
| `role` | `struo_roles` | Role name, `isSuperAdmin` flag, description |
| `permission` | `struo_permissions` | One row per role-collection grant |

On `user`, `password` and `accessToken` are both `Hidden` and `ReadOnly` at once, so the password
and token hashes never appear in an ordinary query result and can't be written directly by a caller.

A user's roles are a `TagSelect` many-to-many relation to `role` — on the admin form, that means
ticking role names. The junction between user and role is a fourth table, `userRole` (table
`struo_user_roles`), which no caller ever sees.

A `permission` row names a role and a collection, and carries exactly three grant flags:
`canRead`, `canWrite`, `canDelete`. There's no fourth flag, and no separately stored "can read
unpublished content" flag. The role itself carries its own `isSuperAdmin`, which isn't a
per-collection grant at all — it's a short-circuit for the whole check chain.

## How effective permissions are computed

A single request can involve several roles at once, so the permission actually applied isn't a
lookup against one role — it's recomputed on every request.

`PermissionResolutionMiddleware` runs this resolution after authentication on every request except those
under `/health`, so the health probes keep answering when the permission data cannot be read. It first unions the
caller's held roles with the `public` role's grants. `public`'s grants are always added in, whether
the caller is anonymous, holds no role, or already holds several — not only as a floor that applies
when the role set happens to be empty.

Skipping that union would let a signed-in user end up reading less than an anonymous visitor:
if `public` opens read on some collection and none of the user's own roles repeat that grant,
signing in becomes a regression. This union query reads the data directly, bypassing the ordinary
projection and permission check, because the query that computes the permission threshold can't
itself be blocked by that same threshold.

The union is then handed to `PermissionResolver.Resolve` to fold down. On a given collection, each
of `canRead`, `canWrite`, and `canDelete` folds to true if any held role sets it — this is an OR
across roles, not an AND. Collection names are compared case-insensitively.

A role carrying `isSuperAdmin` short-circuits straight to all three flags true for every
collection, without consulting any grant row at all. A collection with no grant row is treated as
all three flags false — a safe default, not an oversight.

The folded result is cached for the rest of this request: the controller and every later
permission check reads that same value, never recomputing it. The pipeline order is
authentication, authorization, CSRF, permission resolution, rate limiting, controller, so
permission resolution always sees an identity that has already passed authentication.

## Read, write, delete

What each of the three flags actually guards lines up with the permission column on each row of
[Chapter 13: REST API Endpoint Reference](13-rest-endpoints.md):

- `canRead` guards every kind of read on the collection: listing, a single `GET`, listing and
  reading a single revision, GraphQL reads, and the facets and aggregates returned with a list.
- `canWrite` guards create, update, and revert on the generic path, and also guards file upload.
- `canDelete` guards delete (trash or purge) and restore on the generic path, and also guards
  file delete and restore.

Requesting `deleted=` in a non-default mode needs the delete grant, not the read grant. Why this
check is deliberately stricter, and the full set of accepted spellings and messages, are in
[Chapter 9: Revisions and Soft Delete](09-revisions-and-trash.md).

There's no separate "read unpublished content" flag. Files are the one exception: an unpublished
file is only readable when both conditions hold — the caller is signed in, and it holds a write
grant on `file`. Every other case is `404`; the details are in
[Chapter 15: Files, Media and Image Transforms](15-files-and-media.md).

## `AdminOnly` collections

`AdminOnly` is an attribute a collection can declare; what it declares, and how to set it on a
collection of your own, are in [Chapter 5: Defining Collections](05-collections.md). None of the
framework's built-in collections declares it: `user`, `role`, `permission` and `userRole` are ordinary
collections, governed as described in the next section.

`AdminOnly` governs writes only: create, update, delete, restore from the trash, and revert to a
revision on the generic CRUD path all require the caller to be a super-admin, whatever the
collection's own grants say. Even a role granted `canWrite` is blocked here unless the caller is a
super-admin. Reads are unaffected and follow the ordinary `canRead` check.

Every write point runs the ordinary collection permission check first, with the super-admin check
right after it. Create, update, and revert check the write grant and fail with
`Write not permitted.`; delete and restore check the delete grant and fail with
`Delete not permitted.`. A create or an update that names a link also needs a read grant on the
link's target ([Chapter 8](08-relations.md#what-a-link-write-requires)). A write grant is not a
read grant: without one, the response of an item write carries only the id and the version, over
REST ([Chapter 13](13-rest-endpoints.md)) and GraphQL ([Chapter 14](14-graphql.md)) alike.

A caller with no grant at all on the collection sees one of those two ordinary messages. Only a
caller that already holds the relevant grant, but isn't a super-admin, sees the dedicated message
`Writes to '{collection}' require a super-admin.` — so that message appears only for someone who
would otherwise be allowed to write.

## Users and roles are ordinary collections

`user` and `role` have a row in the permission matrix like any other collection, so a role can be given
read, write or delete on them. `permission` and `userRole` are hidden junctions. They carry no grant of
their own and have no matrix row: each answers with the grant of the collection that owns it, read
following read, and write and delete both following write. A grant stored for either name is ignored.

That makes two grants govern the whole area:

- Assigning roles to a user, through the Roles field on the user form or through `userRole` rows, is a
  write on `user`, and needs read on `role`.
- Changing a role's permission grants, through `PUT /api/roles/{id}/permissions` or `permission` rows,
  is a write on `role`.

Deleting a user or a role still needs `canDelete` on that collection. Creating a user through
`POST /api/users`, resetting another user's password and issuing or revoking an access token need write
on `user`; reading a user's token state and its effective permissions needs read on `user`. Changing
your own password is unchanged.

### The super-admin role

Super-admin is a system role. The `isSuperAdmin` field of `role` is read-only: no caller, a super-admin
included, can set or clear it through the API. A request that carries it is accepted and the field is
ignored, as for any read-only field. The seeded `admin` role is the super-admin role; a role created
through the API never is one, and becoming a super-admin means joining a role that already is. A role
that carries the flag keeps it and is treated the same, whichever migration or seed set it.

### What only a super-admin can do

A caller who is not a super-admin, even with the grant, gets `403` `FORBIDDEN` with a message that
begins `Only a super-admin can` when the target is a super-admin account (a member of any super-admin
role), a super-admin role, or the `public` role. The refused operations are:

- updating, deactivating, deleting, restoring or reverting a super-admin account;
- resetting its password, issuing or revoking its access token, and clearing its login lock;
- updating, restoring or reverting a super-admin role or the `public` role, and writing the permission
  grants of either;
- adding a membership of a super-admin role, or removing one, by any path: the Roles field, a
  `userRole` row, GraphQL;
- creating a role named `public`, or renaming a role to that name, whatever its capitalization and
  surrounding spaces: a role with that name would become the permission floor every caller holds.

Reading stays ordinary: read on `user` shows a super-admin account's token state and effective
permissions. A super-admin passes all of these checks.

### Two rules for every caller

A super-admin role cannot be deleted, softly or permanently, by anyone: `409` `CONFLICT`, `A super-admin
role cannot be deleted.` The same holds for the seeded `public` role, every caller's permission floor: `409`
`CONFLICT`, `The public role cannot be deleted.` A caller who is not a super-admin is refused first, with
the `403` above. The `public` role is found by its name, the way the permission floor finds it.

At least one active account must stay in a super-admin role. Removing the last one from the role,
deactivating it, or deleting it answers `409` `LAST_SUPER_ADMIN`, `At least one active account must
remain in a super-admin role.`, and nothing is written. GraphQL carries the same code in
`extensions.code`, with HTTP status `200` (see [Chapter 14](14-graphql.md#error-shapes)).

Both rules sit in the application layer that every write path shares, so the item endpoints, the
`users` and `roles` controllers and GraphQL all apply them, and each path is covered by a test.

The same layer re-checks the outcome inside the write transaction: when a caller who is not a super-admin
writes a user, the write is rolled back with `403` if it changed whether that user belongs to a super-admin
role, whatever shape the body had. Everything these rules read about membership is read inside that
transaction, after the super-admin role rows are locked, and the last-member count is a locking read of the
latest rows; two super-admins who deactivate each other at the same moment therefore cannot both pass it.
A body that names the same top-level property twice is refused on item create and update (`400`
`BAD_USER_INPUT`), as [Chapter 13](13-rest-endpoints.md) says.

### What a grant on `user` or `role` delegates

The holder of write on `user` and read on `role` can assign any ordinary role to any ordinary
account, and the holder of write on `role` can give any ordinary role any grant, including write on
`user` and `role`. Hand these grants only to people trusted to that extent; a super-admin role and
its members stay out of reach.

## Public read

The core seed migration `SeedCoreData` creates the `admin` and `public` roles on the first `migrate`
(or `MigrateOnStartup`); when a bootstrap admin is configured, it is added to `admin`. `public`'s
grants are every caller's floor — how they're unioned in is covered above under "How effective
permissions are computed". What `public` is granted to read is decided by the
`Rbac:PublicReadCollections` configuration key.

Each collection name in that list becomes one `canRead = true` grant row on `public`. This key
applies once, when the seed migration runs; changing it and restarting, or running `migrate` again,
has no retroactive effect on an existing database. The key name and this limit are in
[Chapter 4: Configuration Reference](04-configuration.md). `public` write grants apply only to signed-in
callers: every GraphQL mutation and every REST write endpoint refuses an anonymous request.

## `Hidden` fields and permissions

A field-level `Hidden` flag is a separate thing from the collection-level `AdminOnly`. What the
attribute declares, and its effect on the admin form, are in
[Chapter 6: Field Types and Editors](06-field-types.md); this section covers only what it means
for permissions.

A `Hidden` field disappears entirely from the query DSL's field allowlist — not just left
unprojected, but rejected as unknown even as a filter or sort target. The core-computed list
of searchable fields excludes it too — built-in search uses that list, and a search provider
receives it only as a hint.

Without this, a field that isn't returned but can still be filtered on — combined with
pagination's `meta.total` — could still be guessed out one character at a time.

`Hidden` is not a write gate. Field-override logic doesn't check this flag at all; what actually
stops a caller from writing an arbitrary value is the system-field and read-only-field check. The
two built-in `Hidden` fields, `password` and `accessToken`, are also declared `ReadOnly`, and it's
that flag that actually protects them.

To block a sensitive field on a collection of your own, set both flags together. `Hidden` alone
still lets a caller who can guess the field name write to it, and the value really is written —
only reading it back is blocked. Adding `ReadOnly` is what makes a submitted value get silently
dropped by the system-field and read-only-field check instead, rather than rejected outright.

## What a permission failure looks like

A permission check fails with only two status codes: a caller that hasn't passed authentication
gets `401`; a caller that has passed authentication but lacks the matching grant gets `403`. The
envelope shape is the same as any other error, covered in
[Chapter 12: REST API Conventions](12-rest-conventions.md).

Take `editor@example.com`, whose role is granted only `article` read, and use it to edit an
article. The request body comes first, the response after:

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

The error examples in this manual leave out `traceId`, which every error response carries; see
[Chapter 12](12-rest-conventions.md#the-response-envelope).

The same caller reading a collection it has no grant on at all, such as `tag`, is also `403`, with
the message changed to `Read not permitted.`. Sending that same request fully anonymous is `401`
instead — what's being distinguished is whether this particular request passed authentication,
which is a different question from whether this caller could pass authentication at all.

## Previewing effective permissions

Before saving a role selection, the user form in the admin UI needs to show what permissions that
selection would actually grant. `GET /api/users/{id}/effective-permissions` is for that screen.
Without `?roles=` it needs read on `user`, the same read that shows a user's role assignments and
effective permissions; a signed-in caller without it gets `403` `FORBIDDEN`,
`Read permission on the user collection is required.`. With `?roles=`, which previews an unsaved
role selection, it needs write on `user` and answers
`Write permission on the user collection is required.` otherwise.

This endpoint runs the exact same two-stage resolution as a real request: union the role grants,
then fold. The preview's answer is computed by the same logic that computes what this user gets
when it actually makes a request, not a separately maintained approximation, and the `public`
floor is unioned in the same way even over a hypothetical role set.

The `roles=` query parameter decides whose roles are being previewed:

- omitted entirely: the preview uses the roles actually stored on this user;
- present but empty: an empty hypothetical role set;
- one or more role ids: that hypothetical set;
- an id that doesn't resolve to a real role: `400` `Unknown role ids: …`; a value that isn't
  even a well-formed GUID gets a different message, `400` `Malformed role id: {value}`.

Whichever case applies, `public`'s grants are still unioned in — switching to a hypothetical role
set never drops that floor. Telling "omitted" apart from "empty string" needs the raw query
string, since ordinary model binding collapses both to the same `null`, but the two previews are
not the same thing. A user id that doesn't exist at all returns `404` `User not found.`, and that
check runs before any role is resolved.

A super-admin's result is fixed at `isSuperAdmin: true` plus an empty `permissions`, because every
collection's grant is already implied true and there is no per-collection list to give.
`GET /api/auth/me` returns the same shape for an actual super-admin session. For anyone else, both
interfaces list only the collections with at least one true flag; a collection with no grant at
all is simply absent from `permissions`.

Take `editor@example.com` again, whose role only grants `article` read. First the result with no
`roles=`, then the result with a hypothetical super-admin role swapped in:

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

The second call swaps in an id that holds `isSuperAdmin`, and the response switches straight to
the super-admin shape — entirely unrelated to what this user's roles actually are in storage,
because this is a hypothesis, not a real swap.

## Managing roles in the admin UI

The admin UI does not offer `permission` and `userRole`: they are hidden junctions that follow the
grant of `role` and `user`, so the permission matrix has no row for them.

To change a role's grants, use the role permission matrix: tick `canRead`, `canWrite`, and
`canDelete` per collection, and submit the whole set in one go. Read on `role` shows the matrix and
write on `role` changes it. The effective-permissions preview panel on the user form updates live to
show what the currently selected role set computes to. A caller without read on `role` cannot see the
Roles selection, so the panel shows the effective permissions computed from the roles stored on the user
instead.

The matrix and the role form share the role's `version`: saving either one moves it on. When someone
else has saved the same role in between, the save is answered with the form's usual notice that the
item was changed by someone else. Reload latest re-reads the role's fields and its grants and drops
unsaved ticks; saving again overwrites with what is on screen.

For a caller who is not a super-admin, the form of a super-admin account or role, or of the `public`
role, is disabled, with a note saying why, and so are its Delete, reset-password and token actions; the
Roles field offers no super-admin role. The Super Admin checkbox of the role form is read-only for
everyone, and the Delete of a super-admin role and of the `public` role is disabled for everyone. A
super-admin role's matrix shows full access and has nothing to edit.

A role's whole grant set is written through `PUT /api/roles/{id}/permissions`, a full overwrite
completed in one transaction; the endpoint's own semantics are in
[Chapter 13: REST API Endpoint Reference](13-rest-endpoints.md). Rejections:

- the body isn't a JSON array: `400`;
- the role id doesn't exist: `404`;
- the same collection appears twice: `400`, `Duplicate collection entries: …`;
- a collection name doesn't exist or is blank: `400`, `Unknown collections: …`;
- the `version` query parameter differs from the role's: `409`, `VERSION_CONFLICT`;
- the `version` isn't an integer or is given twice: `400`, `INVALID_VERSION`.

A row where all three flags are false isn't stored at all — it's equivalent to deleting that
grant. These changes call the same endpoint directly, so nothing needs restarting afterward: the
next request recomputes from whatever is now in the database.

## What's next

That covers roles and permissions. The next chapter,
[Chapter 18: Extension Points](18-extension-points.md),
covers the two places the framework deliberately leaves for a fork to implement.
