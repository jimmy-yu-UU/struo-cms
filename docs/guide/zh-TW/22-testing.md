# 22. 測試與 CI

本專案的測試分為多層，各自以不同指令執行。本章說明各層測試的涵蓋範圍、CI 管線執行的 job，以及 CI 刻意排除的項目。

## 後端測試

後端測試採 xUnit 架構，皆位於 `tests/` 底下，在儲存庫根目錄執行 `dotnet test` 即可一次跑完：

- **`tests/Struo.Tests`**：核心的單元測試與整合測試。
- **`tests/Struo.Tests.SampleTemplate`**：在建置時將 `templates/samples/blog/` 的範本轉成程式碼編譯，並執行範例的 migration 與 schema 檢查。Fork 刪掉 `templates/` 之後此專案仍可建置，僅剩一個不檢查任何東西的測試。
- **`tests/Struo.Tests.Template`**：範本本身的儲存庫守衛測試（涵蓋文件慣例、範本不變式，以及 CI、Docker 與健康檢查規範）。Fork 後可整包刪除（見[第 25 章](25-after-forking.md)）。
- **`tests/Struo.Tests.Fixtures`**：僅供測試使用的內容專案（見下文）。
- **`tests/Struo.Tests.InvalidFixtures`**：僅供測試使用的無效集合專案，用於驗證 metadata 掃描會在啟動期拒絕錯誤宣告。
- **`tests/Struo.Tests.Support`**：共用輔助程式庫（非測試專案）。

預設測試後端為 SQLite：單元測試皆透過 `TestBackend.CreateUnitDatabase()` 取得資料庫，未切換後端時會建立獨立的暫存 SQLite 檔案並於測試結束後刪除，彼此不共用狀態。

### Support 類別庫

`Struo.Tests.Support`（命名空間 `Struo.Tests.Support`）提供四項核心測試基礎設施：測試主機基底類別 `StruoApiFactory`、`TestBackend` 與實機資料庫輔助工具、`TestHostEnvironment`，以及在最後一個測試結束後清理實機資料庫池的 `StruoTestFramework`。

每個會啟動 API 主機或租用實機資料庫池的測試專案，皆須完成兩項初始化設定：

1. **指定測試框架組件屬性**：缺少此屬性會導致資料庫池延遲至行程結束時才釋放，留下未清理的資料庫：
   ```csharp
   [assembly: TestFramework("Struo.Tests.Support.StruoTestFramework", "Struo.Tests.Support")]
   ```
2. **在 Module Initializer 中呼叫 `TestHostEnvironment.Pin`**：傳入該專案主機要載入的內容組件（在 `tests/Struo.Tests` 中為 `ContentAssemblyEnvBootstrap`）。

::: info 測試環境隔離機制（`TestHostEnvironment.Pin` 與 User Secrets）
- `Pin` 會透過環境變數（唯一早於 `AddStruoCms` 生效的覆寫方式）關閉 Redis 連線與內建的 `microsoft`、`google` 兩個 OIDC 提供者，避免本機未納版控的 Development 設定干擾測試（fork 自行新增的提供者不受影響）。
- 測試不會讀取開發者的 user secrets：`Pin` 會將 `APPDATA` 指向不存在的目錄（所有子行程亦繼承此設定），`StruoApiFactory` 建置主機時也會主動移除 user-secrets 設定來源。若自行直接繼承 `WebApplicationFactory<Program>`，請在 `ConfigureAppConfiguration` 呼叫 `HostIsolation.RemoveUserSecrets`。
- 在 Development 環境下，`StruoApiFactory` 會載入 API 專案目錄中未納版控的 `appsettings.Development.json`（若存在）；模擬 fork 啟動流程的測試輔助 `ForkHost` 則載入建置時複製至測試輸出目錄的副本。
:::

`tests/Struo.Tests` 中的 `ApiFactory` 繼承自 `StruoApiFactory` 並指定公開可讀集合；fork 的測試專案可採用相同模式（設定步驟見[第 25 章](25-after-forking.md)）。

