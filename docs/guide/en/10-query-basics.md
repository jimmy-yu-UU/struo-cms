# 10. Querying: Filters, Sorting and Pagination

This chapter covers query syntax for list endpoints, how filtering and sorting work together, and how pagination is calculated. REST and GraphQL share the exact same query semantics.

## Writing a query

List endpoints support two equivalent request shapes. Both parse into the same query model and pass through the same field allowlist before any SQL is generated.

### Query string (`GET`)

`GET /api/items/{collection}` accepts bracket-notation parameters in the form `filter[<field or relation path>][<operator>]=<value>` (see "Query parameter overview" below for all supported parameters). Here is an example combining a filter, a descending sort, and pagination:

<!-- capture: ch10-filter-published-sort-limit -->
```text
$ GET /api/items/article?filter[status][_eq]=published&sort=-publishedAt&limit=1&offset=0
{"success":true,"data":[{"id":"01a2079c-7f36-7c6b-8ef8-eae481708312","version":0,"status":"published","publishedAt":"2026-06-01T00:00:00Z","heroImageId":null,"regions":[],"audiences":[],"keywords":[],"attributes":null,"meta":{},"gallery":[],"faqs":[],"createdAt":"2026-11-23T08:53:46.423328Z","createdBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","updatedAt":"2026-11-23T08:53:46.423377Z","updatedBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","translations":{"en":{"title":"Release notes","body":null,"seoTitle":null,"seoMetaDescription":null,"seoOgImageId":null,"seoOgImage":null}}}],"meta":{"total":2,"limit":1,"offset":0}}
HTTP_STATUS:200
```

Only the top-sorted published article is returned. `meta.total` is `2` (the total number of rows matching the filter), while `limit` and `offset` reflect the effective, clamped pagination values. Subsequent examples in this chapter reuse the same sample dataset; actual `id` values will differ in your environment.

### JSON request (`POST .../query`)

`POST /api/items/{collection}/query` accepts the same query model as a JSON object whose keys map one-to-one to the query-string parameters. You must use this endpoint whenever you need `_and`/`_or` logical groups, or when giving a `deep` relation its own `fields`, `filter`, `sort`, `limit`, `offset`, or nested `deep`. Written as JSON, the query above looks like this:

```json
{
  "filter": { "status": { "_eq": "published" } },
  "sort": ["-publishedAt"],
  "limit": 1,
  "offset": 0
}
```

The request body must be a JSON object with strict key and type rules:

| Key | Root body | `deep` relation entry | Expected JSON type |
|---|---|---|---|
| `filter`, `deep` | Allowed | Allowed | Object |
| `fields`, `sort` | Allowed | Allowed | Array of strings |
| `limit`, `offset` | Allowed | Allowed | 32-bit integer |
| `search` | Allowed | Not allowed | String |
| `facets`, `aggregate` | Allowed | Not allowed | See Chapter 11 |

- **Type validation**: Passing the wrong JSON kind returns `400` naming the offending key, so a non-object `filter` never silently falls back to returning every row.
- **Null and out-of-range handling**: Setting any root key to `null` treats the key as omitted. Inside `deep`, a `null` relation entry expands that relation with default settings (identical to `{}`). Fractional numbers or numbers outside the 32-bit integer range are treated as omitted, matching query-string behavior.
- **Unknown keys**: Key matching is case-sensitive. Any unrecognized key — even with a `null` value — returns `400`, naming the key (including its `deep` path when nested) and listing the keys accepted at that level.

::: info Info: Read-only access and repeated query keys
- **Both forms are reads**: Neither `GET` nor `POST .../query` requires authentication if the collection allows public reads — both require only a read grant. Despite using `POST`, `POST .../query` never requires a write grant.
- **Repeated query-string keys**: Duplicate keys are joined with commas before parsing. For example, `filter[status][_eq]=a&filter[status][_eq]=b` becomes the single value `a,b`, not two separate conditions, and does not raise an error.
- **GraphQL syntax**: Examples throughout this chapter use the query-string format. GraphQL implements identical semantics with underscore-free names (for example, `eq` instead of `_eq` and `some` instead of `_some`); see [Chapter 14: GraphQL](14-graphql.md).
:::

## Query parameter overview

