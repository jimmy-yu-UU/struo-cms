# 23. 範例專案導覽

本章導覽 `samples/Struo.Sample.Blog`——這是一個可直接執行的部落格範例，將[第 5 章：定義集合](05-collections.md)至[第 9 章：版本紀錄與軟刪除](09-revisions-and-trash.md)介紹的各項核心機制逐一落地。以下依序說明範例展示的內容、如何啟用、各檔案重點，以及如何從 fork 中完整移除。

## 範例展示了哪些機制

`samples/Struo.Sample.Blog/` 隨範本附於儲存庫中，為以下每種模型形狀各提供一份實作參考：

- **`Article`**：完整集合，涵蓋多種欄位介面、兩組關聯、版本紀錄、軟刪除與兩個欄位群組。
- **`ArticleTranslation`**：`Article` 的多語翻譯 sidecar。
- **`Tag` 與 `ArticleTag`**：帶有自訂 payload 與排序欄位的多對多 junction 關聯。
- **`Category`**：自我參照的樹狀分類集合。
- **`FaqItem`**：作為 `Repeater` 子型別的純 POCO。

`Struo.Sample.Blog.csproj` 是一個標準類別庫，專案參照依用途分為三項：

- **`Struo.Domain`**：取得 `[CmsCollection]`、`[CmsField]` 等宣告屬性。
- **`SqlSugarCore`**：宣告資料表與索引的最低套件需求（見[第 5 章](05-collections.md)）。
- **`Struo.Infrastructure`**：讓範例的 migration 繼承 `StruoMigration`（也會間接帶入 SqlSugar）。

儲存庫中僅有範例專屬測試專案 `samples/Struo.Sample.Blog.Tests` 參照它。`tests/` 底下的核心測試改用專屬的 `tests/Struo.Tests.Fixtures`（見[第 22 章](22-testing.md)）；`src/Struo.Api/Struo.Api.csproj` 預設不參照範例，`Struo:ContentAssemblies` 亦預設為空陣列。

## 啟用範例

啟用範例須完成兩處編輯，缺一不可：

1. **加入專案參照**：在 `src/Struo.Api/Struo.Api.csproj` 新增：

```xml
<ProjectReference Include="..\..\samples\Struo.Sample.Blog\Struo.Sample.Blog.csproj" />
```

2. **註冊內容組件**：在[第 3 章：快速開始](03-getting-started.md)建立、未納入版控的 `src/Struo.Api/appsettings.Development.json` 中，取消 `"ContentAssemblies"` 的註解（非開發環境可設於 `appsettings.json` 或環境變數 `Struo__ContentAssemblies__0`）：

```json
  // Uncomment to enable the Blog sample (see docs/guide/en/23-sample-walkthrough.md).
  // The Struo.Sample.Blog project reference must be added to Struo.Api.csproj as well.
  "Struo": {
    // "ContentAssemblies": [ "Struo.Sample.Blog" ],
```

`Struo:ContentAssemblies` 於服務註冊階段讀取，修改後必須**重新啟動應用程式行程**才會生效。若只是試用，日後還原這兩處編輯即可（保留範例程式碼不會造成影響）；若要徹底移除，請見文末「完全移除範例」。

### 套用範例 Migration

範例內含 `Migrations/202610080100_CreateBlogSchema.cs`。完成上述編輯後，若 `Database:MigrateOnStartup` 為 `false`，重啟 API 會因尚有待套用的 migration 而拒絕啟動（結束代碼 `1`）：

```text
[10:44:17 WRN]  Migration(s) 202610080100 are out of order: older than the highest applied migration 202612030000. They run after it here, while a new database runs them in version order, so check that they do not depend on later migrations. <s:Struo.Migrations>
[10:44:17 FTL]  StruoCMS host terminated unexpectedly <s:>
System.InvalidOperationException: 1 migration(s) pending, the lowest is 202610080100; run the 'migrate' command, or set Database:MigrateOnStartup to true. Some of them are out of order: older than the highest applied migration.
…
```

上方的 Warning 是因為範例 migration 的版本早於最新已套用的核心 migration（亂序 migration 詳見[第 21 章](21-schema-and-upgrades.md)）。

執行一次 `migrate` 建立 `articles`、`article_translations`、`tags`、`article_tags`、`categories` 五張資料表（若 `MigrateOnStartup` 為 `true`，API 會在啟動時自動套用）：

```
$ dotnet run --project src/Struo.Api -- migrate
…
Applied 202610080100  CreateBlogSchema
```

::: info 啟用後的 Schema 與守衛測試行為
- **Schema 集合數**：重新啟動後，`GET /api/schema` 會列出 11 個集合——七個框架集合加上範例的四個集合（`article`、`articleTag`、`category`、`tag`）。`ArticleTranslation` 屬於 sidecar 而非獨立集合；`articleTag` 雖於後台側欄標示為 `Hidden`，仍會出現在 `/api/schema` 中。
- **範本不變式測試紅燈**：啟用範例期間，`dotnet test` 中的 `TemplateInvariantsTests.Host_project_has_no_project_reference_into_samples` 會維持失敗，因為該測試檢查 `Struo.Api.csproj` 不可直接參照 `samples/`。還原第一步的編輯即可恢復通過。
:::

