# 24. 接上 v0.8.x 的資料庫

本章說明如何將由 v0.8.x 啟動期 CodeFirst 建立的既有資料庫銜接至 FluentMigrator migration，完成後即可依照[第 21 章：資料庫結構管理與升級](21-schema-and-upgrades.md)以 `migrate` 進行日常管理。

這類資料庫包含框架資料表，但缺少版本表。`migrate:baseline` 專為此情境設計：將對應 v0.8 結構的 migration 標記為已套用而不實際執行。以下完整流程已於 PostgreSQL、SQL Server、MySQL 與 MariaDB 實機驗證。

::: danger 升級前必讀：備份與保留表前綴
- **先備份資料庫**：系統不提供回滾 migration 的命令，操作前請務必完成完整備份。
- **保持 `Database:TablePrefix` 不變**：若更換表前綴，`migrate` 會在新名稱下另建一套空的框架資料表，無法銜接既有資料。
:::

## 依序執行的步驟

1. **備份資料庫**。
2. **合併新版核心並重新建置**，確認 `Database:TablePrefix` 維持原設定。
3. **移除 `Database:MigrationsPath` 與 `Database:AutoSyncSchema`**：請清理所有 `appsettings.*` 檔案與環境變數。這兩個鍵沒有作用，保留時 API 啟動會逐一記錄警告：

   ```
   [17:42:58 WRN] The configuration key Database:MigrationsPath is not used: migrations are code in the scanned assemblies and are applied with the 'migrate' command.
   …
   ```

   系統不執行任何 `.sql` 腳本；既有腳本已套用到資料庫的變更會保留，請確認對應的 entity 類別已完整描述這些結構。