A list query is composed of the following parameters:

- **`filter`**: Filters rows by field or relation path (covered in this chapter).
- **`search`**: Builds an OR group of `_contains` conditions across the collection's searchable, non-hidden fields, then ANDs it with `filter` (using the same matching rules as `_contains`). Ignored without error if the collection has no searchable fields; translatable fields are matched via the translation sidecar in the query's resolved locale.
- **`sort`**: Orders results by one or more fields (see "Sorting" below).
- **`limit` / `offset`**: Controls pagination (see "Pagination and `meta`" below).
- **`fields`**: Projects only selected fields on the collection (see [Chapter 11: Advanced Querying](11-query-advanced.md)).
- **`deep`**: Batch-expands related items (see [Chapter 8: Relations](08-relations.md) for the mechanism and [Chapter 11: Advanced Querying](11-query-advanced.md) for full syntax).
- **`facets` / `aggregate`**: Computes facet counts and aggregate summaries over the same filtered result set (see [Chapter 11: Advanced Querying](11-query-advanced.md)).

## Operators and type rules

Operator tokens are identical in query strings and JSON (see Chapter 14 for GraphQL spellings). **Operators are case-sensitive** — `_EQ` or `_startsWith` is rejected with `Unknown operator '<token>'.` — whereas **field names are case-insensitive** everywhere.

| REST operator | Meaning |
|---|---|
| `_eq` / `_neq` | Equal to / not equal to |
| `_in` / `_nin` | In list / not in list |
| `_lt` / `_lte` | Less than / less than or equal to |
| `_gt` / `_gte` | Greater than / greater than or equal to |
| `_null` / `_nnull` | Is null / is not null |
| `_contains` | Contains substring |
| `_starts_with` | Starts with substring |
| `_ends_with` | Ends with substring |

### Supported operators by field type

Which operators a field accepts depends on how its column stores values:

| Operators | Text | Structured | Other |
|---|---|---|---|
| `_eq`, `_neq` | Yes | Yes | Yes |
| `_lt`, `_lte`, `_gt`, `_gte` | Yes | Yes | Yes |
| `_in`, `_nin` | Yes | 400 | Yes |
| `_null`, `_nnull` | Yes | Yes | Yes |
| `_contains`, `_starts_with`, `_ends_with` | Yes | Yes | 400 |

