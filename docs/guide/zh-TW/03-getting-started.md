# 3. 快速開始

本章將帶您實際啟動 StruoCMS 的 API 與管理後台，並使用初始管理員帳號完成第一次登入。您可以選擇透過單一 Docker Compose 指令啟動完整環境，或僅啟動資料庫與快取容器，並在本機執行後端與前端。

## 先決條件

若使用 Docker Compose 啟動完整服務，只需要 **Docker（含 Compose）**。若要在本機直接執行 API 與管理後台，請另外準備以下工具：

- **.NET SDK 10.0.x**
- **Node.js 24**（與 CI 使用的版本一致）
- **pnpm 10.x**（透過 corepack 依 `packageManager` 欄位自動套用，無須手動指定版本）
- **Docker 與 Compose**（或自行架設的 PostgreSQL 與 Redis；若為自架，請於步驟 2 替換為對應的連線字串）

## 方式一：使用 Docker Compose 啟動完整服務

這是最快速的開發與測試啟動方式。

```bash
cp .env.example .env   # 編輯 .env，設定 STRUO_ADMIN_PASSWORD（並更換 STRUO_ADMIN_EMAIL）
docker compose up -d --build
```

此指令會建置 API 與後台兩個容器映像，並啟動 `postgres`、`redis`、`api` 與 `admin` 四個服務。首次啟動時，API 會自動執行資料庫 migration 並植入管理員帳號；您必須先在上述複製出的 `.env` 檔案中設定管理員密碼，否則 Compose 會拒絕啟動。

等待服務就緒並確認狀態：

```bash
docker compose ps
```

`postgres`、`redis` 與 `api` 必須顯示為 `healthy`；`admin` 沒有設定健康檢查，顯示 `Up` 即可。您也可以直接使用 `docker compose up -d --build --wait`，待所有服務就緒後才返回命令列。

啟動完成後，開啟 `http://localhost:8080`，以 `STRUO_ADMIN_EMAIL`（預設為 `admin@admin.com`）與 `STRUO_ADMIN_PASSWORD` 登入。API 服務本身位於 `http://localhost:8081`。

### 常用組態與注意事項

- **主機連接埠覆寫**：預設對外埠為後台 `8080`、API `8081`、PostgreSQL `5432`、Redis `6379`。若連接埠已被佔用，可在 `.env` 中覆寫 `STRUO_ADMIN_PORT`、`STRUO_API_PORT`、`STRUO_PG_PORT` 或 `STRUO_REDIS_PORT`。此變更僅影響主機端，容器內部仍透過服務名稱互連。
- **管理員帳號植入時機**：初始管理員帳號僅於首次啟動、資料庫仍為空時植入一次。若要自訂信箱與密碼，請於首次啟動前在 `.env` 設定 `STRUO_ADMIN_EMAIL` 與 `STRUO_ADMIN_PASSWORD`；密碼必須符合密碼原則，且不可為 `admin`。此帳號與容器內的資料庫帳密僅供本機開發使用。
- **資料保留與清除**：`docker compose down` 會移除容器，但保留資料庫與上傳檔案的 volume；`docker compose down -v` 則會連同 volume 一併刪除，下次啟動將從空白資料庫開始。Compose 未替 Redis 掛載具名 volume，因此執行 `down` 後再 `up` 會清除既有 session（需重新登入）；若僅重啟 API（`docker compose restart api`），登入狀態則會保留。

::: warning 注意：網路綁定與 `Secure` Cookie
- **預設綁定 `127.0.0.1`**：所有連接埠預設僅允許本機連線。若將 `STRUO_BIND_ADDRESS` 設為 `0.0.0.0` 以開放外部存取，固定的開發密碼與未設密碼的 Redis 也會一併暴露於網路上。
- **正式環境模式與 HTTPS**：Compose 中的 `api` 服務以正式環境（Production）執行，session cookie 會帶有 `Secure` 屬性。瀏覽器會將 `http://localhost` 視為安全來源，因此本機登入不受影響；若透過其他主機名稱存取後台，前方必須配置 HTTPS。
:::

## 方式二：在本機執行 API 與管理後台

進行程式碼開發或有客製化需求時，以下六個步驟僅使用 Compose 啟動 PostgreSQL 與 Redis，並在本機直接執行 API 與管理後台。

### 1. 啟動 PostgreSQL 與 Redis

::: info 說明
Compose 執行任何指令都會解析整份 `docker-compose.yml`，因此即使此處不啟動 `api`，仍須先在 `.env` 或環境變數中設定非空的 `STRUO_ADMIN_PASSWORD`，否則指令會失敗。此步驟填入任意非空字串即可，實際的管理員密碼將於步驟 2 設定。
:::

