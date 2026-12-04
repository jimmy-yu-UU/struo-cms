# 8. Relations

This chapter explains how collections reference one another, how related records and junction payloads are read and written, and what happens when referenced records are deleted.

## Three kinds of relation

Every relation in StruoCMS is declared on a `public` instance navigation property carrying two attributes: SqlSugar's `[Navigate]` defines the join shape, and `[CmsRelation]` configures CMS behavior and UI presentation.

`RelationKind` has three values — `ManyToOne`, `OneToMany`, and `ManyToMany` — inferred automatically from the property shape and `[Navigate]` arguments:

- Single-entity (or nullable single-entity) property -> **`ManyToOne`**
- List property -> **`OneToMany`** by default
- List property where `[Navigate]`'s first argument is a junction `Type` -> **`ManyToMany`**

### Many-to-one: `File.Folder`

Throughout the framework and sample, many-to-one uses `NavigateType.OneToOne` and one-to-many uses `NavigateType.OneToMany` (though the scanner determines kind solely from list vs. scalar shape and the presence of a junction type). Here is the framework's `File.Folder`:

```csharp
[SugarColumn(IsNullable = true)]
public Guid? FolderId { get; set; }

[Navigate(NavigateType.OneToOne, nameof(FolderId))]
[CmsRelation(Interface = RelationInterface.TreeSelect, DisplayTemplate = "{Name}", OnDelete = OnDelete.Restrict)]
[SugarColumn(IsIgnore = true)]
public MediaFolder? Folder { get; set; }
```

`MediaFolder.Parent` follows the same pattern to model a folder hierarchy. A many-to-one relation must resolve a valid foreign key and an existing target collection, or startup fails with:

- `M2O relation '{collection}.{relation}' has no foreign key.`
- `Relation '{collection}.{relation}' targets unknown collection '{target}'.`

::: info Info: Cycle guard on self-referencing many-to-one relations
A self-referencing many-to-one relation (such as `MediaFolder.Parent`) sets `SelfReferencing` in metadata and runs a transactional cycle guard on update:

- **Parent unchanged**: Locks only the updated row.
- **Parent changed**: Locks the moved row, then walks and locks every row up the new parent's ancestor chain (including ancestors in the trash), checking for cycles using locking reads.

Updates that would introduce a cycle fail with `400` (creates are exempt). If two concurrent moves together would form a cycle, at most one succeeds; the transaction that loses the database deadlock returns `409 CONFLICT` and can be retried. The walk stops defensively at 64 levels (unrelated to the query DSL relation-depth limit).
:::

### One-to-many: `Category.Articles` and `Category.Children`

From the sample project:

```csharp
[Navigate(NavigateType.OneToMany, nameof(ParentId))]
[CmsRelation(Interface = RelationInterface.RelatedList, DisplayTemplate = "{Name}")]
[SugarColumn(IsIgnore = true)]
public List<Category> Children { get; set; } = [];

[Navigate(NavigateType.OneToMany, nameof(Article.CategoryId))]
[CmsRelation(Interface = RelationInterface.RelatedList, DisplayTemplate = "{Title}")]
[SugarColumn(IsIgnore = true)]
public List<Article> Articles { get; set; } = [];
```

A one-to-many relation holds no foreign key of its own: metadata `ForeignKey` stores the reverse foreign-key property name read from `[Navigate]` on the child side so queries know which column on the target collection to filter by.

### Many-to-many: `User.Roles`

From the framework, junctioned through `UserRole`:

```csharp
[Navigate(typeof(UserRole), nameof(UserRole.UserId), nameof(UserRole.RoleId))]
[CmsRelation(Interface = RelationInterface.TagSelect, DisplayTemplate = "{Name}")]
[SugarColumn(IsIgnore = true)]
public List<Role> Roles { get; set; } = [];
```

When writing a many-to-many relation through the API, send an array of target IDs keyed by the relation's camelCase name:

