# 14. GraphQL API

The GraphQL schema is generated from the same metadata REST reads — how to query it, how to write
to it, and where it diverges from REST are this chapter's subject.

## Schema generated from metadata

GraphQL reads the same collection metadata cache REST does, built once at startup; it's a second,
fully typed API over that metadata, and nothing in the schema is hand-written SDL. Startup logic
generates, per collection, one object type, one list wrapper, one filter input, one create input,
one update input, plus two root query fields and four root mutation fields.

A junction collection is an ordinary collection in the schema, with its own type and mutations
like any other: a collection marked `Hidden` is only kept out of the admin sidebar, and that has
no effect on schema generation.

Naming is entirely mechanical, so a fork can predict every generated name from the rule: types are
PascalCase, fields are camelCase, and a list field's name follows a simple English pluralization
rule — a `y` after a consonant becomes `ies`; a name ending `s`/`x`/`z`/`ch`/`sh` gets `es`;
everything else gets a plain `s`, so `category` becomes `categories`, never `categorys`. Using the
Blog sample's `article` as the example:

| Generated | Name pattern | Example |
|---|---|---|
| Object type | `<X>` | `Article` |
| List wrapper | `<X>List` | `ArticleList` |
| Filter input | `<X>FilterInput` | `ArticleFilterInput` |
| Create/update input | `<X>CreateInput` / `<X>UpdateInput` | `ArticleCreateInput` |
| Junction read type | `<X><Rel>Link` / `<X><Rel>Junction` | `ArticleTagsLink` |
| Junction write input | `<X><Rel>LinkInput` | `ArticleTagsLinkInput` |
| Relation filter input | `<X><Rel>RelationFilterInput` | `ArticleTagsRelationFilterInput` |
| Field name (junction read/write) | `<rel>Links` | `tagsLinks` |

Every generated name must be unique, and the host checks that at startup. A collection whose names
collide with another collection's or with a name the schema always contains stops startup; the
cause chain carries a `MetadataException` that names the collection(s) and the clashing name(s). Two collections collide
when their generated names meet, for example `article` and `articleList` (both produce the type
`ArticleList`) or `category` and `categories` (both produce the query field `categories`). A
collection collides with the built-in names when it generates one of them, for example `revision`
(type `Revision`), `query`, `mutation`, `string` or `tagItem`. The comparison of generated names is exact (GraphQL names are
case-sensitive), and collection names themselves must already differ ignoring case. Rename one of
the collections. Inside one collection, a field name declared twice in the same type stops startup
too, with a message that names the collection, the type, the field and both declarations — for
example a property named `Translations` on a collection with a translation sidecar, a
`[CmsField]` on `Id`, a field or relation named `Version`, or a relation named like an `Image`
field without its `Id` suffix. See
[Chapter 5: Defining Collections](05-collections.md) for the `Name` rules.

An object type always carries `id: ID!` and `version: Long`, one field for every non-hidden,
non-excluded own field, one more for every relation, and one more, `translations: [Translation!]`,
for a collection with a translation sidecar. `version` is declared on every type, but it only
actually resolves a value for a collection that derives from the audit base; on every other
collection this field is always `null`.

A `File`/`Image` field, besides its own `ID` scalar, gets a companion field that resolves the file
itself (`heroImageId` → `heroImage`; a name with no `Id` suffix instead gets a `File` suffix
appended), and a `Files` field gets an extra `<name>Files: [File!]`. The list wrapper carries four
fixed fields: `items`, `total`, `facets`, `aggregate`.

Every other interface has a fixed SDL mapping: text-like interfaces map to `String`, `Boolean`/
`Checkbox` map to `Boolean`, `Date`/`DateTime` map to the type of the same name, `Time` also maps to
`String` holding the UTC instant, ending in `Z`, a `MultiSelect`, `CheckboxGroup`, `Tags`, `Files`
or `Repeater` field maps to an array, `Json`/`KeyValue` map to `Any`, and `File`/`Image`/`Uuid` map
to `ID`; `Number`/`Slider`/`Rating` look at the actual CLR type rather than the interface itself —
an integer CLR type maps to `Int` or `Long`, everything else to `Float`.

`Tags` maps to `[TagItem!]`. `Repeater` generates its own type, `<X><Field>Item`, based on its
sub-fields (omitted entirely when there are no sub-fields); `Password`, `Hidden`, and `Divider`
never appear in the schema at all.

`Translation { locale: String!, fields: Any! }` fixes the read shape of a translation as an array,
one entry per locale — not REST's locale-keyed object; the write shape is left to this chapter's
"Translations" section.

The `translations` of a nested object work as they do at the root: when the target collection has
a sidecar, every expanded row carries them, listing each locale that row has a translation in, and
the strict `locale` argument filters them the same way.

## Endpoint and discovery