```bash
docker compose up -d postgres redis
```

確認兩個服務皆已通過健康檢查：

```bash
docker compose ps
```

狀態必須為 `healthy`，僅顯示 `running` 尚未就緒。

容器採用開發專用帳密（`struo`／`struo`／`struo`），可直接搭配下一步的設定檔使用。預設連接埠為 PostgreSQL `5432` 與 Redis `6379`；若與本機服務衝突，請複製 `.env.example` 為 `.env` 並覆寫 `STRUO_PG_PORT`、`STRUO_REDIS_PORT`。若更改了 `STRUO_PG_PORT`，請記得同步修改步驟 2 連線字串中的 `Port=`。

### 2. 設定 API

```bash
cp src/Struo.Api/appsettings.Development.json.example src/Struo.Api/appsettings.Development.json
```

開啟複製出的設定檔，將 `Auth:BootstrapAdmin:Password` 設為管理員密碼（未設定時，下一步的初始資料植入會拒絕執行），並建議同時更改 `Auth:BootstrapAdmin:Email`（預設為 `admin@admin.com`）。檔案中其餘設定（資料庫連線字串與 `Redis:ConnectionString`）皆已對應步驟 1 的容器預設值，無須修改。`appsettings.Development.json` 已列於 `.gitignore`，不會納入版控。

所有設定鍵皆可透過環境變數覆寫，只需將 `:` 替換為 `__`（例如 `Database__ConnectionString`）；唯一的例外是測試用的四個 `Testing:*Connection` 鍵，它們各自只接受專屬的 `STRUO_TEST_*_CONNECTION` 環境變數，詳見[第 4 章](04-configuration.md)最後一節。

### 3. 建立資料表與初始資料

```bash
dotnet run --project src/Struo.Api -- migrate
```

`migrate` 會依序套用 migration：建立框架資料表，接著植入語系、`admin` 與 `public` 兩個角色，以及管理員帳號。輸出前段為 FluentMigrator 的執行紀錄，隨後逐筆印出 `Applied`，最後一行說明是否已建立管理員帳號，並以結束碼 `0` 結束：

```text
$ dotnet run --project src/Struo.Api -- migrate
[16:25:31 INF]  Beginning Transaction <s:FluentMigrator.Runner.Processors.Postgres.Postgres15_0Processor>
[16:25:31 INF]  Rolling back transaction <s:FluentMigrator.Runner.Processors.Postgres.Postgres15_0Processor>
[16:25:31 INF]  VersionMigration migrating <s:FluentMigrator.Runner.MigrationRunner>
[16:25:31 INF]  Beginning Transaction <s:FluentMigrator.Runner.Processors.Postgres.Postgres15_0Processor>
…
[16:25:31 INF]  Committing Transaction <s:FluentMigrator.Runner.Processors.Postgres.Postgres15_0Processor>
[16:25:31 INF]  202611170000: ConvertStringColumnsToUtf8Mb4 migrated <s:FluentMigrator.Runner.MigrationRunner>
[16:25:31 INF]  => 0.0014508s <s:FluentMigrator.Runner.MigrationRunner>
Applied 202610080000  CreateCoreSchema
Applied 202610080001  SeedCoreData
Applied 202611030000  AddLanguageCodeUniqueIndex
Applied 202611040000  CreateRoleCapabilities
Applied 202611060000  DropRoleCapabilities
Applied 202611170000  ConvertStringColumnsToUtf8Mb4
Bootstrap admin created: admin@example.com.
```

::: warning 注意：不可省略此步驟
範例設定檔將 `Database:MigrateOnStartup` 設為 `false`。若資料庫尚有待套用的 migration，API 啟動時會直接拒絕啟動。若希望每次啟動時自動套用，可將其改為 `true`；完整的六個 migration 命令與啟動檢查機制請參閱[第 21 章：資料庫結構管理與升級](21-schema-and-upgrades.md)。
:::

若資料庫先前已由方式一的 Compose 完整堆疊初始化（兩者共用同一個 PostgreSQL volume），`migrate` 僅會輸出 `Nothing to migrate.`。

### 4. 執行 API

```bash
dotnet run --project src/Struo.Api
```

預設採用 `http` profile，監聽 `http://localhost:5221`，並將 `ASPNETCORE_ENVIRONMENT` 設為 `Development`。

啟動成功會看到類似以下輸出：

```text
[07:39:11 INF]  Now listening on: http://localhost:5221 <s:Microsoft.Hosting.Lifetime>
[07:39:11 INF]  Application started. Press Ctrl+C to shut down. <s:Microsoft.Hosting.Lifetime>
[07:39:11 INF]  Hosting environment: Development <s:Microsoft.Hosting.Lifetime>
…
```

