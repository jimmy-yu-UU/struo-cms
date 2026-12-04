# 23. Sample Project Walkthrough

This chapter walks through `samples/Struo.Sample.Blog` — a runnable blog example demonstrating every modeling primitive covered from [Chapter 5: Defining Collections](05-collections.md) through [Chapter 9: Revisions and Soft Delete](09-revisions-and-trash.md). It explains what the sample illustrates, how to opt it in, what each file does, and how to remove it cleanly from your fork.

## What the sample demonstrates

`samples/Struo.Sample.Blog/` ships alongside the template and provides one concrete example of each core modeling pattern:

- **`Article`**: Full collection featuring diverse field interfaces, two relations, revisions, soft delete, and two field groups.
- **`ArticleTranslation`**: Multilingual translation sidecar for `Article`.
- **`Tag` and `ArticleTag`**: Many-to-many relation through a payload-carrying, sortable junction collection.
- **`Category`**: Self-referencing tree collection.
- **`FaqItem`**: Plain POCO used as a `Repeater` child type.

`Struo.Sample.Blog.csproj` is a standard class library with three references:

- **`Struo.Domain`**: Provides `[CmsCollection]`, `[CmsField]`, and other modeling attributes.
- **`SqlSugarCore`**: The minimum package needed to declare tables and indexes (see [Chapter 5](05-collections.md)).
- **`Struo.Infrastructure`**: Lets the sample's migration inherit from `StruoMigration` (which also pulls SqlSugar transitively).

Only its own test project (`samples/Struo.Sample.Blog.Tests`) references it. Core tests in `tests/` run on the dedicated `tests/Struo.Tests.Fixtures` project instead ([Chapter 22](22-testing.md)). `src/Struo.Api/Struo.Api.csproj` has no `ProjectReference` to it, and `Struo:ContentAssemblies` defaults to `[]`.

## Opting the sample in

Enabling the sample requires two edits:

1. **Add the project reference** to `src/Struo.Api/Struo.Api.csproj`:

```xml
<ProjectReference Include="..\..\samples\Struo.Sample.Blog\Struo.Sample.Blog.csproj" />
```

2. **Register the content assembly** by uncommenting `"ContentAssemblies"` in your gitignored `src/Struo.Api/appsettings.Development.json` (created from the example file in [Chapter 3: Getting Started](03-getting-started.md); outside Development, configure it in `appsettings.json` or via `Struo__ContentAssemblies__0`):

```json
  // Uncomment to enable the Blog sample (see docs/guide/en/23-sample-walkthrough.md).
  // The Struo.Sample.Blog project reference must be added to Struo.Api.csproj as well.
  "Struo": {
    // "ContentAssemblies": [ "Struo.Sample.Blog" ],
```

Because `Struo:ContentAssemblies` is read during service registration, you must **restart the process** for the change to take effect. If you are only evaluating the sample, reverting both edits is enough (leaving the files in place has no side effects). To delete it permanently, follow "Removing the sample completely" below.

### Applying the sample migration

The sample includes `Migrations/202610080100_CreateBlogSchema.cs`. After completing both edits, if `Database:MigrateOnStartup` is `false`, restarting the API stops with exit code `1` because the migration is pending:

```text
[10:44:17 WRN]  Migration(s) 202610080100 are out of order: older than the highest applied migration 202612030000. They run after it here, while a new database runs them in version order, so check that they do not depend on later migrations. <s:Struo.Migrations>
[10:44:17 FTL]  StruoCMS host terminated unexpectedly <s:>
System.InvalidOperationException: 1 migration(s) pending, the lowest is 202610080100; run the 'migrate' command, or set Database:MigrateOnStartup to true. Some of them are out of order: older than the highest applied migration.
…
```

The warning appears because the sample migration's version is older than the newest applied core migration (see [Chapter 21](21-schema-and-upgrades.md) on out-of-order migrations).

Run `migrate` once to create `articles`, `article_translations`, `tags`, `article_tags`, and `categories` (or set `MigrateOnStartup=true` to apply automatically):

```
$ dotnet run --project src/Struo.Api -- migrate
…
Applied 202610080100  CreateBlogSchema
```

::: info Expected schema count and template guard test
- **Schema collections**: After restart, `GET /api/schema` lists 11 collections — the seven framework collections plus the sample's four (`article`, `articleTag`, `category`, `tag`). `ArticleTranslation` is a sidecar rather than a standalone collection; `articleTag` is hidden in the admin sidebar yet still appears in `/api/schema`.
- **Template invariant test**: While the sample is opted in, `TemplateInvariantsTests.Host_project_has_no_project_reference_into_samples` fails in `dotnet test` because it asserts `Struo.Api.csproj` never references `samples/`. Reverting step 1 returns the suite to green.
:::

## File by file

The sample consists of seven `.cs` files, starting from the main collection and finishing with its migration.

### `Article.cs`

`Article` (`AuditableEntity, ISoftDeletable`) is the lead collection:

```csharp
[SugarTable("articles")]
[SugarIndex("ix_articles_categoryid", nameof(CategoryId), OrderByType.Asc)]
[CmsCollection("Article", Icon = "article", Group = "Content", DefaultDisplayField = nameof(Status), Revisions = true)]
[CmsFieldGroup("Content", Label = "Content", Sort = 1)]
[CmsFieldGroup("SEO", Label = "SEO", Sort = 2)]
public sealed class Article : AuditableEntity, ISoftDeletable
```

- **Trash and revisions**: Implements `ISoftDeletable` and enables `Revisions = true` ([Chapter 9](09-revisions-and-trash.md)).
- **Field interfaces** (see [Chapter 6: Field Types and Editors](06-field-types.md)):
  - **Scalars and choices**: `Select` (`Status`), `DateTime` (`PublishedAt`), `MultiSelect` (`Regions`), `CheckboxGroup` (`Audiences`), `Tags` (`Keywords`).
  - **Media and structured data**: `Image` (`HeroImageId`), `Files` (`Gallery`), `Json` (`Attributes`), `KeyValue` (`Meta`), `Repeater` (`Faqs`, child type `FaqItem`).
  - **Hidden field**: A `Hidden` `Text` field (`InternalNote`).
- **Default display field**: `Status` (`draft`/`published`, defaulting to `draft`) serves as `DefaultDisplayField` without declaring `Required` (each other entity's required fields are noted under its own section below).
- **Relations**:
  - `Category`: Many-to-one `Dropdown` (`OnDelete = SetNull`).
  - `Tags`: Many-to-many `TagSelect` via `ArticleTag`, configured with `[CmsRelation(SortField = nameof(ArticleTag.Sort), HelpText = ...)]` for inline editing of each tag's `Note` and sort order with contextual help text ([Chapter 8: Relations](08-relations.md)).
- Title and body live on the translation sidecar rather than `Article` itself.

### `ArticleTranslation.cs`

```csharp
[SugarTable("article_translations")]
public sealed class ArticleTranslation : Struo.Domain.Seo.SeoTranslation
```

`ArticleTranslation` is attached via `[CmsTranslations(typeof(ArticleTranslation))]` on `Article` (the composite unique index on `ArticleId`/`Locale` requires no explicit declaration). Its required, searchable `Title` sits in the `Content` group, `Body` uses `RichText`, and `InternalSlug` is marked `Hidden` ([Chapter 7: Multilingual Content](07-i18n.md)).

Inheriting from `SeoTranslation` automatically adds `SeoTitle`, `SeoMetaDescription`, and `SeoOgImageId` under `Article`'s `SEO` group.

### `Tag.cs` and `ArticleTag.cs`

- **`Tag`** (`[SugarTable("tags")]`): The simplest collection in the sample — a single required, searchable `Name`.
- **`ArticleTag`** (`[SugarTable("article_tags")]`): Serves as the `[Navigate(typeof(ArticleTag), ...)]` junction for `Article.Tags` and also carries `[CmsCollection(..., Hidden = true)]`, making it a readable/writable junction collection. Alongside its two foreign keys, it stores a `Note` payload field and `Sort` (reused as `Article.Tags`'s sort column; see [Chapter 8](08-relations.md)).

::: info `ArticleTag` foreign-key rules and duplicate cleanup
- Although `ArticleTag`'s `ArticleId` and `TagId` declare `Required = true`, that check does not apply when writing payloads through the `Article.Tags` relation array (see [Chapter 8](08-relations.md) for the difference between write paths).
- `ArticleTag` declares no unique index preventing duplicate `(ArticleId, TagId)` pairs, so writing to `articleTag` directly can create duplicates. The next save of the owning `Article` automatically repairs them — keeping the row with the smallest primary key, deleting duplicates, and logging a warning ([Chapter 8](08-relations.md)).
:::

### `Category.cs`

```csharp
[SugarTable("categories")]
[SugarIndex("ix_categories_parentid", nameof(ParentId), OrderByType.Asc)]
[CmsCollection("Category", Icon = "folder", Group = "Content", DefaultDisplayField = nameof(Name))]
public sealed class Category : AuditableEntity, ISoftDeletable
```

`Category` builds a self-referencing tree: `ParentId` backs a `TreeSelect` `Parent` relation (`OnDelete = SetNull`) and an inverse `Children` (`RelatedList`), alongside `Articles` (`RelatedList`) walking `Article.CategoryId` back. Its only scalar field is a required, searchable `Name` ([Chapter 8](08-relations.md)).

### `FaqItem.cs`

`FaqItem` is a plain POCO (no `[SugarTable]`, no `[CmsCollection]`) shaping the `Article.Faqs` `Repeater` entries with a required `Text` (`Question`), a `Textarea` (`Answer`), and a two-option `Select` (`Category`):

```csharp
public sealed class FaqItem
{
    [CmsField(Label = "Question", Interface = FieldInterface.Text, Required = true)]
    public string Question { get; set; } = "";

    [CmsField(Label = "Answer", Interface = FieldInterface.Textarea)]
    public string Answer { get; set; } = "";

    [CmsField(Label = "Category", Interface = FieldInterface.Select)]
    [CmsOptions("general:General", "billing:Billing")]
    public string? Category { get; set; }
}
```

### `Migrations/202610080100_CreateBlogSchema.cs`

`CreateBlogSchema` inherits from `StruoMigration` and creates all five sample tables, every column, `ArticleTranslation`'s unique `(articleid, locale)` index, and four standard indexes on `articles`, `categories`, and `article_tags`; `Down()` drops all five tables in reverse order. Its `Up()` matches what `make:migration --entity` generates for these five types, serving as a complete reference example ([Chapter 21, "Writing a migration"](21-schema-and-upgrades.md#writing-a-migration)).

## Running the sample's end-to-end tests

`frontend/e2e/sample/` contains 9 spec files (`collections`, `items`, `relations`, `revisions`, `trash`, `conflict`, `revert-conflict`, `unsaved-guard`, `not-found`) totaling 16 tests, wired into Playwright's `sample` project via `pnpm e2e:sample`.

Running it requires all prerequisites of `pnpm e2e` (running API, reachable database, seeded bootstrap admin — see [Chapter 22: Testing and CI](22-testing.md)) plus the sample enabled in `Struo:ContentAssemblies`. See `frontend/e2e/README.md` for full setup details; notably, `relations.spec.ts` creates and cleans up its own `category` and `tag` rows through the API because the sample ships no seed data.

## Removing the sample completely

Because the sample and its tests are self-contained, removing them takes four steps and requires no edits to `tests/` (core tests use `tests/Struo.Tests.Fixtures`):

1. **Revert host wiring and example config**:
   - If you opted the sample in, remove the `ProjectReference` to `Struo.Sample.Blog.csproj` from `Struo.Api.csproj` and re-comment or delete `"ContentAssemblies"` in `appsettings.Development.json`.
   - Whether or not you opted in, remove the sample `"ContentAssemblies"` line and the two comments above `"Struo"` from the tracked `src/Struo.Api/appsettings.Development.json.example`.
2. **Delete the sample projects**: Delete the entire `samples/` directory (containing both the sample and `Struo.Sample.Blog.Tests`) and remove the `<Folder Name="/samples/">` block from `StruoCMS.slnx`.
3. **Clean up frontend E2E scripts and notes**:
   - Delete `frontend/e2e/sample/` (`frontend/playwright.config.ts` registers `sample` only when that folder exists, so no config edit is needed).
   - Remove `"e2e:sample"` and `"e2e:all"` from `frontend/package.json`.
   - Trim sample references from `frontend/e2e/README.md` and remove "Manually verifying sample-only flows" from `frontend/README.md`.
4. **Drop sample tables and version row**: If any database applied the sample migration, deleting the code leaves its tables behind and marks the version row as `Orphaned` in `migrate:status` (harmless at startup, but persistent). Clean them up with:

```sql
DROP TABLE IF EXISTS article_tags, article_translations, articles, categories, tags;
DELETE FROM struo_schema_versions WHERE version = 202610080100;
```

::: warning Database-specific cleanup note
Replace `struo_` with your `Database:TablePrefix`. The sample tables declare no foreign-key constraints between them, so `CASCADE` is unnecessary. The statements above work on PostgreSQL, SQL Server, MySQL, and MariaDB; on SQLite, `DROP TABLE` accepts one table per statement, so split it into five statements.
:::

After step 4, `migrate:status` shows only the seven core migrations:

```
$ dotnet run --project src/Struo.Api -- migrate:status
202610080000   Applied   2026-12-04 02:44:13Z  CreateCoreSchema
202610080001   Applied   2026-12-04 02:44:13Z  SeedCoreData
202611030000   Applied   2026-12-04 02:44:13Z  AddLanguageCodeUniqueIndex
202611040000   Applied   2026-12-04 02:44:13Z  CreateRoleCapabilities
202611060000   Applied   2026-12-04 02:44:13Z  DropRoleCapabilities
202611170000   Applied   2026-12-04 02:44:13Z  ConvertStringColumnsToUtf8Mb4
202612030000   Applied   2026-12-04 02:44:13Z  AddFileStorageKeyIndex
7 applied, 0 pending, 0 orphaned
```

Verify the removal by running:

```
dotnet build
dotnet test
cd frontend && pnpm test && pnpm build && pnpm e2e
```

## What's next

To define your own collections, head to [Chapter 5: Defining Collections](05-collections.md); if you are just getting started, begin at [Chapter 3: Getting Started](03-getting-started.md). If you are upgrading a v0.8.x database, continue to [Chapter 24: Joining a Database Built by v0.8.x](24-upgrading-from-0-8.md).
