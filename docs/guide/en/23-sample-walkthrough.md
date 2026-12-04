# 23. Blog Sample Walkthrough

This chapter walks through the optional blog sample shipped as templates under `templates/samples/blog/`, demonstrating every modeling primitive covered from [Chapter 5: Defining Collections](05-collections.md) through [Chapter 9: Revisions and Soft Delete](09-revisions-and-trash.md). It explains what the sample illustrates, how to install it, what each file does, and how to remove it from your fork.

## What the sample demonstrates

The blog sample is not a project in `StruoCMS.slnx` and is not compiled with the solution. Instead, it ships as uncompiled `*.cs.template` files under `templates/samples/blog/`, providing one concrete example of each core modeling pattern:

- **`Article`**: Full collection featuring diverse field interfaces, two relations, revisions, soft delete, and two field groups.
- **`ArticleTranslation`**: Multilingual translation sidecar for `Article`.
- **`Tag` and `ArticleTag`**: Many-to-many relation through a payload-carrying, sortable junction collection.
- **`Category`**: Self-referencing tree collection.
- **`FaqItem`**: Plain POCO used as a `Repeater` child type.

`tests/Struo.Tests.SampleTemplate` compiles the template files in `templates/samples/blog/` at build time and runs the sample's migration and schema checks (if your fork deletes `templates/`, that project still builds with a single no-op test). Core tests in `tests/` run on the dedicated `tests/Struo.Tests.Fixtures` project instead ([Chapter 22](22-testing.md)) and never depend on the blog sample.

## Installing the sample

Run a single command from the repository root (on Windows cmd and PowerShell, use `.\struo sample:install`):

```bash
./struo sample:install
```

This copies seven files into the host project `src/Struo.Api` (deriving the namespace prefix from the host application name, `Struo.Api` by default):

- Six entity files under `Content/Blog/` in `src/Struo.Api` (`Article.cs`, `ArticleTranslation.cs`, `ArticleTag.cs`, `Category.cs`, `Tag.cs`, and `FaqItem.cs`), in namespace `Struo.Api.Content.Blog`.
- One migration under `Migrations/<version>_CreateBlogSchema.cs` in `src/Struo.Api`, in namespace `Struo.Api.Migrations`, where `<version>` is the UTC timestamp (`yyyyMMddHHmm`) at install time (chosen the same way as `make:migration`).

The command prints each created file and ends with `Next step: ./struo migrate`. Once copied, those files are ordinary fork source code — keep them, edit them, build on top of them, or delete them anytime.

**No wiring is needed**: no `ProjectReference` and no `Struo:ContentAssemblies` entry. Because the host assembly is scanned automatically, the `[CmsCollection]` classes and migration take effect right away. Run `./struo migrate` next to create the tables (and restart the host if it was already running).

::: info Install command safeguards
- **Never overwrites**: If any destination file already exists, if a collection, entity type, or table name collides with an existing one, or if scanned assemblies already contain a `CreateBlogSchema` migration, the command writes nothing, names the blocker(s), and exits `2`.
- **Source files only, source tree only**: The command does not connect to the database. Published builds and container images contain no templates and fail with a one-line message (exit code `1`).
:::

### Applying the sample migration

Installation creates `Migrations/<version>_CreateBlogSchema.cs` in the host project. If `Database:MigrateOnStartup` is `false`, starting the API before applying it stops with exit code `1` because the migration is pending.

Run `./struo migrate` once to create `articles`, `article_translations`, `tags`, `article_tags`, and `categories` (or set `MigrateOnStartup=true` to apply automatically):

```
$ ./struo migrate
…
Applied 202612041338  CreateBlogSchema
```

::: info Expected schema count
After restarting, `GET /api/schema` lists 11 collections — the seven framework collections plus the sample's four (`article`, `articleTag`, `category`, `tag`). `ArticleTranslation` is a sidecar rather than a standalone collection; `articleTag` is hidden in the admin sidebar yet still appears in `/api/schema`. Installing the sample keeps every test (including `TemplateInvariantsTests`) green, and committing the installed files into your fork leaves both tests and CI unaffected.
:::

## File by file

The seven installed `.cs` files live under `Content/Blog/` and `Migrations/` in `src/Struo.Api`, starting from the main collection and finishing with its migration.

### `Content/Blog/Article.cs`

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

### `Content/Blog/ArticleTranslation.cs`

```csharp
[SugarTable("article_translations")]
public sealed class ArticleTranslation : Struo.Domain.Seo.SeoTranslation
```

`ArticleTranslation` is attached via `[CmsTranslations(typeof(ArticleTranslation))]` on `Article` (the composite unique index on `ArticleId`/`Locale` requires no explicit declaration). Its required, searchable `Title` sits in the `Content` group, `Body` uses `RichText`, and `InternalSlug` is marked `Hidden` ([Chapter 7: Multilingual Content](07-i18n.md)).

Inheriting from `SeoTranslation` automatically adds `SeoTitle`, `SeoMetaDescription`, and `SeoOgImageId` under `Article`'s `SEO` group.

### `Content/Blog/Tag.cs` and `ArticleTag.cs`