單元測試使用 CodeFirst 建立資料表，若 fork 的測試 entity 宣告了唯一群組索引，名稱請控制在 63 字元以內（見[第 21 章〈各後端的差異〉](21-schema-and-upgrades.md#各後端的差異)）。

### 實機後端的測試

四個測試連線設定分別對應四種實機後端：`Testing:PostgresConnection`、`Testing:SqlServerConnection`、`Testing:MySqlConnection` 與 `Testing:MariaDbConnection`。各鍵優先讀取專屬環境變數（如 `STRUO_TEST_PG_CONNECTION`），其次才讀設定檔；這四個鍵不套用 `Section__Key` 規則，由測試專屬的 `ConfigurationBuilder` 直接讀取（完整鍵名與變數對照見[第 4 章：設定參考](04-configuration.md)的 `Testing` 一節）。

設定了連線的後端會執行以下測試套件（未設定連線時全部標記為略過，並在略過理由中指出需設定的環境變數或設定鍵）：

- **Migration 實機測試**（如 `CoreMigrationsLiveTests`）：套用核心 migration 並以 `SchemaChecker` 驗證結構。
- **`LiveRepositoryTests`**：對每個已設連線的後端執行，不受 `STRUO_TEST_BACKEND` 影響。
- **`PostgresOnlyTests`**：僅於 PostgreSQL 成立的測試。
- **`TestDatabaseLiveTests`**：驗證測試資料庫本身的建立與清理流程。

::: warning 實機測試資料庫的名稱與權限要求
為避免誤連正式或工作資料庫，測試僅接受資料庫名稱包含 `test`（不分大小寫）的連線字串，否則直接拒絕連線。該資料庫須事先建立，且登入帳號須具備建立與刪除資料庫的權限（如 `LiveRepositoryTests` 會在同一伺服器上動態建刪資料庫）。
:::

::: tip PostgreSQL 實機測試連線建議
- 建議加上 `GSS Encryption Mode=Disable`，避免每條新連線嘗試 GSS 導致有逾時限制的測試（如 migration 鎖測試）逾時。
- 由於測試行程將 `APPDATA` 指向不存在的目錄（見 [Support 類別庫](#support-類別庫)），Windows 上的 Npgsql 無法讀取 `%APPDATA%\postgresql\` 中的 `pgpass.conf` 與憑證檔。請在連線字串中直接提供密碼，或透過 `Passfile`、`SSL Certificate`、`SSL Key`、`Root Certificate` 明確指定檔案路徑。
- `PgTestConnectionString.DisablePooling` 會關閉 Npgsql 連線池，用於隔離測試主機環境才觀察到的 socket 中斷現象（並非正式環境的已知問題）。
:::

### 將整套測試切換至實機後端

透過環境變數 `STRUO_TEST_BACKEND` 可將整套測試切換至指定後端：`Sqlite`（預設）、`PostgreSQL`、`SqlServer`、`MySql` 或 `MariaDb`（不分大小寫）。若值無效或未提供對應連線字串，整個測試執行會立即失敗並提示所需設定：

```bash
STRUO_TEST_BACKEND=MySql dotnet test
```

切換後兩種測試資料庫皆會移至目標後端：

- **API 測試主機**（`ApiFactory` 與 CORS 測試主機）：每個主機建立專屬資料庫，結束時自行刪除。
- **單元測試**：從各後端的資料庫池租用資料庫（首次讀取連線字串或名稱時建立，命名為 `<名稱>_unit_<序號>_<執行 id>`）；每次租用皆為空庫，歸還時清除所有資料表。
- **MySQL／MariaDB 編碼與嚴格模式**：測試資料庫會以 `utf8mb4` 建立，請確認 MySQL 維持預設嚴格 `sql_mode`（非嚴格模式會靜默截斷或替換值，掩蓋長度與字元集缺陷）。
- **SQLite 專屬測試**：僅適用於 SQLite 的測試會標註 `[SqliteOnlyFact]` 或 `[SqliteOnlyTheory]`，在實機後端會以 `SQLite-only:` 開頭的理由自動略過。

資料庫池在測試結束時自動清理。若執行途中意外中止而殘留測試庫（在 MySQL／MariaDB 上，因連線仍開啟而刪除失敗的測試資料庫也會存留至連線關閉），可執行以下指令清除殘留資料庫：

```bash
STRUO_TEST_BACKEND=<後端> STRUO_TEST_DROP_LEFTOVERS=1 dotnet test --filter "FullyQualifiedName~Drop_leftover_databases_on_request"
```

::: warning 勿於共用測試伺服器並行清理
此指令會強制刪除所選後端上其他執行所遺留的測試資料庫，請勿在同一伺服器仍有其他測試套組執行時使用。
:::

### 核心測試使用專屬 Fixture

`tests/Struo.Tests.Fixtures` 是專為核心測試建立的小型內容專案，涵蓋核心必須支援的各種資料模型形狀：

- 具備翻譯 sidecar、版本紀錄與軟刪除的文章（`fxArticle`）
- 透過含額外 payload 的 junction 關聯的標籤（`fxTag`）
- 自我參照的分類樹
- 以 `Hidden` 欄位儲存清單、陣列、字典與自訂類別的 stash
- 在翻譯 sidecar 上宣告 `Hidden` 清單欄位的詞彙表
- 兩個純類別（分別作為 `Repeater` 子型別與 stash 自訂類別）

此專案附帶兩支 migration，並由 `tests/Struo.Tests` 透過 `ContentAssemblyEnvBootstrap` 固定指定為內容組件。其集合帶有 `fx` 前綴、資料表命名為 `fx_*`，不會出現在任何正式發布主機中，也絕不與 fork 的業務集合撞名。核心測試完全不參照 `templates/`（`tests/Struo.Tests.Template` 有對應守衛測試），因此移除範例無須更動 `tests/`（步驟見[第 23 章：部落格範例導覽](23-sample-walkthrough.md)）。

### 規則守衛測試

以下測試專門用於固定系統不變式與契約，而非驗證單一功能：

- **`SqliteTestDatabaseUsageTests`**：確保所有單元測試都透過 `TestBackend.CreateUnitDatabase()` 取得資料庫以支援後端切換，攔截直接使用 `SqliteTestDatabase` 的測試（僅允許 `Struo.Tests.Support` 與各專案頂層 `Support/` 目錄使用）。
- **`CodeCitationConventionTests`**（`tests/Struo.Tests.Template`）：確保手冊與程式碼中的引用皆指向程式建構，而非行號。
- **`TemplateInvariantsTests.Host_project_has_no_project_reference_into_templates`**（`tests/Struo.Tests.Template`）：確認 `Struo.Api` 未參照 `templates/` 底下的任何專案。安裝部落格範例不會讓這個或任何其他守衛測試失敗，把安裝好的檔案提交進 fork 也同樣不影響測試與 CI。
- **`OptionsValidationTests`**：啟動真實主機流程，驗證設定錯誤（缺少連線字串、`Query:MaxLimit` 為 `0`、啟用 OIDC 但缺 `ClientId`）會在啟動當下即失敗，而非延至第一個請求。
- **`CoreSchemaSnapshotTests`**：將核心 schema 鎖定於版控快照（詳見下方「Schema 契約」）。

### 測試自訂搜尋提供者與寫入通知

針對保留給 fork 實作的兩個擴充介面，測試套件提供對應的測試替身（詳見[第 18 章：擴充點](18-extension-points.md)）：

- **`ScriptedSearchProvider`**：將腳本化的 `SearchOutcome` 接入 `ISearchProvider`，同時記錄收到的每筆 `SearchRequest`。
- **`RecordingItemChangeListener`**：記錄每次 `OnChangedAsync` 呼叫，並支援掛載腳本化回呼。

## 前端測試

前端測試使用 Vitest，本節所有指令均於 `frontend/` 目錄下執行：

- **測試設定**：定義於 `frontend/vite.config.ts` 的 `test` 區塊（環境為 `jsdom`，啟用 `globals`、`restoreMocks`、`clearMocks`，`setupFiles` 指向 `vitest.setup.ts`）。
- **檔案擺放**：元件與 `lib/` 的 `*.test.ts` 就近置於原始碼旁；跨檔案守衛測試主要位於 `frontend/tests/`，語系測試則置於 `frontend/src/locales/`。

四個核心前端守衛測試：

- **`frontend/tests/iconCoverage.test.ts`**：掃描 `frontend/src/`，確認所有出現的 `pi-` 圖示 token 皆於 `ICON_MAP` 有對應鍵值。
- **`frontend/src/locales/locales.test.ts`**：確認 `zh-TW` 與 `en` 兩份語系目錄的鍵集合完全對稱。
- **`frontend/tests/coreLabels.test.ts`**：比對 `schema/core-collections.json` 與語系檔的 `core` 命名空間，確保每個核心集合、欄位、關聯、選項與群組在 `en` 皆與伺服器相符、在 `zh-TW` 皆有翻譯。
- **`frontend/tests/schemaContract.test.ts`**：將 `schema/` 下兩份 JSON 檔直接輸入真實的欄位介面 registry，驗證前後端欄位型別一致（見下方「Schema 契約」）。

::: warning 單元測試不含 TypeScript 型別檢查
`pnpm test` 僅執行 Vitest；完整的型別檢查需執行 `pnpm build`（`vue-tsc -b && vite build`）。單元測試通過並不代表 TypeScript 型別正確。
:::

## 端到端測試

端到端測試使用 Playwright（設定於 `frontend/playwright.config.ts`，`workers: 1`），分為兩個專案：

- **`core`（`pnpm e2e`）**：`testDir` 為 `./e2e` 並透過 `testIgnore: '**/e2e/sample/**'` 排除範例，在未啟用任何內容集合的狀態下執行。
- **`sample`（`pnpm e2e:sample`）**：`testDir` 為 `./e2e/sample`，需先依[第 23 章](23-sample-walkthrough.md)執行 `./struo sample:install`、`./struo migrate` 並啟動主機（以 `--list` 檢視共 9 個 spec 檔、16 項測試）。設定檔僅在 `e2e/sample/` 存在時註冊此專案；刪除 `e2e/sample/` 後僅剩 `core`。
- **`pnpm e2e:all`**：同時執行兩個專案。

執行環境說明：

- **本機開發模式（未設 `E2E_BASE_URL`）**：`use.baseURL` 預設為 `http://localhost:5173`，`webServer` 僅啟動前端 dev server（`pnpm dev`，`reuseExistingServer: true`），不會自動啟動 API 或資料庫。請事先啟動 API 與已完成 `migrate`（植入 bootstrap 管理員）的資料庫。
- **指向已部署環境（設定 `E2E_BASE_URL`）**：不啟動 dev server，`E2E_API` 必須位於同一主機以共享認證 cookie。帳密覆寫與前置條件詳見 `frontend/e2e/README.md`。

在 API 與資料庫就緒的情況下，可於本機一次執行前端測試、建置與核心 E2E：

```
cd frontend && pnpm test && pnpm build && pnpm e2e
```

## Schema 契約

管理後台所依賴的 schema 契約由兩份納入版控的 JSON 快照組成：`schema/core-collections.json` 記錄七個框架集合的 `GET /api/schema` 傳輸格式，`schema/interfaces.json` 記錄所有宣告的欄位介面與關聯介面成員。另外還有 `schema/core-graphql.graphql`，以 SDL 記錄框架集合的 GraphQL schema。

- **後端驗證**：`CoreSchemaSnapshotTests` 驗證上述三份快照皆與程式碼一致（其中 `CoreGraphQlSchema_MatchesCommittedSnapshot` 檢查 GraphQL SDL，前端不讀取該檔）。
- **前端驗證**：`schemaContract.test.ts` 將兩份 JSON 快照直接傳入真實的 registry 與型別解析邏輯進行驗證，而非在測試中重複宣告預期值。

這項契約測試直接併入 `dotnet test` 與 `pnpm test`，無須額外指令。修改核心 schema 後請依下列指令重新產生快照（完整規則見 `schema/README.md`）：

```bash
UPDATE_SCHEMA_SNAPSHOT=1 dotnet test --filter CoreSchemaSnapshot
```

```powershell
$env:UPDATE_SCHEMA_SNAPSHOT = 1
dotnet test --filter CoreSchemaSnapshot
Remove-Item Env:UPDATE_SCHEMA_SNAPSHOT
```

::: warning PowerShell 務必清除環境變數
在 PowerShell 中設定 `$env:UPDATE_SCHEMA_SNAPSHOT` 後，請務必執行 `Remove-Item Env:UPDATE_SCHEMA_SNAPSHOT`。否則該變數會持續留存在目前的終端機 session 中，導致後續每次 `dotnet test` 都靜默覆寫快照而非進行驗證。
:::

## 手冊建置關卡

在 `docs/` 下執行 `pnpm build` 包含四個連續檢查階段，任一失敗即中止建置：

1. `vitepress build`：建置站台並解析所有章節連結。
2. `check-rendered-chapters.mjs`：確認每一章皆實際渲染出內容而非空白頁。
3. `check-table-width.mjs`：阻擋超過 4 欄的表格，以及顯示寬度超過 60 的儲存格（CJK 字元寬度計為 2）。
4. `capture/capture.mjs --check`：不連網檢查手冊中所有實測擷取區塊的標記完整性，並驗證中英兩版逐位元組一致。

同一目錄下的 `pnpm test`（`node --test "scripts/**/*.test.mjs"`）則執行守衛腳本本身的單元測試。CI 會執行它，但它不屬於下方的五道基本關卡。

## CI 執行的工作

`.github/workflows/ci.yml` 定義了七個 job。`backend`、`frontend`、`docs`、`docker` 與 `e2e` 會在推上 `main`、每個 pull request 與手動觸發時執行；`sonar-backend` 與 `sonar-frontend` 於相同時機觸發但附帶額外條件。

| Job | 執行目錄 | 核心驗證內容 |
|---|---|---|
| `backend` | 儲存庫根目錄 | Release 建置與 `dotnet test`（僅 SQLite，實機測試略過） |
| `frontend` | `frontend/` | 鎖定版安裝、`pnpm test`、`pnpm build`（含 `vue-tsc`） |
| `docs` | `docs/` | 鎖定版安裝、腳本 `pnpm test`、四段式 `pnpm build` |
| `docker` | 儲存庫根目錄 | 建置兩映像、Trivy 掃描、單容器與 Compose smoke test |
| `e2e` | `frontend/` | 以隨機密碼起 Compose，對 `:8080` 執行 `pnpm e2e` |
| `sonar-backend` | 儲存庫根目錄 | 收集覆蓋率並送交 SonarQube Cloud（須設定變數與 secret） |
| `sonar-frontend` | `frontend/` | 產生 LCOV 覆蓋率並送交 SonarQube Cloud |

各工作實際執行的指令與流程如下：

- **`backend`**：執行 `dotnet restore`、`dotnet build --no-restore --configuration Release`、`dotnet test --no-build --configuration Release --verbosity normal`（因未設定 `STRUO_TEST_*` 與 `STRUO_TEST_BACKEND`，僅執行 SQLite 測試）。另外在範本儲存庫中（僅範本儲存庫執行，fork 不執行），最後兩步會檢查主機的 `Content/` 與 `Migrations/` 維持空白，並實際執行 `./struo sample:install`、建置主機，以及 `migrate`、`migrate:status` 與 `migrate:check`。
- **`frontend`**：執行 `pnpm install --frozen-lockfile --ignore-scripts`、`pnpm test`、`pnpm build`（`vue-tsc -b && vite build`，於建置階段完成 TypeScript 型別檢查）。
- **`docs`**：執行 `pnpm install --frozen-lockfile --ignore-scripts`、`pnpm test`，接著執行四段式的 `pnpm build`。
- **`docker`**（不需任何 secret，fork PR 與 Dependabot 皆可完整執行）：
  - 建置並標記 `struo-api:ci` 與 `struo-admin:ci`（不同於[第 20 章](20-deployment.md)本機慣用的 `:local` 標籤）。
  - API 映像以 SQLite（`Data Source=/app/App_Data/struo-ci.db` 掛載於具名 volume `struo-ci-data`）執行 `migrate`，隨後啟動 API 並輪詢 `/health/ready`。
  - 後台映像啟動後輪詢首頁，確認回應包含 `assets/index-` 以驗證靜態資源可經 nginx 存取。
  - Trivy 掃描兩個映像：凡有上游修補版本的 `HIGH` 或 `CRITICAL` 漏洞即阻擋合併（尚無修補版本者忽略）。
  - 最後以 `docker compose up --wait` 啟動整套 Compose stack，依序驗證 `8081` 埠的 `/health/ready`、`8080` 埠的 `assets/index-`，以及經 nginx 轉送的匿名 `/api/config`；失敗時先輸出 `docker compose logs`，結束一律執行 `docker compose down --volumes`。
- **`e2e`**（不依賴 `docker` job 且不需 secret）：
  - 安裝前端依賴與 Playwright Chromium，以隨機 `STRUO_ADMIN_PASSWORD` 啟動 `docker compose up --wait`。
  - 將 `E2E_BASE_URL` 與 `E2E_API` 皆指向 `http://localhost:8080`（經 admin 容器共享來源與 cookie）、`E2E_PASSWORD` 設為同一隨機密碼，執行 `pnpm e2e`（list + HTML reporter，保留失敗 trace）。
  - 失敗時印出 `docker compose ps` 與 `logs` 並上傳 `playwright-report/` 與 `test-results/` 產物（通過時不上傳）；結束一律執行 `docker compose down --volumes`。

::: details 進階細節：Trivy SARIF 上傳條件與 SonarQube Cloud Job
- **Trivy SARIF 上傳**：阻擋性掃描會在所有環境執行，但上傳 SARIF 至 Security 分頁（code scanning）僅在公開儲存庫的 push 與同儲存庫 PR 執行（私有儲存庫缺少 GitHub Advanced Security 時上傳會失敗；已啟用 code scanning 的私有儲存庫可移除 `sarif-gate` 步驟中的 `github.event.repository.private` 條件）。
- **`sonar-backend` 與 `sonar-frontend`**：皆需要 `SONAR_TOKEN` secret 及儲存庫變數 `SONAR_ORGANIZATION`、`SONAR_BACKEND_PROJECT_KEY`、`SONAR_FRONTEND_PROJECT_KEY`。未設 `SONAR_ORGANIZATION`、Dependabot 更新，或來自外部 fork 的 PR 都會略過。
  - `sonar-backend` 依 `.config/dotnet-tools.json` 還原 `dotnet-sonarscanner` 與 `dotnet-coverage`，依序執行 `begin`、建置、`dotnet dotnet-coverage collect` 包覆 `dotnet test` 產出 `coverage.xml`，最後 `end` 送出。
  - `sonar-frontend` 執行 `pnpm install --frozen-lockfile --ignore-scripts` 與 `pnpm vitest run --coverage --coverage.reporter=lcov`，再透過以 commit SHA 鎖定（由 Dependabot 更新）的 `sonarqube-scan-action` 上傳。
:::

## 五道基本關卡（Standing Gates）

推送變更前應執行的五個標準驗證關卡：

- `dotnet build`
- `dotnet test`
- `frontend/` 目錄下的 `pnpm test`
- `frontend/` 目錄下的 `pnpm build`
- `docs/` 目錄下的 `pnpm build`

僅更動單一區域時執行對應關卡即可；若單次變更跨越後端、前端或手冊其中兩個以上區域，推送前應跑完所有五個關卡。`docs/` 的 `pnpm test`、`docker`、`e2e`、`sonar-backend` 與 `sonar-frontend` 雖於 CI 執行，但不計入這五道基本關卡。

## CI 刻意不執行的項目

- **`pnpm e2e:sample` 與 `pnpm e2e:all`**：CI 的 `e2e` job 僅執行核心的 `pnpm e2e`，因為 `sample` 專案需先執行 `./struo sample:install` 與 `./struo migrate` 安裝部落格範例，而出廠範本預設不含範例程式碼（`backend` job 的最後一步會驗證範例的安裝、建置與 migration 檢查，但這一步只在範本儲存庫執行）。凡涉及範例前端流程的修改，合併前請於本機手動驗證。
- **實機資料庫測試**：CI 未設定任何 `STRUO_TEST_*` 連線，因此實機測試在 CI 中一律顯示為略過。
- **獨立 Schema 契約 Job**：不需額外建立 job，前後端契約驗證已分別內建於 `backend`（`dotnet test`）與 `frontend`（`pnpm test`）之中。

## 接下來

測試與 CI 說明到此結束。接下來請參閱[第 23 章：部落格範例導覽](23-sample-walkthrough.md)，逐一檢視部落格範例如何運用各項核心機制。
