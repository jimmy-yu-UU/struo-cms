# 1. StruoCMS 是什麼

每當從零打造一套內容管理系統時，團隊往往得重複實作相同的基礎建設：使用者與權限管理、檔案儲存、多語系內容，以及 REST 與 GraphQL API。StruoCMS 是一個可直接 fork 的 headless CMS template，建構於 .NET 10 與 SqlSugar 之上，已完整驗證的資料庫包含 PostgreSQL、SQL Server、MySQL 與 MariaDB，並搭配以 Vue 3 打造的單頁管理後台。

Fork 之後，你只需在自己的專案中宣告內容集合，StruoCMS 便會將它們轉化為資料表結構、API 與後台管理介面，讓團隊專注於業務內容模型本身，免去重造基礎建設的成本。

## 核心功能

- **集合引擎**：透過單一 C# entity 宣告，同時驅動資料表結構、REST 端點、GraphQL schema、查詢 DSL 與後台表單畫面——只需修改一處，五個層面同步更新。
- **REST API**：所有回應皆採用統一回應格式——成功時為 `{success, data, meta?}`，失敗時為 `{success:false, error:{code, message, details?, traceId?}}`，讓用戶端能以一致的方式處理回應。
- **GraphQL API**：Schema 由與 REST 相同的集合 metadata 產生，兩套 API 對外呈現完全一致的資料結構。
- **查詢 DSL**：所有篩選條件、排序規則與關聯路徑，在組裝 SQL 之前都會先對照 metadata 進行驗證；拼錯的欄位名稱會立即遭到拒絕。
- **身分驗證**：支援 cookie 與 bearer token 兩種機制，密碼一律使用 Argon2id 雜湊儲存；若需整合既有身分系統，核心亦內建 OpenID Connect（OIDC）單一登入（預設關閉）。
- **角色式權限（RBAC）**：以集合為單位授予讀取、寫入與刪除權限。
- **檔案與媒體管理**：支援本機硬碟或 S3 相容儲存後端，並於檔案下載時提供即時圖片轉換，無須另外架設轉檔服務。
- **版本紀錄與軟刪除**：兩者皆為核心功能，並可依個別集合需求獨立啟用或停用，不強制全站開啟。
- **多語內容**：欄位可依語系獨立儲存翻譯，同一筆資料的不同語言版本互不干擾。
- **網站設定與品牌**：全站共用一筆設定資料，super-admin 可直接於後台修改，無須異動設定檔或重新部署。
- **管理後台**：以 Vue 3 建構的單頁應用程式，將上述所有功能整合於單一操作介面。

## 由你自行定義的部分

內容模型從你的專案開始：全新安裝的 StruoCMS 不含任何業務集合，Article、Tag、Category 等集合都由你自行宣告。Fork 之後，你可以把集合類別放在 API 主機專案（`Struo.Api`）中，或獨立成組件並設定在 `Struo:ContentAssemblies`。StruoCMS 啟動時會自動掃描這些組件，產生對應的 REST 端點與 GraphQL schema；資料表則由 migration 建立，可透過 `make:migration` 從同一個類別直接產生。

除了宣告集合之外，以下三項工作由你負責：

- 為自訂集合撰寫資料庫 migration。
- 在自訂服務或集合中實作商業邏輯。
- 將整個專案部署至目標環境。

核心僅負責框架層，不介入業務領域。

::: tip 選用的部落格範例：`./struo sample:install`
`templates/samples/blog/` 內附一套選用的部落格範例範本，透過 Article、Category 等集合展示如何運用核心工具定義內容模型。執行 `./struo sample:install`（Windows 為 `.\struo sample:install`）後，檔案會複製進主機專案 `src/Struo.Api`，成為專案本身的原始碼，你可以保留、修改或直接刪除。安裝、導覽與移除方式請參閱[第 23 章：部落格範例導覽](23-sample-walkthrough.md)。
:::

## 全新安裝的預設狀態

剛完成安裝、尚未加入任何自訂集合的 StruoCMS 具備以下狀態：

- **資料庫**：執行 `migrate` 後，資料庫中共有十二張表——十一張框架資料表，加上記錄已套用 migration 的版本表 `struo_schema_versions`。
- **後台側欄**：沒有內容群組，僅有 System 群組。對 super-admin 而言，System 下只顯示 Language、Role 與 User；File、MediaFolder、Permission 與 UserRole 這四個框架集合宣告了 `Hidden = true`（此為介面顯示旗標，而非權限控制），因此不會列於側欄。
- **固定項目**：Dashboard 一律顯示；Media Library 需具備 `file.read` 權限（或 super-admin）才會顯示；Settings 僅對 super-admin 顯示。

::: info 說明
這是完全正常的初始狀態，並非安裝異常。核心刻意不預載任何業務內容，留待你的自訂集合填入。
:::

## 支援的資料庫

`Database:DbType` 支援五種設定值：`PostgreSQL`、`MySql`、`SqlServer`、`Sqlite` 與 `Oracle`。

| `DbType` | 驗證狀態 |
|---|---|
| `PostgreSQL` | 已驗證（PostgreSQL 13.2） |
| `SqlServer` | 已驗證（SQL Server 2025） |
| `MySql` | 已驗證（MySQL 8.4、MariaDB 11.8） |
| `Sqlite` | 僅供測試套件使用 |
| `Oracle` | 具備型別對應，未經驗證 |

「已驗證」代表完整測試套件皆於該資料庫後端全數通過。使用 MariaDB 時，請將 `DbType` 設為 `MySql`。在所有後端上，框架資料表均由同一組核心 migration 建立。

各資料庫後端之間仍存在少數行為差異：

- SQL Server 的 `id` 排序順序：見[第 10 章](10-query-basics.md)。
- 平均值計算的精度：見[第 11 章](11-query-advanced.md)。
- MySQL／MariaDB 的字元集與 `sql_mode`，以及 Oracle 的限制：見[第 21 章〈各後端的差異〉](21-schema-and-upgrades.md#各後端的差異)。

::: warning 注意
Oracle 後端尚未經過實機測試。若計畫於正式環境使用 Oracle，請務必自行完成完整驗證。
:::

## 接下來

- 想先了解系統內部如何分層，以及核心與範例的邊界：繼續閱讀[第 2 章：系統架構](02-architecture.md)。
- 想直接啟動 API 與管理後台進行體驗：直接前往[第 3 章：快速開始](03-getting-started.md)。
