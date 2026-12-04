# 23. 部落格範例導覽

本章導覽內附的部落格範例——它以範本檔形式放在 `templates/samples/blog/`，將[第 5 章：定義集合](05-collections.md)至[第 9 章：版本紀錄與軟刪除](09-revisions-and-trash.md)介紹的各項核心機制逐一落地。以下依序說明範例展示的內容、如何安裝、各檔案重點，以及如何從 fork 中移除。

## 範例展示了哪些機制

部落格範例不是獨立專案（不屬於方案檔 `StruoCMS.slnx`，也不會隨解決方案編譯）。它以未編譯的 `*.cs.template` 範本檔存放在 `templates/samples/blog/`，為以下每種模型形狀各提供一份實作參考：

- **`Article`**：完整集合，涵蓋多種欄位介面、兩組關聯、版本紀錄、軟刪除與兩個欄位群組。
- **`ArticleTranslation`**：`Article` 的多語翻譯 sidecar。
- **`Tag` 與 `ArticleTag`**：帶有自訂 payload 與排序欄位的多對多 junction 關聯。
- **`Category`**：自我參照的樹狀分類集合。
- **`FaqItem`**：作為 `Repeater` 子型別的純 POCO。

`tests/Struo.Tests.SampleTemplate` 會在建置時將 `templates/samples/blog/` 的範本轉成程式碼編譯，並執行範例的 migration 與 schema 檢查（若 fork 刪掉 `templates/`，該專案仍可建置，僅剩一個不檢查任何東西的測試）。`tests/` 底下的核心測試則使用專屬的 `tests/Struo.Tests.Fixtures`（見[第 22 章](22-testing.md)），完全不依賴部落格範例。

## 安裝範例

在儲存庫根目錄執行單一指令（Windows 的 cmd 與 PowerShell 寫 `.\struo sample:install`）：

```bash
./struo sample:install
```

指令會把七個檔案複製進主機專案 `src/Struo.Api`（命名空間開頭取自主機的應用程式名稱，預設為 `Struo.Api`）：

- 六個實體檔位於 `src/Struo.Api` 底下的 `Content/Blog/`（`Article.cs`、`ArticleTranslation.cs`、`ArticleTag.cs`、`Category.cs`、`Tag.cs`、`FaqItem.cs`），命名空間為 `Struo.Api.Content.Blog`。
- 一支 migration 位於 `src/Struo.Api` 底下的 `Migrations/<版號>_CreateBlogSchema.cs`，命名空間為 `Struo.Api.Migrations`。版號為安裝當下的 UTC 時間（`yyyyMMddHHmm`），取號方式與 `make:migration` 相同。

指令會列出建立的每個檔案，最後一行印出 `Next step: ./struo migrate`。複製出來的檔案就是 fork 自己的原始碼——你可以保留、修改、以它為基底繼續開發，或隨時刪除。

安裝後**不需要任何接線**：不用加 `ProjectReference`，也不用設定 `Struo:ContentAssemblies`。主機組件本身就會被掃描，裡面的 `[CmsCollection]` 類別與 migration 會自動生效；若 API 當時正在執行，請在套用 migration 後重新啟動。

::: info 安裝指令的安全界線
- **絕不覆寫**：若目的地已有同名檔案、現有組件已有同名的集合／實體型別／資料表，或掃描到的組件裡已有名為 `CreateBlogSchema` 的 migration，指令什麼都不會寫入，直接列出阻擋項目並以結束代碼 `2` 結束。
- **只寫原始碼、限原始碼樹執行**：此指令不連線資料庫；在已發布成品或容器映像中不含範本檔，執行時會以一行訊息失敗（結束代碼 `1`）。
:::

### 套用範例 Migration

安裝會在主機專案的 `Migrations/` 產生 `<版號>_CreateBlogSchema.cs`。若 `Database:MigrateOnStartup` 為 `false`，尚未套用前啟動 API 會因有待執行的 migration 而中止（結束代碼 `1`）。

執行 `./struo migrate` 建立 `articles`、`article_translations`、`tags`、`article_tags`、`categories` 五張資料表（若 `MigrateOnStartup` 為 `true`，API 會在啟動時自動套用）：