- **`Tag`** (`[SugarTable("tags")]`): The simplest collection in the sample — a single required, searchable `Name`.
- **`ArticleTag`** (`[SugarTable("article_tags")]`): Serves as the `[Navigate(typeof(ArticleTag), ...)]` junction for `Article.Tags` and also carries `[CmsCollection(..., Hidden = true)]`, making it a readable/writable junction collection. Alongside its two foreign keys, it stores a `Note` payload field and `Sort` (reused as `Article.Tags`'s sort column; see [Chapter 8](08-relations.md)).

::: info `ArticleTag` foreign-key rules and duplicate cleanup
- Although `ArticleTag`'s `ArticleId` and `TagId` declare `Required = true`, that check does not apply when writing payloads through the `Article.Tags` relation array (see [Chapter 8](08-relations.md) for the difference between write paths).
- `ArticleTag` declares no unique index preventing duplicate `(ArticleId, TagId)` pairs, so writing to `articleTag` directly can create duplicates. The next save of the owning `Article` automatically repairs them — keeping the row with the smallest primary key, deleting duplicates, and logging a warning ([Chapter 8](08-relations.md)).
:::

### `Content/Blog/Category.cs`

```csharp
[SugarTable("categories")]
[SugarIndex("ix_categories_parentid", nameof(ParentId), OrderByType.Asc)]
[CmsCollection("Category", Icon = "folder", Group = "Content", DefaultDisplayField = nameof(Name))]
public sealed class Category : AuditableEntity, ISoftDeletable
```

`Category` builds a self-referencing tree: `ParentId` backs a `TreeSelect` `Parent` relation (`OnDelete = SetNull`) and an inverse `Children` (`RelatedList`), alongside `Articles` (`RelatedList`) walking `Article.CategoryId` back. Its only scalar field is a required, searchable `Name` ([Chapter 8](08-relations.md)).

### `Content/Blog/FaqItem.cs`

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

### `Migrations/<version>_CreateBlogSchema.cs`

`<version>` in the filename is the UTC timestamp (`yyyyMMddHHmm`) generated when `./struo sample:install` runs. `CreateBlogSchema` inherits from `StruoMigration` and creates all five sample tables, every column, `ArticleTranslation`'s unique `(articleid, locale)` index, and four standard indexes on `articles`, `categories`, and `article_tags`; `Down()` drops all five tables in reverse order. Its `Up()` matches what `make:migration --entity` generates for these five types, serving as a complete reference example ([Chapter 21, "Writing a migration"](21-schema-and-upgrades.md#writing-a-migration)).

## Running the sample's end-to-end tests

`frontend/e2e/sample/` contains 9 spec files (`collections`, `items`, `relations`, `revisions`, `trash`, `conflict`, `revert-conflict`, `unsaved-guard`, `not-found`) totaling 16 tests, wired into Playwright's `sample` project via `pnpm e2e:sample`.

Running it requires all prerequisites of `pnpm e2e` (running API, reachable database, seeded bootstrap admin — see [Chapter 22: Testing and CI](22-testing.md)) plus running `./struo sample:install` and `./struo migrate` before starting the host. See `frontend/e2e/README.md` for full setup details; notably, `relations.spec.ts` creates and cleans up its own `category` and `tag` rows through the API because the sample ships no seed data.

## Removing the sample

Removing an installed blog sample requires no edits to `.csproj`, `StruoCMS.slnx`, or `tests/` (core tests use `tests/Struo.Tests.Fixtures`):

1. **Delete the installed source files**: Remove `Content/Blog/` and the `<version>_CreateBlogSchema.cs` migration file under `src/Struo.Api`.
2. **(Optional) Remove templates and sample E2E specs**: If your fork will not use the blog sample, you may also delete `templates/` and `frontend/e2e/sample/` (`frontend/playwright.config.ts` registers `sample` only when `e2e/sample/` exists, so no config edit is needed, and `tests/Struo.Tests.SampleTemplate` still builds after `templates/` is removed). Optionally remove `"e2e:sample"` and `"e2e:all"` from `frontend/package.json`.
3. **Drop sample tables and version row**: If any database already ran `migrate`, deleting the files leaves the five tables behind and marks the migration as `Orphaned` in `migrate:status` (which does not block startup). For a clean slate, either use a throwaway database or drop the tables and version row using the installed version number:

```sql
DROP TABLE IF EXISTS article_tags, article_translations, articles, categories, tags;
DELETE FROM struo_schema_versions WHERE version = <version>;
```

::: warning Database-specific cleanup note
Replace `struo_` with your `Database:TablePrefix` and `<version>` with the version number generated at install time. The sample tables declare no foreign-key constraints between them, so `CASCADE` is unnecessary. The statements above work on PostgreSQL, SQL Server, MySQL, and MariaDB; on SQLite, `DROP TABLE` accepts one table per statement, so split it into five statements.
:::

After cleaning up, `migrate:status` shows only the seven core migrations:

```
$ ./struo migrate:status
202610080000   Applied   2026-12-04 13:38:33Z  CreateCoreSchema
202610080001   Applied   2026-12-04 13:38:33Z  SeedCoreData
202611030000   Applied   2026-12-04 13:38:33Z  AddLanguageCodeUniqueIndex
202611040000   Applied   2026-12-04 13:38:33Z  CreateRoleCapabilities
202611060000   Applied   2026-12-04 13:38:33Z  DropRoleCapabilities
202611170000   Applied   2026-12-04 13:38:33Z  ConvertStringColumnsToUtf8Mb4
202612030000   Applied   2026-12-04 13:38:33Z  AddFileStorageKeyIndex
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