4. **在執行 baseline 之前，為 fork 既有的自訂資料表建立 migration**：針對每個表已存在的集合、翻譯 sidecar 與 junction，各執行一次 `make:migration`（以下範例以 `samples/Acme.Content` 為例，實作時請將 `--output` 與 `--namespace` 改為你的內容專案路徑與命名空間）：

   ```
   $ dotnet run --project src/Struo.Api -- make:migration CreateNotes --entity Note --output ../../samples/Acme.Content/Migrations --namespace Acme.Content.Migrations
   Created ../../samples/Acme.Content/Migrations\202610120942_CreateNotes.cs
   ```

   檢視產生的檔案後重新建置（若以容器映像部署，請一併重建映像）。`--output` 相對路徑以 `src/Struo.Api` 為基準，且目標目錄須先存在（見[第 21 章〈撰寫 migration〉](21-schema-and-upgrades.md#撰寫-migration)）。

   ::: warning 第 4 步兩項關鍵限制
   - **切勿為尚未建立的表產生 migration**：`migrate:baseline` 會將此時存在的每支 fork migration 標記為已套用而不執行，導致尚未存在的表永遠不會被建立。新表請於第 5 步之後再新增。
   - **擁有多套 v0.8.x 資料庫的 fork**：請先將**所有**既有資料庫都完成 baseline，再加入第 4 步以外的新 fork migration；否則較晚執行 baseline 的資料庫會直接跳過這些新增的 migration。對任一資料庫執行 baseline 前，請先確認其結構已涵蓋當下所有 fork migration 所建立的內容。
   :::

5. **執行一次 `migrate:baseline`**：在此之前，`migrate` 與 API 啟動都會拒絕執行並提示先跑 `migrate:baseline`。命令會取得 migration 鎖，在單一交易內寫入核心（截至 `SeedCoreData`）、範例（若啟用）與 fork 的版本紀錄，並印出 FluentMigrator 執行的 SQL：

   ```
   $ dotnet run --project src/Struo.Api -- migrate:baseline
   …
   Recorded 202610080000  CreateCoreSchema
   Recorded 202610080001  SeedCoreData
   Recorded 202610080100  CreateBlogSchema
   Recorded 202610120942  CreateNotes
   4 migration(s) recorded as applied.
   ```

   ::: info `migrate:baseline` 的執行安全性
   `SeedCoreData` 只會被記錄、不會重新執行，既有的使用者、角色與語言資料完全不受影響。此命令僅新增版本表，即使 v0.8.x 服務仍在運作中亦可安全執行。若資料庫已有版本紀錄，或缺少框架資料表，命令將拒絕並以代碼 `1` 結束。
   :::

6. **僅限 MySQL 與 MariaDB：將資料庫與框架資料表轉為 `utf8mb4`**：`migrate` 會拒絕預設字元集（資料庫或框架資料表）非 `utf8mb4` 的目標，請先依下方「MySQL／MariaDB：字元集換成 utf8mb4」完成轉換。PostgreSQL 與 SQL Server 直接進入第 7 步。

7. **執行 `migrate`**：套用晚於 `SeedCoreData` 的核心 migration（如 `AddLanguageCodeUniqueIndex`、`CreateRoleCapabilities`、`DropRoleCapabilities`、`ConvertStringColumnsToUtf8Mb4`、`AddFileStorageKeyIndex`）及任何 baseline 之後新增的 migration；無待套用項目時輸出 `Nothing to migrate.`。
   - **語言代碼重複**：若有兩筆語言代碼在資料庫判定為相等，`AddLanguageCodeUniqueIndex` 會中止執行。
   - **MySQL／MariaDB 定序碰撞**：若唯一欄位存在兩個在 `utf8mb4` 定序下相等的值，`ConvertStringColumnsToUtf8Mb4` 會中止執行（找出並清理重複值的方法見[版本紀錄](changelog.md)）。
   - **大型檔案表寫入鎖定**：`AddFileStorageKeyIndex`（`202612030000`）會在檔案表的 `storagekey` 欄位建立非唯一索引；資料表很大時，建索引期間寫入可能被擋住。
   - **漏做第 6 步**：`migrate` 會在套用任何項目之前中止並印出需執行的轉換語句。

8. **執行 `migrate:check`**：
   - PostgreSQL 應回報 `0 error(s), 0 warning(s)`。
   - MySQL 與 MariaDB 在所有字串欄位均為 `utf8mb4` 時同樣回報 `0 error(s), 0 warning(s)`；否則每個非 `utf8mb4` 欄位回報一筆警告。
   - SQL Server 會對每個 `varchar` 字串欄位發出警告：

   ```
   $ dotnet run --project src/Struo.Api -- migrate:check
   WARNING article_tags.note: database has non-Unicode varchar (length 255); characters outside the collation's code page are lost, use nvarchar
   …
   0 error(s), 30 warning(s)
   ```

   警告數量取決於實際資料表數。若出現任何**錯誤**，表示 entity 定義與資料庫表不一致（常見原因為 entity 新增欄位但表未同步，或 `.sql` 腳本改過表而 entity 未更新），請先修正再於開發環境啟動（開發環境啟動檢查遇到錯誤會拒絕啟動）。

9. **執行下方「各後端的手動 SQL 步驟」中屬於第 9 步的項目**：`migrate:check` 無法偵測 SQL Server 的 access token 索引與 MySQL／MariaDB 的時間精度。在 SQL Server 上，請務必完成這些步驟再啟動 API（否則轉換前寫入的中文與 emoji 會變成 `?` 而無法復原）。

10. **啟動 API**。

## 各後端的手動 SQL 步驟

執行以下 SQL 語句前，請先停止 API 服務。範例名稱以預設前綴 `struo_` 為準，若自訂了 `Database:TablePrefix` 請相應調整。各小節開頭皆標明它在上方十步驟中的執行時機。

### SQL Server：access token 索引（必做）

> **執行時機**：第 9 步（`migrate` 與 `migrate:check` 之後，啟動 API 之前）。

v0.8.x 在 `struo_users.accesstoken` 建立了唯一索引。由於 SQL Server 的唯一索引僅允許一個 `NULL`，建立第二位沒有 access token 的使用者時會失敗。請替換為一般索引：

```sql
DROP INDEX ux_struo_users_accesstoken ON struo_users;
CREATE INDEX ix_struo_users_accesstoken ON struo_users (accesstoken);
```

PostgreSQL 與 MySQL／MariaDB 允許多筆 `NULL` 並存，此步驟為選做（PostgreSQL 的 `DROP INDEX` 不帶 `ON struo_users`，其餘相同）。

### SQL Server：`varchar` 換成 `nvarchar`

> **執行時機**：第 9 步（完成上方 access token 索引修改之後，啟動 API 之前）。

::: danger 寫入非 ASCII 文字前務必先轉換
v0.8.x 建立的字串欄位為 `varchar`，超出定序字碼頁的字元（如 Latin1 定序下的中文與 emoji）寫入時會被存成 `?`，即使事後轉為 `nvarchar` 也無法復原。
:::

含索引的欄位無法原地 `ALTER COLUMN`，須先刪索引、修改欄位、再重建原索引。以下唯讀查詢會為核心、範例與 fork 的所有表產生這三組語句，完整保留長度、可否為 null 及索引名稱、唯一性與欄位順序：

```sql
WITH cols AS (
    SELECT c.object_id, c.column_id, c.name, c.max_length, c.is_nullable
    FROM sys.columns c
    JOIN sys.tables t ON t.object_id = c.object_id
    JOIN sys.types ty ON ty.user_type_id = c.user_type_id
    WHERE ty.name = 'varchar' AND t.is_ms_shipped = 0
),
idx AS (
    SELECT DISTINCT i.object_id, i.index_id, i.name, i.is_unique
    FROM sys.indexes i
    JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
    JOIN cols ON cols.object_id = ic.object_id AND cols.column_id = ic.column_id
    WHERE i.is_primary_key = 0 AND i.is_unique_constraint = 0
)
SELECT stmt FROM (
    SELECT 1 AS step, OBJECT_NAME(object_id) AS tbl, name AS item,
           'DROP INDEX ' + QUOTENAME(name) + ' ON ' + QUOTENAME(OBJECT_NAME(object_id)) + ';' AS stmt
    FROM idx
    UNION ALL
    SELECT 2, OBJECT_NAME(object_id), name,
           'ALTER TABLE ' + QUOTENAME(OBJECT_NAME(object_id)) + ' ALTER COLUMN ' + QUOTENAME(name)
           + ' nvarchar(' + CASE WHEN max_length = -1 OR max_length > 4000 THEN 'max'
                                 ELSE CAST(max_length AS varchar(4)) END + ')'
           + CASE WHEN is_nullable = 1 THEN ' NULL;' ELSE ' NOT NULL;' END
    FROM cols
    UNION ALL
    SELECT 3, OBJECT_NAME(object_id), name,
           'CREATE ' + CASE WHEN is_unique = 1 THEN 'UNIQUE ' ELSE '' END + 'INDEX ' + QUOTENAME(name)
           + ' ON ' + QUOTENAME(OBJECT_NAME(object_id)) + ' ('
           + (SELECT STRING_AGG(QUOTENAME(c.name) + CASE WHEN ic.is_descending_key = 1 THEN ' DESC' ELSE '' END, ', ')
                     WITHIN GROUP (ORDER BY ic.key_ordinal)
              FROM sys.index_columns ic
              JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
              WHERE ic.object_id = idx.object_id AND ic.index_id = idx.index_id AND ic.is_included_column = 0)
           + ');'
    FROM idx
) s
ORDER BY step, tbl, item;
```

請先完成上一步的 access token 索引修改，檢視產生的語句後，包覆於 `SET XACT_ABORT ON; BEGIN TRANSACTION;` 與 `COMMIT;` 之間一次執行。完成後 `migrate:check` 應回報 `0 error(s), 0 warning(s)`。

### MySQL／MariaDB：`datetime` 換成 `datetime(6)`

> **執行時機**：第 9 步（`migrate` 與 `migrate:check` 之後，啟動 API 之前）。

v0.8.x 建立的時間欄位多為秒級精度的 `datetime`，新資料庫則使用微秒級 `datetime(6)`；若維持 `datetime`，同一秒內寫入的資料無法透過預設排序（`createdAt` 由新到舊）區分先後。

以下查詢會為核心、範例與 fork 的所有表（排除版本表的 `appliedon` 與已是 `datetime(6)` 的欄位）產生每表一句的 `ALTER TABLE` 語句，並保留可否為 null：

```sql
SET SESSION group_concat_max_len = 1000000;
SELECT CONCAT('ALTER TABLE `', TABLE_NAME, '` ',
              GROUP_CONCAT(CONCAT('MODIFY `', COLUMN_NAME, '` datetime(6) ',
                                  IF(IS_NULLABLE = 'YES', 'NULL', 'NOT NULL'))
                           ORDER BY ORDINAL_POSITION SEPARATOR ', '),
              ';') AS stmt
FROM information_schema.COLUMNS
WHERE TABLE_SCHEMA = DATABASE()
  AND COLUMN_TYPE = 'datetime'
  AND TABLE_NAME <> 'struo_schema_versions'
GROUP BY TABLE_NAME
ORDER BY TABLE_NAME;
```

::: warning `MODIFY` 的預設值行為與勿寫成 Fork Migration
- `MODIFY` 會移除語句中未重新宣告的欄位預設值。核心與範例的時間欄位均無預設值；若你的自訂欄位有預設值，請補回產生的語句中。
- 請勿將此轉換寫成 fork migration，否則日後執行 baseline 的部署會將其標記為已套用卻從未實際執行。
:::

### MySQL／MariaDB：字元集換成 utf8mb4

> **執行時機**：第 6 步（`migrate:baseline` 之後、執行 `migrate` 之前）。

非 `utf8mb4` 的字串欄位會拒絕 emoji 等 4 位元組字元並導致 API 回傳 `INTERNAL_SERVER_ERROR`，`migrate:check` 也會逐欄警告。由於未指定字元集的欄位會繼承所在資料表的預設值，`migrate` 與開啟 `Database:MigrateOnStartup` 的啟動在套用任何項目之前，都會先讀取資料庫的預設字元集／定序及每張既有框架資料表的預設定序——只要任一項非 `utf8mb4`（如 `utf8mb3` 或 `latin1`），系統不會套用或改動任何內容，`migrate` 以代碼 `1` 結束、API 中止啟動，並印出需執行的 `ALTER` 語句。

::: details 範例輸出：MySQL 8.4 對 utf8mb3 資料庫執行 `migrate` 的拒絕訊息
```
migrate failed: migrations on MySQL and MariaDB need utf8mb4 as the default character set of the database and the framework tables, and the items below do not have it, so nothing was applied or changed.
Database `u3` has the default character set utf8mb3.
Table `struo_file_translations` has the default collation utf8mb3_general_ci.
Table `struo_files` has the default collation utf8mb3_general_ci.
Table `struo_languages` has the default collation utf8mb3_general_ci.
Table `struo_media_folders` has the default collation utf8mb3_general_ci.
Table `struo_permissions` has the default collation utf8mb3_general_ci.
Table `struo_revisions` has the default collation utf8mb3_general_ci.
Table `struo_roles` has the default collation utf8mb3_general_ci.
Table `struo_schema_versions` has the default collation utf8mb3_general_ci.
Table `struo_site_settings` has the default collation utf8mb3_general_ci.
Table `struo_user_roles` has the default collation utf8mb3_general_ci.
Table `struo_user_sessions` has the default collation utf8mb3_general_ci.
Table `struo_users` has the default collation utf8mb3_general_ci.
Run these statements, then run 'migrate' again:
ALTER DATABASE `u3` CHARACTER SET utf8mb4;
ALTER TABLE `struo_file_translations` CONVERT TO CHARACTER SET utf8mb4;
ALTER TABLE `struo_files` CONVERT TO CHARACTER SET utf8mb4;
ALTER TABLE `struo_languages` CONVERT TO CHARACTER SET utf8mb4;
ALTER TABLE `struo_media_folders` CONVERT TO CHARACTER SET utf8mb4;
ALTER TABLE `struo_permissions` CONVERT TO CHARACTER SET utf8mb4;
ALTER TABLE `struo_revisions` CONVERT TO CHARACTER SET utf8mb4;
ALTER TABLE `struo_roles` CONVERT TO CHARACTER SET utf8mb4;
ALTER TABLE `struo_schema_versions` CONVERT TO CHARACTER SET utf8mb4;
ALTER TABLE `struo_site_settings` CONVERT TO CHARACTER SET utf8mb4;
ALTER TABLE `struo_user_roles` CONVERT TO CHARACTER SET utf8mb4;
ALTER TABLE `struo_user_sessions` CONVERT TO CHARACTER SET utf8mb4;
ALTER TABLE `struo_users` CONVERT TO CHARACTER SET utf8mb4;
Convert tables of your own that do not default to utf8mb4 with ALTER TABLE ... CONVERT TO CHARACTER SET utf8mb4;
'migrate:check' lists their columns.
```
:::

執行步驟取決於資料庫目前的預設字元集：

| 資料庫的預設字元集 | 要執行的語句 |
|---|---|
| 不是 `utf8mb4` | 先執行 `ALTER DATABASE`，再對每張表執行 `ALTER TABLE` |
| 是 `utf8mb4`（任何定序） | 直接對每張表執行帶資料庫定序的 `ALTER TABLE` |

可直接執行錯誤訊息印出的語句，或用下方查詢一次產生所有待轉換資料表（含 fork 自訂表，以及表預設為 `utf8mb4` 但內含非 `utf8mb4` 欄位的表）的 `ALTER TABLE` 語句：

- **執行順序**：資料庫非 `utf8mb4` 時，**務必先執行 `ALTER DATABASE`**，再執行 `ALTER TABLE` 語句或下方產生器查詢（查詢會讀取資料庫定序；若資料庫尚未轉換，將 `COLLATE latin1_swedish_ci` 接在 `CONVERT TO CHARACTER SET utf8mb4` 後會被伺服器拒絕）；若資料庫已是 `utf8mb4` 則略過 `ALTER DATABASE`。如此可確保舊表與日後新建資料表使用一致定序，避免跨欄比對觸發 `Illegal mix of collations`。
- **實測涵蓋**：以下語句已在 MySQL 8.4 與 MariaDB 11.8 上，針對 `utf8mb3`、`latin1` 以及「庫為 `utf8mb4_unicode_ci`、表為 `utf8mb3`」三種組合驗證通過。

```sql
ALTER DATABASE `<your database>` CHARACTER SET utf8mb4;
```

```sql
SELECT CONCAT('ALTER TABLE `', t.TABLE_NAME, '` CONVERT TO CHARACTER SET utf8mb4 COLLATE ',
              s.DEFAULT_COLLATION_NAME, ';') AS stmt
FROM information_schema.TABLES t
JOIN information_schema.SCHEMATA s ON s.SCHEMA_NAME = t.TABLE_SCHEMA
WHERE t.TABLE_SCHEMA = DATABASE()
  AND t.TABLE_TYPE = 'BASE TABLE'
  AND (t.TABLE_COLLATION NOT LIKE 'utf8mb4\_%'
       OR EXISTS (SELECT 1 FROM information_schema.COLUMNS c
                  WHERE c.TABLE_SCHEMA = t.TABLE_SCHEMA
                    AND c.TABLE_NAME = t.TABLE_NAME
                    AND c.CHARACTER_SET_NAME IS NOT NULL
                    AND c.CHARACTER_SET_NAME <> 'utf8mb4'))
ORDER BY t.TABLE_NAME;
```

::: warning `CONVERT TO` 的副作用提醒
- **整表文字欄位一併轉換**：`CONVERT TO` 會轉換表內所有文字欄位（保留索引與可否為 null，既有 `utf8mb3`／`latin1` 文字讀取結果不變）並重設表的預設字元集與定序。若有欄位刻意宣告為其他字元集（如 `ascii`），也會被一併轉換，執行前請先檢視語句。
- **`TEXT` 升級為 `MEDIUMTEXT`**：在 MySQL 8.4 與 MariaDB 11.8（對 `latin1` 與 `utf8mb3` 皆然），`CONVERT TO` 會將 `TEXT` 欄位擴大為 `MEDIUMTEXT`，轉換後 `migrate:check` 不會回報錯誤或警告。核心表不含 `TEXT` 欄位，但 fork 自訂表若用 `AsString`（8193–65535）或 `AsFixedLengthString`（256–65535）建立則可能包含 `TEXT`。
:::

全部執行完畢後，上方查詢應回傳零筆，`migrate` 可正常執行，`migrate:check` 亦不再出現字元集警告。

#### 轉換後的比對結果

欄位轉換後的定序取決於轉換方式：

| 轉換方式 | 欄位最終定序 |
|---|---|
| `CONVERT TO`（未指定 `COLLATE`） | 字元集的預設定序 |
| `CONVERT TO`（指定 `COLLATE <c>`） | `<c>` |
| `migrate` 重新宣告欄位 | 該資料表的預設定序 |

`utf8mb4` 的預設定序在 MySQL 8.4 為 `utf8mb4_0900_ai_ci`，在 MariaDB 11.8 為 `utf8mb4_uca1400_ai_ci`（與資料庫定序無關）。若想評估唯一索引或排序是否因更換定序而改變，可展開下方的實測對照表；若原始定序不在表中或指定了其他 `COLLATE`，請改用[版本紀錄](changelog.md)提供的重複值查詢，以目標定序先行檢查。

::: details 展開：五種常見起點定序的比對變化（MySQL 8.4／MariaDB 11.8）
- **A**：MySQL 8.4，`utf8mb3_general_ci` → `utf8mb4_0900_ai_ci`
- **B**：MariaDB 11.8，`utf8mb3_general_ci` → `utf8mb4_uca1400_ai_ci`
- **C**：MariaDB 11.8，`utf8mb3_uca1400_ai_ci` → `utf8mb4_uca1400_ai_ci`
- **D**：MySQL 8.4，`latin1_swedish_ci` → `utf8mb4_0900_ai_ci`
- **E**：MariaDB 11.8，`latin1_swedish_ci` → `utf8mb4_uca1400_ai_ci`

各格表示「轉換前 → 轉換後」，「是」代表兩值判定相等；最後一列表示 `a` 是否排在 `_` 之前。

**組合 A、B、C：**

| 成對的值 | A | B | C |
|---|---|---|---|
| `a` 與 `a` 加結尾空白 | 是 → 否 | 是 → 是 | 是 → 是 |
| `ß`（sharp s）與 `ss` | 否 → 是 | 否 → 是 | 是 → 是 |
| `ß`（sharp s）與 `s` | 是 → 否 | 是 → 否 | 否 → 否 |
| 全形 `Ａ` 與 `A` | 否 → 是 | 否 → 是 | 是 → 是 |
| `a` 與 `a` 加 U+200B | 否 → 是 | 否 → 是 | 是 → 是 |
| `a` 排在 `_` 之前 | 是 → 否 | 是 → 否 | 否 → 否 |

**組合 D、E（破折號表示 `latin1` 無法儲存該配對）：**

| 成對的值 | D | E |
|---|---|---|
| `a` 與 `a` 加結尾空白 | 是 → 否 | 是 → 是 |
| `ß`（sharp s）與 `ss` | 否 → 是 | 否 → 是 |
| `ß`（sharp s）與 `s` | 否 → 否 | 否 → 否 |
| 全形 `Ａ` 與 `A` | — | — |
| `a` 與 `a` 加 U+200B | — | — |
| `a` 排在 `_` 之前 | 是 → 否 | 是 → 否 |
:::

## 升級後的遺留項目

- **`struo_schema_migrations` 資料表**：曾使用 `MigrationsPath` 的部署會留有此表。系統不讀取它，`migrate:check` 也不會回報它；確認 entity 已反映所有腳本效果後可刪除，或留作歷史紀錄。
- **`db/migrations/` 目錄**：fork 中的舊目錄可直接刪除。
- **索引命名差異**：v0.8.x 建立的唯一群組索引與翻譯 sidecar 索引命名為 `Index_{表}_{欄位}_Unique`（PostgreSQL 為小寫），新資料庫則命名為 `ux_…`。`migrate:check` 依欄位結構比對而非名稱；日後若需撰寫依名稱刪除或更名索引的 migration，請先查詢實際索引名稱。

## 如果漏了第 4 步

若執行 baseline 時漏了第 4 步，fork 自訂表的 migration 不會寫入版本表。初期不會出現異狀（`migrate:check` 只比對 entity 與資料表，API 也能正常啟動），但日後補上該支 migration 後，`migrate:status` 會將其列為 `Pending`，API 會拒絕啟動，執行 `migrate` 則會因資料表已存在而失敗：

```
$ dotnet run --project src/Struo.Api -- migrate
…
migrate failed: Migration run failed; lowest unrecorded version: 202610120942. 42P07: relation "notes" already exists
```

只要 baseline 之後尚未套用過任何後續 migration，清空版本表、補齊第 4 步的 migration，重新執行 `migrate:baseline`，再以 `migrate:status`、`migrate` 與 `migrate:check` 驗證即可復原：

```sql
DELETE FROM struo_schema_versions;
```

## 接下來

完成銜接後，日常結構管理與核心升級流程請回到[第 21 章：資料庫結構管理與升級](21-schema-and-upgrades.md)；各版本的具體變更與升級說明請參閱[版本紀錄](changelog.md)。
