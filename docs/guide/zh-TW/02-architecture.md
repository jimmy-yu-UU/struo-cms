# 2. 系統架構

Fork StruoCMS 之後，你會陸續加入業務內容模型，甚至替換部分基礎元件。開始動手前，先掌握系統的分層方式、核心與範例的邊界，以及各元件的可替換程度。

## 四個專案與依賴方向

後端 solution 在 `src/` 下分為四個專案，各自承擔明確的職責：

- **`Struo.Domain`**：純粹的 domain 型別定義。
- **`Struo.Application`**：應用層介面、設定選項，以及查詢與安全性合約。
- **`Struo.Infrastructure`**：SqlSugar 連線與組態、身分驗證、檔案儲存、健康檢查與各項 DI 擴充方法。
- **`Struo.Api`**：ASP.NET Core 主機專案，包含 controller、GraphQL、Scalar、Serilog、`AddStruoCms()` 背後的主機組裝邏輯，以及由你專案維護的 `Program.cs`。

專案之間的依賴為嚴格的單向流動：

- `Struo.Domain` 不依賴任何專案。
- `Struo.Application` 依賴 `Struo.Domain`。
- `Struo.Infrastructure` 依賴 `Struo.Application` 與 `Struo.Domain`。
- `Struo.Api` 依賴 `Struo.Application` 與 `Struo.Infrastructure`（不直接參照 `Struo.Domain`，僅透過中間兩層間接使用）。

`Struo.Domain` 不包含任何 `PackageReference` 或 `ProjectReference`，連 SqlSugar 的持久化屬性也不會出現在 domain 型別上。

::: info 測試專案與 `InternalsVisibleTo`
測試專案 `tests/Struo.Tests` 參照上述全部四個專案，以及 `tests/Struo.Tests.Support` 與測試專用的 `tests/Struo.Tests.Fixtures`、`tests/Struo.Tests.InvalidFixtures`。

`Struo.Api`、`Struo.Application` 與 `Struo.Infrastructure` 皆對其開放 `InternalsVisibleTo`。若你的 fork 重新命名了測試專案，這三處 `InternalsVisibleTo` 宣告必須一併更新。
:::

## 核心與範例的界線

核心範圍涵蓋 `src/Struo.*` 底下的所有程式碼，以及框架自身持久化管理的十一個 entity（集中列於 `FrameworkEntityTypes.All`）。

框架資料表的實際名稱為 `Database:TablePrefix` 加上基底名稱。`TablePrefix` 預設為 `struo_`，因此 `User` 對應的資料表為 `struo_users`；若將前綴設為空字串，則直接使用基底名稱。部落格範例與你的自訂集合不套用此前綴。

| Entity | 基底名稱 | 是否為集合 |
|---|---|---|
| `Language` | `languages` | 是 |
| `File` | `files` | 是 |
| `FileTranslation` | `file_translations` | 否 |
| `MediaFolder` | `media_folders` | 是 |
| `User` | `users` | 是 |
| `Role` | `roles` | 是 |
| `Permission` | `permissions` | 是 |
| `UserRole` | `user_roles` | 是 |
| `Revision` | `revisions` | 否 |
| `SiteSettings` | `site_settings` | 否 |
| `UserSession` | `user_sessions` | 否 |

上述十一個 entity 中，標示為「是」的七個宣告了 `[CmsCollection]`，會作為完整集合暴露；其餘四個僅作為框架資料表。

此外，核心還包含兩個位於 `src/Struo.*` 之外的目錄，fork 時務必保留：

- **`frontend/`**：Vue 3 管理後台。
- **`schema/`**：供 schema contract gate 驗證前後端契約一致性的快照檔案。

框架資料表由 `Struo.Infrastructure` 內的核心 migration 負責建立與維護：

- `CreateCoreSchema`：建立框架資料表。
- `SeedCoreData`：植入初始語言、角色與管理員帳號。
- `AddLanguageCodeUniqueIndex`：為語言的 `code` 欄位加上唯一索引。
- `CreateRoleCapabilities` 與 `DropRoleCapabilities`：先建立後移除 `role_capabilities` 表，因此完整套用後的資料庫不含此表。
- `ConvertStringColumnsToUtf8Mb4`：於 MySQL／MariaDB 將核心資料表的字串欄位轉換為 `utf8mb4`（在其他資料庫後端不執行任何操作）。
- `AddFileStorageKeyIndex`：為 `files` 表的 `storagekey` 欄位加上索引，供 `files:sweep` 查詢檔案參照。