The single endpoint is `POST /graphql`, mounted in the same web application as everything REST
serves. Schema exposure runs on two separate paths, both gated by the same `GraphQl:ExposeSchema`
switch: built-in introspection (`__schema`, `__type`), and HotChocolate's own `GET /graphql?sdl` — a
safe `GET` that returns the whole schema as plain SDL text, which the CSRF middleware ignores
entirely.

Left unset, the switch defaults to open only in Development; turning it on in Production is just an
environment variable, `GraphQl__ExposeSchema=true`, with no rebuild needed.

Schema exposure and query execution are two separate concerns: an anonymous `POST /graphql` query
still returns data normally in Production. What the switch actually gates is tooling that depends
on the schema — codegen, schema import, IDE plugins — which should point at a Development or
staging environment instead. Nitro, the built-in browser IDE, ignores this switch altogether and
only ever appears in Development.

| Route | Development | Production |
|---|---|---|
| Introspection, `?sdl` | On (default) | Per `GraphQl:ExposeSchema` |
| Nitro IDE | On | Always off |

Authentication rules are shared with REST: a cookie-authenticated `/graphql` request still needs the
`X-Struo-CSRF` header, because GraphQL over HTTP is always `POST` — the rule applies equally to a
read-only query and to a mutation, see [the REST API conventions chapter](12-rest-conventions.md).

A bearer token authenticates `/graphql` the same way, even though the route carries no `[Authorize]`
of its own; a bearer-carrying caller is resolved to its own identity and needs no CSRF header
either.

## Querying: single items, lists, arguments

A single-item field is `{collection}(id: ID!, locale: String)`; an id that's missing, or already
soft-deleted, returns `null` rather than an error — GraphQL's `null` corresponds to REST's 404, same
intent, different shape.

A list field takes the plural name and nine arguments: `filter`, `sort: [String!]`, `limit: Int`,
`offset: Int`, `search: String`, `locale: String`, `deleted: DeletedFilter`, `facets: [String!]`,
`aggregate: AggregateInput` — there is no `fields` and no `deep`; projection and relation expansion
are decided entirely by the client's own selection set.

`deleted` is the SDL enum `EXCLUDE`/`ONLY`/`WITH`, the same shared enum REST uses; `ONLY`/`WITH`
go through the identical delete-permission gate.

`facets` and `aggregate` exist only on root list fields, never on a nested to-many list. The
response's `facets` is `[FacetResult!]!` — an empty array, not an omitted key, when not requested;
`aggregate` is `Any`, `null` when not requested.

`FacetResult { field: String!, values: [FacetValue!]! }` and
`FacetValue { value: Any, count: Int! }` are two shared output types, and `AggregateInput` gives
each of REST's aggregate operators its own `[String!]` field.

The `Any` scalar preserves the original JSON kind, so a numeric facet value comes back as a
number, not a string. `FacetValue.count` and a list field's `total` are both non-nullable `Int!`;
only `count` also carries an extra checked cast on top, throwing rather than silently overflowing
when a bucket count is unreasonably large — `total` just shares the same 32-bit ceiling.

A `Date`, `DateTime` or `Time` field in a translation's fields or in a facet value prints the text
the field itself prints. A `Date` is `2026-03-04`; a `DateTime` or `Time` is the UTC instant ending
in `Z`, such as `2026-03-04T05:06:07.25Z`, with fractional seconds only when there are some. The
`min` and `max` of an aggregate print the same way over a `Date` or `DateTime` field; they do not
accept a `Time` field. A facet on a field of a related collection, such as `articles.publishedAt`
on `categories`, prints the same way. A null value is `null`. A revision's `snapshot` is also an
`Any`; [Chapter 9](09-revisions-and-trash.md) describes how it prints date-times.

The query below shows a single-item field, a many-to-one relation (with no arguments), and a
nested to-many list with its own `sort`/`limit` arguments; later examples reuse the same test
data — the id is data-specific, and your own environment will differ:

```graphql
query { article(id: "01a2079c-7ee6-749b-95b0-b8a92cfca896") { id status version category { name } tags(sort: ["name"], limit: 1) { name } } }
```

The actual response:

```json
{"data":{"article":{"id":"01a2079c-7ee6-749b-95b0-b8a92cfca896","status":"published","version":3,"category":{"name":"Guides"},"tags":[{"name":"release"}]}}}
```

`article` with only `id` returns that same item; `category` is many-to-one, straight to an object
with no arguments at all; `tags` is many-to-many, carrying its own `sort: ["name"], limit: 1`, so
only one comes back. The read shape of the `translations` array is already covered in this chapter's
opening section, "Schema generated from metadata." A list field taking `sort`, `limit`, `facets`,
and `aggregate` all at once is equally legal:

```graphql
query { articles(filter: { status: { eq: "published" } }, sort: ["-publishedAt"], limit: 1, facets: ["status"], aggregate: { count: ["publishedAt"] }) { total facets { field values { value count } } aggregate } }
```