- **Text fields**: `string` properties, including `Json` fields and `string` properties marked `[SugarColumn(IsJson = true)]`. All text fields support `_in` and `_nin`.
- **Structured fields**: Properties of a structured type as defined in [Chapter 6](06-field-types.md#how-a-property-decides-its-column), backing multi-value interfaces (`MultiSelect`, `CheckboxGroup`, `Tags`, `KeyValue`, `Files`, `Repeater`) or `Hidden`, stored as JSON. String operators match against the stored JSON text; `_in`/`_nin` return `400`.
- **Other fields**: Numbers, booleans, `Guid`, date-times, and many-to-one foreign-key properties (which follow the rules under "Type conversion and date-time handling" below). Using a string operator on these returns `400`, naming the field and operator and listing the accepted operators. `_in`/`_nin` on any type outside the supported conversion types also returns `400`.

::: tip Tip: Filtering date and time fields
To match a specific day on a general `DateTime` column, use a range instead of `_starts_with`:
`filter[createdAt][_gte]=2026-03-04&filter[createdAt][_lt]=2026-03-05`.

For fields using the `Date` interface (stored at UTC midnight by the admin SPA), you can filter directly by calendar date, such as `filter[eventDate][_eq]=2026-05-10`. For `Time` fields, pass the full timestamp such as `filter[openAt][_eq]=1970-01-01T09:30:00Z`.
:::

### String matching behavior

`_contains`, `_starts_with`, and `_ends_with` always match **plain text**, not wildcard patterns. Across SQLite, PostgreSQL, MySQL, MariaDB, and SQL Server, `%`, `_`, `[`, and `\` are treated literally: `_contains=100%` matches rows containing the literal characters `100%`, and `_contains=a_c` does not match `abc`. An empty string matches every non-null row. Case sensitivity depends on the database backend:

| Backend | Comparison of `a` and `A` |
|---|---|
| SQLite | Equal (ASCII letters only) |
| PostgreSQL | Case-sensitive (different) |
| MySQL, MariaDB, SQL Server | Equal under the default collation |

### Accepted value shapes and `_null` / `_nnull`

| Input value | Operators | Result |
|---|---|---|
| JSON `null` | All except `_null`, `_nnull` | `400` naming `_null` and `_nnull` |
| Literal text `null` or `[null]` | All, on text or structured fields | Matched as plain text |
| List (array) | `_in`, `_nin` | Matched element by element |
| List (array) | `_null`, `_nnull` | Ignored |
| List (array) | Every other operator | `400` |
| JSON object (standalone or in a list) | All | `400` |
| String | `_in`, `_nin` | Parsed as a comma-separated list |

`_in`/`_nin` accept a comma-separated list in query strings and a JSON array in JSON bodies. In a query string, commas split elements; inside a JSON array, commas stay part of each element, so `["a,b"]` is treated as a single value.

::: warning Caution: `_null`/`_nnull` and literal `null` in query strings
- **`_null` and `_nnull` ignore their value**: Both translate strictly to `IS NULL` and `IS NOT NULL`. Passing `filter[publishedAt][_null]=false` is identical to `=true` — it **never** flips to "is not null." The only value they reject is a JSON object (`400`); `null` and lists are ignored.
- **Query strings cannot send JSON `null`**: `filter[code][_eq]=null` compares the column against the literal word `"null"` rather than testing `IS NULL`. Always use `_null` or `_nnull` to test for NULL.
:::

<!-- capture: ch10-filter-publishedat-null -->
```text
$ GET /api/items/article?filter[publishedAt][_null]=true
{"success":true,"data":[{"id":"01a2079c-7f48-70b5-918e-8342d5dfebc0","version":0,"status":"draft","publishedAt":null,"heroImageId":null,"regions":[],"audiences":[],"keywords":[],"attributes":null,"meta":{},"gallery":[],"faqs":[],"createdAt":"2026-11-23T08:53:46.440681Z","createdBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","updatedAt":"2026-11-23T08:53:46.440782Z","updatedBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","translations":{"en":{"title":"Draft piece","body":null,"seoTitle":null,"seoMetaDescription":null,"seoOgImageId":null,"seoOgImage":null}}}],"meta":{"total":1,"limit":25,"offset":0}}
HTTP_STATUS:200
```

Changing `_null]=true` to `_null]=false` returns the exact same row with `meta.total` still `1`.

### Type conversion and date-time handling

Except for `_null`/`_nnull`, every filter value is converted to the field's CLR type before hitting SQL (for instance, a `Guid` foreign key compares `uuid = uuid`, not as text). Supported conversion types are `Guid`, `int`, `long`, `short`, `byte`, `bool`, `DateTime`, `decimal`, `double`, and `float`; `string` properties compare as text.

- **Invalid values fail fast**: Values that fail conversion — such as `abc` for an integer, out-of-range numbers, `NaN` for a float, or unparseable date text — return `400` naming the field and never reach the database.
- **Culture-invariant parsing**: Always send numbers with `.` as the decimal separator regardless of server locale (the host also pins its default culture to invariant at startup). Booleans accept `true`, `false`, `1`, or `0`.
- **Operators are independent of field interfaces**: `_gt` is valid on a `Text` field and executes as a string comparison.
- **Date-time instants (UTC)**:
  - **Filter comparisons**: On `DateTime` fields, `_eq`, `_neq`, `_gt`, `_gte`, `_lt`, `_lte`, `_in`, and `_nin` compare exact instants—values with `Z` or an offset evaluate at that instant, while timezone-less values are treated as UTC, independent of both the database server and API host time zones.
  - **Read/write format**: All REST responses serialize `DateTime` values as UTC instants ending in `Z`. On write, `2026-10-14T10:00:00+08:00` is stored and read back as `2026-10-14T02:00:00Z`.

::: details Advanced details: Empty lists, text `_nin` restrictions, and parameter name collisions
- **Empty lists and duplicates**:
  - An empty list carries no values: `_in` matches zero rows, and `_nin` adds no condition.
  - A `null` list element or nested array returns `400`; duplicate values in a text list are bound only once.
  - On text fields, numeric or boolean elements (or passing a number/boolean instead of a list) return `400` naming the field. Passing a string instead of an array parses it as a comma-separated list (`"a,b"` yields two values).
  - On non-text fields, empty elements in a query-string list (`1,,2` or a lone `,`) return `400`.
- **Text lists and `_nin` inside `_or`**:
  - `_in`/`_nin` on text fields bind each value as an individual SQL parameter, so quotes, backslashes, commas, empty strings, and literal `null`/`[null]` match exact column text.
  - A text `_nin` cannot be placed inside an `_or` group because it expands into a conjunction of inequalities (`col <> v1 AND col <> v2 …`) that cannot sit inside a single-level OR group. Attempting this returns `400` advising you to move it to the root level or into `_and`. Text `_in` inside `_or` is supported.
  - Because text `_nin` evaluates as an inequality, rows where the column is `NULL` never match.
- **Columns differing only by trailing digits**: SqlSugar generates parameter names from the column name plus a positional suffix. If a query combines two fields such as `address` and `address2` in a way that produces colliding parameter names, the request returns `400` naming both fields. When their generated names do not collide, both fields work normally.
:::

## `_and` and `_or` logical groups

In query strings, separate `filter[...]` keys are ANDed by default (even on the same field with different operators). To express OR logic, or to apply the same operator to the same field multiple times, use `_and`/`_or` in `POST .../query`:

```json
{"filter":{"_or":[{"status":{"_eq":"draft"}},{"categoryId":{"_eq":"01a2079c-7ebb-7ddb-a3b3-f9677322a32a"}}]}}
```

Posting this body to `/api/items/article/query` matches all three articles (the draft satisfies the first branch, and all three belong to `Guides`, satisfying the second), yielding `meta.total: 3`.

### Nesting and size limits

| Limit | Default | Scope |
|---|---|---|
| Logical nesting depth | 1 level | Per scope (resets inside quantifiers) |
| Condition count (`Query:MaxFilterConditions`) | 50 | REST: root + all `deep`; GraphQL: per query field |
| List values (`Query:MaxInValues`) | 500 | REST: root + all `deep`; GraphQL: per query field |

- **Single level of nesting**: A child inside `_and`/`_or` cannot itself be another logical group (`Nested logical groups are not supported; use a single level of _and/_or over field conditions.`). The inner filter of a `_some`/`_none` quantifier starts a fresh scope and may contain its own single level of `_and`/`_or`.
- **Condition count**: Counts every leaf comparison across `_and`/`_or` branches and quantifier inner filters (`Too many filter conditions (max 50).`). Cross-relation filters have no separate count cap because each adds a nested subquery rather than fetching an ID set.
- **List values**: Counts every `_in`/`_nin` item (comma-separated items in query strings, array elements in JSON), failing with `Too many values in _in/_nin filters (max 500, Query:MaxInValues).`.

::: details Advanced details: Filter shape error messages
- An empty `filter` object returns `Empty filter object.` (omitting `filter` altogether is valid).
- A field value must be an operator object: `{"status":"draft"}` returns `Filter for field 'status' must be an object of operators.`, and `{"status":{}}` returns `Filter for field 'status' has no operator.`.
- `_and`/`_or` must hold an array; otherwise `'_or' must be an array.`.
- Query-string keys missing a field or operator segment return `Malformed filter key 'filter[status]'.`.
:::

## Relation paths: per-segment vs. `_some` / `_none`

[Chapter 8: Relations](08-relations.md) explains how dotted paths push down into nested subqueries. The key behavioral distinction is whether multiple conditions can match *different* related rows or must match the *same* row.

### Matched per segment (dotted paths)

With plain dotted paths, separate conditions can be satisfied by different related rows. For example:
`filter[tags.name][_eq]=howto&filter[tags._junction.note][_eq]=hero`
returns both "Release notes" and "Getting started" — it only requires the article to have *any* tag named `howto` and *any* tag link whose note is `hero`, not necessarily the same tag.

### Bound to the same row (`_some` / `_none`)

A quantifier compiles its entire inner filter into a single subquery, requiring every condition inside it to hold on the **same** related row. `_none` negates that subquery (so an item with zero related rows also satisfies `_none`). Rewriting the example above with `_some`:

<!-- capture: ch10-some-quantifier-junction -->
```text
$ GET /api/items/article?filter[tags._some.name][_eq]=howto&filter[tags._some._junction.note][_eq]=hero
{"success":true,"data":[{"id":"01a2079c-7ee6-749b-95b0-b8a92cfca896","version":0,"status":"published","publishedAt":"2026-03-01T00:00:00Z","heroImageId":null,"regions":[],"audiences":[],"keywords":[],"attributes":null,"meta":{},"gallery":[],"faqs":[],"createdAt":"2026-11-23T08:53:46.343476Z","createdBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","updatedAt":"2026-11-23T08:53:46.343529Z","updatedBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","translations":{"en":{"title":"Getting started","body":null,"seoTitle":null,"seoMetaDescription":null,"seoOgImageId":null,"seoOgImage":null},"zh-TW":{"title":"開始使用","body":null,"seoTitle":null,"seoMetaDescription":null,"seoOgImageId":null,"seoOgImage":null}}}],"meta":{"total":1,"limit":25,"offset":0}}
HTTP_STATUS:200
```

Only "Getting started" matches, because its `howto` tag link carries the note `hero`. On "Release notes," the note `hero` belongs to its `release` tag rather than `howto`.

`_some`/`_none` also work on many-to-one relations: `_some` behaves like an equivalent dotted path, while `_none` matches rows where either no target satisfies the condition or the foreign key is `NULL`.

### Syntax and reserved words

- **JSON syntax**: A quantifier sits as a key inside the relation object (`{"tags":{"_some":{...}}}`), holding a complete filter rooted at the target collection. It recursively supports dotted paths, nested `_some`/`_none`, `_junction.<field>`, and one level of `_and`/`_or`. A single relation object can include both `_some` and `_none` (ANDed together).
- **Query-string syntax**: A quantifier appears as a path segment (`filter[tags._some.name][_eq]=howto`). Conditions sharing the same `(prefix, quantifier)` pair (case-insensitive prefix) are grouped into one quantifier. Each `(prefix, quantifier)` pair can appear only once per query string; to write multiple independent same-row conditions on the same relation, combine them with `_and` in a JSON body:

  ```json
  {"filter":{"_and":[{"tags":{"_some":{"name":{"_eq":"howto"},"_junction.note":{"_eq":"hero"}}}},{"tags":{"_some":{"name":{"_eq":"release"}}}}]}}
  ```

- **Reserved names**: `_and`, `_or`, `_some`, `_none`, `_junction`, and their underscore-free GraphQL equivalents are reserved (case-insensitively) and cannot be used as field or relation names; violations fail at startup ([Chapter 5](05-collections.md)).

::: details Advanced details: Quantifier error messages
- Empty or non-object value: `'tags._some' must be a non-empty filter object.`
- Mixing a quantifier with scalar operators on the same field object: `'tags' mixes a relation quantifier with scalar operators; a relation path has no scalar operators.`
- Misplaced quantifier segment:
  - `'tags._some': '_some' must be followed by a condition on the related collection.`
  - `'_some.name': '_some' must follow a relation name.`
:::

### `_junction`: filtering link payload fields

`_junction.<field>` filters fields stored on a many-to-many link row itself rather than on either endpoint collection, both in dotted paths and inside `_some`/`_none`.

- It must immediately follow a many-to-many relation that declares a junction collection, followed by exactly one non-hidden payload field (no further path segments). Using it after a many-to-one relation fails with: `'category._junction.note': '_junction' is only valid after a many-to-many relation with a junction collection.`.
- **Authorization before field lookup**: The caller must hold a read grant on the junction collection itself. This check runs before parsing the field name so unreadable junctions cannot be probed for field names.
- **Depth and OR rules**: `_junction` does not consume relation depth budget. Within the same quantifier, a `_junction` condition cannot be ORed with a condition on the target collection.

::: info Info: Soft-delete boundary on relation subqueries
Relation subqueries always apply the target collection's own soft-delete filter regardless of the outer request's `deleted=` parameter; see [Chapter 9: Revisions and Soft Delete](09-revisions-and-trash.md).
:::

## Filtering translatable fields

Every operator works on translatable fields as well. The query engine rewrites the condition into a subquery against the translation sidecar using the query's resolved locale — you do not have to pass `locale=` if you want the site default:

- `GET /api/items/article?filter[title][_contains]=start`: Without `locale=`, matches against the site default (`en`) and returns the matching article (`meta.total: 1`).
- `GET /api/items/article?filter[title][_contains]=%E9%96%8B%E5%A7%8B&locale=zh-TW`: Explicitly targets `zh-TW`, returns the same article with `translations` narrowed to `zh-TW` (`meta.total: 1`).

`locale=` is first checked against a character allowlist; invalid codes fail with `Locale '<code>' contains invalid characters. Codes must match [A-Za-z0-9_-]{1,35}.`. Next, it must match an enabled language, or it fails with `Unknown or disabled locale '<code>'.`. When `locale=` is omitted, the effective locale always resolves to the site default — even when the root collection has no translatable fields, in case a relation path traverses one that does.

## Sorting

`sort=` takes a comma-separated list of fields applied in order, with a leading `-` for descending order. A query accepts at most `Query:MaxSortFields` sort fields (default 5); exceeding it returns `Too many sort fields (max 5).`.

Dotted relation paths are supported in `sort=`, provided every hop is **many-to-one** (for example, `sort=category.name` returns `200`). Traversing any one-to-many or many-to-many hop is rejected:

<!-- capture: ch10-sort-to-many-400 -->
```text
$ GET /api/items/article?sort=tags.name
{"success":false,"error":{"code":"BAD_USER_INPUT","message":"Sort across to-many relations is not supported: 'tags.name'."}}
HTTP_STATUS:400
```

Error examples throughout this manual omit `traceId`, which every error response includes; see [Chapter 12](12-rest-conventions.md#the-response-envelope).

### Default order and stable pagination

- **Default order**: Without `sort=`, queries order by `createdAt DESC, id ASC` (or `id ASC` on collections without `CreatedAt`). This guarantees deterministic order even on backends like PostgreSQL where heap order shifts after row updates.
- **Automatic tiebreaker**: Unless the caller already sorts by `id`, the engine appends `id ASC` as the final tiebreaker so paging never duplicates or skips rows when sort keys are non-unique.
- **Translatable fields**: Sorting by a translatable field opens a locale-scoped correlated subquery against the translation sidecar; rows lacking a translation for that locale sort as `NULL`. Sort keys share the same field allowlist as filters.

::: warning Caution: Cross-database `NULL` and `id` ordering differences
- **`NULL` placement**: The query engine never emits `NULLS FIRST`/`NULLS LAST`, deferring to each database's default. On ascending sorts, SQLite, SQL Server, and MySQL/MariaDB sort `NULL` first, whereas PostgreSQL sorts `NULL` last.
- **SQL Server `uniqueidentifier` ordering**: `id ASC` follows the database's native column ordering. On PostgreSQL, MySQL/MariaDB, and SQLite this matches string order, but SQL Server's `uniqueidentifier` compares the last 6 bytes first, so UUIDv7 values do not sort in creation order. Pagination remains stable; simply do not infer creation time from `id` order on SQL Server.
:::

## Pagination and `meta`

Pagination uses only `limit` and `offset` — there is no `page` parameter, cursor/keyset paging, or `Link` header:

- **`limit`**: Missing, non-positive, non-numeric (`limit=abc`), or out-of-32-bit-range (`limit=99999999999`) values are not errors; they fall back to `Query:DefaultLimit` (default 25). Values above the cap clamp to `Query:MaxLimit` (default 100). For example, `GET /api/items/article?limit=abc` succeeds with `meta: {"total":3,"limit":25,"offset":0}`.
- **`offset`**: Floors at `0` and caps at `Query:MaxOffset` (default 100000). Exceeding the cap returns `400` in REST and `POST .../query`, or HTTP `200` with a `BAD_USER_INPUT` error in GraphQL (see [Chapter 14](14-graphql.md)), with the message: `Offset 100001 exceeds the maximum of 100000; narrow the result set with filters instead of paging deeper.`. Nested list `offset` values inside `deep` share the same cap.
- **`meta` object**: Every list response includes `meta` with the effective clamped `limit`, `offset`, and `total` — the count of rows matching the filter and `deleted=` mode prior to pagination (not the whole table count).

## `deleted=`

`deleted=` is always read from the URL query string across list queries, `POST .../query`, and single-item reads. See [Chapter 9: Revisions and Soft Delete](09-revisions-and-trash.md) for accepted values, defaults, and permission rules.

Enforcement happens at every layer: REST endpoints and GraphQL list fields check it before executing a query, and the built-in `IItemUseCases` implementation enforces it again in `QueryAsync` and `GetAsync`. Fork code calling those methods directly gets the same protection; forks replacing `IItemUseCases` must enforce this rule themselves.

## Field allowlist and path validation

Filtering, sorting, and projection all share a single allowlist:

- **Allowed fields**: The collection's own non-hidden `[CmsField]` properties, declared many-to-one foreign keys (unless a `Hidden = true` field shares the name; filtering, sorting, or aggregating on one requires read permission on the target collection—see below), and `id` (always valid even though it is not listed among fields).
- **Ignored columns**: A `[CmsField]` on a property marked `[SugarColumn(IsIgnore = true)]` has no database column, so it is excluded from `filter`, `sort`, `facets`, `aggregate`, relation leaf segments, and `_junction` (returning unknown-field errors, skipped by `search`, and omitted from GraphQL filter input types). It can still be selected via `fields=`.
- **`Sortable` is UI-only**: `[CmsField(Sortable = ...)]` only controls whether the admin SPA's table header is clickable; it does not affect the API `sort=` allowlist.

Unknown fields on the root collection are rejected consistently:

<!-- capture: ch10-unknown-field-400 -->
```text
$ GET /api/items/article?filter[bogus][_eq]=x
{"success":false,"error":{"code":"BAD_USER_INPUT","message":"Unknown field 'bogus' on collection 'article'."}}
HTTP_STATUS:400
```

Dotted paths are validated hop by hop against the relation graph with distinct errors:

- Unknown relation: `Unknown relation '<rel>' on '<collection>' in path '<path>'.`
- Unknown leaf field: `Unknown field '<leaf>' on collection '<collection>' in path '<path>'.`
- Depth limit exceeded: `Relation path '<path>' exceeds the maximum depth of <max>.`

<!-- capture: ch10-unknown-relation-400 -->
```text
$ GET /api/items/article?filter[bogus.name][_eq]=x
{"success":false,"error":{"code":"BAD_USER_INPUT","message":"Unknown relation 'bogus' on 'article' in path 'bogus.name'."}}
HTTP_STATUS:400
```

Leaf fields follow the same visibility rule as root fields (non-hidden fields plus `id`). The relation depth budget is shared across the path: segments consumed by a `_some`/`_none` quantifier reduce the budget remaining for its inner path, though the error message always reports the configured maximum.

::: warning Caution: Hidden-field protection and relation authorization
- **Hidden fields are excluded from the allowlist**: Allowing filters on hidden fields (such as password hashes) would turn `meta.total` into a character-by-character probing oracle.
- **Read grants never propagate along paths**: Every collection traversed by a dotted path requires its own read grant; otherwise the entire request is refused (`FORBIDDEN`, or `UNAUTHORIZED` for anonymous callers) rather than silently dropping the condition. Authorization runs before leaf-field lookup so existing and fabricated fields on an unreadable collection return the same refusal.
- **Many-to-one foreign-key read grants**: Filtering, sorting, or aggregating on a many-to-one foreign key requires read permission on the target collection; otherwise the request fails with `403 FORBIDDEN` (`401 UNAUTHORIZED` for anonymous callers) and `Read not permitted on '<target>'.` — matching facet behavior. The sole exception is when the foreign key itself is also declared as a visible (non-`Hidden`) `[CmsField]`; self-referencing relations and callers with read permission are unaffected.
- **Public collections and cross-collection queries**: If a collection in `Rbac:PublicReadCollections` is queried with public filters or `deep=` touching another collection, that target collection must also be listed in `Rbac:PublicReadCollections`.
:::

For the full error response shape, see [Chapter 12: REST API Conventions](12-rest-conventions.md).

## What's next

With filtering, sorting, and pagination covered, proceed to [Chapter 11: Advanced Querying](11-query-advanced.md) for field projection, relation expansion, facets, and aggregates.