上述 migration 均透過 `migrate` 命令或 `Database:MigrateOnStartup` 套用；API 服務不會依 entity 類別自動建表。Fork 為自訂集合撰寫的 migration 歸屬於該 fork；選用的部落格範例以範本檔形式放在 `templates/samples/blog/`，執行 `./struo sample:install` 後才會將實體與 migration 複製進主機專案 `src/Struo.Api`。核心框架程式碼絕不參照 `templates/` 下的任何內容，此邊界受自動化測試保護。

## 單一宣告驅動全站介面

一個內容 entity 類別的宣告，同時決定五個層面的結構：資料表結構、REST 端點、GraphQL schema、查詢 DSL，以及管理後台表單。

內容 entity 類別會將兩組屬性宣告在同一類別上，而非由兩個獨立層分別維護：

- SqlSugar 屬性：`[SugarTable]`、`[SugarColumn]`、`[SugarIndex]`、`[Navigate]`
- StruoCMS 屬性：`[CmsCollection]`、`[CmsField]`

這些屬性僅於應用程式啟動時掃描一次，掃描結果會快取於單例的 metadata provider 中，不會在每次請求時重複掃描。

## 可替換與不可替換的元件

### 可替換的元件

- **資料庫引擎**：`Database:DbType` 的五個設定值一對一對應 SqlSugar 的 `DbType`，替換的是底層資料庫 provider，而非 SqlSugar 本身。Migration 透過不分資料庫廠牌的 `[ColumnShape]`／`ColumnTypeMap` 以及輔助方法 `AsShape`、`AsJson`、`AsLongText`、`AsTimestamp` 決定欄位型別，讓五種引擎共用同一份 migration（各引擎驗證狀態見第 1 章）。
- **檔案儲存後端**：透過核心提供的 `IFileStorage` 介面替換，內建本機硬碟與 S3 相容儲存兩種實作。
- **搜尋提供者**：透過 `ISearchProvider` 介面擴充。核心以 `TryAddScoped` 註冊預設空實作 `NullSearchProvider`（不接管搜尋）；在 fork 註冊自訂實作之前，系統使用內建的 `LIKE` 掃描。
- **變更通知監聽器**：透過 `IItemChangeListener` 介面擴充。核心預設註冊 `ItemChangeNotifier` 負責派送事件；預設未註冊任何監聽器，fork 可依需求註冊任意數量來接收寫入通知。
- **身分儲存（Identity stores）**：身分資料存取由 `Struo.Application/Security/` 下的七個介面負責，核心在 `AddStruoInfrastructure` 中以 `AddScoped`（非 `TryAdd`）註冊對應的 `SqlSugar*` 實作。若要替換其中任一個，請在 `AddStruoCms()` 之後註冊自訂實作，讓後註冊的版本覆蓋預設值。
  - 七個介面分別為：`IUserCredentialStore`、`IUserAccountStore`、`IPermissionGrantStore`、`IRolePermissionStore`、`ISuperAdminDirectory`、`IExternalUserStore`、`IUserSessionStore`。

### 不可替換的元件

- **SqlSugar 與核心資料存取層**：所有內容 entity 均直接標註 SqlSugar 屬性並繼承其語意；`IItemRepository` 僅有單一實作 `SqlSugarItemRepository`，並非可抽換的泛用 ORM 抽象層。
- **FluentMigrator**：所有 migration 皆為繼承 `StruoMigration` 的 FluentMigrator 類別，`migrate` 系列命令亦建構於其上。

::: warning 注意：升級 SqlSugar 前請審慎評估
SqlSugar 的主版本升級，或 `[SugarIndex]` 等屬性的語意異動，會直接影響 fork 中的每一個 entity 類別，核心無法替你吸收此類變動。升級前，請先確認 `Directory.Packages.props` 中 `SqlSugarCore` 的版本，並詳細閱讀目標版本的 changelog。
:::

::: details 進階細節：`SqlSugarClientFactory` 內建慣例與 Raw SQL 例外
**內建慣例（無須 fork 重複設定）**：
- 框架資料表所需的 bare JSON 欄位寬度由 `SqlSugarClientFactory` 內部自動計算。
- 翻譯 sidecar 資料表的唯一索引由 `TranslationSidecarIndexPolicy` 推導，並由同一個 factory 套用。
- 軟刪除查詢過濾條件由同一個 factory 統一註冊（`db.QueryFilter.AddTableFilter<ISoftDeletable>`）。

