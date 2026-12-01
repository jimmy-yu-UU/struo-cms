# 9. Revisions and Soft Delete

This chapter explains how StruoCMS captures restorable snapshots on every write and how soft delete (trash) makes deletions reversible.

## Enabling revisions per collection

Enable revision history by setting `Revisions = true` on `[CmsCollection]`. Revisions and soft delete are completely independent — a collection can enable neither, either, or both (see [Chapter 5: Defining Collections](05-collections.md)).

All revisions live in one shared framework table keyed by collection name, item ID, and revision number. No framework collection enables revisions by default; in the sample, `Article` enables both `Revisions = true` and `ISoftDeletable`.

Once enabled, no separate endpoint call is needed: create, update, revert, trash, and restore all capture a revision inside the same database transaction as the write itself.

## What a snapshot holds, and when it's captured

Snapshots are built directly from the persisted entity right after the database write. To ensure a future revert can restore the complete item state regardless of who later inspects the revision, snapshots store the full entity with no field-level RBAC filtering and no hidden-field stripping.

Each snapshot is a flat JSON object whose shape intentionally matches an update request body so reverts run directly through the standard update path:

- `id`
- `version` (present only when the entity inherits `AuditableEntity`)
- Every own `[CmsField]` except system-managed and translatable fields (`Json` fields are parsed into real JSON values rather than stored as raw strings)
- Every many-to-one foreign-key ID under the relation's camelCase name
- Every many-to-many relation under the relation name:
  - Without junction payload: an ordered ID array (reverting updates membership only and leaves existing junction payloads untouched)
  - With junction payload: an ordered array of `{ id, ...payload }` objects (including hidden payload fields), ordered by `SortField` when declared
- `translations`: every stored locale for the item (full translation state, not just the current query locale; translatable `Json` fields are parsed into structured JSON as well)

### Capture timing and guarantees

- **Transactional atomicity**: Create, update, revert, trash, and restore all write their revision within the same database transaction; rolled-back writes or failed captures never leave orphaned revisions or half-applied states.
- **`sourceRevisionNumber`**: Populated only on `revert` revisions (identifying which revision was re-applied); empty for all other operations.
- **Soft-delete deduplication gate**: Trash and restore record a revision only when the soft-delete update actually affected a row, so concurrent trash calls or re-trashing an already-trashed item never produce duplicate revisions.
- **No-op updates still record revisions**: Even when an update changes no values, the write executes, increments the version, and writes a new `update` revision (no old/new diffing). Revision numbers start at `1` per `(collection, itemId)` and increment by `max + 1`, recording timestamp and actor.

::: details Advanced details: Internal format marker, date-times, and table growth
- **Internal format marker**: Every server-captured snapshot includes an internal format marker never exposed by any API response. Reverting a marked snapshot stores invalid-JSON translatable `Json` text as a JSON string so reads round-trip identically; reverting an unmarked snapshot stores translatable `Json` string values verbatim.
- **Date-time formatting**: Server-written date-times in snapshots are UTC instants ending in `Z`. Zone-less date-times already in a snapshot are returned as stored without a zone.
- **Framework table and unique index**: The revisions table is an internal framework table (not a `[CmsCollection]`), so it cannot be browsed via the generic item API; it is append-only and has no `UpdatedAt`/`UpdatedBy`. Core migration `CreateCoreSchema` creates a composite unique index `ux_<prefix>revisions_item_no` over `(collection, itemId, revisionNumber)` to guard against concurrent numbering races, verified by both the Development startup check and `migrate:check`.
- **Unbounded retention**: Revisions have no expiration or cleanup schedule, and the list endpoint returns all revisions unpaginated. Only permanent deletion (`?purge=true`) removes an item's revision history — plan table capacity accordingly for high-write revisioned collections.
:::

### Redacting hidden fields and unreadable links

Because stored snapshots contain complete item state, external single-revision reads always receive a **redacted copy** that strips:

- Any top-level key whose field has `Hidden = true`.
- Any translatable key inside `translations` with `Hidden = true`.
- Any hidden payload key inside `{ id, ...payload }` many-to-many elements (bare-ID elements carry no payload).
- Links the caller cannot see on a normal item read: many-to-many relations and non-declared-field many-to-one foreign keys are omitted when the caller lacks target read access, and payload-carrying relations shrink to bare IDs when the caller lacks junction read access.