The response shows `total` at 2, and `facets.status` reporting two `published` and one `draft` —
facet and aggregate math is identical to [Chapter 11](11-query-advanced.md).

## Filtering

Filtering is the same semantics as Chapter 10 — the same validator, the same filter tree, the same
depth and condition caps, see [Querying: Filters, Sorting and Pagination](10-query-basics.md) —
this section only lists the spelling differences:

- Operator tokens: `_eq`→`eq`, `_neq`→`neq`, `_in`→`in`, `_nin`→`nin`, `_lt`→`lt`,
  `_lte`→`lte`, `_gt`→`gt`, `_gte`→`gte`, `_contains`→`contains`,
  `_starts_with`→`startsWith`, `_ends_with`→`endsWith`.
- `_null`/`_nnull` → a synthesized `isNull: true`/`isNull: false` argument.
- `_some`/`_none` → `some`/`none`.
- `_junction.<field>` → a nested `junction: { <field>: … }`.
- `_and`/`_or` → `and`/`or`.
- A relation's filter input: a relation whose junction has an exposable payload gets an extra
  one (see below).

Beyond the spelling, two things are genuine behavior differences. The first is `isNull`: unlike
REST's `_null`/`_nnull`, this argument's value is actually read.

The second is which field interfaces can be filtered at all: REST places no restriction on which
interface can be filtered, checking only whether the field name is on the allowlist, while GraphQL
only gives filter fields to fields on `Text`, `Textarea`, `Slug`, `Email`, `Url`, `Color`, `Phone`,
`Select`, `Radio`, `Number`, `Slider`, `Rating`, `Boolean`, `Checkbox`, `Date`, `DateTime`, `Time`
and `Uuid`. `RichText`, `Markdown`, `Code`, `Json`, `KeyValue`, `MultiSelect`, `CheckboxGroup`,
`Tags`, `Files`, `File`, `Image`, and `Repeater` fields have no filter fields in GraphQL at all
(`Hidden`, `Divider` and `Password` fields are not in the GraphQL schema).

The string filters carry `contains`, `startsWith` and `endsWith`, an id column such as `createdBy`
included. Those three operators are accepted on a text field only. On any other field the request
fails with an `errors` entry whose code is `BAD_USER_INPUT` and whose message names the field and
the operator. The message spells the operator the REST way (`_contains`, `_null`); the list of
operator tokens above gives the GraphQL spelling of each (`contains`, `isNull`). Two other rules of
Chapter 10 do not reach GraphQL: an operator whose value is `null` is skipped before the rule runs,
and a list for a single-value operator such as `eq` is refused by the GraphQL schema with its own
message.

A number field's filter input follows its type: `IntFilter` for an `Int` field (`int`), `LongFilter`
for a `Long` field (`long`, for example the size of a file) and `FloatFilter` for any other number.
Each takes its own scalar, so a `Long` operand may exceed 2^31 − 1 where an `Int` operand may not.

A many-to-one relation contributes two fields to the filter input: its own foreign key as an
`IdFilter` (one of the generated scalar filter input types, dedicated to id-typed fields), plus the
target type's own nested filter input; a one-to-many or many-to-many relation contributes only the
nested filter input. A key that also carries `[CmsField]` takes the field's own filter type, and a
key whose field is `Hidden = true` is left out ([Chapter 8](08-relations.md)).

Cross-relation nested filtering flattens down to the same dotted path REST uses, and both converge
on the same filter tree. GraphQL has no sort grammar of its own — `sort: [String!]` takes the same
`-field` strings REST's `sort=` does.

`some`/`none` is a reserved word every filter input carries, and it's only meaningful inside a
relation's own inner filter. Using it on the root, or on a nested list's own `filter` argument, is
rejected (`'some' is only valid inside a relation filter.`), as is nesting one quantifier directly
inside another — express that as one level of nested relation filter instead. An empty or non-object
value is rejected too.

A nested to-many list's own `filter` argument takes the plain target filter input, not the
relation-specific one, and `some`/`none` used there is rejected the same way: each is its own
independent root.

When a many-to-many relation's junction carries an exposable payload, the field's type on the
parent's filter input switches to `<Parent><Rel>RelationFilterInput`, gaining an extra
`junction: <Parent><Rel>JunctionFilterInput` field alongside the target's own filterable fields and
its own `and`/`or`/`some`/`none`; when the junction has no filterable fields, that whole `junction`
field and its input type are omitted together.

A submitted `junction` filter flattens down to REST's `_junction.<field>`. The query below shows
both a same-row quantifier (`some` paired with `junction`) and `tagsLinks`' own read shape:

<!-- capture: ch14-some-junction -->
```text
$ POST /graphql
body:
{"query": "query { articles(filter: { tags: { some: { name: { eq: \"howto\" }, junction: { note: { eq: \"hero\" } } } } }) { total items { id status tagsLinks { node { name } junction { note } } } } }"}
{"data":{"articles":{"total":1,"items":[{"id":"01a2079c-7ee6-749b-95b0-b8a92cfca896","status":"published","tagsLinks":[{"node":{"name":"howto"},"junction":{"note":"hero"}}]}]}}}
HTTP_STATUS:200
```