```
$ ./struo migrate
…
Applied 202612041338  CreateBlogSchema
```

::: info 安裝後的 Schema 集合數
重新啟動後，`GET /api/schema` 會列出 11 個集合——七個框架集合加上範例的四個集合（`article`、`articleTag`、`category`、`tag`）。`ArticleTranslation` 屬於 sidecar 而非獨立集合；`articleTag` 雖於後台側欄標示為 `Hidden`，仍會出現在 `/api/schema` 中。安裝範例不會讓任何測試（包含 `TemplateInvariantsTests`）失敗，把安裝好的檔案提交進 fork 也同樣不影響測試與 CI。
:::

## 逐檔導覽

安裝後的七個 `.cs` 檔案位於 `src/Struo.Api` 底下的 `Content/Blog/` 與 `Migrations/`，以下從主集合開始依序檢視至 migration。

### `Content/Blog/Article.cs`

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

### `Content/Blog/ArticleTranslation.cs`

```csharp
[SugarTable("article_translations")]
public sealed class ArticleTranslation : Struo.Domain.Seo.SeoTranslation
```

`ArticleTranslation` 由 `Article` 上的 `[CmsTranslations(typeof(ArticleTranslation))]` 關聯（`ArticleId`／`Locale` 的複合唯一索引由框架自動辨識，無須另外宣告）。其中必填、可搜尋的 `Title` 歸屬 `Content` 群組，`Body` 為 `RichText`，另含一個 `Hidden` 的 `InternalSlug`（詳見[第 7 章：多語內容](07-i18n.md)）。

繼承 `SeoTranslation` 可直接獲得 `SeoTitle`、`SeoMetaDescription` 與 `SeoOgImageId` 三個欄位，自動歸入 `Article` 宣告的 `SEO` 群組。

### `Content/Blog/Tag.cs` 與 `ArticleTag.cs`

- **`Tag`**（`[SugarTable("tags")]`）：範例中最精簡的集合，僅含一個必填、可搜尋的 `Name`。
- **`ArticleTag`**（`[SugarTable("article_tags")]`）：作為 `Article.Tags` 的 `[Navigate(typeof(ArticleTag), ...)]` junction，本身也加上 `[CmsCollection(..., Hidden = true)]` 成為可讀寫的 junction collection。除兩個外鍵外，另帶連結專屬的 payload 欄位 `Note` 與兼作 `Article.Tags` 排序依據的 `Sort`（完整機制見[第 8 章](08-relations.md)）。

::: info `ArticleTag` 的外鍵必填規則與重複配對修復
- `ArticleTag` 的 `ArticleId`／`TagId` 雖宣告了 `Required = true`，但透過 `Article.Tags` 關聯陣列寫入 payload 時該規則不生效（兩條寫入路徑的差異詳見[第 8 章](08-relations.md)）。
- `ArticleTag` 未對 `(ArticleId, TagId)` 宣告唯一索引，直接寫入 `articleTag` 可能產生重複配對；下次儲存所屬 `Article` 時系統會自動修復——保留主鍵最小的一筆、刪除其餘重複列並記錄警告（見[第 8 章](08-relations.md)）。
:::

### `Content/Blog/Category.cs`

```csharp
[SugarTable("categories")]
[SugarIndex("ix_categories_parentid", nameof(ParentId), OrderByType.Asc)]
[CmsCollection("Category", Icon = "folder", Group = "Content", DefaultDisplayField = nameof(Name))]
public sealed class Category : AuditableEntity, ISoftDeletable
```

`Category` 透過自我參照構成樹狀結構：`ParentId` 搭配 `TreeSelect` 介面的 `Parent` 關聯（`OnDelete = SetNull`），並以 `Children`（`RelatedList`）反向走回同一外鍵；另以 `Articles`（`RelatedList`）反向列出引用該分類的文章。自身欄位僅有必填且可搜尋的 `Name`（各關聯介面詳見[第 8 章](08-relations.md)）。

### `Content/Blog/FaqItem.cs`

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

### `Migrations/<版號>_CreateBlogSchema.cs`