Redaction applies to every historical revision (for example, `Article.InternalNote` and `ArticleTranslation.InternalSlug` in the sample) on external reads only. Reverts read the raw unredacted snapshot so hidden fields restore accurately without ever appearing in response bodies.

## Listing, viewing and reverting

Revisions expose three REST endpoints:

- `GET /api/items/{collection}/{id}/revisions` — lists revision metadata newest-first (`revisionNumber`, `operation`, `createdAt`, `createdBy`, `sourceRevisionNumber`), **without snapshots**.
- `GET /api/items/{collection}/{id}/revisions/{n}` — returns a single revision with its redacted `snapshot` as structured JSON.
- `POST /api/items/{collection}/{id}/revisions/{n}/revert` — applies that snapshot (no body required); accepts optional `?version=` for optimistic concurrency.

Permissions, status codes, and UI behavior:

- **Permissions**: Listing and viewing require the collection's read grant; reverting requires its write grant (there is no separate revision permission tier). Viewing history for a **trashed item** additionally requires **delete permission** on the collection — without it, REST returns `404` (not `403`, avoiding disclosing the item's existence) and GraphQL returns an empty list or `null`.
- **Missing items/revisions**: On collections with revisions disabled, list returns `[]` and single view returns `404`. Unknown revision numbers return `404`; on revisioned collections, unknown item IDs return `404` on both endpoints. Listing always sorts by `revisionNumber` descending (not `createdAt`).
- **GraphQL**: Setting `Revisions = true` automatically adds a revisions list field (`snapshot` is `null`), a single-revision field, and a revert mutation sharing one `Revision` type matching REST.
- **Admin SPA panel**: Built over the three REST endpoints (not GraphQL); shown on saved items when `Revisions = true`, with the revert button requiring write permission. Operation labels cover create, update, and revert (trash/restore fall back to a generic label). Reverting sends the item version loaded by the form; on `409 VERSION_CONFLICT`, the panel closes and the form displays a dedicated reload-only notice while preserving form contents and omitting the regular save-conflict banner.

Listing revisions for an item created and updated once returns newest-first metadata without snapshots:

<!-- capture: ch9-list-revisions -->
```text
$ GET /api/items/article/01a2079c-92ba-755f-8900-59ac7908e3cc/revisions
{"success":true,"data":[{"revisionNumber":2,"operation":"update","createdAt":"2026-11-23T08:53:51.527738Z","createdBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","sourceRevisionNumber":null},{"revisionNumber":1,"operation":"create","createdAt":"2026-11-23T08:53:51.469786Z","createdBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","sourceRevisionNumber":null}]}
HTTP_STATUS:200
```

### How revert works

Reverting loads the target revision's raw snapshot, strips its `version` key (preventing a spurious conflict with the current row), and applies it through the standard update pipeline tagged `revert`, appending a new `revert` revision. History is strictly append-only — to undo a revert, revert again to an earlier revision number.