## 逐檔導覽

範例包含七個 `.cs` 檔案，以下從主集合開始依序檢視至 migration。

### `Article.cs`

`Article`（繼承 `AuditableEntity` 並實作 `ISoftDeletable`）是範例的主集合：

```csharp
[SugarTable("articles")]
[SugarIndex("ix_articles_categoryid", nameof(CategoryId), OrderByType.Asc)]
[CmsCollection("Article", Icon = "article", Group = "Content", DefaultDisplayField = nameof(Status), Revisions = true)]
[CmsFieldGroup("Content", Label = "Content", Sort = 1)]
[CmsFieldGroup("SEO", Label = "SEO", Sort = 2)]
public sealed class Article : AuditableEntity, ISoftDeletable
```

- **垃圾桶與版本紀錄**：同時實作 `ISoftDeletable` 並設定 `Revisions = true`（詳見[第 9 章](09-revisions-and-trash.md)）。
- **涵蓋的欄位介面**（各介面行為見[第 6 章：欄位型別與編輯介面](06-field-types.md)）：
  - **基本與選項**：`Select`（`Status`）、`DateTime`（`PublishedAt`）、`MultiSelect`（`Regions`）、`CheckboxGroup`（`Audiences`）、`Tags`（`Keywords`）。
  - **媒體與結構化資料**：`Image`（`HeroImageId`）、`Files`（`Gallery`）、`Json`（`Attributes`）、`KeyValue`（`Meta`）、`Repeater`（`Faqs`，子型別為 `FaqItem`）。
  - **隱藏欄位**：標記 `Hidden` 的 `Text` 欄位 `InternalNote`。
- **預設顯示欄位**：`Status`（`draft`／`published`，預設 `draft`）雖為 `DefaultDisplayField`，但未標示 `Required`（範例中其他檔案各自的必填欄位見下方說明）。
- **兩組關聯**：
  - `Category`：多對一 `Dropdown`（`OnDelete = SetNull`）。
  - `Tags`：透過 `ArticleTag` junction 實作的多對多 `TagSelect`，搭配 `[CmsRelation(SortField = nameof(ArticleTag.Sort), HelpText = ...)]`，可在表單中就地編輯每個標籤的 `Note` 與排序並顯示說明文字（詳見[第 8 章：關聯](08-relations.md)）。
- 標題與內文未放在 `Article` 本體，而是宣告在翻譯 sidecar 中。

### `ArticleTranslation.cs`

```csharp
[SugarTable("article_translations")]
public sealed class ArticleTranslation : Struo.Domain.Seo.SeoTranslation
```

`ArticleTranslation` 由 `Article` 上的 `[CmsTranslations(typeof(ArticleTranslation))]` 關聯（`ArticleId`／`Locale` 的複合唯一索引由框架自動辨識，無須另外宣告）。其中必填、可搜尋的 `Title` 歸屬 `Content` 群組，`Body` 為 `RichText`，另含一個 `Hidden` 的 `InternalSlug`（詳見[第 7 章：多語內容](07-i18n.md)）。

繼承 `SeoTranslation` 可直接獲得 `SeoTitle`、`SeoMetaDescription` 與 `SeoOgImageId` 三個欄位，自動歸入 `Article` 宣告的 `SEO` 群組。

### `Tag.cs` 與 `ArticleTag.cs`

- **`Tag`**（`[SugarTable("tags")]`）：範例中最精簡的集合，僅含一個必填、可搜尋的 `Name`。
- **`ArticleTag`**（`[SugarTable("article_tags")]`）：作為 `Article.Tags` 的 `[Navigate(typeof(ArticleTag), ...)]` junction，本身也加上 `[CmsCollection(..., Hidden = true)]` 成為可讀寫的 junction collection。除兩個外鍵外，另帶連結專屬的 payload 欄位 `Note` 與兼作 `Article.Tags` 排序依據的 `Sort`（完整機制見[第 8 章](08-relations.md)）。

::: info `ArticleTag` 的外鍵必填規則與重複配對修復
- `ArticleTag` 的 `ArticleId`／`TagId` 雖宣告了 `Required = true`，但透過 `Article.Tags` 關聯陣列寫入 payload 時該規則不生效（兩條寫入路徑的差異詳見[第 8 章](08-relations.md)）。
- `ArticleTag` 未對 `(ArticleId, TagId)` 宣告唯一索引，直接寫入 `articleTag` 可能產生重複配對；下次儲存所屬 `Article` 時系統會自動修復——保留主鍵最小的一筆、刪除其餘重複列並記錄警告（見[第 8 章](08-relations.md)）。
:::

### `Category.cs`

```csharp
[SugarTable("categories")]
[SugarIndex("ix_categories_parentid", nameof(ParentId), OrderByType.Asc)]
[CmsCollection("Category", Icon = "folder", Group = "Content", DefaultDisplayField = nameof(Name))]
public sealed class Category : AuditableEntity, ISoftDeletable
```