- **ID parsing and link limit**: Each ID is parsed to the target's primary key type (`Guid` or number; a JSON number and the same number as a string match one ID). Invalid IDs fail with `400` (`One or more ids in '{relation}' are not valid.`). Arrays exceeding `Query:MaxRelationLinks` (default `1000`) fail with `400` and write nothing (revision reverts are exempt).
- **Existence check**: Every ID must exist in the target collection, or the entire write fails with `One or more ids in '{relation}' do not exist in '{target}'.`
- **Diff-based sync**: Incoming targets are diffed against existing junction rows — removed targets are deleted, new targets are inserted, and retained targets keep their existing junction primary key instead of being recreated. Body handling for the three cases:
  - Relation key omitted: skipped.
  - Key present with non-array value: skipped.
  - Explicit `[]`: deletes all junction rows for that relation.

::: warning Caution: No database-level foreign key constraints
This schema layer defines no database-level `FOREIGN KEY` constraints — `OnDelete` and referential integrity checks are enforced in application code. Direct SQL edits or external ETL pipelines bypass these checks and can leave dangling child rows.
:::

### `[Navigate]` declaration rules and startup validation

On a `[CmsRelation]` property, the scanner accepts only two `[Navigate]` constructor forms:

- **Many-to-one and one-to-many**: `[Navigate(NavigateType.…, foreignKey)]` (`OneToOne` and `ManyToOne` on single-entity properties; `OneToMany` on list properties).
- **Many-to-many**: `[Navigate(junctionType, parentKey, targetKey)]` on list properties.

Every key property must match the CLR type of the primary key it points to (ignoring `?` on both sides, so `long?` matches `long`, while `int` vs. `long` fails):

| Relation kind | Key property location | Must match type of |
|---|---|---|
| Many-to-one | Foreign key on declaring entity | Target's primary key |
| One-to-many | Foreign key on target collection class | Declaring entity's primary key |
| Many-to-many | Junction's parent key | Declaring entity's primary key |
| Many-to-many | Junction's target key | Target's primary key |

