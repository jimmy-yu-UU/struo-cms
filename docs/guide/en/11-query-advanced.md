# 11. Querying: Projection, Deep Expansion, Facets and Aggregates

Building on the query interface in [Chapter 10](10-query-basics.md), this chapter explains how to trim returned fields (`fields=`), expand nested relations (`deep=`), and compute facet counts (`facets=`) and aggregate summaries (`aggregate`) over the same filtered result set.

## Field projection (`fields=`)

`fields=` restricts which of the collection's own scalar fields are returned. The following fields are outside `fields=` control and are always included when applicable:

- **`id`**: Always returned whether or not it appears in `fields=`.
- **`version`**: Always returned for collections inheriting `AuditableEntity` (used for optimistic concurrency). Collections implementing only `IAuditable` or no auditing base never carry a `version` key.
- **`translations` and `deep`-expanded relations**: Attached after projection and never excluded by `fields=`.

<!-- capture: ch11-fields-id-status -->
```text
$ GET /api/items/article?fields=id,status
{"success":true,"data":[{"id":"01a2079c-7f48-70b5-918e-8342d5dfebc0","version":0,"status":"draft","translations":{"en":{"title":"Draft piece","body":null,"seoTitle":null,"seoMetaDescription":null,"seoOgImageId":null,"seoOgImage":null}}},{"id":"01a2079c-7f36-7c6b-8ef8-eae481708312","version":0,"status":"published","translations":{"en":{"title":"Release notes","body":null,"seoTitle":null,"seoMetaDescription":null,"seoOgImageId":null,"seoOgImage":null}}},{"id":"01a2079c-7ee6-749b-95b0-b8a92cfca896","version":0,"status":"published","translations":{"en":{"title":"Getting started","body":null,"seoTitle":null,"seoMetaDescription":null,"seoOgImageId":null,"seoOgImage":null},"zh-TW":{"title":"開始使用","body":null,"seoTitle":null,"seoMetaDescription":null,"seoOgImageId":null,"seoOgImage":null}}}],"meta":{"total":3,"limit":25,"offset":0}}
HTTP_STATUS:200
```

Even though only `id` and `status` were requested, all three articles still include `version` and full `translations`. Later examples reuse the same test dataset; actual `id` values will differ in your environment.

In a `POST .../query` JSON body, pass a string array under `fields` (not `field` or `select`): `{"fields":["id","status"]}`.

`fields=` only selects scalar fields on the root collection. Passing a relation path is rejected outright rather than ignored or reduced to `category`:

<!-- capture: ch11-fields-relation-path-400 -->
```text
$ GET /api/items/article?fields=category.name
{"success":false,"error":{"code":"BAD_USER_INPUT","message":"Relation paths are not supported in field selection: 'category.name'."}}
HTTP_STATUS:400
```