`Category` 透過自我參照構成樹狀結構：`ParentId` 搭配 `TreeSelect` 介面的 `Parent` 關聯（`OnDelete = SetNull`），並以 `Children`（`RelatedList`）反向走回同一外鍵；另以 `Articles`（`RelatedList`）反向列出引用該分類的文章。自身欄位僅有必填且可搜尋的 `Name`（各關聯介面詳見[第 8 章](08-relations.md)）。

### `FaqItem.cs`

`FaqItem` 是純 POCO（不含 `[SugarTable]` 與 `[CmsCollection]`），僅作為 `Article.Faqs`（`Repeater`）的子型別結構，定義必填的 `Question`（`Text`）、`Answer`（`Textarea`）與具兩個選項的 `Category`（`Select`）：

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

`CreateBlogSchema` 繼承自 `StruoMigration`，單支建立範例全部五張資料表、所有欄位、`ArticleTranslation` 的 `(articleid, locale)` 唯一索引，以及 `articles`、`categories`、`article_tags` 上的四個一般索引；`Down()` 則依相反順序刪除五張表。其 `Up()` 內容與對五個型別執行 `make:migration --entity` 的產出一致，可作為完整範例參考（詳見[第 21 章〈撰寫 migration〉](21-schema-and-upgrades.md#撰寫-migration)）。

## 執行範例的端到端測試

`frontend/e2e/sample/` 包含 9 個 spec 檔（`collections`、`items`、`relations`、`revisions`、`trash`、`conflict`、`revert-conflict`、`unsaved-guard`、`not-found`），共 16 項測試，於 `frontend/playwright.config.ts` 中對應 `sample` 專案，執行指令為 `pnpm e2e:sample`。

除了 `pnpm e2e` 的標準前置條件（執行中的 API、可連線資料庫、已植入的 bootstrap 管理員，見[第 22 章：測試與 CI](22-testing.md)）外，還須將範例加入 `Struo:ContentAssemblies`。完整的執行前提與各 spec 資料說明見 `frontend/e2e/README.md`；特別注意範例本身不含種子資料，像 `relations.spec.ts` 會自行透過 API 建立與清除所需的 `category` 與 `tag`。

## 完全移除範例

範例與其測試皆獨立放置，移除只需四個步驟，且無須修改 `tests/`（核心測試使用 `tests/Struo.Tests.Fixtures`，不依賴範例）：

1. **還原專案參照與設定**：
   - 若已啟用範例，請自 `Struo.Api.csproj` 移除 `Struo.Sample.Blog.csproj` 的 `ProjectReference`，並將 `appsettings.Development.json` 中的 `"ContentAssemblies"` 改回註解或刪除。
   - 無論是否曾啟用，皆請刪除納入版控的 `src/Struo.Api/appsettings.Development.json.example` 中對應範例的 `"ContentAssemblies"` 行，以及 `"Struo"` 上方指向範例的兩行註解。
2. **刪除範例程式碼與方案項目**：刪除整個 `samples/` 目錄（含範例與 `Struo.Sample.Blog.Tests`），並自 `StruoCMS.slnx` 移除 `<Folder Name="/samples/">` 區塊。
3. **移除前端範例測試與文件段落**：
   - 刪除 `frontend/e2e/sample/`（`frontend/playwright.config.ts` 僅在該目錄存在時才加入 `sample` 專案，無須修改）。
   - 自 `frontend/package.json` 移除 `"e2e:sample"` 與 `"e2e:all"` 腳本。
   - 修剪 `frontend/e2e/README.md` 中的範例段落，以及 `frontend/README.md` 的「Manually verifying sample-only flows」一節。
4. **清理資料庫殘留表與版本紀錄**：若資料庫曾套用過範例 migration，程式碼刪除後資料表仍會保留，且 `migrate:status` 會將版本列為 `Orphaned`（不影響啟動，但會持續顯示）。請執行以下 SQL 清理：

```sql
DROP TABLE IF EXISTS article_tags, article_translations, articles, categories, tags;
DELETE FROM struo_schema_versions WHERE version = 202610080100;
```

::: warning 多後端清理語句注意
請將 `struo_` 替換為你的 `Database:TablePrefix`。範例五張表之間沒有外鍵約束，無須加 `CASCADE`。上述兩道語句適用於 PostgreSQL、SQL Server、MySQL 與 MariaDB；若使用 SQLite，因 `DROP TABLE` 一次僅支援單張表，請拆分為五道 `DROP TABLE IF EXISTS` 語句。
:::

完成第 4 步後，`migrate:status` 僅保留七支核心 migration：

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

最後依序執行三道驗證指令確認移除乾淨：

```
dotnet build
dotnet test
cd frontend && pnpm test && pnpm build && pnpm e2e
```

## 接下來

範例導覽到此結束。要開始設計自己的業務集合，請參閱[第 5 章：定義集合](05-collections.md)；剛接觸本專案請由[第 3 章：快速開始](03-getting-started.md)起步；若要銜接 v0.8.x 建立的資料庫，請見[第 24 章：接上 v0.8.x 的資料庫](24-upgrading-from-0-8.md)。