檔案名稱中的 `<版號>` 為執行 `./struo sample:install` 當下的 UTC 時間（`yyyyMMddHHmm`）。`CreateBlogSchema` 繼承自 `StruoMigration`，單支建立範例全部五張資料表、所有欄位、`ArticleTranslation` 的 `(articleid, locale)` 唯一索引，以及 `articles`、`categories`、`article_tags` 上的四個一般索引；`Down()` 則依相反順序刪除五張表。其 `Up()` 內容與對五個型別執行 `make:migration --entity` 的產出一致，可作為完整範例參考（詳見[第 21 章〈撰寫 migration〉](21-schema-and-upgrades.md#撰寫-migration)）。

## 執行範例的端到端測試

`frontend/e2e/sample/` 包含 9 個 spec 檔（`collections`、`items`、`relations`、`revisions`、`trash`、`conflict`、`revert-conflict`、`unsaved-guard`、`not-found`），共 16 項測試，於 `frontend/playwright.config.ts` 中對應 `sample` 專案，執行指令為 `pnpm e2e:sample`。

除了 `pnpm e2e` 的標準前置條件（執行中的 API、可連線資料庫、已植入的 bootstrap 管理員，見[第 22 章：測試與 CI](22-testing.md)）外，還須先依序執行 `./struo sample:install` 與 `./struo migrate`，再啟動主機。完整的執行前提與各 spec 資料說明見 `frontend/e2e/README.md`；特別注意範例本身不含種子資料，像 `relations.spec.ts` 會自行透過 API 建立與清除所需的 `category` 與 `tag`。

## 移除範例

移除已安裝的部落格範例不需要更動 `.csproj`、`StruoCMS.slnx` 或 `tests/`（核心測試使用 `tests/Struo.Tests.Fixtures`，不依賴範例）：

1. **刪除範例原始碼**：刪除主機專案 `src/Struo.Api` 底下的 `Content/Blog/` 資料夾與那支 `<版號>_CreateBlogSchema.cs` migration 檔即可。
2. **（選做）清理範本檔與前端範例測試**：若整個 fork 確定不會再使用部落格範例，可一併刪除 `templates/` 與 `frontend/e2e/sample/`（`frontend/playwright.config.ts` 僅在 `e2e/sample/` 存在時註冊 `sample` 專案，無須修改；`tests/Struo.Tests.SampleTemplate` 在刪掉 `templates/` 後仍可建置）。你也可視需要從 `frontend/package.json` 移除 `"e2e:sample"` 與 `"e2e:all"` 腳本。
3. **清理資料庫殘留表與版本紀錄**：若資料庫已執行過 `migrate`，刪除程式碼後範例建立的五張資料表會留在資料庫裡，且 `migrate:status` 會把那支 migration 顯示為 `Orphaned`（不會阻止系統啟動）。想要乾淨的環境，可改用拋棄式資料庫，或依實際安裝的版本號執行以下 SQL 清理：

```sql
DROP TABLE IF EXISTS article_tags, article_translations, articles, categories, tags;
DELETE FROM struo_schema_versions WHERE version = <版號>;
```

::: warning 多後端清理語句注意
請將 `struo_` 替換為你的 `Database:TablePrefix`，並將 `<版號>` 換成安裝時產生的 migration 版本號。範例五張表之間沒有外鍵約束，無須加 `CASCADE`。上述兩道語句適用於 PostgreSQL、SQL Server、MySQL 與 MariaDB；若使用 SQLite，因 `DROP TABLE` 一次僅支援單張表，請拆分為五道 `DROP TABLE IF EXISTS` 語句。
:::

完成清理後，`migrate:status` 僅保留七支核心 migration：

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

最後依序執行三道驗證指令確認移除乾淨：

```
dotnet build
dotnet test
cd frontend && pnpm test && pnpm build && pnpm e2e
```

## 接下來

範例導覽到此結束。要開始設計自己的業務集合，請參閱[第 5 章：定義集合](05-collections.md)；剛接觸本專案請由[第 3 章：快速開始](03-getting-started.md)起步；若要銜接 v0.8.x 建立的資料庫，請見[第 24 章：接上 v0.8.x 的資料庫](24-upgrading-from-0-8.md)。
