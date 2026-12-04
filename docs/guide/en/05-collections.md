# 5. Defining Collections

Adding a new content type to StruoCMS requires writing a C# class in your own content project and creating the migrations for its tables. No framework code needs to be modified: that single class drives the database schema, the REST and GraphQL endpoints, and the admin SPA form.

The API host never creates tables automatically from classes. Instead, `make:migration` generates migrations from your entity metadata, and `migrate` applies them to the database.

## A minimal collection

A collection is a C# class marked with `[CmsCollection]` (from `Struo.Domain.Metadata.Attributes`), which can be applied only once per class. The smallest valid collection needs three elements:

1. `[SugarTable]` on the class.
2. Exactly one primary-key property carrying `[SugarColumn(IsPrimaryKey = true)]`.
3. At least one public instance property carrying `[CmsField]`.

Inheriting from `AuditableEntity` is recommended, though not required — the framework's `Language` implements `IAuditable` directly with a `long` auto-increment primary key, while the blog sample's `ArticleTag` has no base class at all.

The `Announcement` example below lives in a content project named `Acme.Content` (you choose the name; see "Where content projects live and how they are found" below) and includes several commonly used options:

```csharp
using SqlSugar;
using Struo.Domain.Auditing;
using Struo.Domain.Metadata.Attributes;
using Struo.Domain.Metadata.Enums;

namespace Acme.Content;

[SugarTable("announcements")]
[CmsCollection("Announcement", Icon = "megaphone", Group = "Content", DefaultDisplayField = nameof(Title))]
public sealed class Announcement : AuditableEntity
{
    [SugarColumn(IsPrimaryKey = true)]
    public override Guid Id { get; set; }

    [CmsField(Label = "Title", Interface = FieldInterface.Text, Required = true, Searchable = true, Sort = 1)]
    public string Title { get; set; } = string.Empty;

    [CmsField(Label = "Body", Interface = FieldInterface.Textarea, Sort = 2)]
    public string Body { get; set; } = string.Empty;

    [CmsField(Label = "Priority", Interface = FieldInterface.Select, Sort = 3)]
    [CmsOptions("low:Low", "medium:Medium", "high:High")]
    public string Priority { get; set; } = "medium";

    [CmsField(Label = "Published At", Interface = FieldInterface.DateTime, Sort = 4)]
    public DateTime? PublishedAt { get; set; }
}
```

After generating and applying its migration (see "Creating the tables" below) and restarting the API, this class produces:

- An `announcements` table in the database
- An **Announcement** entry under the **Content** sidebar group in the admin SPA
- A complete set of REST and GraphQL endpoints
- An admin edit form with four inputs

A newly declared collection starts with no RBAC grants, so only a super-admin can access it until permissions are assigned.

::: warning Caution
In Development, if a collection is declared before its table exists, the startup schema check reports the missing table and refuses to start the host.
:::

### Primary keys, audit fields, and naming conventions