Any mismatch aborts startup with a message naming the relation, both key types, and the expected type (changing an existing column's type requires a migration).

::: details Advanced details: Complete startup validation checklist (`[Navigate]`, keys, `SortField`)
- **Attributes and inheritance**: A `[CmsRelation]` without `[Navigate]`, or placed on a `static` or non-public property, fails startup naming that property. Overriding or hiding (`new`) a base navigation property without repeating `[CmsRelation]` also fails (not inherited). A `[Navigate]` without `[CmsRelation]` is ignored as a relation — except for many-to-many forms, where the scanner still inspects the junction type to verify that any junction collection exposes writable keys and that every junction type declares a single primary key.
- **Unsupported `[Navigate]` forms**: Because foreign keys are assumed to target the primary key, startup rejects: a second key after `NavigateType` (even if it is the target PK), `whereSql` or `mappingSql` arguments (even `null`), the two extra class keys on many-to-many, unlisted `NavigateType` values or shapes, null/empty/blank keys or junction types, and subclasses of `Navigate`.
- **Exact key lookup**: Every key name in `[Navigate]` must match a property name **case-sensitively** (M2O/O2O on the declaring entity; O2M on the target class; M2M both keys as two distinct properties on the junction type) and must be backed by a database column (`[SugarColumn(IsIgnore = true)]` is rejected). Error messages call out case-only near matches when present.
- **Many-to-one foreign keys carrying `[CmsField]`**:
  - GraphQL lists the key once in create, update, and filter inputs using the field's declared type (e.g., `Int` / `IntFilter` for an `int?` `Number` field instead of `ID` / `IdFilter`), and omits it when `Hidden = true` (see [Chapter 6](06-field-types.md)).
  - If a one-to-many relation's child key is hidden that way, the child collection must declare a reciprocal many-to-one relation back to the parent on that key (used by the admin `RelatedList` filter), or startup fails; that reciprocal relation behaves like any other many-to-one (`OnDelete = Restrict` by default, rendered on the child form).
  - A `File` or `Image` field cannot serve as a relation key (startup failure).
- **`SortField` validation**: Valid on many-to-many only. Must match an exact property name on the junction type that is column-backed, has a setter, is neither foreign key nor the junction primary key, and has type `short`, `ushort`, `int`, `uint`, `long`, `ulong`, `float`, `double`, `decimal`, or `string` (nullable or not). Anything else fails startup naming the relation and property.
:::

## `[CmsRelation]` options

All `[CmsRelation]` settings are named parameters (no constructor).

### Display and picker options

| Member | CLR type | Default | Effect |
|---|---|---|---|
| `Interface` | `RelationInterface` | `Dropdown` | Admin picker component |
| `DisplayTemplate` | `string?` | `null` | `{Field}` template; falls back to ID |
| `PickerQuery` | `string?` | `null` | Stored in metadata; unused by admin SPA |
| `SortField` | `string?` | `null` | Many-to-many only; junction sort column |
| `HelpText` | `string?` | `null` | Helper line below input (any interface) |

### Write and delete options

| Member | CLR type | Default | Effect |
|---|---|---|---|
| `OnDelete` | `OnDelete` | `Restrict` | Many-to-one only; delete cascade rule |
| `Editable` | `bool` | `true` | Whether admin picker accepts input |

- **Relation display label**: A relation's metadata label is always the PascalCase CLR property name and cannot be overridden via attribute.
- **Read-only keys override `Editable`**: If a many-to-one foreign key is a `ReadOnly` field or an audit field, schema metadata always reports the relation as non-editable regardless of `Editable` (the server never writes that key from a request; see [Chapter 6](06-field-types.md)).
- **Depth caps**: There is no per-relation depth cap. REST `deep` and relation paths use the global `Query:MaxRelationDepth` (see "Reading related data with `deep`"), and GraphQL selection sets also follow [Chapter 14, "Depth and cost caps"](14-graphql.md#depth-caps).

## Junction entities and payloads

A junction entity is a regular SqlSugar entity — it does not need `[CmsCollection]` and carries no `[CmsRelation]`. Every junction type must obey two rules:

- **Single primary key**: Must declare **exactly one** `[SugarColumn(IsPrimaryKey = true)]` property (used by M2M sync to update rows). Missing or composite keys abort startup: `Junction type '{type}' (used by '{owner}.{relation}') must declare exactly one [SugarColumn(IsPrimaryKey = true)] property; the M2M sync updates junction rows by primary key.`
- **Pair uniqueness**: Uniqueness across the two foreign keys is not added automatically — `UserRole` declares its own unique index, whereas the sample's `ArticleTag` does not.

### Junction collections and link payloads

Adding `[CmsCollection]` to a junction entity turns it into a **junction collection** — a full collection in its own right. Every `[CmsField]` on it — excluding the two foreign keys, `SortField`, and any `IsSystem`/`ReadOnly` fields — forms the relation's **payload** (data belonging to the link itself). This list is computed in one place and stays consistent across writes, `_junction` projections, revision snapshots, and GraphQL links.

::: warning Caution: Writable foreign keys on junction collections
Both foreign keys on a junction collection must be declared as **writable** `[CmsField]`s (any interface works — `UserRole` uses `Text`, `ArticleTag` uses `Uuid`), or startup fails: `Junction collection '{junction}' (used by '{owner}.{relation}') must declare its foreign keys '{fkA}' and '{fkB}' as writable [CmsField]s (e.g. Interface = FieldInterface.Uuid); otherwise items created through the API store empty keys.`

A key marked `ReadOnly`, an audit/soft-delete column, or `Hidden = true` is rejected even if a many-to-one relation on the junction references it.
:::

A junction collection may set `Hidden = true` to hide itself from the admin sidebar while remaining in `/api/schema`, the RBAC matrix, and GraphQL (see [Chapter 5: Defining Collections](05-collections.md)). Core `UserRole` is an exception in the RBAC matrix — it inherits `user`'s grants ([Chapter 17](17-roles-and-permissions.md)) — whereas `ArticleTag` is granted independently. The relation's schema entry exposes the junction collection, payload field names, and sort field so clients know a junction write grant is also needed.

Example from `ArticleTag`:

```csharp
[CmsCollection("Article tag", Icon = "tag", Group = "Content", Hidden = true)]
public sealed class ArticleTag
{
    [SugarColumn(IsPrimaryKey = true)] public Guid Id { get; set; }

    [CmsField(Label = "Article", Interface = FieldInterface.Uuid, Required = true, Sort = 1)]
    public Guid ArticleId { get; set; }

    [CmsField(Label = "Tag", Interface = FieldInterface.Uuid, Required = true, Sort = 2)]
    public Guid TagId { get; set; }

    [SugarColumn(IsNullable = true)]
    [CmsField(Label = "Note", Interface = FieldInterface.Text, MaxLength = 200, Sort = 3)]
    public string? Note { get; set; }

    [CmsField(Label = "Sort", Interface = FieldInterface.Number, Sort = 4)]
    public int Sort { get; set; }
}
```

Here only `Note` is payload (`ArticleId` and `TagId` are the link keys; `Sort` is `Article.Tags`'s `SortField`). GraphQL exposes `<rel>Links: [<Parent><Rel>Link!]` returning `{ node, junction }` entries while keeping `<rel>` unchanged.

### Payload write rules

- **Mixed array items**: Each element may be a bare ID (links without modifying payload) or `{ id, ...payload }` (links and merges named payload fields); other shapes are rejected. When the same ID repeats, an object wins over a bare ID, a later object wins over an earlier one, and first-appearance position determines sort order.
- **Sort column rewrite**: The junction's `SortField` is always rewritten to each element's index in the merged array.
- **Authorization first**: The junction collection's write grant (plus super-admin if `AdminOnly`) is verified before binding payload values, returning `403` rather than leaking `400` validation errors.
- **Validation**:
  - `MaxLength` errors include relation and target context: `Relation 'tags', target '<id>': Field 'note' exceeds maximum length 200.`
  - `Required` is **never enforced** on junction payloads; omitted fields retain stored values.
  - `NOT NULL` payload columns (see [Chapter 5](05-collections.md)) cannot store `null`: setting one to `null` fails, and linking a brand-new target requires a value for every `NOT NULL` payload field without an initializer (both bare IDs and objects omitting it fail with `Relation '{relation}', target '{id}': Field '{name}' is required.`). Already-linked targets preserve omitted fields.

## Every `OnDelete` value

`OnDelete` controls what happens when a referenced target is deleted. It applies to many-to-one relations only — setting `Cascade` or `SetNull` on a one-to-many or many-to-many relation fails startup. Trashing (soft delete) and purging (`?purge=true`) are distinct stages; the table shows **purge** behavior:

| Value | Behavior on purge |
|---|---|
| `Restrict` (default) | Rejects delete while referenced by live rows (`409 CONFLICT`) |
| `SetNull` | Sets referencing rows' foreign key to `null` before purge |
| `Cascade` | Recursively deletes all referencing rows and dependents |

- **`Restrict`**:
  - **Error message and scope**: Fails with `Cannot delete '{collection}/{id}': referenced by '{sourceCollection}'.` Runs on trash as well as every recursion level of a purge, without row locks (a concurrent transaction can race past it). A many-to-one declared on a junction entity also defaults to `Restrict`.
  - **Self-referencing rows**: On trash, the soft-delete `UPDATE` runs before the `Restrict` check (rolling back on conflict), so a row whose `Restrict` foreign key points at itself can be trashed; permanently deleting a live (non-trashed) self-referencing row is still rejected.
  - **Trashed referencing rows**: Trashed referrers do not block a purge—nullable keys are set to `null`, while non-nullable keys still reject the purge (see [Chapter 9](09-revisions-and-trash.md)).
- **`SetNull`**: Runs on purge only; trashing leaves referencing rows unchanged (`Article.Category` and `Category.Parent` use this).
- **`Cascade`**: Recursively cleans up each referencing row's junctions, translations, and revisions with cycle protection, bypassing the soft-delete filter so trashed referrers are cascaded as well. Neither core nor sample uses `Cascade`.

## What a link write requires

Writing any link requires both write permission on the modified collection and two checks on the referenced collection: **read permission** and **row existence**.

### Check 1: Read permission on the target collection

| Key in request body | Read grant required on |
|---|---|
| Many-to-many relation (including `[]`) | Relation's target collection |
| Many-to-one foreign key (including `null`) | Relation's target collection |
| Either foreign key of a junction row | Collection that key references |
| `File`, `Image`, or `Files` field | `file` |
| File/image field inside `translations` | `file` |
| `folderId` on file upload | `mediaFolder` |

Without the read grant, the write fails with `403` (`Read not permitted on '{target}'.`) before inspecting any ID — so existing, missing, trashed, and malformed IDs all produce the same response.

Exceptions (super-admins can read every collection):

- Keys omitted from the request body (existing links stay intact).
- Keys the server never writes from client requests: `ReadOnly` fields, system fields ([Chapter 6](06-field-types.md)), and `deletedAt`/`deletedBy` on soft-deletable collections.
- **Unchanged values on update**: On update, `File`/`Image`/`Files` (including inside `translations`), junction keys, and many-to-one foreign keys that are also declared fields are allowed through if every spelling of that key in the body equals the currently stored value — allowing forms to submit back what they loaded. This allowance never applies to `Hidden` fields or creates.
- Deleting a whole non-default locale with `null` removes its file links without requiring read access on `file`.

### Check 2: Target row existence

Once read access is verified, every referenced row must exist (and not be in the trash):

- Many-to-many IDs follow the rules under "Many-to-many" above.
- Many-to-one foreign keys, junction keys, or file IDs referencing a missing or trashed row fail with `400`: `The id in '{key}' does not exist in '{target}'.` (`Files` lists return `One or more ids in '{field}' do not exist in 'file'.`).
- Creates check every submitted ID; updates check only IDs not already present in the stored value, allowing saves on items that already hold a dangling ID.
- **"No link" sentinels**: An all-zero GUID (`Guid.Empty`), `""` in a string key, and `0` in a non-nullable numeric key mean "no link" and skip existence checks. Sending `""` to a GUID key is invalid and returns `400`: `Field '{key}' has an invalid value.`
- Revision reverts do not check foreign keys, junction keys, or file IDs (see [Chapter 9](09-revisions-and-trash.md)).

In the admin SPA, any relation or file field whose target the signed-in user cannot read renders as a disabled input with a note and is excluded from saved payloads.

## Reading related data with `deep`

REST expands relations via the `deep` parameter using batched queries per relation per page (avoiding ORM eager-include and N+1 queries):

- Many-to-one: 1 extra query
- One-to-many: 1 extra query
- Many-to-many: 2 extra queries (junction rows, then targets)
- Translatable targets: +1 translation query per translatable target collection per expanded row set (shared across relations on the same parent set reaching the same target; nested `deep` sets count separately). Total queries scale with relation nodes in the `deep` tree, not row count.

### Query forms, validation, and authorization

- **Query string vs. JSON query**: `?deep=folder,tags` supports single-level relation names only. Per-relation field selection, nested `filter`/`sort`/`limit`/`offset`, and multi-level nesting require the JSON query endpoint (full limits and rules in [Chapter 11](11-query-advanced.md)). Supplying `filter`, `sort`, `limit`, or `offset` on a many-to-one relation fails with `filter/sort/limit/offset are only supported on to-many relations; '{relation}' on '{collection}' is many-to-one.`
- **Nested pagination**: Nested `limit` clamps to `Query:MaxLimit`; omitting `limit` returns all child rows per parent (unbounded for to-many relations).
- **Nested sorting and tie-breaking**: Per-parent sorting and pagination run in memory (`null` sorts first, and incomparable values treat as equal to preserve stable ordering):
  - With a nested sort: one-to-many lists break ties by ascending `id`; many-to-many lists preserve junction manual order.
  - Without a nested sort: one-to-many keeps fetch order; many-to-many follows `SortField` or insertion order.
  - SQL Server note: single-parent windowed queries sort in SQL while multi-parent queries sort in memory, so tied `Guid` rows may order differently between the two.
- **Upfront validation and depth cap**: The entire `deep` tree is validated before search or root queries even on empty pages; exceeding `Query:MaxRelationDepth` (default `6`), unknown relations (`Unknown relation '{name}' on '{collection}'.`), negative `limit`/`offset`, and dotted nested sort paths are all rejected (see [Chapter 11](11-query-advanced.md) for the remaining limits and messages).
- **RBAC difference**: `deep` silently omits unreadable relations (pruned before validating nested filters/sorts; if all requested relations are pruned, the request succeeds with no expansion). By contrast, dotted filter or sort paths fail upfront with `403` (`Read not permitted on '{target}'.`) before path parsing, preventing field discovery.

One-to-many expansion example (`article` has a translation sidecar, so each expanded item includes `translations`):

<!-- capture: ch8-deep-category-articles -->
```text
$ GET /api/items/category/01a2079c-92b5-7fb2-bff9-eaa797cceb59?deep=articles
{"success":true,"data":{"id":"01a2079c-92b5-7fb2-bff9-eaa797cceb59","version":0,"name":"Tutorials","createdAt":"2026-11-23T08:53:51.413705Z","createdBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","updatedAt":"2026-11-23T08:53:51.413748Z","updatedBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","articles":[{"id":"01a2079c-92ba-755f-8900-59ac7908e3cc","version":0,"status":"draft","publishedAt":null,"heroImageId":null,"regions":[],"audiences":[],"keywords":[],"attributes":null,"meta":{},"gallery":[],"faqs":[],"createdAt":"2026-11-23T08:53:51.418788Z","createdBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","updatedAt":"2026-11-23T08:53:51.418794Z","updatedBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","translations":{"en":{"title":"Getting started with StruoCMS","body":"<p>Run the API and the admin SPA.</p>","seoTitle":null,"seoMetaDescription":null,"seoOgImageId":null,"seoOgImage":null},"zh-TW":{"title":"開始使用 StruoCMS","body":"<p>先把 API 與後台跑起來。</p>","seoTitle":null,"seoMetaDescription":null,"seoOgImageId":null,"seoOgImage":null}}}]}}
HTTP_STATUS:200
```

When expanding a many-to-many relation with payload, each expanded target includes a reserved `_junction` object containing non-`Hidden` payload fields under camelCase keys (relations without payload omit `_junction`). If the caller lacks read permission on the junction collection, `_junction` is omitted entirely (never `null`). `_junction` is reachable only via `deep`:

<!-- capture: ch8-deep-article-tags -->
```text
$ GET /api/items/article/01a2079c-92ba-755f-8900-59ac7908e3cc?deep=tags
{"success":true,"data":{"id":"01a2079c-92ba-755f-8900-59ac7908e3cc","version":0,"status":"draft","publishedAt":null,"heroImageId":null,"regions":[],"audiences":[],"keywords":[],"attributes":null,"meta":{},"gallery":[],"faqs":[],"createdAt":"2026-11-23T08:53:51.418788Z","createdBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","updatedAt":"2026-11-23T08:53:51.418794Z","updatedBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","tags":[{"id":"01a2079c-7ed1-7d66-b800-7ed99f652340","version":0,"name":"howto","createdAt":"2026-11-23T08:53:46.321861Z","createdBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","updatedAt":"2026-11-23T08:53:46.321939Z","updatedBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","_junction":{"note":"primary tag"}}],"translations":{"en":{"title":"Getting started with StruoCMS","body":"<p>Run the API and the admin SPA.</p>","seoTitle":null,"seoMetaDescription":null,"seoOgImageId":null,"seoOgImage":null},"zh-TW":{"title":"開始使用 StruoCMS","body":"<p>先把 API 與後台跑起來。</p>","seoTitle":null,"seoMetaDescription":null,"seoOgImageId":null,"seoOgImage":null}}}}
HTTP_STATUS:200
```

## Filtering on relations (overview)

Dotted filter paths push down into nested subqueries rather than pre-fetching ID sets, so adding relation filters does not add extra queries. Unknown relations fail with `Unknown relation '{name}' on '{collection}' in path '{path}'.`

Separate dotted conditions can match different related rows; requiring both conditions on the same row uses the `_some`/`_none` quantifier syntax. Junction payloads have their own filter syntax, and sorting across relations requires an all-many-to-one path (full syntax is covered in the query DSL and advanced query chapters).

## The relation picker and junction list editor in the admin SPA

`RelationInterface` provides four admin input components:

- **`Dropdown`**: Single-value searchable dropdown (debounced against the target collection).
- **`TreeSelect`**: Single-value tree picker that loads target rows from a self-referencing many-to-one relation (capped at 1,000 rows, showing a notice when truncated) and includes a clear button to reset the relation to empty.
- **`RelatedList`**: Read-only, paginated, lazily loaded list of related items (filtering via a reciprocal many-to-one relation when declared, otherwise via the reverse foreign key). Clicking a row opens its edit page; shown only after the parent item has been saved.
- **`TagSelect`**: Switches automatically between a plain tag picker and a per-row links editor depending on whether the junction has visible payload fields or a `SortField`.

### `TagSelect` modes

- **No visible payload and no `SortField`**: Renders as a multi-value tag picker showing selected items as chips (each with a remove button; clicking empty space opens the picker; unmodifiable values omit the remove button).
- **With visible payload or `SortField`**: Renders as a bordered per-row links editor (`HelpText` underneath):
  - **Columns and reordering**: The header shows order (only with `SortField`), the target label, each visible payload column, and remove. Each linked item renders reorder controls (first row's up and last row's down disabled), display text, visible payload inputs via the standard field-type registry, and a remove button; rows stack vertically on narrow screens.
  - **Adding rows and read-only mode**: The bottom row holds an **"Add {target}"** button that opens the dropdown to append new items (shown alone when no links exist; hidden in read-only mode, where all buttons are disabled).

### Authorization tiers and validation

- **No read grant on the junction**: Rows appear without payload columns (the API omits `_junction`).
- **Read without write grant** (or non-super-admin on an `AdminOnly` junction): Payload fields render read-only, and saving sends bare IDs (updating membership and `SortField` order only).
- **Write grant present**: Payload fields are editable.

Additional form rules:

- **Disabled state and hidden fields**: The parent form's disabled state overrides all tiers. Hidden junction payload fields never appear in the admin UI because the API omits them from `_junction`.
- **Validation and blanks**: Required and max-length rules are pre-checked client-side, while server payload validation errors display at the top of the form. Blank numeric or boolean payload fields save as `null` rather than `""`, so declare them nullable or mark them `Required`.

## What's next

With relations in place, the next step is revision history and soft delete — covered in [Chapter 9: Revisions and Soft Delete](09-revisions-and-trash.md).