Error examples throughout this manual omit `traceId`, which every error response includes; see [Chapter 12](12-rest-conventions.md#the-response-envelope).

::: info Info: Scope of `fields=`
`fields=` applies only to list queries (`GET /api/items/{collection}` and `POST .../query`). Single-item reads (`GET /api/items/{collection}/{id}`) read only `deep` from the query string and always project all visible own fields — any `fields=` parameter is silently ignored.
:::

## Deep expansion (`deep=`)

`deep` runs **after** root filtering, sorting, and pagination complete — it batch-expands relations solely for the fetched page of parent rows, not the whole table. As covered in [Chapter 8: Relations](08-relations.md), the entire `deep` tree is validated before the search lookup or the root query, independent of row count.

::: warning Caution: Nested `filter` never shrinks the parent page
A nested `filter` inside `deep` only filters the expanded child rows; it **never** removes parent rows from the root page. For example, `{"deep":{"tags":{"filter":{...}}}}` does not mean "return only articles having matching tags" — the parent page is already fixed, and only each article's `tags` array is filtered. To filter parent rows by related data, use a top-level relation filter or `_some`/`_none` (see [Chapter 10](10-query-basics.md)).
:::

### Nested filtering, sorting, and translations

- **Validation and shared budgets**: Nested `filter` and `sort` run through `QueryValidator` against the target collection's metadata. Nested `sort` shares the `Query:MaxSortFields` limit; nested `filter` conditions and `_in`/`_nin` values share the request-wide `Query:MaxFilterConditions` and `Query:MaxInValues` budgets with the root `filter`.
- **No dotted paths in nested `sort`**: Nested list sorting does not accept relation paths and returns `Sort across relations is not supported for nested lists: '<field>'.` (distinct from top-level `sort=` returning `Sort across to-many relations is not supported: '<path>'.` when crossing to-many relations).
- **Translations**: Expanded items on translatable collections always carry `translations` (unaffected by nested `fields`). For the `_junction` payload shape on many-to-many links, see [Chapter 8](08-relations.md) and the full example at the end of this chapter.
- **Translation batching**: Relations expanded on the same set of parent rows targeting the same collection share a single translation query, while further nested `deep` levels run their own batch; sorting a nested list by a translatable field (in-memory path) adds one batched translation query per relation.

### Depth, breadth, and row limits

All limit keys can be configured as documented in [Chapter 4: Configuration Reference](04-configuration.md):

| Configuration key | Default | Purpose |
|---|---|---|
| `Query:MaxRelationDepth` | `6` | Maximum relation hops (inclusive; shared with filter/sort) |
| `Query:MaxDeepRelations` | `20` | Maximum relation nodes across the entire `deep` tree |
| `Query:MaxExpandRows` | `1000` | Maximum rows fetched per relation (never truncated) |
| `Query:MaxOffset` | `100000` | Maximum `offset` for any nested list (over it: 400) |

`Query:MaxRelationDepth` counts every hop inclusively: `category` plus five `parent` hops (depth 6) succeeds, while a seventh hop fails with `Relation nesting too deep (depth {n}); the maximum is {max}.`:

<!-- capture: ch11-deep-too-deep-400 -->
```text
$ POST /api/items/article/query
body:
{"deep":{"category":{"deep":{"parent":{"deep":{"parent":{"deep":{"parent":{"deep":{"parent":{"deep":{"parent":{"deep":{"parent":{"deep":{}}}}}}}}}}}}}}}}
{"success":false,"error":{"code":"BAD_USER_INPUT","message":"Relation nesting too deep (depth 7); the maximum is 6."}}
HTTP_STATUS:400
```

Exceeding `Query:MaxDeepRelations` returns `Too many relations in deep (max 20).`. Exceeding `Query:MaxExpandRows` returns `400` naming the relation (e.g., `Relation 'children' has more than 1000 rows to expand; narrow the nested filter or expand fewer parent rows.`) rather than silently truncating results.

::: details Advanced details: `Query:MaxExpandRows` single-parent pushdown and many-to-many counting
- **Single-parent one-to-many pushdown (bypasses the cap)**: When a page expands **exactly one** parent row across a **one-to-many** relation and the nested list specifies a `limit`, the database executes the nested `filter`, `sort`, `offset`, and `limit` directly, reading only that window. Parents with more than `Query:MaxExpandRows` children can therefore still be queried.
  - Ordering matches list queries (`id` appended as the final tiebreaker; newest first when no nested `sort` is given).
  - **Subtle ordering difference**: Pushdown delegates `NULL` placement and text collation to the database, whereas multi-parent in-memory sorting always places `NULL` first. The same nested `sort` may therefore order ties or `NULL`s differently between single-parent and multi-parent pages.
  - Both REST and GraphQL always supply the site's default locale when `locale=` is omitted, so a single-parent nested `sort` on a translatable field still pushes down and sorts cleanly; with multiple parents, it sorts in memory using that locale's translation values. Missing a locale occurs only when calling the repository directly without one, which throws a query error.
  - Whenever there are multiple parents, no nested `limit`, or a many-to-many relation, nested `limit` applies *after* fetching and does not reduce the row count checked against the cap.
- **Many-to-many counts junction rows**: For many-to-many relations, the row count measures every junction row linking the page's parents to their targets, read *before* any nested `filter` runs. Because a nested `filter` cannot lower that count, reduce the parent page's `limit` (or links per parent) instead. Exceeding it returns: `Relation 'tags' has more than 1000 rows to expand; the count is junction rows linking this page's parents to their targets; a nested filter does not lower it, so request fewer parent rows.`.
:::

## Facet counting (`facets=`)

`facets=` computes value distribution summaries over the same filtered result set without altering `data` or pagination. When omitted, no facet queries run and `facets` is absent from `meta` (not `null`).

Pass a comma-separated list in query strings or a string array in JSON. Duplicate paths are deduplicated to their first occurrence using exact case-sensitive matching — neither rejected nor double-counted. Because matching is case-sensitive, `status` and `Status` are treated as two distinct paths and computed separately.

### Four path forms and supported interfaces

A facet path may cross **at most one** relation hop and can never include quantifiers (`_some`/`_none`) or `_junction`:

| Form | Example | Grouped by |
|---|---|---|
| Own scalar field | `facets=status` | The field itself |
| Many-to-one foreign key | `facets=categoryId` | The root row's foreign-key column |
| Bare relation name | `facets=tags` | Target ID (see note) |
| One-hop relation + leaf field | `facets=category.name` | Target ID first, then merged by leaf value |

> Note: For a bare relation name, the target ID is the foreign key (many-to-one), the child row's ID (one-to-many), or the junction's target foreign key (many-to-many).

Own fields and leaf fields share the same list of supported interfaces:

- **Text**: `Text`, `Textarea`, `Slug`, `Email`, `Url`, `Color`, `Phone`
- **Choice**: `Select`, `Radio`, `Boolean`, `Checkbox`
- **Numeric**: `Number`, `Slider`, `Rating`
- **Date and identity**: `Date`, `DateTime`, `Time`, `Uuid`, `File`, `Image`

Unsupported interfaces include long text (`RichText`, `Markdown`, `Code`), multi-value interfaces (`MultiSelect`, `CheckboxGroup`, `Tags`, `KeyValue`, `Files`, `Repeater`), `Json`, `Hidden`, `Divider`, `Password`, and **translatable own fields** (whose values live per-locale on translation rows). Requesting a facet on a hidden field returns the exact same error as an unknown field so hidden fields cannot be probed.

When a one-hop leaf field is translatable, it automatically uses the query's resolved locale (defaulting to the site default if `locale=` is omitted).

### Pruning: why facets include filtered-out rows

A facet answers: "If I switched this path to each candidate value, how many rows would still match *everything else* in the query?" — not "how many rows in the current result set hold each value?" Before computing each facet, the engine removes conditions in that facet's own family from a working copy of `filter`:

- **Own-field facet**: Drops conditions on that field.
- **Many-to-one foreign-key facet**: Drops conditions on the foreign key, any path starting with `<relation>.`, and any `_some`/`_none` on that relation (`categoryId` and `category.name` belong to the same family). Only a many-to-one's own foreign key acts as a family root — a root filter that happens to share a child foreign-key name on a one-to-many relation is never swept in.
- Emptied `_and`/`_or` groups collapse automatically; if every condition is pruned away, the facet runs with no `filter`. `search=` is never pruned.

<!-- capture: ch11-facets-status -->
```text
$ GET /api/items/article?filter[categoryId][_eq]=01a2079c-7ebb-7ddb-a3b3-f9677322a32a&filter[status][_eq]=published&facets=status
{"success":true,"data":[...],"meta":{"total":2,"limit":25,"offset":0,"facets":{"status":[{"value":"published","count":2},{"value":"draft","count":1}]}}}
HTTP_STATUS:200
```

`data` is abbreviated to `...` to highlight `meta`. Although `filter[status][_eq]=published` restricts `data` and `total` to the 2 published articles, `status`'s own condition is pruned before computing `facets.status`, so the draft article in `Guides` is counted as `draft: 1`. For any own-field facet, every `{"value": v, "count": n}` equals `meta.total` when replacing that field's filter with `filter[<field>][_eq]=v`.

### Counting semantics, `NULL` buckets, and limits

- **Distinct root rows**: `count` counts distinct root rows rather than raw join rows. Bare-relation to-many facets group by target ID with `COUNT(DISTINCT ...)`, preventing duplicate counts when one root links to multiple targets; own fields and foreign keys belong to one group per row and need no `DISTINCT`.
- **Ordering and truncation**: Every facet sorts by `count DESC, value ASC` and truncates to `Query:MaxFacetValues` (default 50, with no `otherCount`). Own-field, foreign-key, and bare-relation facets sort and truncate in SQL (database decides `NULL` tie placement); one-hop leaf facets re-sort and truncate in memory with `null` always sorted last.
- **Per-request cap**: Limited by `Query:MaxFacets` (default 10) facet paths per request.
- **Soft-delete filtering**: `deleted=` governs only root rows. Any facet crossing a relation always enforces the target collection's soft-delete filter — except a many-to-one foreign-key facet, which reads the root row's own column and still counts IDs pointing to trashed targets.
- **Custom search providers**: If a fork replaces the `search=` candidate-ID source (see [Chapter 18: Extension Points](18-extension-points.md)), facets (and aggregates below) still operate on the `deleted=`-filtered candidate set and cannot leak trashed rows.

::: warning Caution: One-hop leaf merging and the four `null` bucket meanings
- **Double counting**: One-hop relation + leaf facets run an ID/count query first, fetch leaf values second, and merge equal leaf values in memory. Consequently, a root row linked to two distinct targets sharing the same leaf value is counted twice.
- **Two-stage truncation**: `Query:MaxFacetValues` (default 50) truncates once on the first-stage target-ID grouping and again after merging, so values that only become equal after merging can still be dropped if their target IDs fall past the first-stage cap.
- **Different meanings of `null` across forms**:
  1. **Own field / many-to-one foreign key**: Root rows where the column is `NULL`.
  2. **Bare relation name**: **No** "unlinked" bucket exists (no anti-join is run; use `_none` to count unlinked rows).
  3. **One-hop + translatable leaf**: The target exists, but has no translation row for the current locale (not "missing target").
  4. **One-hop + non-translatable leaf**: If the target row was hard-deleted or the ID resolves to no row, that group is dropped entirely rather than merged into `null`.
:::

## Aggregates (`aggregate[<op>]`)

Aggregates compute only when requested, never alter `data` or pagination, and are **never pruned** — even alongside `facets`, aggregates always run against the request's complete, unpruned `filter`. A single request accepts at most `Query:MaxAggregates` (default 10) `(op, field)` pairs.

In query strings, each op is a key holding a comma-separated field list (`aggregate[sum]=price&aggregate[max]=price,rating`); in JSON, pass an object mapping each op to an array of field names.

| Op | Allowed interfaces | Result when 0 rows match |
|---|---|---|
| `count` | Any own field (including many-to-one foreign keys) | `0` |
| `sum` / `avg` | `Number`, `Slider`, `Rating` | `null` |
| `min` / `max` | The three above plus `Date`, `DateTime` | `null` |

- **Return types**: `sum` preserves the field's numeric family (integers widen to a larger integer type, `decimal` stays `decimal`, `double`/`float` become `double`); `avg` is always `double`.
- **Foreign keys and translatable fields**: A many-to-one foreign key without `[CmsField]` supports only `count` (the validator defaults it to `Uuid`, intentionally preventing nonsensical sums or averages) and requires read permission on the target collection (see [Chapter 10](10-query-basics.md)). Translatable own fields cannot be aggregated with any op, including `count`.

::: warning Caution: Cross-database `avg` and `sum` precision
- **MySQL / MariaDB `avg` truncation**: Averages return only `div_precision_increment` extra decimal places beyond the column's scale (default 4), so averaging `1, 2, 2` returns `1.6667`. PostgreSQL, SQL Server, and SQLite do not impose this four-decimal cut.
- **SQL Server integer casts**: Integer `avg` casts to `FLOAT` (preventing integer division) and `sum` casts to `BIGINT` (preventing overflow past 2^31). Because `FLOAT` represents integers exactly only up to 2^53, averaging `long` values beyond that range loses precision.
:::

<!-- capture: ch11-aggregate-count-max -->
```text
$ GET /api/items/article?aggregate[count]=publishedAt&aggregate[max]=publishedAt
{"success":true,"data":[...],"meta":{"total":3,"limit":25,"offset":0,"aggregate":{"count":{"publishedAt":2},"max":{"publishedAt":"2026-06-01T00:00:00Z"}}}}
HTTP_STATUS:200
```

Only two of the three articles have a `publishedAt` value (`count: 2`), and `max` returns the later timestamp; the draft article's null `publishedAt` affects neither result.

::: details Advanced details: Additional SQL query cost for facets and aggregates
A standard list query executes 2 SQL statements (one `COUNT`, one paginated `SELECT`). Facets and aggregates leave those untouched and run additional queries:

- **Own field, foreign key, or bare relation**: +1 query each (a bare relation on a soft-deletable target adds +1 more query to filter out trashed targets, except for one-to-many whose query already applies soft-delete filtering).
- **One-hop relation + leaf field**: +2 queries (or +3 if the target is soft-deletable and the leaf is translatable, to check live target IDs first).
- **Aggregates**: Batched in groups of 10 `(op, field)` pairs — the batch size of 10 is a hard-coded constant independent of `Query:MaxAggregates`, so a default request adds just 1 query unless you raise the cap above 10.
:::

## Validation errors

Facet and aggregate validation errors return `400` / `BAD_USER_INPUT`, except when crossing into an unreadable target collection, which returns `FORBIDDEN` (or `UNAUTHORIZED` for anonymous callers). See the next chapter for the full error envelope format.

::: details Advanced details: Facet and aggregate error messages
- Unknown own field or unresolved single-segment path: `Unknown field 'bogusField' on collection 'article'.`
- Unresolved relation segment in a one-hop path: `Unknown relation 'bogusRelation' on collection 'article'.`
- More than one relation hop: `Facet paths support exactly one relation hop: 'category.parent.name'.`
- Empty path segment: `Facet path must not be empty.`
- Quantifier or `_junction` in facet path: `Facet paths cannot contain quantifiers or '_junction': '<path>'.`
- Unsupported facet interface: `Field 'regions' on collection 'article' (MultiSelect) cannot be used as a facet.`
- Translatable own field as facet: `Field '<field>' on collection '<collection>' is translatable and cannot be used as a facet.`
- Translatable field in aggregate (including `count`): `Field '<field>' on collection '<collection>' is translatable and cannot be aggregated.`
- Incompatible aggregate op for interface: `Aggregate 'sum' is not supported on field 'status' (Select).`
- Unknown aggregate op: `Unknown aggregate op 'bogus'.`
- Cap exceeded: `Too many facets (max 10).`, `Too many aggregate fields (max 10).`
- Target collection unreadable (`FORBIDDEN` / `UNAUTHORIZED`, checked before path parsing): `Read not permitted on '<collection>'.`
- Shape errors (JSON and query string): `'facets' must be an array of strings.`, `'aggregate' must be an object.`, `'aggregate.<op>' must be an array of strings.`, `Malformed aggregate key '<key>'.`
:::

## Complete example

`filter`, `sort`, `limit`/`offset`, `fields`, `deep`, `facets`, and `aggregate` all compose cleanly in a single request without interfering with one another:

<!-- capture: ch11-full-example -->
```text
$ GET /api/items/article?filter[status][_eq]=published&sort=-publishedAt&limit=1&offset=0&fields=id,status&deep=category,tags&facets=status&aggregate[count]=publishedAt
{"success":true,"data":[{"id":"01a2079c-7f36-7c6b-8ef8-eae481708312","version":0,"status":"published","category":{"id":"01a2079c-7ebb-7ddb-a3b3-f9677322a32a","version":0,"name":"Guides","createdAt":"2026-11-23T08:53:46.300774Z","createdBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","updatedAt":"2026-11-23T08:53:46.301026Z","updatedBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b"},"tags":[{"id":"01a2079c-7ed1-7d66-b800-7ed99f652340","version":0,"name":"howto","createdAt":"2026-11-23T08:53:46.321861Z","createdBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","updatedAt":"2026-11-23T08:53:46.321939Z","updatedBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","_junction":{"note":null}},{"id":"01a2079c-7eda-7db8-be61-b1683556f728","version":0,"name":"release","createdAt":"2026-11-23T08:53:46.331106Z","createdBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","updatedAt":"2026-11-23T08:53:46.331157Z","updatedBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","_junction":{"note":"hero"}}],"translations":{"en":{"title":"Release notes","body":null,"seoTitle":null,"seoMetaDescription":null,"seoOgImageId":null,"seoOgImage":null}}}],"meta":{"total":2,"limit":1,"offset":0,"facets":{"status":[{"value":"published","count":2},{"value":"draft","count":1}]},"aggregate":{"count":{"publishedAt":2}}}}
HTTP_STATUS:200
```

Notice how each feature behaves together:

- **`meta`**: `total` is `2` (total filtered rows, not page size), `limit`/`offset` show the clamped pagination values, `facets.status` includes `draft: 1` due to self-pruning, and `aggregate.count.publishedAt` runs against the full unpruned `filter`.
- **`data`**: `fields=id,status` keeps only the requested scalar fields while still attaching `version`, `translations`, and the `deep`-expanded `category` and `tags` (with each tag's `_junction` payload).

## What's next

With querying complete, [Chapter 12: REST API Conventions](12-rest-conventions.md) covers the REST layer itself: the unified response envelope, HTTP status and error code mappings, optimistic concurrency, and CSRF.