- 當 `MigrateOnStartup` 為 `false` 時，上述訊息前不會出現任何資料庫 migration 日誌。
- 當 `MigrateOnStartup` 為 `true` 時，前方會先顯示 FluentMigrator 日誌與每支已套用 migration 的 `Applied migration <version> <name>.` 紀錄；首次套用種子 migration 時，亦會加印一行說明管理員帳號是否建立。

若啟動失敗，日誌會記下一筆 `Fatal` 紀錄並以結束碼 `1` 中止。例如省略步驟 3 時會出現以下訊息（已略去堆疊追蹤）：

```text
[07:38:36 FTL]  StruoCMS host terminated unexpectedly <s:>
System.InvalidOperationException: 6 migration(s) pending, the lowest is 202610080000; run the 'migrate' command, or set Database:MigrateOnStartup to true.
…
```

另開一個終端機，確認 API 正常回應：

```bash
curl -s -w "\nHTTP_STATUS:%{http_code}\n" http://localhost:5221/api/ping
```

```text
{"success":true,"data":{"status":"ok","service":"StruoCMS","utc":"2026-11-20T07:39:12.1993283Z"}}
HTTP_STATUS:200
```

### 5. 執行管理後台

在剛剛執行 `curl` 的終端機中啟動前端開發伺服器：

```bash
cd frontend
pnpm install
pnpm dev
```

啟動成功會看到：

```text
…
  VITE v8.3.2  ready in 299 ms

  ➜  Local:   http://127.0.0.1:5173/
```

啟動橫幅顯示 `127.0.0.1`（開發伺服器綁定於 IPv4），直接開啟 `http://localhost:5173` 同樣可以連線。

Vite 開發伺服器會自動將 `/api` 代理至 `http://localhost:5221`，使瀏覽器將管理後台與 API 視為同源，因此開發環境（Development）無須另外設定 CORS。同時，它也會轉發各身分提供者的 OIDC 回呼與登出路徑；若要測試外部登入，請向提供者登記 `http://localhost:5173` 加上對應的回呼路徑——Entra 為 `http://localhost:5173/signin-oidc`，Google 為 `http://localhost:5173/signin-oidc-google`（詳見[第 16 章](16-authentication.md)）。

### 6. 第一次登入

開啟 `http://localhost:5173`，輸入 `admin@admin.com`（若您在步驟 2 更換過 `Auth:BootstrapAdmin:Email`，則改用新信箱）與步驟 2 設定的密碼登入。

此組帳號由步驟 3 的 `migrate` 在空資料庫上植入一次，讀取自 `Auth__BootstrapAdmin__Email`／`Auth__BootstrapAdmin__Password`（或設定檔內的同名鍵）；未提供密碼則會失敗。帳號植入完成後，如需變更信箱或密碼，只能透過登入後台修改。

## 啟動後的驗證與可用端點

登入後，側欄僅會顯示 System 群組而沒有內容集合——這是預期中的正常狀態，原因可參閱[第 1 章：StruoCMS 是什麼](01-what-is-struocms.md)。

### 健康檢查端點

API 提供兩個健康檢查端點，皆位於 API 自身的連接埠上（本機執行為 `http://localhost:5221`，Compose 為 `http://localhost:8081`；若存取後台連接埠 `8080`，只會回傳 SPA 頁面）：

- **`/health/live`**：只要應用程式行程仍在運作即回傳 `200`，不執行任何外部依賴檢查。
- **`/health/ready`**：待資料庫與快取檢查皆通過後才回傳 `200`。

::: warning 注意：`/health/ready` 的快取檢查行為
未設定 `Redis:ConnectionString` 時，快取檢查會退回記憶體快取並回傳通過。因此，`/health/ready` 回傳 `200` 並不能單獨證明 Redis 實際可連線。
:::

### OpenAPI 與 Scalar 文件

互動式 API 文件位於 `/scalar`，原始 OpenAPI 規格位於 `/openapi/v1.json`。預設情況下，這兩個路由僅於開發環境（Development）啟用；其他環境（包含正式環境）一律回傳 `404`，除非將 `OpenApi:Enabled` 設為 `true`。

::: danger 重要安全提醒：OpenAPI 端點未設驗證
`/scalar` 與 `/openapi/v1.json` 皆未經身分驗證即公開整份 API 規格。若您決定在開發環境（Development）以外啟用它們，請務必在前方自行加上驗證保護層。
:::

## 下一步

服務已順利啟動，接著您可以定義自己的第一個內容集合（後續章節將詳細說明）。若想查閱所有設定鍵、預設值與驗證規則，請閱讀[第 4 章：設定參考](04-configuration.md)。