`total` is 1, the same quantifier query as Chapter 10's; `tagsLinks` returns both `node` (the target
itself) and `junction` (the link's own payload).

## Nested to-many list arguments

A nested to-many relation field carries its own four arguments — `filter`, `sort: [String!]`,
`limit: Int`, `offset: Int` — computed separately from the root list field's own set, resolved by
walking the client's own selection tree into the same nested-expansion spec REST's `deep=` uses.
A nested `offset` above `Query:MaxOffset` (default 100000) is a `BAD_USER_INPUT` error naming the
relation and the cap.

A many-to-one relation goes the other way: it's always an argument-free object field, since at most
one row is ever resolved; the `tags(sort: ["name"], limit: 1)` seen earlier is this argument set in
actual use.

Selecting the same relation twice at the same level — `tags` and `tagsLinks`, or a repeated
alias — merges the nested expansion, but only the first occurrence's
`filter`/`sort`/`limit`/`offset` counts; it isn't resolved twice, independently.

## Mutations: create, update, delete

Every collection gets four fixed mutations; a collection with revisions turned on gets one more,
`revert<X>`.

Every mutation needs a signed-in caller (session cookie or bearer token), whatever the `public` role
is granted: an anonymous mutation gets `UNAUTHORIZED` before any permission check runs, the same as a
REST write. Queries stay open to anonymous callers within their read grants.

| Mutation | Signature |
|---|---|
| `create<X>` | `(input: <X>CreateInput!, locale: String): <X>` |
| `update<X>` | `(id: ID!, input: <X>UpdateInput!, locale: String): <X>` |
| `delete<X>` | `(id: ID!, purge: Boolean): Boolean` |
| `restore<X>` | `(id: ID!): <X>` |
| `revert<X>` | `(id: ID!, revisionNumber: Int!, version: Long): <X>` |

The `locale` argument only appears on the single-item query, the list query, `create`, and `update`
— `delete`/`restore`/`revert` all have none. A create input carries writable own fields, many-to-one
foreign keys that are not read-only fields, audit fields or soft-delete columns, many-to-many id
arrays, and a typed translation list; an update input is the same, plus a `version: Long`. A `null`
or omitted `version` skips the comparison. GraphQL's `Long` type
rejects a value that is not a 64-bit integer before the resolver runs, and nothing is written.
Written as a literal in the `version` input field or the `revert<X>` argument (`1.5`, `"abc"`,
`true`, or an integer outside the 64-bit range) it answers `INVALID_VERSION`. Passed as a variable,
or written as a literal anywhere else an `Int`, `Long` or `Float` is expected (`limit`, `offset`,
`revisionNumber`, a filter operand, an element of a list operand such as `in`), it answers
`BAD_USER_INPUT`, because a variable's error does not say which field it feeds. The message says
what the value must be and none of it is logged as a server fault. The HTTP status follows GraphQL's
own rules, so read the code, not the status.

`create` and `update` convert the typed input back into the JSON body the item service already
consumes, then re-read that row after writing, so the returned node's shape matches what a query
would produce.

The node a mutation returns carries the item only for a caller who can read the collection. A caller
who holds the write grant (the delete grant for `restore<X>`) and no read grant gets `id` and
`version`. Every other field of the node is `null`, a list field included, and the response has no
`errors`: the write is applied, and an error would read as a failure. A `null` there does not say
the field is empty. REST answers the same caller `{ id, version }`
([Chapter 13](13-rest-endpoints.md)).

HotChocolate fills every declared input field with `null` regardless of whether the caller sent
it, which would make a partial update indistinguishable from "clear everything else." So both
resolvers only pass along the keys the caller actually sent to the service layer, nested inputs
included. [The REST API conventions chapter](12-rest-conventions.md)'s rule — omitting a key keeps
the existing value, and an explicit `null` is still rejected — applies here identically.

A many-to-many relation on the create and update inputs is a plain `[ID!]` array of target ids,
sharing the same sync logic as REST. An `AdminOnly` write still requires a super-admin, and a
delete blocked by a restrict-guarded relation still returns `CONFLICT`.

`delete`/`restore` against an unknown id return `false`/`null` rather than an error — like a
query, "id doesn't exist" is data, not a fault. Deleting an item already in the trash again still
returns `true`: delete is idempotent, and only an unknown id returns `false` — that repeat call
bumps no `version` and records no revision. `delete<X>(purge:)` defaults to `false`, and the trash
and purge rules match REST.

GraphQL has no counterpart to the parsing quirks of `POST .../query`, `fields=`, or `?purge=`, and
no file endpoint at all — a file upload can only go through REST.

### `<rel>Links`

As soon as a many-to-many relation's junction declares at least one exposable payload field, the
schema additionally generates a more complete read/write field pair, alongside the plain-id
`<rel>`/`[ID!]`; a relation with no exposable payload never gets this pair at all.

On read, `<rel>Links: [<Parent><Rel>Link!]` sits next to `<rel>: [<Target>!]`, and the link type is
`{ node: <Target>!, junction: <Parent><Rel>Junction }` — `junction` is `null` when the caller can't
read the junction collection, which is also why this field isn't marked non-nullable.

On write, the create and update inputs gain an extra `<rel>Links: [<Parent><Rel>LinkInput!]`, and
the link input is `{ id: ID!, …writable payload fields }`. Using the Blog sample's `Article.tags`
as an example (excerpted from `GET /graphql?sdl`'s actual response):

```graphql
type ArticleTagsJunction {
  note: String
}

type ArticleTagsLink {
  node: Tag!
  junction: ArticleTagsJunction
}

input ArticleTagsLinkInput {
  id: ID!
  note: String
}
```

`Article`'s type gains two matching fields:

```graphql
tags(filter: TagFilterInput, sort: [String!], limit: Int, offset: Int): [Tag!]
tagsLinks: [ArticleTagsLink!]
```

A submitted `<rel>Links` converts to REST's mixed-array write shape; if one mutation sends both
`<rel>` and `<rel>Links` at once, `<rel>Links` wins outright — even an explicit `<rel>Links: null`
overrides a simultaneously sent `<rel>` array rather than leaving that array in place.

Selecting `<rel>Links` triggers the same expansion selecting `<rel>` would, even without selecting
the `node` sub-field; the whole extra field pair is omitted as soon as every payload field is hidden
or unmappable. Below is the actual response after sending `tagsLinks`:

<!-- capture: ch14-update-tagslinks -->
```text
$ POST /graphql
body:
{"query": "mutation { updateArticle(id: \"01a2079c-7ee6-749b-95b0-b8a92cfca896\", input: { tagsLinks: [{ id: \"01a2079c-7eda-7db8-be61-b1683556f728\", note: \"editor pick\" }] }) { id tagsLinks { node { name } junction { note } } } }"}
{"data":{"updateArticle":{"id":"01a2079c-7ee6-749b-95b0-b8a92cfca896","tagsLinks":[{"node":{"name":"release"},"junction":{"note":"editor pick"}}]}}}
HTTP_STATUS:200
```

`tagsLinks` replaces the article's whole set of tag links: the response lists only `release`, with
the note "editor pick," and the `howto` link, which the sent array does not mention, is gone.
Sending the mutation again, this time with both `tags: ["<howto's id>"]` and `tagsLinks: null`,
results in `tagsLinks`' `null` winning — the link stays unchanged, and nothing from the `tags`
array's content is ever applied.

## Translations

A collection with a translation sidecar gets one more field on both create and update inputs,
`translations: [<X>TranslationInput!]`, each entry shaped
`{ locale: String!, fields: <X>TranslationFieldsInput }` — mirroring the read side's array shape
back onto the write side exactly.

The resolver converts this array back into the locale-keyed object the write path already consumes,
applying the same "only the keys actually sent" pruning before that conversion; when the same locale
appears twice, the mutation fails with `BAD_USER_INPUT`, as REST does.

On update the stored row is merged field by field: a field the input sends is updated, one it leaves
out keeps its value, and an explicit `null` clears it. A required translation that's missing comes
back with `extensions.code` `BAD_USER_INPUT` and `extensions.details`, a list of
`{ field, message, locale }`.

An entry with `fields: null` deletes that locale's translation on update, with the same rules as
`null` in REST ([Chapter 7](07-i18n.md)): the default locale cannot be deleted, and a locale with no
stored row is skipped. An entry that leaves `fields` out is rejected. `revert{X}` removes the
locales its snapshot lacks, as REST does.

A translatable own field never appears on the create or update input directly — it's only
reachable through this typed `translations` input; create still requires one translation for the
default locale.

Changing an article's `en` translation title and leaving everything else alone, `updateArticle`'s
returned `translations` array shows only `title` changed to the new value — the `zh-TW` entry is
completely untouched.

## Revisions

A collection declaring `Revisions = true` gets three extra fields:
`{collection}Revisions(id: ID!): [Revision!]!`,
`{collection}Revision(id: ID!, revisionNumber: Int!): Revision`,
`revert{X}(id: ID!, revisionNumber: Int!, version: Long): X`.

The shared `Revision` type is
`{ revisionNumber, operation, createdAt, createdBy, sourceRevisionNumber, snapshot }`; on the list
field, `snapshot` is always `null`, and only the single-item field fills it in, matching REST;
`sourceRevisionNumber` is only ever filled on the one record a revert operation leaves behind,
and stays empty for every other operation.

The Blog sample's `article` turns this option on: `articleRevisions` returns a newest-to-oldest
metadata list with no snapshot content, `articleRevision` additionally takes a revision number and
returns the structured `snapshot` along with it, and `revertArticle` applies that snapshot and
returns the item itself, reverted.

## Error shapes

An anonymous caller sending a query with no read grant hits the thing this chapter's readers find
most surprising:

<!-- capture: ch14-anon-users -->
```text
$ POST /graphql (no cookie)
body:
{"query":"{ users { total } }"}
HTTP/1.1 200 OK
Content-Type: application/graphql-response+json; charset=utf-8
Date: Mon, 23 Nov 2026 08:53:47 GMT
Server: Kestrel
Vary: Accept
X-Content-Type-Options: nosniff

{"errors":[{"message":"Read not permitted.","path":["users"],"extensions":{"code":"UNAUTHORIZED"}}],"data":null}
HTTP_STATUS:200
```

The response status is `200`, not `401`; `data` is `null`, and the error itself sits inside the
`errors` array, with `extensions.code` at `UNAUTHORIZED`. For an error raised in a resolver, a
caller has to check the error's own `extensions.code`, never the status line.

Every error in the `errors` array also carries `extensions.traceId`, the same request trace id the REST
error envelope carries (see [Chapter 12](12-rest-conventions.md)), for the errors described in both
parts of this section. The examples here leave it out.

GraphQL's error filter is the counterpart of REST's exception handler: it folds whatever exception a
resolver throws into the same lookup table, stamping on the identical stable code string; the
transport-layer status of an exception a resolver throws is `200`, with one exception, and
failures before any resolver runs are described in the next paragraphs. `SEARCH_UNAVAILABLE` works
the same way — REST maps it to 503, and here it is `200` paired with this code. The exception is
`DATABASE_UNAVAILABLE`: a response with that code in `errors` is sent as `503` with the
`Retry-After` header, as on REST, even when other root fields resolved and `data` carries them.

An exception with no entry in the lookup table is masked to a fixed, generic message, still fully
logged server-side; a search-provider failure is masked the same way.

There's a second kind of failure on a different path entirely. A document fails before any resolver
ever runs and carries no exception: a document that names a field that does not exist gets an error
with no `extensions.code`, and so does a document over the depth limit; a document that does not
parse carries `HC0011` and a document over the cost limit carries `HC0047`, both codes of the
GraphQL server itself. None of these errors has a `data` key. Without an `Accept` header, with
`*/*` or with `application/graphql-response+json` they are answered with HTTP `400`; with
`Accept: application/json` the same error comes back with `200`. The limits and the
self-reference depth are described under "Depth caps" below. This request sends no `Accept`:

<!-- capture: ch14-bogus-field-400 -->
```text
$ POST /graphql
body:
{"query": "query { bogusThing { id } }"}
HTTP/1.1 400 Bad Request
Content-Type: application/graphql-response+json; charset=utf-8
Date: Mon, 23 Nov 2026 08:53:47 GMT
Server: Kestrel
Vary: Accept
X-Content-Type-Options: nosniff

{"errors":[{"message":"The field `bogusThing` does not exist on the type `Query`.","locations":[{"line":1,"column":9}],"extensions":{"type":"Query","field":"bogusThing","responseName":"bogusThing","specifiedBy":"https://spec.graphql.org/September2025/#sec-Field-Selections"}}]}
HTTP_STATUS:400
```

The error message names the unknown field `bogusThing`, but carries no `extensions.code` — what
tells the two kinds of GraphQL error apart is the `data` key, not the status: an error a resolver
raises, or the shared validator raises, comes with `data` (`null`, or an object with a null member),
carries one of the stable codes listed in [Chapter 12](12-rest-conventions.md#error-codes), and has
status `200`; a document that fails before any resolver runs has no `data` key, carries no code or
only a code of the GraphQL server itself, and its status changes with `Accept`. A malformed request
is the exception, described in the next paragraph: it carries `BAD_USER_INPUT` and its status is
`400`. A value that is not a number where a number is expected, written as a literal or passed in a
variable, is refused before any resolver runs as well: no `data` key, `BAD_USER_INPUT`, and a status
that changes with `Accept`.

A `POST` whose JSON body the server cannot read as a GraphQL request is answered with HTTP `400`
with no `Accept` header, with `*/*` and with `application/json`, with no `data` key and one error
whose `extensions.code` is `BAD_USER_INPUT` and whose message is the GraphQL server's own. Examples:
a body that is not JSON (`Invalid JSON document.`), a body with no `query` or an empty one
(`Request must contain either a query or a document id.`), and a `query`, `operationName`,
`variables` or `extensions` of the wrong type
(`Invalid 'query' value. Expected string or null, but got Number.`). The server writes no
error-level log entry for these requests.

A `GET` whose `variables` or `extensions` query parameter the server cannot take gets the same
answer: HTTP `400` with those three `Accept` values and with `application/graphql-response+json`,
no `data` key, one error with `BAD_USER_INPUT`, and no error-level log entry. `variables` takes a
JSON object, `null`, or an array whose elements are objects or `null`; `extensions` takes a JSON
object. A value that is not JSON, or is nested more than 64 levels deep, is refused with a message
such as `Invalid 'variables' value. Expected object, array, or null, but got invalid JSON.`; a
value of another kind is named in the message, as in `but got String.`. A parameter that appears
more than once is read as its values joined with commas.

A JSON request body over `Api:MaxJsonBodyBytes` is answered with HTTP `413` and one error whose
`extensions.code` is `PAYLOAD_TOO_LARGE`, in the same `errors` shape; there is no `data` key. That
holds whether the request declared its length or streamed the body, and the message is the fixed
`Request body is too large.`, which names no limit. A body the server stops reading with a
client-error status, declared length or not, answers with that status and one error with
`BAD_USER_INPUT` and the message `The request body could not be read.`: `408` when the client
stops sending and the read times out, `400` when the body arrives broken, such as a chunk with a
bad size. The server writes one warning-level log entry for such a failure. A read that fails in
any other way answers HTTP `500` in the same `errors` shape with `INTERNAL_SERVER_ERROR` and the
masked message, and is logged at error level with the exception.

A `multipart/form-data` request to `/graphql` is refused before its body is read, with HTTP `415`
and one error with `BAD_USER_INPUT` and the message
`GraphQL does not accept multipart requests; upload a file through POST /api/files.`. Files go
through the REST endpoint described in [Chapter 15](15-files-and-media.md).

A request to `/graphql` that no GraphQL handler takes is answered with HTTP `404`, no `data` key
and one error with `NOT_FOUND` and the message `The GraphQL endpoint does not take this request.`:
a `POST` of a media type the GraphQL server does not read, such as `text/plain`, a `GET` without
`query`, and the schema route while the schema is closed. The answer is the same with every
`Accept`, and the server writes no log entry above information level for it.

A request stopped before it reaches the GraphQL server is answered in the `errors` shape too, with
no `data` key, with the status, code and message REST gives the same refusal, and with
`Content-Type: application/json`. A cookie-authenticated `POST` without the `X-Struo-CSRF` header
is HTTP `403` with `FORBIDDEN` and the message `Missing required 'X-Struo-CSRF' header.`. A failure
of the server at this stage, such as a credential store that cannot be reached during
authentication, is HTTP `500` with `INTERNAL_SERVER_ERROR` and the masked message, logged at error
level.

The messages the shared validator raises for the `sort` argument and for relation paths — an unknown
field, an unknown relation, a sort across a to-many relation, a `sort` or `filter` path or a
selection set past `Query:MaxRelationDepth`; see [Chapter 10](10-query-basics.md) and [Chapter
11](11-query-advanced.md) — are stamped `BAD_USER_INPUT` on GraphQL too, taking the first path:
`200` paired with a code. A typed `filter` argument does not take that path: a field the schema does
not have, written inside `filter`, is the request-level error above, with no code. A `sort` or
`filter` path through a relation the caller cannot read is the exception: its code is `FORBIDDEN`,
on that same `200`-with-a-code path (REST answers `403`); a selected relation the caller cannot read
is no error, and the field comes back `null`.

The table puts the cases of this section side by side. Tell them apart by `errors` and
`extensions.code`: two rows share `400`, and the status of two others follows `Accept`.

| Request to `/graphql` | Status | `data` key | `extensions.code` |
|---|---|---|---|
| A resolver or the shared validator refuses it | `200` | Present | A code of Chapter 12 |
| The database cannot serve it | `503` | Present if a resolver met it | `DATABASE_UNAVAILABLE` |
| The document fails before a resolver runs | `400`; `200` with `Accept: application/json` | Absent | None, or the server's own |
| A value that is no number where one is expected | `400`; `200` with `Accept: application/json` | Absent | `BAD_USER_INPUT` |
| A body or query string that is no GraphQL request | `400` | Absent | `BAD_USER_INPUT` |
| A body over the size limit | `413` | Absent | `PAYLOAD_TOO_LARGE` |
| A body the server stops reading | `408` or `400` | Absent | `BAD_USER_INPUT` |
| `multipart/form-data` | `415` | Absent | `BAD_USER_INPUT` |
| A request no GraphQL handler takes | `404` | Absent | `NOT_FOUND` |
| Stopped before the GraphQL server | As on REST | Absent | As on REST |

## Depth caps

Seven independent caps each guard their own concern:

| Limit | Value | Guards against |
|---|---|---|
| Execution depth (`GraphQl:MaxExecutionDepth`) | 12 by default | Selection sets nested too deep; introspection fields exempt |
| Cost (`GraphQl:MaxFieldCost`/`GraphQl:MaxTypeCost`) | 150 by default | Alias amplification: one costly field under many aliases |
| Field repetition (`GraphQl:MaxFieldCycleDepth`) | 3 by default | A query far down relations such as `parent` |
| Relation path depth (`Query:MaxRelationDepth`) | 6 by default | Cross-relation filters and expansion; shared with REST |
| Sort fields (`Query:MaxSortFields`) | 5 by default | Long sorts; shared with REST |
| Relation nodes (`Query:MaxDeepRelations`) | 20 by default | Wide relation expansion; shared with REST |
| Rows per relation (`Query:MaxExpandRows`) | 1000 by default | One relation fetch reading too many rows; shared with REST |

A document over the execution depth limit is rejected before any resolver runs: the message is `The
GraphQL document has an execution depth of N which exceeds the max allowed execution depth of 12.`
with N the depth of the document and 12 the configured `GraphQl:MaxExecutionDepth`; `extensions`
carries `detectedExecutionDepth` and `allowedExecutionDepth`, and there is no `extensions.code`.
Every field level you select counts as one, so `{ categories { items { name } } }` is 3 levels deep.

A document over the cost limit is rejected the same way: `extensions.code` is HotChocolate's
`HC0047`, the message is `The maximum allowed field cost was exceeded.`, and `extensions` carries
`fieldCost` and `maxFieldCost`. Fifty aliases of `articles { items { id } }` cost 550 against the
default limit of 150.

Field repetition is a separate rule, not part of the execution depth limit.
`GraphQl:MaxFieldCycleDepth` sets how many times the same field (the same field name on the same
type) may appear along one path, and the next one is rejected. The default is 3, and the examples
below use it. The simplest case
is the self-referencing `parent`: on a path such as `{ categories { items { parent { parent { parent
{ name } } } } } }`, `parent` nests 3 levels at most. A path that goes back and forth through two
types is bound the same way: `Category.articles` appears 3 times in `{ categories { items { articles
{ category { articles { category { articles { id } } } } } } } }`, which passes validation, and one
more is rejected. The rejected response holds one error with `extensions.code` `HC0087` and the
message `Maximum allowed coordinate cycle depth was exceeded.` A document that exceeds both the
execution depth limit and this rule has both errors in the response, and a document deeper than the
limit that repeats no field more often than the limit allows has only the depth error.

None of these three errors has a `data` key; without `Accept`, with `*/*` or with
`application/graphql-response+json` the status is `400`, with `Accept: application/json` it is
`200`.

Each relation field you select counts as one node of the deep tree, so a query that selects many
relations can hit `MaxDeepRelations` without sending any `deep` argument.

The execution depth, cost and field repetition limits are set under `GraphQl:` (see
[Chapter 4](04-configuration.md)), in configuration only: configuring `GraphQlOptions` in code has
no effect. The cost defaults are measured against the core schema alone: the heaviest ordinary query
costs 33 and a 50-alias amplification costs 550, so 150 sits between them. A fork that adds heavier
queries measures its own heaviest legitimate query, the way `GraphQlCostAnalysisTests` does for the
core, and sets the cost limits just above it.

## Adding your own types and fields

A fork adds to the schema from `Program.cs`. `ConfigureGraphQl` hands you HotChocolate's own `IRequestExecutorBuilder`, so what you write against
it is HotChocolate's API, not a StruoCMS one. It runs after the core schema is registered:

```csharp
using HotChocolate.Types;

public sealed record BuildInfo(string Version);

[ExtendObjectType("Query")]
public sealed class BuildInfoQuery
{
    public BuildInfo GetBuildInfo() => new("1.4.2");
}
```

Register it in `Program.cs` through the callback of `AddStruoCms()`:

```csharp
builder.AddStruoCms(cms => cms.ConfigureGraphQl(graphQl => graphQl
    .AddTypeExtension<BuildInfoQuery>()));
```

`{ buildInfo { version } }` is then served at `/graphql` next to the generated fields.

A field you add to `Mutation` is yours to protect. The CMS's sign-in check and permissions are
attached to the fields it generates, not to the `Mutation` type, so a fork's own field runs for an
anonymous caller unless it checks. Your actions also run after the core's, so a setting you change on
the builder (introspection, the cost and depth rules, the dependency-injection scopes) replaces the
core's. CSRF protection is HTTP middleware and still applies. A mutation that requires a signed-in
caller:

```csharp
[ExtendObjectType("Mutation")]
public sealed class BuildInfoMutation
{
    public string RefreshBuildInfo([Service] IHttpContextAccessor accessor) =>
        accessor.HttpContext?.User.Identity?.IsAuthenticated == true
            ? "refreshed"
            : throw new GraphQLException("Sign in to run this mutation.");
}
```

A type or root field of yours must not reuse a name the schema already has: a collection's generated
types, the shared types such as `Revision`, or the generated root fields such as `articles`. Startup
fails with a `GraphQL name collision` message naming the name; rename yours.

## What's next

Upload, download, and transcoding all stay on the REST side; files and media are the next topic.