- **Primary key**: `AuditableEntity` declares `Id` as `abstract`, so omitting the override is a compile error. The override must carry `[SugarColumn(IsPrimaryKey = true)]`, because the base property has no attribute and SqlSugar will not recognize it as the key otherwise. Every collection must have **exactly one** property marked as primary key; having zero or more than one aborts startup with a `MetadataException` naming the class. For new items, the framework generates a version-7 GUID automatically.
- **Audit system fields**: `AuditableEntity` provides `CreatedAt`, `CreatedBy`, `UpdatedAt`, and `UpdatedBy`. None of them needs `[CmsField]`; the scanner registers all four automatically as read-only system fields.
- **Optimistic concurrency**: `AuditableEntity` also includes `Version` (no `[CmsField]` needed). The `version` property appears in item responses only for collections inheriting `AuditableEntity` — collections such as `Language` or `ArticleTag` do not have one.
- **Ignored ordinary properties**: Any property without `[CmsField]` whose name is not one of the four audit fields is skipped by the scanner, so you can keep regular helper properties on the entity class.
- **Table and column names**: Base table names follow lowercase, plural, `snake_case` conventions written explicitly in `[SugarTable]`. `Database:TablePrefix` (see [Chapter 4: Configuration Reference](04-configuration.md)) applies only to framework tables, never to your own collections. Column names follow SqlSugar's lowercase conversion of CLR property names.
- **Nullability inference**: Nullable properties (`DateTime?`, `Guid?`, `int?`, `string?`) map automatically to nullable columns—`make:migration` and `migrate:check` both read this from metadata, so `[SugarColumn(IsNullable = true)]` is redundant. To create a `NOT NULL` column, declare a non-nullable type (`Guid`, `string`); see [Chapter 6, "Declarations rejected at startup"](06-field-types.md#declarations-rejected-at-startup) for conflicting `IsNullable` declarations.

### Startup validation for property declarations

`[CmsField]` must be placed on a `public` instance property. Placing it on a non-public or `static` property fails startup with a message naming that property. Five additional declarations also fail startup with corrective messages:

| Invalid declaration | How to fix |
|---|---|
| Overrides or hides `[CmsField]` without re-declaring | Repeat `[CmsField]` on the new property |
| Overrides a `[SugarColumn]` property without re-declaring it | Repeat `[SugarColumn]` on the override |
| Writable field without a `public` setter | Add a public `set`/`init`, or set `ReadOnly = true` |
| Overrides or hides a `[CmsRelation]` without re-declaring it | Repeat it with `[Navigate]` and `[SugarColumn]` |
| Translation class field marked `ReadOnly = true` | Remove `ReadOnly`, or move the property to parent |

Because `[CmsField]` and `[CmsRelation]` are not inherited and SqlSugar reads only a property's own `[SugarColumn]`, any override must re-declare each attribute.

`ReadOnly = true` is intended for server-computed or server-populated values:

- A get-only computed property marked `ReadOnly = true` works as a read-only field.
- A get-only property with an initializer always reads back as that initializer, regardless of what the column holds.
- On a collection class, a non-public setter decorated with `[JsonInclude]` still receives deserialized values.
- Every field on a translation class must have a setter and cannot be `ReadOnly`, because a `translations` payload writes every field on the sidecar. For `Repeater` child types, see [Chapter 6](06-field-types.md).

::: details Advanced details: GraphQL input type requirements
GraphQL generates three input types, and each must have at least one writable entry. Otherwise, the host aborts startup with a message naming the subject, the excluded fields, and how to fix it.

Here, a writable field is one without `Hidden = true` or `ReadOnly = true`, and whose interface is not `Hidden`, `Divider`, or `Password`:

| Input type | Fields that count | Relations that count | Startup error prefix |
|---|---|---|---|
| Collection create input | Writable, non-translatable field | Writable M2O key, M2M relation | `Collection '<name>' has nothing GraphQL can write ...` |
| Translations input (sidecar) | Writable, translatable field | None | `Collection '<name>' has a translation sidecar, ...` |
| `Repeater` item input | Writable sub-field (even if `Hidden`) | None | `Repeater '<collection>.<field>' has no sub-field ...` |
:::

## `[CmsCollection]` options

`[CmsCollection]` supports the following members:

| Member | Type | Default | Effect |
|---|---|---|---|
| `Label` | `string` | constructor argument | Sidebar and page title |
| `Icon` | `string?` | `null` | Sidebar icon key (see below) |
| `Group` | `string?` | `null` | Sidebar navigation group |
| `Name` | `string?` | camelCase class name | Collection identity (see below) |
| `DefaultDisplayField` | `string?` | `null` | Item display title field |
| `AdminOnly` | `bool` | `false` | Generic CRUD writes require super-admin |
| `Hidden` | `bool` | `false` | Sidebar only; REST, GraphQL, RBAC and schema unaffected |
| `Creatable` | `bool` | `true` | `false` blocks create via generic items API |
| `Revisions` | `bool` | `false` | Enable revision history |

### Key option behaviors

- **`Name`**:
  - Serves as the collection's persistent identity—the REST route segment, GraphQL type names, and the key stored in RBAC permission grants and revision rows. When omitted, it defaults to the camelCased class name, so a later class rename would silently orphan existing permissions and history.
  - Must match `^[a-z][A-Za-z0-9]*$` and be unique across all collections (framework ones included), and its derived GraphQL names must not collide with other collections or built-in types ([Chapter 14: GraphQL](14-graphql.md)); any violation throws `MetadataException` at startup.
  - Does not change the translation sidecar foreign-key convention: the sidecar key property must still be named `{ClassName}Id`, so rename it alongside the class.
- **`DefaultDisplayField`**: Must resolve to a real field (matched against the camelCase field name); an unknown name throws `MetadataException` at startup.
- **`AdminOnly`**: When `true`, generic CRUD writes always require a super-admin regardless of RBAC grants on the collection; reads still follow standard RBAC.
- **`Creatable`**: Set to `false` for collections whose rows are created through dedicated pipelines (such as the core's `file`, whose rows come from uploads, and `user`). `POST /api/items/{collection}` returns `400 BAD_USER_INPUT` before reading the request body, GraphQL's `create` mutation returns `200` with a `BAD_USER_INPUT` error, and `/api/schema` reports `creatable: false` so the admin SPA hides the **New** button. Reading, updating, and deleting are unaffected.
- **Soft delete and revisions**: These are independent opt-ins. Enable soft delete by implementing `ISoftDeletable`, and enable revisions by setting `Revisions = true` on `[CmsCollection]`.

::: tip Tip
Set `Name` explicitly on every custom collection before it holds any data so future C# class renames do not orphan existing records or RBAC grants.
:::

### Choosing a sidebar icon

The `Icon` value is looked up in `ICON_MAP` inside `frontend/src/lib/icons.ts`. Built-in keys include `article`, `tag`, `folder`, `megaphone`, `image`, `file`, `user`, and `table`.

If `Icon` is omitted or does not match a key in `ICON_MAP`, the sidebar falls back to a generic file icon without breaking the layout. To use a custom icon, register a new key in `ICON_MAP` as part of admin SPA customization.

## `[CmsField]` options

All `[CmsField]` settings are passed as named arguments:

| Member | Type | Default | Effect |
|---|---|---|---|
| `Label` | `string?` | `null` | Field label; defaults to PascalCase name |
| `Interface` | `FieldInterface` | `Text` | Decides field type, GraphQL type, admin editor |
| `Required` | `bool` | `false` | Required-value validation (see below) |
| `Searchable` | `bool` | `false` | Adds field to full-text search whitelist |
| `Sortable` | `bool` | `false` | Makes admin list column header sortable |
| `Sort` | `int` | `0` | Field order in admin form and list |
| `ReadOnly` | `bool` | `false` | Read-only protection; disables admin input |
| `Hidden` | `bool` | `false` | Hides from schema and API; write unaffected |
| `HelpText` | `string?` | `null` | Helper text beneath the admin form input |
| `Translatable` | `bool` | `false` | Marks field for translation sidecar |
| `Group` | `string?` | `null` | Assigns field to a `[CmsFieldGroup]` |
| `MaxLength` | `int` | `0` (unset) | Input length cap (UTF-16 code units) |

Keep these details in mind when configuring fields:

- **No CLR-type inference for `Interface`**: Placing `[CmsField]` on an `int` without specifying `Interface` produces a `Text` field, not `Number`.
- **External key and fallback label**: The JSON/API key is the camelCase form of the CLR property name. When `Label` is omitted, the PascalCase property name is used verbatim with no inserted spaces or casing changes.
- **`Sort` ordering**: Fields sort in ascending order of `Sort`, using declaration order as a tiebreaker. The four audit fields are fixed at `Sort = 1000`, so only fields with a higher `Sort` value appear after them.
- **`MaxLength` cap**: Enforces a CMS-layer length cap that cannot exceed the declared column width (or startup fails). See [Chapter 6](06-field-types.md) for defaults and rules.

### Required checks and NOT NULL columns

`Required` validation depends on the operation:

- **Create**: The field must be supplied and non-empty.
  - **Non-nullable value types** (`int`, `long`, `decimal`, `double`, `float`, `bool`, `DateTime`): If the request omits the key and the property still holds its type default after write interceptors run, validation fails with `400 BAD_USER_INPUT` (`Field '{name}' is required.`). Explicitly sending `0`, `false`, or a date is valid; a non-default property initializer or a write interceptor that populates a non-default value also passes.
  - **Non-nullable `Guid`**: `Guid.Empty` counts as missing (and such fields cannot accept `null`).
- **Update**: Validation runs against the **merged entity**, not the raw request body. Omitting a key keeps the stored value and passes (unaffected by the omitted-default rule above); explicitly sending `null` or a blank/whitespace-only string fails.
- **Server-owned fields** (`ReadOnly = true` or system fields): Exempt from the omitted-default rule and save normally at their default or initial value; any client-sent value is ignored.

Even when `Required` is `false`, a writable field backed by a `NOT NULL` column cannot store `null` (read-only and system fields are exempt):

- **String and structured fields**: Sending `null` on create or update, omitting a field with no initializer on create, or reverting a snapshot containing `null` returns `400 BAD_USER_INPUT` (`Field '{name}' is required.`). Unlike `Required`, a non-required `NOT NULL` string column still stores whitespace-only strings as sent.
- **Non-nullable value types**: Explicitly sending `null` or `""` returns `400 BAD_USER_INPUT` (`Field '{name}' has an invalid value.`).

Column nullability follows the property declaration: `Nullable<T>`, `string?`, or `[SugarColumn(IsNullable = true)]` yields a nullable column (which `make:migration` translates into `.Nullable()`), and all others are `NOT NULL`. Marking `Nullable<T>` or `string?` with `[SugarColumn(IsNullable = false)]` is rejected at startup (see [Chapter 6, "Declarations rejected at startup"](06-field-types.md#declarations-rejected-at-startup)).

Behavior for fields without `Required`:

| Property declaration | Request | Result |
|---|---|---|
| `string`, no initializer | Omitted on create, or `null` | `400` |
| `string`, no initializer | `null` on update | `400` |
| `string = ""` | Omitted on create | `201`, stores `""` |
| `string = ""` | `null` | `400` |
| `string?` | Omitted, or `null` | Stores `null` |
| `string` with `IsNullable = true` | Omitted, or `null` | Stores `null` |
| Structured type (e.g. `List<string>`), no init | Omitted on create, or `null` | `400` |
| Structured type (e.g. `List<string>`), no init | `null` on update | `400` |
| Any type | Omitted on update | Keeps stored value |

### `Searchable`, `Sortable`, and ignored properties (`IsIgnore`)

- **`Searchable` constraints**:
  - Combining `Searchable = true` with `Hidden = true` throws `MetadataException` at startup (remove one of the two). By contrast, a field using `FieldInterface.Hidden` without `Hidden = true` can be searchable.
  - Because search matches text, `Searchable = true` is valid only on `string` properties or structured fields stored as JSON text — namely multi-value interfaces (`MultiSelect`, `CheckboxGroup`, `Tags`, `KeyValue`, `Files`, `Repeater`) or structured-type properties on `FieldInterface.Hidden` (defined in [Chapter 6](06-field-types.md#how-a-property-decides-its-column)). Any other type fails startup with `MetadataException`.
  - `Repeater` sub-fields have no database column of their own and cannot be searched; marking one `Searchable` fails startup.
- **`Sortable` scope**: Controls only whether the admin list header can be clicked to sort. The query DSL `sort` parameter ignores this flag and allows sorting on any known database column.
- **`[SugarColumn(IsIgnore = true)]` properties**: Has no database column, with the following behavior:
  - **Queries and GraphQL**: Selectable via `fields=`, but cannot be filtered, sorted, faceted, aggregated, searched, or used as the terminal segment of a relation path, and omitted from GraphQL filter inputs.
  - **Startup validation**: Setting `Searchable = true` or `Sortable = true` fails startup with `MetadataException` (remove the flag or remove `IsIgnore`).
  - **Read and write behavior**: Writes carrying this field succeed without persisting the value; responses and subsequent reads return whatever the property itself produces.

### Name restrictions

Field and relation names cannot use any of these five reserved query-DSL keywords (with or without a leading underscore, such as `and` or `_and`, matched case-insensitively):

- `and`
- `or`
- `some`
- `none`
- `junction`

Using a reserved word aborts startup with `MetadataException`.

Field and relation names also cannot be `id` or `version`, nor `translations` on a collection with a translation sidecar. The CMS adds those fields automatically, and any duplicate name within a GraphQL type aborts startup with a `MetadataException` naming both declarations (see [Chapter 14](14-graphql.md)).

## Field groups and option lists

### Field groups (`[CmsFieldGroup]`)

`[CmsFieldGroup]` can be applied multiple times on a collection class, once per group. Its members are `Name` (constructor argument), `Label`, and `Sort`. Fields join a group via `[CmsField(Group = "SameName")]`. For example, the sample's `Article` declares `Content` and `SEO`: its own fields use `Group = "Content"`, while the three SEO fields inherited from its translation sidecar use `Group = "SEO"`.

::: info Info
Field groups are exposed to REST and GraphQL clients in schema metadata, but the default admin form does not render group sections — it splits non-system fields into shared and translatable buckets (sorted by `Sort`) and places translatable fields into per-language tabs.
:::

### Option lists (`[CmsOptions]`)

`CmsOptionsAttribute` accepts `params string[]`, where each entry is `"value:label"` or a bare `"value"` (whose label defaults to the value itself). Splitting occurs on the **first** colon only. A blank option value fails startup scanning.

`[CmsOptions]` is valid only on these five interfaces — placing it on any other interface fails startup:

- `Select`
- `MultiSelect`
- `Radio`
- `CheckboxGroup`
- `Tags`

In practice, the first four require options to offer selectable choices (`MultiSelect` and `CheckboxGroup` enforce this at startup), whereas `Tags` is typically left free-form. In the blog sample, `Article.Keywords` is a free-form `Tags` field without options, while `Article.Regions` and `Article.Audiences` declare explicit option lists.

## Where content projects live and how they are found

A fork can place its collections and migrations in either of two supported layouts:

- **Directly in the host project**: Put collection classes in `Content/` and migrations in `Migrations/` inside `src/Struo.Api`. The metadata scanner always covers the host project (`Struo.Api`) and the framework assembly automatically, so no configuration or extra references are needed. `Program.cs`, `Content/`, and `Migrations/` in `src/Struo.Api` belong to the fork; the upstream template keeps `Content/` and `Migrations/` empty (checked by CI in the template repository only, never in forks), so merging upstream updates does not touch them and your fork can commit its own files there freely.
- **In a separate content class library**: To keep content models in their own project, both of the following are required (simply placing a DLL alongside the host will not load it):

1. Add a `ProjectReference` from `Struo.Api` to your class library.
2. Add the library's assembly name to `Struo:ContentAssemblies`.

Either layout works; choose whichever fits your codebase. If an assembly listed in `Struo:ContentAssemblies` cannot be resolved, startup fails with an error naming that entry (see [Chapter 4: Configuration Reference](04-configuration.md)).

A separate content project is a standard .NET class library:

- **Entities only**: Reference `Struo.Domain` (for attributes and enums) and the `SqlSugarCore` package (for `[SugarTable]` and `[SugarColumn]`).
- **Entities plus migrations**: Also reference `Struo.Infrastructure`, because custom migrations derive from `StruoMigration`.

::: info Info
Metadata scanning runs once at startup, so adding a new content project or collection requires a restart. If any type in a scanned assembly fails to load, startup aborts and reports the assembly name, failed type count, and loader errors (see [Chapter 4](04-configuration.md#struo-contentassemblies)).
:::

## Creating the tables

Every table is created through a migration. A single collection may need several tables: its own table, its translation sidecar table, and one table per many-to-many junction. Run `make:migration` once per table, passing that table's entity type name to `--entity`:

```bash
./struo make:migration CreateAnnouncements --entity Announcement --output src/Acme.Content/Migrations
```

The `--output` directory must already exist (if the collection lives in `src/Struo.Api`, create its `Migrations/` directory first and point `--output` there). When invoked via `./struo`, relative paths resolve against the **directory where the command was started** (when using the long form `dotnet run --project src/Struo.Api`, they resolve from `src/Struo.Api`). Place migrations inside a scanned assembly (`Struo.Api` or a class library listed in `Struo:ContentAssemblies`).

Review the generated migration, inspect the SQL with `migrate:preview`, and apply it with `migrate`:

```bash
./struo migrate
```

::: warning Caution
To alter a table that already contains data, write a new migration rather than editing one that has already been applied. See [Chapter 21, "Writing a migration"](21-schema-and-upgrades.md#writing-a-migration) for rules and multi-step patterns.
:::

## Checklist

To add a new collection, work through these steps in order:

1. Choose where the content classes live: directly in `src/Struo.Api` (`Content/` for entities and `Migrations/` for migrations), or in a referenced class library.
2. Decorate the entity with `[SugarTable]` and `[CmsCollection]` (setting `Name` explicitly), and declare exactly one primary key with `[SugarColumn(IsPrimaryKey = true)]`.
3. Add `[CmsField]` to every exposed property, ensure each GraphQL input type has at least one writable item, and add `[CmsOptions]` where needed (`MultiSelect` and `CheckboxGroup` require it).
4. Implement `ISoftDeletable` or set `Revisions = true` if required.
5. Add `[CmsRelation]` and `[Navigate]` for any relations (see [Chapter 8: Relations](08-relations.md)).
6. No extra wiring is needed if the classes live in the host project; if using a separate class library, add the `ProjectReference` and register its assembly name in `Struo:ContentAssemblies`.
7. Run `make:migration --entity` once per new table, review the generated files, and run `migrate`.
8. Restart the application so the metadata scanner picks up the new collection.
9. Grant RBAC permissions; otherwise, only a super-admin can access it.

## What's next

With your collection defined, the next step is selecting the right interface and data type for each field — covered in [Chapter 6: Field Types and Editors](06-field-types.md).
