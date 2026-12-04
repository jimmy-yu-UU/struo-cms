# 14. GraphQL API

GraphQL reads the same startup-cached collection metadata as REST to expose a second, strongly typed API. This chapter covers schema generation, queries and mutations, behavioral differences from REST, error shapes, and depth/cost protection.

## Schema generated from metadata

The entire GraphQL schema is generated dynamically at startup from collection metadata — there is no hand-written SDL. For each collection, the host generates an object type, list wrapper, filter input, create input, update input, two root query fields, and four root mutation fields. Junction collections are treated as ordinary collections in the schema (collection-level `Hidden` affects only the admin sidebar, not schema generation).

Naming is completely mechanical — PascalCase for types, camelCase for fields, and a simple English pluralization rule for list fields (consonant + `y` → `ies`; endings in `s`/`x`/`z`/`ch`/`sh` → `+es`; everything else → `+s`, so `category` becomes `categories`):

| Generated artifact | Name pattern | Example (`article`) |
|---|---|---|
| Object type | `<X>` | `Article` |
| List wrapper | `<X>List` | `ArticleList` |
| Filter input | `<X>FilterInput` | `ArticleFilterInput` |
| Create/update input | `<X>CreateInput` / `<X>UpdateInput` | `ArticleCreateInput` |
| Junction read type | `<X><Rel>Link` / `<X><Rel>Junction` | `ArticleTagsLink` |
| Junction write input | `<X><Rel>LinkInput` | `ArticleTagsLinkInput` |
| Relation filter input | `<X><Rel>RelationFilterInput` | `ArticleTagsRelationFilterInput` |
| Junction field name | `<rel>Links` | `tagsLinks` |

### Object fields and SDL type mapping

- **Standard and relation fields**: Every object type exposes `id: ID!` and `version: Long` (declared on every type, though only collections inheriting the audit base resolve a non-null value), every non-hidden, non-excluded own field, every relation, and `translations: [Translation!]` when the collection has a translation sidecar. Nested expanded objects carry `translations` identically and respect the `locale` argument.
- **Resolved file fields**: Every `File`/`Image` field adds a companion resolver field alongside its `ID` scalar (`heroImageId` → `heroImage`, or appending `File` when the name lacks an `Id` suffix); `Files` adds `<name>Files: [File!]`. In queries, resolved file fields respect the query's `locale` argument (returning only that locale's translation) and expand nested selections such as `heroImage { folder { name } }`.
- **List wrapper**: Every `<X>List` exposes four fields: `items`, `total` (32-bit `Int!`), `facets`, and `aggregate`.
- **Interface-to-SDL mappings**:
  - Text-like interfaces and `Time` (UTC instant ending in `Z`) → `String`; `Boolean`/`Checkbox` → `Boolean`; `Date`/`DateTime` → same-named scalars.
  - `Number`/`Slider`/`Rating` follow the underlying CLR type: integer types map to `Int` or `Long`, all others to `Float`.
  - `File`/`Image`/`Uuid` → `ID`; `Json`/`KeyValue` → `Any`.
  - `MultiSelect`, `CheckboxGroup`, `Files`, `Tags` (`[TagItem!]`), and `Repeater` (generating `<X><Field>Item`, omitted if it has no sub-fields) → arrays.
  - `Password`, `Hidden`, and `Divider` never appear in the schema.
- **Translation read shape**: `Translation { locale: String!, fields: Any! }` uses an array (one entry per locale) rather than REST's locale-keyed object.

::: warning Caution: Startup name-collision checks
Every generated GraphQL name must be unique (compared case-sensitively, while collection names themselves must differ case-insensitively). Startup fails with a `MetadataException` in the cause chain naming the clashing collections/names (see [Chapter 5: Defining Collections](05-collections.md)) when:
- Two collections generate the same name (e.g., `article` and `articleList` both generate `ArticleList`; `category` and `categories` both generate query field `categories`).
- A collection clashes with built-in names (e.g., `revision` vs. `Revision`, `query`, `mutation`, `string`, `tagItem`).
- One collection declares the same field name twice on a type (e.g., a `Translations` property on a translatable collection, `[CmsField]` on `Id`, a field/relation named `Version`, or a relation matching an `Image` field name without its `Id` suffix).
:::

