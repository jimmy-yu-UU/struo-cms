# 21. 資料庫結構管理與升級

本章說明資料表如何建立與修改，以及核心的結構更新如何帶入你的 fork。如果既有的資料庫是由 v0.8.x 的 CodeFirst 建立，請先依[第 24 章：接上 v0.8.x 的資料庫](24-upgrading-from-0-8.md)將其銜接至 migration。

## Migration 是唯一的結構來源

系統中的每一張資料表、每一個欄位與索引，都必須來自 FluentMigrator migration。API 不會依 entity 類別自動建表或修改資料表。已套用的 migration 會記錄於版本表 `{前綴}schema_versions`（前綴來自 `Database:TablePrefix`，預設為 `struo_`）。

Migration 分佈於三個位置：

- **核心（`src/Struo.Infrastructure/Migrations/Core/`）**：
  - `CreateCoreSchema`：建立框架資料表。
  - `SeedCoreData`：植入語言、`admin` 與 `public` 兩個角色、bootstrap 管理員，以及 `Rbac:PublicReadCollections` 指定的公開讀取權限。
  - `AddLanguageCodeUniqueIndex`：為語言的 `code` 欄位加上唯一索引。
  - `CreateRoleCapabilities` 與 `DropRoleCapabilities`：建立並於後續版本移除角色系統權限表。
  - `ConvertStringColumnsToUtf8Mb4`：將 MySQL／MariaDB 上核心資料表的字串欄位轉為 `utf8mb4`（在其他資料庫後端不執行任何操作）。
  - `AddFileStorageKeyIndex`：在檔案表的 `storagekey` 欄位建立非唯一索引（資料表很大時，建索引期間寫入可能被擋住）。
- **部落格範例（執行 `./struo sample:install` 後位於主機專案 `src/Struo.Api` 的 `Migrations/`）**：`CreateBlogSchema`，安裝後隨主機組件一併掃描；未安裝則不存在。
- **你的 fork**：放於 API 主機專案中，或放於列在 `Struo:ContentAssemblies` 且參照 `Struo.Infrastructure` 的內容專案中。

執行命令時，系統會掃描 `Struo.Infrastructure`、API 主機專案，以及 `Struo:ContentAssemblies` 中的所有組件，並依版本號由小到大執行。資料植入（seeding）亦屬於 migration，因此只會在執行 `migrate` 或開啟 `MigrateOnStartup` 時發生。

## 結構與維運命令

以下六個 migration 命令皆作為 `Struo.Api` 的第一個命令列參數：

| 命令 | 用途 |
|---|---|
| `migrate` | 套用所有待套用的 migration |
| `migrate:status` | 列出每支 migration 的套用狀態 |
| `migrate:preview` | 印出待套用 migration 的 SQL，不實際執行 |
| `migrate:check` | 唯讀比對資料庫結構與 entity 定義 |
| `migrate:baseline` | 將對應 v0.8 結構的 migration 標記為已套用（不執行） |
| `make:migration` | 產生新的 migration 檔案 |

除了上述結構命令，`Struo.Api` 另提供兩個獨立的維運命令：

| 維運命令 | 用途 |
|---|---|
| `files:sweep` | 清理檔案儲存體中的孤兒 blob（預設試跑） |
| `auth:unlock --email <email>` | 從伺服器端解除單一帳號的登入鎖定 |

