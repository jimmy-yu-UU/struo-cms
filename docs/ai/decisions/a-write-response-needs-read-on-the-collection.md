# A write response needs read on the collection

## Decision

The response of an item write carries the item only for a caller who can read the collection. A
caller who holds the write grant (the delete grant for a restore) and no read grant is answered the
id and the version, or the id alone on a collection with no `version`.

- REST: `POST`, `PUT`, `restore` and `revert` on `api/items/{collection}` answer `{ id, version }`.
  The status code and the `Location` header are the same for both callers.
- GraphQL: `create<X>`, `update<X>`, `restore<X>` and `revert<X>` answer a node whose `id` and
  `version` resolve and whose every other field is `null`, a list field included. The response has
  no `errors`, and the schema is the same for both callers.

`WriteResponse.ForCaller` decides it in one place. `ItemsController` applies it to what it sends;
the GraphQL mutations wrap the narrowed result in `ReducedItem`, the node type the two resolvers
that answer an empty list for a missing key ask about first. A create or an update whose re-read is
refused answers the same reduced node. `IItemUseCases` returns the full
projection: the revision snapshot, the change notification and an interceptor see the whole item.

The response of `POST /api/files` is not narrowed. It carries the metadata of the file the caller
has just sent, and the metadata of a published file is readable anonymously.

The response of `PUT /api/files/{id}/content` is not narrowed either. It carries the metadata that
`GET /api/files/{id}` serves, which a caller with the write grant can always read, and the new
`version`.

## Why

A write needs the write grant only, so a response that echoes the stored item reads it for a caller
who was never granted read: an update with an empty body is enough. The narrowing is in the
transport layer because the same use-case result feeds consumers that need all of it.

GraphQL answers `null` with no error, not a `FORBIDDEN` per field and not a `null` payload. The
write is committed by the time the node resolves. An error would read as a failed write, and a
`null` payload would withhold the id of a created item; both invite a retry that creates the item a
second time. The cost is that `null` there does not tell an empty field from a withheld one, which
the manual says.

## Evidence

Measured on SQLite on 2026-11-27, on the commit before the narrowing, with a caller granted write
and no read on `fxArticle` on a host with no public read grant (`NoPublicReadApiFactory`):

| Request | Answer |
|---|---|
| `GET api/items/fxArticle/{id}` | `403` |
| `POST`, `PUT`, `PUT` with `{}`, `revert` | the item, 16 keys |
| `restore` (delete grant, no read) | the item, 16 keys |
| GraphQL `create`, `update` | the write result, after a refused re-read: the scalars resolved |
| GraphQL `restore`, `revert` | the write result: the scalars resolved |

The admin SPA reads only `id` and `version` from the response of a write. No other controller
answers stored content the caller cannot read: the user, role, permission and settings writes
answer what the caller sent, or `204`.

With the narrowing in the GraphQL resolver and nothing else changed, the scalars were `null` and
`galleryFiles` and `translations` were `[]`: `FileFieldResolvers.ResolveList` and
`CollectionSchemaBuilder.TranslationList` answer an empty list for a parent without the key. They
are the only two; every other field resolver answers `null` for a missing key.

Every collection object type in the schema has `id` as its only required field, so a `null` field
never fails the node (`No_field_of_a_collection_type_but_the_id_is_required`).

Pinned by `WriteResponseTests`, `WriteResponseNeedsReadTests` and
`GraphQlWriteResponseNeedsReadTests`; the last selects a scalar, a tag list, a many-to-one and a
many-to-many relation, a `<rel>Links` field, a file field, a file list, `translations` and a
repeater, for a caller who can read every target and `file` but not the collection.

## Unknowns

- Measured on SQLite only. The narrowing reads the permission service and the write result and
  issues no query.
- No test counts the queries a narrowed node issues. The file and relation resolvers load by the
  keys of the parent, which a narrowed node does not hold.
- A fork's own controller or mutation that returns the result of an `IItemUseCases` write is not
  narrowed unless it calls `WriteResponse.ForCaller`.

## Referenced from

- `src/Struo.Application/Query/WriteResponse.cs`
- `src/Struo.Api/GraphQl/ReducedItem.cs`