## Endpoint and discovery

GraphQL runs at `POST /graphql` inside the same ASP.NET Core host as REST. Schema exposure — both introspection (`__schema`, `__type`) and HotChocolate's `GET /graphql?sdl` plain-text SDL endpoint (a safe `GET` ignored by CSRF middleware) — is gated by `GraphQl:ExposeSchema`. The built-in Nitro browser IDE ignores this switch and runs in Development only:

| Feature / route | Development | Production |
|---|---|---|
| Introspection, `GET /graphql?sdl` | On (default) | Controlled by `GraphQl:ExposeSchema` |
| Nitro browser IDE | On | Always off |

To expose the schema in Production without rebuilding, set `GraphQl__ExposeSchema=true`.

::: warning Caution: Schema exposure, authentication, and CSRF
- **Exposure does not gate execution**: Disabling `GraphQl:ExposeSchema` blocks only introspection and `?sdl` (point codegen and IDE plugins at Development or staging) — anonymous and authenticated `POST /graphql` queries still execute normally in Production.
- **Cookie auth always requires `X-Struo-CSRF`**: Because GraphQL over HTTP uses `POST`, cookie-authenticated requests need `X-Struo-CSRF` for **both queries and mutations** (see [Chapter 12](12-rest-conventions.md)).
- **Bearer tokens**: Even though `/graphql` carries no `[Authorize]` attribute, callers sending `Authorization: Bearer <token>` authenticate as their token identity and are exempt from CSRF.
:::

## Querying: single items, lists, and arguments