- **`files:sweep`**：預設為試跑模式，加 `--apply` 才會刪除，`--force` 允許孤兒比例超過 50% 時強制刪除，`--min-age-hours N` 設定寬限期（預設 `24`）；除標準結束代碼外，另以 `3` 表示被 50% 防呆機制拒絕（詳見[清除孤兒 blob](20-deployment.md#清除孤兒-blob)）。
- **`auth:unlock`**：供所有管理員都無法登入時應急使用，需要設定 `Redis:ConnectionString`（未設 Redis 時計數存於 API 應用程式行程的記憶體中，命令會說明此事並以 `1` 結束，須重啟 API 才能清除）；`--email` 缺失或無效時以 `2` 結束（詳見[帳號被鎖住時怎麼恢復](16-authentication.md#帳號被鎖住時怎麼恢復)）。

此外，`Struo.Api` 也提供 `sample:install [blog]` 命令（`blog` 是目前唯一的名稱，同時為預設值），用來將部落格範例的原始碼複製進主機專案；它只寫入原始檔、不連線資料庫，且僅能在原始碼樹中執行（詳見[第 23 章：部落格範例導覽](23-sample-walkthrough.md)）。

若第一個參數是單純的字詞（不以 `-` 或 `/` 開頭且不含 `=`），但不符合任何已知命令（例如 `migrat`、`migrate-status`、`bogus:cmd`），程式會在 stderr 印出 `Unknown command '<字詞>'. Available: …` 並以代碼 `2` 結束，不會啟動主機。以 `-` 或 `/` 開頭、或含有 `=` 的參數（如 `--urls …`、`--Key:Sub=v`、`Key:Sub=v`）則視為一般主機設定，會照常啟動主機。

### 執行方式與共用規則

- **開發儲存庫中**：在 repo 根目錄執行 `./struo <命令>`（Windows 的 cmd 與 PowerShell 寫 `.\struo <命令>`；不帶參數執行 `./struo` 即啟動主機）。腳本實際執行 `dotnet run --project src/Struo.Api -- <命令>`，長寫法照常可用，兩者皆套用 `http` 啟動設定檔（環境為 `Development`，自動讀取 `appsettings.Development.json`）。在 Windows 上，參數含有 `& ^ | < >` 時請加上引號。另支援兩個環境變數：
  - `STRUO_HOST_PROJECT`：主機專案改過名稱或位置時指定（絕對路徑或相對於 repo 根目錄，預設 `src/Struo.Api`）。
  - `STRUO_RUN_OPTIONS`：附加在 `dotnet run` 上的選項（例如 `--no-build`、`--configuration Release`）。
- **已發布成品與容器映像**：使用 `dotnet Struo.Api.dll <命令>`，或直接以 API 映像執行 `docker run --rm … <image> <命令>`。
- **設定載入**：命令讀取與 API 相同的設定來源（`appsettings.*`、`Section__Key` 環境變數，以及命令後的 `--Section:Key=value` 參數）。設定檔從 content root 讀取（預設為目前工作目錄，可用 `--contentRoot <目錄>` 指定）。
- **結束代碼**：`0` 成功、`1` 失敗、`2` 用法錯誤（`files:sweep` 另以 `3` 表示觸發 50% 防呆拒絕）。

### 各命令行為說明

#### `migrate`

先輸出 FluentMigrator 每一步的日誌，再為每支套用的 migration 印出一行 `Applied <版本>  <名稱>`；套用到 seed migration 時，最後會加上一行說明是否建立管理員。若無待套用項目則僅輸出 `Nothing to migrate.`。

#### `migrate:status`

逐行列出每支 migration 的狀態：

```
$ ./struo migrate:status
202610080000   Applied   2026-12-04 13:38:33Z  CreateCoreSchema
202610080001   Applied   2026-12-04 13:38:33Z  SeedCoreData
202611030000   Applied   2026-12-04 13:38:33Z  AddLanguageCodeUniqueIndex
202611040000   Applied   2026-12-04 13:38:33Z  CreateRoleCapabilities
202611060000   Applied   2026-12-04 13:38:33Z  DropRoleCapabilities
202611170000   Applied   2026-12-04 13:38:33Z  ConvertStringColumnsToUtf8Mb4
202612030000   Applied   2026-12-04 13:38:33Z  AddFileStorageKeyIndex
202612041338   Applied   2026-12-04 13:38:58Z  CreateBlogSchema
8 applied, 0 pending, 0 orphaned
```

`CreateBlogSchema` 只有在安裝了部落格範例（`./struo sample:install`）時才會出現；預設設定下共七支核心 migration（第七支為 `AddFileStorageKeyIndex`），結尾為 `7 applied, 0 pending, 0 orphaned`。

其中 `Pending` 表示尚未套用；`Orphaned` 表示版本表中有紀錄，但目前掃描的組件已找不到該支 migration（例如刪掉已套用過的 migration 檔之後）。孤兒紀錄不會阻止系統啟動。

#### `migrate:preview`

印出待套用 migration 將執行的 SQL 且不寫入資料庫，最後一行輸出 `-- <n> migration(s) pending`。

::: info 預覽時的密碼雜湊遮罩
在全新資料庫上預覽時，輸出會包含 `SeedCoreData` 的 `INSERT` 語句與 bootstrap 管理員的 email，但密碼雜湊會遮罩顯示為 `<redacted>`。實際執行 `migrate` 時才會寫入真實雜湊。
:::

#### `migrate:check`

唯讀比對資料庫實際資料表與 entity 宣告的結構，不加鎖也不寫入；無異常時輸出 `0 error(s), 0 warning(s)`。

- **錯誤（以代碼 `1` 結束）**：缺資料表、缺欄位、可否為 null 不符、型別類別不符、字串長度不符，或缺少必要的唯一索引。
- **警告（不影響結束代碼）**：資料庫多出未宣告於 entity 的欄位、SQL Server 的非 Unicode 字串欄位，以及 MySQL／MariaDB 中字元集非 `utf8mb4` 的字串欄位（轉換語句見[第 24 章](24-upgrading-from-0-8.md)）。

::: warning MySQL／MariaDB 的 `utf8mb4` 前置檢查
在 MySQL 與 MariaDB 上，只要有待套用的 migration，`migrate` 與 `Database:MigrateOnStartup` 在套用任何項目之前，都會先檢查資料庫本身與所有既有框架資料表的預設字元集是否皆為 `utf8mb4`。若有任一項不符，系統不會套用或修改任何內容，`migrate` 會以代碼 `1` 結束、API 也會中止啟動，並列出找到的項目與所需的 `ALTER` 語句（詳見[第 24 章](24-upgrading-from-0-8.md#mysql-mariadb-字元集換成-utf8mb4)）。全新空資料庫僅檢查資料庫預設值；尚未建立的資料表與 fork 自訂資料表不在此限。
:::

`make:migration` 的用法見下方「撰寫 migration」，`migrate:baseline` 見[第 24 章](24-upgrading-from-0-8.md)。

## 啟動時的檢查

在 API 開始接受請求前，`StartupMigrationGate` 會先檢查資料庫狀態：

1. **待套用 Migration 攔截**：`Database:MigrateOnStartup` 在所有環境中預設皆為 `false`。若資料庫仍有待套用的 migration，API 會拒絕啟動並以代碼 `1` 結束：

```
[10:15:06 FTL]  StruoCMS host terminated unexpectedly <s:>
System.InvalidOperationException: 7 migration(s) pending, the lowest is 202610080000; run the 'migrate' command, or set Database:MigrateOnStartup to true.
…
```

因此正式部署應將 `migrate` 作為獨立的前置步驟，完成後再啟動新版 API。若設為 `true`，API 會取得 migration 鎖並自動套用待執行項目（本機 Compose 環境採用此模式）。
2. **既有框架表但缺少版本表**：不論 `MigrateOnStartup` 為何，主機都會拒絕啟動，並提示先執行一次 `migrate:baseline`（見[第 24 章](24-upgrading-from-0-8.md)）。
3. **MySQL／MariaDB 字元集檢查**：當 `MigrateOnStartup` 為 `true` 且資料庫或框架資料表的預設字元集非 `utf8mb4` 時，主機同樣會在套用第一支 migration 前中止，輸出與 `migrate` 相同的訊息。
4. **開發環境結構比對**：在開發環境中，啟動還會執行與 `migrate:check` 相同的比對，只要有任何錯誤便拒絕啟動。其他環境不會在啟動時執行此檢查，須自行呼叫 `migrate:check`。

## 版本表、鎖與交易

- **版本表**：`{前綴}schema_versions` 包含 `version`、`appliedon`、`description` 三欄，並在 `version` 上建立唯一索引。系統僅依據版本號判斷某支 migration 是否已套用。
- **分散式 Migration 鎖**：`migrate`、`migrate:baseline` 與 `MigrateOnStartup` 皆會先取得以表前綴命名的 advisory lock：
  - PostgreSQL：`pg_try_advisory_lock`
  - MySQL／MariaDB：`GET_LOCK`
  - SQL Server：`sp_getapplock`
  - **多副本排隊與逾時**：多副本同時啟動時，僅有一個副本負責套用，其餘副本等待鎖釋放後會確認無待套用項目。等待時間上限為 `Database:MigrationLockTimeoutSeconds`（預設 `60`，範圍 `1`–`3600`），逾時則失敗。
  - **為何正式環境建議獨立執行**：開啟 `MigrateOnStartup` 時，Kestrel 要等所有 migration 完成後才開始監聽；若某支 migration 執行數分鐘（例如大型資料表建索引），容器存活探測可能中途將容器殺掉，建議依[第 20 章](20-deployment.md)將 `migrate` 作為獨立工作執行。
  - **不支援鎖的後端**：SQLite 與 Oracle 不取得鎖（Oracle 會記錄警告，不支援同時執行多個 `migrate`）。
- **交易與部分失敗**：每支 migration 皆於獨立交易中執行。若執行失敗，該支會回滾且錯誤訊息會指出最小的未套用版本，先前已套用的維持不變。

::: danger DDL 隱含提交與無回滾命令
MySQL、MariaDB 與 Oracle 的 DDL 語句會觸發隱含提交（implicit commit），失敗的 migration 可能停在半完成狀態。此外，migration 僅向前推進、不提供回滾命令，部署前請務必先備份資料庫。
:::

## 撰寫 migration

使用 `make:migration` 產生 migration 檔案。此命令僅讀取 entity metadata，不連線資料庫，也絕不覆寫既有檔案：

```
make:migration <Name> [--entity <Type>] --output <dir> [--namespace <Ns>]
```

- **版本號**：自動取 UTC 時間至分鐘（`yyyyMMddHHmm`）；若目錄中已有同版本檔案，會自動遞增一分鐘。
- **`--entity`**：指定集合、翻譯 sidecar 或 junction 的型別名稱，自動依 metadata 產生 `Create.Table`；省略時則產生空白骨架。
- **`--output`**：目標目錄必須已存在。透過 `./struo` 執行時，相對路徑以**下指令時所在的目錄**為基準；改用長寫法 `dotnet run --project src/Struo.Api` 執行時，相對路徑仍以 `src/Struo.Api` 為基準（需寫 `../../<你的專案>/Migrations` 或直接給絕對路徑）。目標目錄不存在時會輸出完整路徑並以代碼 `2` 結束（`Output directory '<完整路徑>' does not exist.`）；傳入空值 `--output ""` 同樣為用法錯誤，輸出 `Option '--output' needs a value.` 並以代碼 `2` 結束。

以下為針對範例的 `Tag` 所產生的片段（省略開頭 `using`、`namespace`、後續欄位與 `Down()`）：

```csharp
[Migration(202610120958, "CreateTags")]
public sealed class CreateTags : StruoMigration
{
    public override void Up()
    {
        Create.Table("tags")
            .WithColumn("id").AsGuid().PrimaryKey()
            .WithColumn("name").AsString(255).NotNullable()
            .WithColumn("createdat").AsTimestamp(Db).NotNullable()
…
```

### 撰寫守則

- **使用可攜式呼叫**：繼承 `StruoMigration`，使用 FluentMigrator 的標準方法（`Create.Table`、`Alter.Table`、`Create.Index`、`Insert.IntoTable`）。跨後端型別有差異的欄位請使用 `AsTimestamp(Db)`、`AsJson(Db)`、`AsLongText(Db)` 或 `AsShape(ColumnShape.<形狀>, Db)`。
- **資料表命名**：框架資料表使用 `FrameworkTable("users")` 以自動套用表前綴；自訂業務資料表不加前綴。
- **不要寫原生 SQL，也不要引用 Entity 類別**：Migration 應是撰寫當下的結構快照，避免受日後 entity 修改影響。
- **已套用的 Migration 不可修改**：只要該支 migration 可能已在任何環境套用過，就應新增後續 migration，絕不回頭編輯舊檔。

::: warning 後端條件分支禁用 `IfDatabase("…")`
僅在特定資料庫確有不同寫法時才分支，且必須使用強型別常數判斷（例如 `if (Db == StruoDbType.MySql)`）。切勿使用 FluentMigrator 的 `IfDatabase("…")`：它接受自由字串，拼錯時不會報錯而是靜默略過，但該支 migration 仍會被標記為已套用。
:::

### 涉及既有資料的漸進式變更

自動結構比對無法推斷商業意圖，凡是牽涉既有資料的變更都應拆分為安全步驟：

1. **欄位更名**：先撰寫使用 `Rename.Column` 的 migration，再修改 entity；切勿「刪舊欄、加新欄」，以免遺失資料。
2. **移除屬性**：確認該欄位不再使用後，再以獨立的 `Delete.Column` migration 移除。
3. **限縮欄位型別**：先新增目標欄位、回填並驗證資料，最後再切換並刪除舊欄；原地限縮容易失敗或截斷資料。
4. **對已有資料的資料表新增 `NOT NULL` 欄位**：先新增可為 null 的欄位、回填預設資料，最後補上 `NOT NULL` 約束。
5. **在含重複值的欄位建立唯一索引**：先完成資料去重，再建立唯一索引。
6. **拆分或合併欄位**：務必撰寫搬移資料的 migration。

::: tip 驗證 Migration 的最佳實務
撰寫完成後，先以 `migrate:preview` 檢視產生的 SQL，再到目標資料庫後端的拋棄式實例上依序執行 `migrate` 與 `migrate:check`（SQLite 接受的 DDL 不見得能通過其他後端）。在 fork 自身的自動化測試中，可在 `async` 測試方法裡呼叫 `SchemaChecker.Check` 並斷言零錯誤。
:::

## 核心的四個 raw SQL 例外

「所有資料庫存取一律透過 SqlSugar」的不變式（見[第 2 章：系統架構](02-architecture.md)）僅允許四個刻意設計的例外；由於其中三項與 migration 和結構檢查相關，這裡一併整理：

1. **關聯篩選的子查詢包裝**：在 SqlSugar 產生的 SQL 外層組合四種固定格式。
2. **Migration 鎖（`MigrationLockSql`）**：各後端專屬的一組參數化取得與釋放鎖語句。
3. **`IndexCatalog` 索引查詢**：供 `migrate:check` 讀取索引的唯讀系統目錄查詢（Oracle 無此查詢，會記錄警告並跳過索引檢查）。
4. **SQL Server 隔離檢查**：啟動時唯讀查詢一次 `READ_COMMITTED_SNAPSHOT` 狀態（見[第 20 章](20-deployment.md#sql-server-開啟-read-committed-snapshot)）。

::: details 進階細節：MySQL／MariaDB 的型別化目錄讀取與排序機制
- **三個型別化目錄查詢（非 raw SQL，僅於 MySQL／MariaDB 執行）**：`migrate:check` 與開發環境啟動檢查透過型別化 `Where` 查詢 `information_schema.COLUMNS` 取得各欄位字元集；`migrate` 則分別查詢 `information_schema.SCHEMATA`（資料庫預設字元集與定序）與 `information_schema.TABLES`（資料表預設定序）。`Where` 條件中的所有值均採參數綁定，查詢中僅目錄表名為字串，且不做任何寫入。
- **排序完全不組 SQL 文字**：欄位排序、關聯路徑排序與翻譯欄位排序皆為型別化的 SqlSugar 運算式，其中翻譯欄位排序會將語言代碼以 SQL 參數綁定。
:::

## 升級核心

核心的結構變動會以核心 migration 的形式隨 `Struo.Infrastructure` 發布，合併新版核心時便會一併進入你的 fork（[版本紀錄](changelog.md)會列出每支新增的核心 migration）。標準升級流程為：

1. 合併核心後，執行 `migrate:status` 確認新增的 `Pending` 項目。
2. 執行 `migrate:preview` 檢視即將執行的 SQL。
3. 查閱[版本紀錄](changelog.md)中該版本的「升級說明」，確認是否需要手動修正既有資料。
4. 備份資料庫後執行 `migrate`，完成後以 `migrate:check` 驗證結構一致。

### 比已套用版本更舊的 Migration（亂序套用）

當兩個分支各自新增 migration 且版本號較低者較晚合併時，在已執行過高版本 migration 的資料庫上，低版本項目雖處於 `Pending`，卻比目前最新已套用版本還舊；而在全新資料庫上兩者則會依版本順序執行，導致兩邊歷史順序不同。

StruoCMS 仍會套用此類亂序（out-of-order）migration，並清楚標示：

- `migrate` 與開啟 `MigrateOnStartup` 的啟動會記錄警告，列出亂序版本與目前最高已套用版本。
- `migrate:status` 會在該列加上 `(out of order)` 標記。
- 關閉 `MigrateOnStartup` 時，主機在因待套用 migration 而拒絕啟動前，亦會先記錄同一則警告。

以下為七支核心 migration 皆已套用後，才加入一支版本較舊的 fork migration（`CreateNotes`，版本號 `202611100000`）時的狀態輸出：

```
$ ./struo migrate:status
202610080000   Applied   2026-12-04 13:38:33Z  CreateCoreSchema
202610080001   Applied   2026-12-04 13:38:33Z  SeedCoreData
202611030000   Applied   2026-12-04 13:38:33Z  AddLanguageCodeUniqueIndex
202611040000   Applied   2026-12-04 13:38:33Z  CreateRoleCapabilities
202611060000   Applied   2026-12-04 13:38:33Z  DropRoleCapabilities
202611100000   Pending   -                     CreateNotes  (out of order)
202611170000   Applied   2026-12-04 13:38:33Z  ConvertStringColumnsToUtf8Mb4
202612030000   Applied   2026-12-04 13:38:33Z  AddFileStorageKeyIndex
7 applied, 1 pending, 0 orphaned
```

::: warning 處理亂序 Migration 的步驟
1. 先用 `migrate:preview` 檢查該支 migration 的 SQL，確認它沒有依賴高版本 migration 已更名或刪除的物件。
2. 若有相依衝突，且**尚未在任何資料庫套用過**，請將其版本號調高至超過目前最高已套用版本；若已在任何地方執行過，切勿修改版本號，應改為新增後續 migration。
3. 同時測試兩種執行順序：全新空資料庫，以及已套用高版本 migration 的既有資料庫。
:::

## 各後端的差異

- **MySQL／MariaDB**：
  - **字元集與 `utf8mb4`**：Migration 不指定欄位字元集，資料表沿用資料庫預設值，`AsString` 欄位沿用所在資料表預設值。建立資料庫時務必明確指定 `CHARACTER SET utf8mb4`（像 SqlSugar `CreateDatabase` 等工具可能建出無法儲存 emoji 的 `utf8mb3`）。`migrate` 的前置檢查會拒絕非 `utf8mb4` 的資料庫或框架表並給出轉換語句，`migrate:check` 則會對每個非 `utf8mb4` 字串欄位發出警告（轉換語句見[第 24 章](24-upgrading-from-0-8.md)）。
  - **嚴格模式**：請維持伺服器預設的嚴格 `sql_mode`，避免非嚴格模式靜默截斷或替換資料。
- **SQL Server**：`migrate:check` 會對 `varchar` 欄位發出警告，因為超出定序字碼頁的字元寫入時會被替換成 `?`。
- **Oracle**：僅提供型別對應，未經實際資料庫實例驗證；不支援 migration 鎖，且 `migrate:check` 會記錄警告並跳過型別、長度與索引檢查。
- **單元測試的 CodeFirst 唯一群組索引長度**：單元測試以 CodeFirst 建表時，唯一群組索引命名為 `Index_{表}_{欄位}_Unique`，名稱總長應控制在 **63 字元以內**（MySQL／MariaDB 拒絕超過 64 字元的識別字，PostgreSQL 則會截斷超過 63 字元的名稱）。

## 接下來

結構管理與升級機制就說明到此。接下來請參閱[第 22 章：測試與 CI](22-testing.md)，了解系統的測試分層以及 CI 管線執行的各項驗證閘門。