**資料庫存取原則與例外**：
所有應用程式資料庫存取均須經由 SqlSugar，結構變更與初始資料則一律透過 FluentMigrator migration。核心僅保留四個刻意的字串 SQL 例外：
1. 關聯篩選的子查詢包裝。
2. Migration 鎖定語法（`MigrationLockSql`）。
3. `IndexCatalog` 讀取索引資訊的唯讀系統目錄查詢。
4. SQL Server 啟動時檢查 `READ_COMMITTED_SNAPSHOT` 的系統目錄查詢。

此外，針對 MySQL／MariaDB 另有三個讀取欄位字元集與資料庫／資料表預設字元集的型別化查詢，其字串僅用於指定系統目錄資料表名稱。完整說明請參閱[第 21 章](21-schema-and-upgrades.md#核心的四個-raw-sql-例外)。
:::

## 技術堆疊

| 層級 | 技術 | 版本或依據 |
|---|---|---|
| .NET SDK | 10.0.0（`rollForward: latestMinor`） | `global.json` |
| 後端建置 | `net10.0`、nullable、警告視為錯誤 | `Directory.Build.props` |
| 開發資料庫 | PostgreSQL `17-alpine` | `docker-compose.yml` |
| 開發快取 | Redis `7-alpine`（快取與 session ticket） | `docker-compose.yml` |
| API 文件 | Scalar（Mars 主題，預設 JS／Axios） | `Struo.Api` |
| 前端框架 | Vue 3.5.x、Vite 8.3.2、TypeScript 6.0.x | `frontend/package.json` |
| 前端樣式 | Tailwind CSS 4.3.x、shadcn-vue | `frontend/package.json` |
| 前端元件 | reka-ui 2.10.x、TipTap 3.31.x | `frontend/package.json` |
| 狀態與路由 | Pinia 4.x、vue-router 5.x、vue-i18n 11.x | `frontend/package.json` |
| 前端測試 | Playwright 1.63.x、Vitest 4.1.x | `frontend/package.json` |
| CI 版本 | Node 24、pnpm 10、.NET SDK `10.0.x` | `.github/workflows/ci.yml` |

- **共用建置設定與版本鎖定**：`Directory.Build.props` 套用於整個 solution，fork 新增的專案會自動繼承；`global.json` 鎖定的 `10.0.0`（含 `latestMinor`）與 CI 安裝的 `10.0.x` 為各自獨立的版本設定。
- **套件分布**：`Struo.Api` 包含 GraphQL、OpenAPI 與 Serilog；`Struo.Infrastructure` 包含 `SqlSugarCore`、FluentMigrator、S3、密碼雜湊與影像處理套件（詳見各自的 `.csproj`）。設定 `Redis:ConnectionString` 時，Redis 除了快取外，也負責儲存 cookie 驗證的 session ticket。

## 請求處理管線

在進入 controller 或 GraphQL 執行器之前，每筆 HTTP 請求會依下列順序通過中介軟體管線：

1. `X-Content-Type-Options: nosniff` 標頭
2. Serilog 請求紀錄
3. CORS
4. 全域例外處理
5. 身分驗證（Authentication）
6. 授權（Authorization）
7. CSRF 防護
8. 權限解析
9. 速率限制（Rate Limiter）
10. Controller 或 GraphQL 端點

::: info 說明：例外處理的順序
全域例外處理刻意配置於身分驗證之前，確保即使驗證階段本身發生非預期錯誤，仍能回傳符合統一回應格式的 `500` 錯誤。
:::

查詢參數在組裝 SQL 之前，會先經由 `QueryValidator` 對照 metadata 進行白名單驗證。進入 controller 後，資料存取一律經由 `IItemRepository`（唯一實作 `SqlSugarItemRepository`），沒有任何 controller 直接操作 `ISqlSugarClient`。

::: warning 注意：自訂程式碼存取資料庫必須使用 `async` 方法
`ISqlSugarClient` 為整個應用程式行程共用的單一 `SqlSugarScope`。若你在 fork 的後端程式碼中存取資料庫，所有資料庫操作都必須位於 `async` 方法內。詳細規範請參閱 `docs/ai/conventions.md` 中的「Database access and the shared client」。
:::

## 接下來

掌握系統分層與核心邊界後，接著透過[第 3 章：快速開始](03-getting-started.md)實際啟動 API 與管理後台。