- **Single item**: `{collection}(id: ID!, locale: String)`. Missing or soft-deleted IDs return `null` rather than an error (GraphQL's equivalent of REST `404`).
- **List**: Uses the plural collection name with nine arguments — `filter`, `sort: [String!]`, `limit: Int`, `offset: Int`, `search: String`, `locale: String`, `deleted: DeletedFilter` (`EXCLUDE`/`ONLY`/`WITH`, with `ONLY`/`WITH` requiring delete permission), `facets: [String!]`, and `aggregate: AggregateInput`. There is no `fields` or `deep` argument; selection sets drive projection and relation expansion directly.
- **Facets and aggregates**: Available on root list fields only (never on nested to-many lists). `facets` is `[FacetResult!]!` (returning `[]` when omitted) and `aggregate` is `Any` (`null` when omitted), using shared types `FacetResult { field: String!, values: [FacetValue!]! }`, `FacetValue { value: Any, count: Int! }`, and `AggregateInput` (one `[String!]` field per REST op). `Any` preserves raw JSON kinds (numeric facet values return numbers, not strings), and `FacetValue.count` is a checked 32-bit `Int!` so overflow throws rather than wrapping silently.
- **Date and time serialization**: `Date`, `DateTime`, and `Time` inside translation fields, facets (including related fields like `articles.publishedAt` on `categories`), and `min`/`max` aggregates format identically to fields themselves: `Date` as `2026-03-04`, `DateTime`/`Time` as UTC instants ending in `Z` (e.g., `2026-03-04T05:06:07.25Z`, omitting trailing fractional seconds when zero), and null as `null` (`Time` does not support `min`/`max`). Revision `snapshot` formatting is covered in [Chapter 9](09-revisions-and-trash.md).

Single-item query with a many-to-one relation (no arguments) and a nested to-many list with `sort`/`limit`:

```graphql
query { article(id: "01a2079c-7ee6-749b-95b0-b8a92cfca896") { id status version category { name } tags(sort: ["name"], limit: 1) { name } } }
```

Response (IDs are dataset-specific):

```json
{"data":{"article":{"id":"01a2079c-7ee6-749b-95b0-b8a92cfca896","status":"published","version":3,"category":{"name":"Guides"},"tags":[{"name":"release"}]}}}
```

List query combining filter, sort, limit, facets, and aggregates (computed identically to [Chapter 11](11-query-advanced.md)):

```graphql
query { articles(filter: { status: { eq: "published" } }, sort: ["-publishedAt"], limit: 1, facets: ["status"], aggregate: { count: ["publishedAt"] }) { total facets { field values { value count } } aggregate } }
```

## Filtering and differences from REST

GraphQL shares [Chapter 10](10-query-basics.md)'s validator, filter tree, and depth/condition caps, differing only in spelling:

- **Operators**: Underscore-free camelCase — `eq`, `neq`, `in`, `nin`, `lt`, `lte`, `gt`, `gte`, `contains`, `startsWith`, `endsWith`.
- **Nulls, quantifiers, and logic**: `_null`/`_nnull` merge into `isNull: Boolean`; `_some`/`_none` → `some`/`none`; `_junction.<field>` → `junction: { <field>: … }`; `_and`/`_or` → `and`/`or`.
- **Sorting**: Uses the exact same `-field` strings as REST `sort=` via `sort: [String!]`.

### Behavioral differences from REST

1. **`isNull` reads its boolean value**: Unlike REST's `_null`/`_nnull`, `isNull: true` tests `IS NULL` and `isNull: false` tests `IS NOT NULL`.
2. **Filterable interfaces are schema-gated**: GraphQL generates filter inputs only for `Text`, `Textarea`, `Slug`, `Email`, `Url`, `Color`, `Phone`, `Select`, `Radio`, `Number`, `Slider`, `Rating`, `Boolean`, `Checkbox`, `Date`, `DateTime`, `Time`, and `Uuid`. `RichText`, `Markdown`, `Code`, `Json`, `KeyValue`, `MultiSelect`, `CheckboxGroup`, `Tags`, `Files`, `File`, `Image`, and `Repeater` have no GraphQL filter fields (`Hidden`, `Divider`, and `Password` are excluded from the schema).
3. **String and null operators**: String filters (including ID fields like `createdBy`) expose `contains`, `startsWith`, and `endsWith`, but only text columns accept them — using them on non-text columns returns `BAD_USER_INPUT` naming the field and REST-style operator (e.g., `_contains`). Operators given `null` are skipped; passing a list to a scalar operator like `eq` is rejected directly by the GraphQL schema.
4. **Numeric filter types**: Numeric columns use `IntFilter`, `LongFilter` (allowing values above 2^31 − 1, such as file size), or `FloatFilter` according to CLR type.
5. **Relation filter inputs**: Many-to-one relations contribute both their foreign key as `IdFilter` (or the field's own filter type if decorated with `[CmsField]`; omitted if `Hidden = true`, see [Chapter 8](08-relations.md)) and the target's nested filter input; to-many relations contribute only the nested filter input.
6. **Quantifier placement**: `some`/`none` are valid only inside a relation's inner filter — placing them at the root or on a nested list's `filter` argument fails (`'some' is only valid inside a relation filter.`), as does directly nesting one quantifier inside another or passing empty/non-object values.
7. **Junction filters**: Many-to-many relations with exposable junction payload switch to `<Parent><Rel>RelationFilterInput`, adding `junction: <Parent><Rel>JunctionFilterInput` (omitted if no junction field is filterable), flattened to REST's `_junction.<field>`.

Same-row quantifier (`some` + `junction`) paired with `tagsLinks`:

<!-- capture: ch14-some-junction -->
```text
$ POST /graphql
body:
{"query": "query { articles(filter: { tags: { some: { name: { eq: \"howto\" }, junction: { note: { eq: \"hero\" } } } } }) { total items { id status tagsLinks { node { name } junction { note } } } } }"}
{"data":{"articles":{"total":1,"items":[{"id":"01a2079c-7ee6-749b-95b0-b8a92cfca896","status":"published","tagsLinks":[{"node":{"name":"howto"},"junction":{"note":"hero"}}]}]}}}
HTTP_STATUS:200
```

## Nested to-many list arguments

Nested to-many relation fields carry four arguments — `filter`, `sort: [String!]`, `limit: Int`, `offset: Int` — compiled from the selection tree into the same nested expansion spec as REST `deep=` (a nested `offset` exceeding `Query:MaxOffset` fails with `BAD_USER_INPUT`). Many-to-one relations are always argument-free object fields.

Selecting the same relation twice at the same level (e.g., `tags` and `tagsLinks`, or via aliases) merges into one expansion, and **only the first occurrence's** `filter`/`sort`/`limit`/`offset` arguments apply.

## Mutations: create, update, delete

Every collection exposes four mutations, plus `revert<X>` when revisions are enabled. **Every mutation requires an authenticated caller** (session cookie or bearer token) regardless of grants on the `public` role — anonymous mutations receive `UNAUTHORIZED` before permission checks run.

| Mutation | Signature |
|---|---|
| `create<X>` | `(input: <X>CreateInput!, locale: String): <X>` |
| `update<X>` | `(id: ID!, input: <X>UpdateInput!, locale: String): <X>` |
| `delete<X>` | `(id: ID!, purge: Boolean): Boolean` |
| `restore<X>` | `(id: ID!): <X>` |
| `revert<X>` | `(id: ID!, revisionNumber: Int!, version: Long): <X>` |

- **Inputs and partial updates**: `CreateInput` exposes writable own fields, non-read-only/non-audit/non-soft-delete many-to-one foreign keys, many-to-many `[ID!]` arrays, and typed translations; `UpdateInput` adds `version: Long` (omitted or `null` skips concurrency checks). Resolvers strip HotChocolate's auto-populated `null`s so only caller-supplied keys reach the service layer (including nested inputs), preserving [Chapter 12](12-rest-conventions.md)'s partial-update rules. `locale` appears only on single-item query, list query, `create`, and `update`.
- **Numeric and `version` validation**: Invalid numeric values are rejected before the resolver runs without writing (never logged as server faults; inspect `extensions.code` rather than HTTP status):
  - **Literal `version` values**: An invalid literal written in `UpdateInput.version` or `revert<X>(version: ...)` (`1.5`, `"abc"`, `true`, or an integer outside the 64-bit range) returns `INVALID_VERSION`.
  - **Variables and all other numeric slots**: Any invalid value passed as a variable (including `version`, because a variable error cannot name the target field) or written as a literal in any other `Int`/`Long`/`Float` slot (`limit`, `offset`, `revisionNumber`, filter operands, list elements) returns `BAD_USER_INPUT`.
- **Idempotency**: `delete`/`restore` on unknown IDs return `false`/`null` rather than throwing. Deleting an already-trashed item still returns `true` (without bumping `version` or recording a revision). `purge` defaults to `false`.
- **Permissions and uploads**: `AdminOnly` writes require a super-admin, and restrict-blocked deletes return `CONFLICT`. File uploads remain REST-only (see [Chapter 15](15-files-and-media.md)).

::: info Info: Mutation return values without read permission
`create` and `update` re-read the item after writing so the node matches a query response. If the caller holds write permission (or delete for `restore<X>`) but **no read grant** on the collection, the returned node populates only `id` and `version` — every other field (including lists) returns `null` with no `errors`, since the write succeeded. A `null` there means unreadable, not empty (REST returns `{ id, version }`; see [Chapter 13](13-rest-endpoints.md)).
:::

### Payload-bearing many-to-many links: `<rel>Links`

Whenever a many-to-many junction declares at least one exposable payload field (omitted if all payload fields are hidden or unmappable), the schema adds a `<rel>Links` pair alongside plain-ID `<rel>`/`[ID!]`:

- **Read**: `<rel>Links: [<Parent><Rel>Link!]` with `{ node: <Target>!, junction: <Parent><Rel>Junction }` (`junction` is `null` if the caller cannot read the junction collection). Selecting `<rel>Links` triggers relation expansion even if `node` is not selected.
- **Write**: `<rel>Links: [<Parent><Rel>LinkInput!]` with `{ id: ID!, …writable payload fields }`, converted to REST's mixed-array write shape. If a mutation supplies both `<rel>` and `<rel>Links`, **`<rel>Links` always takes precedence** — even an explicit `<rel>Links: null` overrides a simultaneously provided `<rel>` array.

SDL excerpt for the Blog sample's `Article.tags`:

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

Corresponding fields on `Article`:

```graphql
tags(filter: TagFilterInput, sort: [String!], limit: Int, offset: Int): [Tag!]
tagsLinks: [ArticleTagsLink!]
```

Replacing tag links with payload via `tagsLinks`:

<!-- capture: ch14-update-tagslinks -->
```text
$ POST /graphql
body:
{"query": "mutation { updateArticle(id: \"01a2079c-7ee6-749b-95b0-b8a92cfca896\", input: { tagsLinks: [{ id: \"01a2079c-7eda-7db8-be61-b1683556f728\", note: \"editor pick\" }] }) { id tagsLinks { node { name } junction { note } } } }"}
{"data":{"updateArticle":{"id":"01a2079c-7ee6-749b-95b0-b8a92cfca896","tagsLinks":[{"node":{"name":"release"},"junction":{"note":"editor pick"}}]}}}
HTTP_STATUS:200
```

`tagsLinks` replaces the whole set of tag links: the `howto` link, not in the sent array, is removed. Sending both `tags: ["<howto's id>"]` and `tagsLinks: null` lets `tagsLinks: null` win — the links stay unchanged and the `tags` array is not applied.

## Translations

Translatable collections expose `translations: [<X>TranslationInput!]` on create and update inputs (`{ locale: String!, fields: <X>TranslationFieldsInput }`), mirroring the read array. Translatable own fields never appear directly at the input root:

- **Create**: Must supply the default locale; duplicate locales fail with `BAD_USER_INPUT`.
- **Update and locale deletion**: Prunes unsent keys before merging field by field — sent fields update, omitted fields stay untouched, explicit `null` clears a field, and `fields: null` deletes that locale's translation (default locale cannot be deleted; missing rows are skipped; omitting `fields` is rejected; see [Chapter 7](07-i18n.md)).
- **Errors and revert**: Missing required translations return `extensions.code: "BAD_USER_INPUT"` with `extensions.details` (`{ field, message, locale }`). `revert{X}` deletes locales absent from the snapshot, matching REST.

## Revisions

Collections with `Revisions = true` gain three fields:

- `{collection}Revisions(id: ID!): [Revision!]!` — newest-to-oldest metadata list (`snapshot` is always `null`).
- `{collection}Revision(id: ID!, revisionNumber: Int!): Revision` — single revision with its structured `snapshot`.
- `revert{X}(id: ID!, revisionNumber: Int!, version: Long): X` — applies the snapshot and returns the reverted item.

The shared `Revision` type exposes `{ revisionNumber, operation, createdAt, createdBy, sourceRevisionNumber, snapshot }`, with `sourceRevisionNumber` populated only on records created by a revert.

## Error shapes

In GraphQL, distinguish error categories by **presence of the `data` key and `extensions.code`** rather than the HTTP status line. Every error entry also includes `extensions.traceId` matching the 32-character request ID from [Chapter 12](12-rest-conventions.md) (omitted from examples below).

### 1. Resolver and shared-validator errors (`data` present, HTTP `200`)

An anonymous query against an unreadable collection still returns HTTP `200` with the error inside `errors`:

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

- GraphQL's error filter maps resolver exceptions using [Chapter 12](12-rest-conventions.md#error-codes)'s stable code table, masking unknown exceptions and search-provider failures while logging full server-side details. `SEARCH_UNAVAILABLE` also returns HTTP `200` with its code.
- **Exception — `DATABASE_UNAVAILABLE`**: Any response carrying this code in `errors` is sent as HTTP `503` with a `Retry-After` header, even when other root fields resolved into `data`.
- Shared-validator errors on `sort`, relation paths, and depth return `BAD_USER_INPUT` (`200`). Traversing an unreadable relation in `sort` or `filter` returns `FORBIDDEN` (`200`), whereas selecting an unreadable relation field in the selection set returns `null` without error.

### 2. Pre-resolver document errors (no `data` key)

Documents failing before any resolver runs — unknown fields, execution depth exceeded, batch size exceeded (`HC0009`), parse failures (`HC0011`), or cost exceeded (`HC0047`) — omit `data`. Their HTTP status follows `Accept`: `400` without `Accept`, with `*/*`, or with `application/graphql-response+json`, and `200` with `Accept: application/json`:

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

Unknown fields inside typed `filter` inputs produce this uncoded request-level error. Non-numeric values in numeric slots (literals or variables) also omit `data` and follow `Accept`, while carrying `extensions.code: "BAD_USER_INPUT"`.

### Summary of `/graphql` error shapes

| Request scenario | HTTP status | `data` key | `extensions.code` |
|---|---|---|---|
| Resolver or shared validator rejects | `200` | Present | Chapter 12 code |
| Database unavailable | `503` | Present if hit in resolver | `DATABASE_UNAVAILABLE` |
| Document fails pre-resolver | `400` (`200` for `application/json`) | Absent | None, or server code |
| Non-numeric in numeric slot | `400` (`200` for `application/json`) | Absent | `BAD_USER_INPUT` |
| Body/query not a GraphQL request | `400` | Absent | `BAD_USER_INPUT` |
| JSON body over size cap | `413` | Absent | `PAYLOAD_TOO_LARGE` |
| Body read aborted / timed out | `408` or `400` | Absent | `BAD_USER_INPUT` |
| `multipart/form-data` | `415` | Absent | `BAD_USER_INPUT` |
| No GraphQL handler matches | `404` | Absent | `NOT_FOUND` |
| Stopped before GraphQL server | Same as REST | Absent | Same as REST |

::: details Advanced details: HTTP-level and malformed-request error rules
- **Malformed POST JSON**: Returns HTTP `400` (with no `Accept`, `*/*`, or `application/json`), no `data`, `BAD_USER_INPUT`, and no error-level log. Examples: `Invalid JSON document.`, `Request must contain either a query or a document id.`, and `Invalid 'query' value. Expected string or null, but got Number.` (same for `operationName`, `variables`, `extensions`).
- **Malformed GET `variables`/`extensions` and variable batching**: Returns HTTP `400` across all four `Accept` values (including `application/graphql-response+json`), no `data`, `BAD_USER_INPUT`, and no error-level log. `variables` accepts a JSON object, `null`, or an array of objects/`null` (variable batching is supported; cost summing is described under "Depth and cost caps" below); `extensions` accepts a JSON object. Invalid JSON or nesting past 64 levels returns `Invalid 'variables' value. Expected object, array, or null, but got invalid JSON.`; wrong JSON kinds name the received kind (e.g., `but got String.`); repeated query parameters join with commas.
- **Size cap and read failures**: Exceeding `Api:MaxJsonBodyBytes` (declared length or streamed) returns `413` / `PAYLOAD_TOO_LARGE` with `Request body is too large.` (no limit value). Client read timeouts (`408`) or malformed chunks (`400`) return `BAD_USER_INPUT` with `The request body could not be read.` and log one Warning. Other read failures return `500` / `INTERNAL_SERVER_ERROR` with the masked message and log an error.
- **Unsupported media and unmatched routes**: `multipart/form-data` is rejected before reading the body with `415` / `BAD_USER_INPUT` and `GraphQL does not accept multipart requests; upload a file through POST /api/files.` (see [Chapter 15](15-files-and-media.md)). Requests no GraphQL handler accepts (e.g., `text/plain` POST, `GET` without `query`, or closed schema routes) return `404` / `NOT_FOUND` with `The GraphQL endpoint does not take this request.` regardless of `Accept`, logging nothing above Information.
- **Pre-GraphQL middleware rejections**: Return `Content-Type: application/json`, no `data`, and `errors` matching REST's status, code, and message — missing `X-Struo-CSRF` returns `403` / `FORBIDDEN` (`Missing required 'X-Struo-CSRF' header.`); middleware faults such as unreachable credential stores return `500` / `INTERNAL_SERVER_ERROR` (masked and logged at error level).
:::

## Depth and cost caps {#depth-caps}

Eight independent caps guard query resource usage:

| Limit | Default | Guards against |
|---|---|---|
| Execution depth (`GraphQl:MaxExecutionDepth`) | `12` | Deep selection sets (introspection exempt) |
| Cost (`GraphQl:MaxFieldCost` / `MaxTypeCost`) | `150` | Alias amplification of costly fields |
| Field cycle (`GraphQl:MaxFieldCycleDepth`) | `3` | Deep self- or mutual-reference loops |
| Batch size (`GraphQl:MaxBatchSize`) | `50` | Oversized variable batches |
| Relation depth (`Query:MaxRelationDepth`) | `6` | Cross-relation filters/expansion (shared) |
| Sort fields (`Query:MaxSortFields`) | `5` | Excessive sort keys (shared with REST) |
| Relation nodes (`Query:MaxDeepRelations`) | `20` | Wide relation expansion (shared) |
| Rows per relation (`Query:MaxExpandRows`) | `1000` | Large relation fetches (shared with REST) |

The first four GraphQL-specific caps fail pre-resolver (no `data` key; HTTP status follows the `Accept` rule under "Pre-resolver document errors" above):

- **Execution depth**: Counts every selected field level (e.g., `{ categories { items { name } } }` is depth 3). Violations return `The GraphQL document has an execution depth of N which exceeds the max allowed execution depth of 12.` with `detectedExecutionDepth` and `allowedExecutionDepth` in `extensions` (no `extensions.code`).
- **Field cost**: Violations return `HC0047` with `The maximum allowed field cost was exceeded.` plus `fieldCost` and `maxFieldCost` in `extensions` (50 aliases of `articles { items { id } }` cost 550 vs. the 150 cap). For variable batches, `fieldCost` and `typeCost` are summed across all variable sets before comparing against the caps.
- **Field cycle depth**: Limits how many times the same field on the same type may appear along one path (default 3), catching both self-references (`parent` nested 3 deep passes; 4th fails) and mutual cycles (`Category.articles` appearing 3 times in `articles → category → articles → category → articles` passes; a 4th fails). Violations return `HC0087` with `Maximum allowed coordinate cycle depth was exceeded.`. Exceeding both execution depth and cycle depth returns both errors; exceeding only depth returns only the depth error.
- **Batch size**: Caps variable sets per request at `GraphQl:MaxBatchSize` (default `50`, range `1`–`1024`). Exceeding it returns `HC0009` with `The batch size exceeds the maximum allowed batch size of N.`.

::: warning Caution: Configuring limits and tuning cost caps
- **Configuration-only**: `GraphQl:MaxExecutionDepth`, `MaxFieldCost`, `MaxTypeCost`, `MaxFieldCycleDepth`, and `MaxBatchSize` must be set via configuration/environment variables (see [Chapter 4](04-configuration.md)); configuring `GraphQlOptions` in code has no effect.
- **Selections count toward `MaxDeepRelations`**: Every selected relation field counts as a node in the `deep` tree, so wide selection sets can hit `Query:MaxDeepRelations` even without passing a `deep` argument.
- **Tuning cost caps**: The default `150` is calibrated against the core schema (heaviest legitimate query costs 33; a 50-alias amplification costs 550). If your fork adds heavier legitimate queries, benchmark them like `GraphQlCostAnalysisTests` and raise the cost limit just above your heaviest query.
:::

## Adding your own types and fields

Forks can extend the GraphQL schema from `Program.cs` via `AddStruoCms(cms => cms.ConfigureGraphQl(...))`, which exposes HotChocolate's `IRequestExecutorBuilder` after core schema registration completes.

Keep three caveats in mind:

- **Name collisions**: Custom types and root fields must not reuse any generated type, shared type (such as `Revision`), or generated root field (such as `articles`), or startup fails with `GraphQL name collision` naming the colliding name.
- **Protect custom mutations yourself**: CMS authentication and RBAC attach only to generated fields—custom `Mutation` fields run anonymously unless you check auth explicitly (HTTP-level CSRF middleware still applies).
- **Core overrides**: Because `ConfigureGraphQl` runs after core setup, changing introspection, cost, depth, or DI scope settings on the builder overrides core defaults.

For full query and authenticated mutation examples, see [Chapter 18: Extension Points](18-extension-points.md).

## What's next

File upload, download, and image transformation remain on the REST side — see [Chapter 15: Files and Media](15-files-and-media.md).