- **Optimistic concurrency**: Pass the last-seen item version via `?version=` (REST) or `version` (GraphQL). If the item has changed since, revert fails with `409 VERSION_CONFLICT` and writes nothing; omitting version applies to current state; a non-integer `?version=` returns `400 INVALID_VERSION` (see [Chapter 12](12-rest-conventions.md)).
- **Permissions and unreadable links**: Reverts enforce standard write grants and `AdminOnly`, plus junction write grants when applying junction payloads ([Chapter 8: Relations](08-relations.md)). Relations or file fields pointing at collections the caller cannot read are skipped — keeping current links (except when the revert deletes the whole locale holding them) while applying the rest of the snapshot ([Chapter 8, "What a link write requires"](08-relations.md#what-a-link-write-requires)). The admin confirmation dialog lists any skipped fields.
- **Trashed vs. purged targets**: Revert is the only write path that tolerates a many-to-many target trashed since the snapshot was taken (restoring the link), whereas a **permanently purged** many-to-many target fails revert with `400`. Many-to-one foreign keys, junction keys, and file IDs restore verbatim even if their target row was purged.
- **Scope and locale cleanup**: Reverts restore own fields, relations, and translations while leaving system fields, soft-delete state, `ReadOnly` fields, and other items untouched. Any enabled non-default locale currently on the item but absent from the snapshot is deleted via the `null`-locale mechanism ([Chapter 7](07-i18n.md), removing its file links without requiring `file` read access); default and disabled locales are left intact.

::: warning Caution: Restore before reverting a trashed item
Revert loads the current row using the standard update read path, which excludes trashed items. Reverting an item currently in the trash returns `404` — restore it first, then revert.
:::

## Soft delete: `ISoftDeletable`

`ISoftDeletable` is a zero-dependency marker interface defining `DateTime? DeletedAt` and `Guid? DeletedBy`. A `null` `DeletedAt` means the row is live; trashing stamps both properties automatically.

Among framework collections, only `File` implements `ISoftDeletable`; in the sample, `Article` and `Category` implement it as well (relying on nullable-type inference without `[SugarColumn]`). Neither property may carry `[CmsField]` (rejected at startup), and neither appears in field metadata, item projections, or generic write payloads.

### Global query filter and atomic updates

A globally registered query filter (`DeletedAt IS NULL`) applies to every database connection scope, automatically excluding trashed rows from lists, single-item reads, relation expansion, cross-relation ID resolution, many-to-many existence checks, and delete-restriction checks.

The filter is bypassed individually only for queries that explicitly need deleted rows:

- Single-item reads requesting deleted data.
- Lists and counts driven by `?deleted=`.
- Recursive cascade lookups during purge.
- Lookup of trashed rows referencing a purged target via a `Restrict` relation.
- Internal file-deletion purge queries.

The filter applies only to queries, not updates: trash and restore each run as a single atomic update guarded on current state (`DeletedAt IS NULL` or `IS NOT NULL`), preventing concurrent races. On `AuditableEntity` collections, the update also increments `Version` so concurrent writers with stale versions fail cleanly with a version conflict.

::: warning Caution: Unique indexes and soft-deleted rows
Because the soft-delete filter operates at the query level rather than as an index predicate, a trashed row still occupies its unique-index value until permanently purged. Neither core nor sample puts a unique index on a soft-deletable entity, and `make:migration` cannot emit filtered/partial unique indexes — write one manually in a migration if needed.
:::

## `DELETE`, `?purge`, and restore

- **`DELETE /api/items/{collection}/{id}`**: Moves soft-deletable items to the trash and permanently deletes all others (`204` on success, `404` on unknown ID). Re-trashing an already-trashed item succeeds (`204`).
- **`?purge=true`**: Forces permanent deletion (collections without soft delete always delete permanently). The items endpoint checks for exact case-insensitive `true` (`?purge=1` or bare `?purge` silently trashes without error); the files endpoint binds `purge` strictly as a boolean (`true`/`false`), rejecting `1` with `400 VALIDATION`.
- **`POST /api/items/{collection}/{id}/restore`**: Clears `DeletedAt`/`DeletedBy` and increments `Version` (relations, junctions, and translations were untouched by trash). Requires the collection's **delete permission** (not write), returning the projected item (`id` and `version` only without read access) or `404`.

### Purge execution order

Purge runs eight steps in order inside a single transaction:

1. Check `Restrict` foreign keys against live (non-trashed) rows only.
2. Process trashed rows referencing the target via `Restrict`:
   - **Nullable foreign key**: Set the key to `null` (no version bump, no audit change, no revision, no change notification; restoring the row later leaves its key `null`). For example, core `File.FolderId` is nullable, so purging a folder returns trashed files from that folder to the library root when restored.
   - **Non-nullable foreign key**: Reject the purge with `409 CONFLICT` without changing anything: `Cannot delete '{collection}/{id}': {n} trashed '{sourceCollection}' item(s) reference it and the reference cannot be cleared. Delete them permanently first.` (Neither core nor sample has a non-nullable `Restrict` key.)
3. Apply `SetNull` foreign keys.
4. Recursively `Cascade` dependent rows.
5. Delete own and incoming junction rows.
6. Delete translation sidecar rows.
7. Delete revisions.
8. Delete the row itself.

If both live and trashed referencing rows exist, step 1 blocks the purge and nothing changes. No row lock sits between steps 1 and 2 (see [Chapter 8](08-relations.md) for the concurrent race). Restore performs no reference checks.

### Trash round-trip example

Trash an item, query it with `?deleted=only` (narrowed by `filter[id][_eq]`), and restore it:

<!-- capture: ch9-trash-round-trip -->
```text
$ DELETE /api/items/article/01a2079c-92fc-7d5b-b6b7-57e89f4b83db

HTTP_STATUS:204

$ GET /api/items/article?deleted=only&filter[id][_eq]=01a2079c-92fc-7d5b-b6b7-57e89f4b83db
{"success":true,"data":[{"id":"01a2079c-92fc-7d5b-b6b7-57e89f4b83db","version":1,"status":"draft","publishedAt":null,"heroImageId":null,"regions":[],"audiences":[],"keywords":[],"attributes":null,"meta":{},"gallery":[],"faqs":[],"createdAt":"2026-11-23T08:53:51.484809Z","createdBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","updatedAt":"2026-11-23T08:53:51.484816Z","updatedBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","translations":{"en":{"title":"Scratch article","body":null,"seoTitle":null,"seoMetaDescription":null,"seoOgImageId":null,"seoOgImage":null}}}],"meta":{"total":1,"limit":25,"offset":0}}
HTTP_STATUS:200

$ POST /api/items/article/01a2079c-92fc-7d5b-b6b7-57e89f4b83db/restore
{"success":true,"data":{"id":"01a2079c-92fc-7d5b-b6b7-57e89f4b83db","version":2,"status":"draft","publishedAt":null,"heroImageId":null,"regions":[],"audiences":[],"keywords":[],"attributes":null,"meta":{},"gallery":[],"faqs":[],"createdAt":"2026-11-23T08:53:51.484809Z","createdBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","updatedAt":"2026-11-23T08:53:51.484816Z","updatedBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b"}}
HTTP_STATUS:200
```

Trashing bumps `version` to `1`, and restoring bumps it to `2`. `deletedAt` never appears in projections — trash state is discoverable only via `?deleted=`.

## The `deleted=` filter and permissions

`deleted=` applies to lists, query endpoints, and single-item reads, accepting three case-insensitive values (missing or blank defaults to `exclude`):

| Value | Behavior | Required permission |
|---|---|---|
| `exclude` (default) | Live items only | Read |
| `only` | Trashed items only (`DeletedAt IS NOT NULL`) | Read + **Delete** |
| `with` | Both live and trashed items | Read + **Delete** |

Any other spelling (`all`, `true`, `trash`) returns `400`:

```text
Query parameter 'deleted' must be exclude|only|with.
```

Even for the JSON query endpoint, `deleted=` is always read from the query string (`POST .../query?deleted=only`). GraphQL uses uppercase enum values with the same permission gate.

Requesting `only` or `with` requires **delete permission** on the collection so read-only callers cannot infer whether rows were deleted:

```text
Viewing deleted items requires delete permission.
```

For collections without soft delete, `deleted=` has no effect. Note that **relation filter subqueries always apply the target collection's soft-delete filter** regardless of the outer `?deleted=` value — trashed related rows never satisfy dotted-path or quantifier conditions.

## How trash and revisions interact

- **Trash and restore revisions**: Only collections with both `ISoftDeletable` and `Revisions = true` record trash and restore revisions (in the same transaction, gated on actually affecting a row, capturing field values at that moment).
- **Purge clears history**: Permanent purge writes no revision and deletes the item's entire revision history so no unreachable orphan snapshots remain (a custom store implementation that omits this cleanup throws an exception).
- **Viewing history of trashed items**: Listing or viewing revisions for a trashed item requires **both read and delete permission** on the collection; without delete permission, REST returns `404` and GraphQL returns an empty list or `null` to avoid disclosing the item's existence.

## What's next

With revisions and soft delete covered, the next step is filtering, sorting, and searching content — covered in [Chapter 10: Query Basics](10-query-basics.md).
