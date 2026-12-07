# StruoCMS

[![CI](https://github.com/jimmy-yu-UU/struo-cms/actions/workflows/ci.yml/badge.svg)](https://github.com/jimmy-yu-UU/struo-cms/actions/workflows/ci.yml)

StruoCMS 是一個 headless CMS template，建構於 .NET 10 與 SqlSugar 之上，已完整驗證的資料庫包含 PostgreSQL、SQL Server、MySQL 與 MariaDB，並提供以 Vue 3 打造的單頁管理後台。Fork 之後，您只需在自己的專案中宣告內容集合，StruoCMS 便會將其轉化為資料表結構、API 與管理介面。`./struo project:init <名稱>` 會為您的 fork 設定專屬的方案檔名稱、user-secrets 識別碼與預設專案名稱。

內容模型完全由您定義：全新安裝的 StruoCMS 不包含任何預設內容集合，Article、Tag、Category 等集合皆由您自行宣告。可執行 `./struo sample:install`，選擇性地將一組小型部落格範例（Article、Tag、Category 等實體及其 migration）複製到主機專案，展示如何運用核心機制建立自訂集合；複製後的檔案即屬於您，可自行保留、修改或刪除。

> [!NOTE]
> **專案狀態**：StruoCMS 目前是 1.0 的候選版本（release candidate）：1.0 規劃的功能已全部完成，正式版之前只進行修正。修正仍可能是破壞性變更（例如設定鍵預設值、資料表結構或 API 端點格式異動）。現行版本與所有破壞性變更皆記錄於[版本紀錄](CHANGELOG.zh-TW.md)；將新版核心合併至您的 fork 前，請務必逐項核對影響範圍。

## 核心功能

- **集合引擎**：只需宣告帶有 attribute 的 C# entity，StruoCMS 即可由單一定義推導出資料表結構、REST 端點、GraphQL schema、查詢 DSL 與後台表單畫面。
- **REST 與 GraphQL API**：兩者皆由同一份集合 metadata 自動產生；所有 REST 回應均採用統一回應格式。
- **身分驗證與角色式權限（RBAC）**：支援 cookie 與 bearer token 驗證、Argon2id 密碼雜湊，以及預設關閉的 OpenID Connect（OIDC）單一登入；讀取、寫入與刪除權限以集合為單位授予。
- **檔案與媒體管理**：支援本機硬碟或 S3 相容儲存後端，並於檔案下載時提供即時圖片轉換。
- **版本紀錄與軟刪除**：兩者皆為核心功能，可依個別集合需求獨立啟用或停用。
- **多語內容、網站設定與品牌**：欄位支援依語系獨立儲存翻譯；網站設定與品牌資訊由全站共用，super-admin 可直接於後台修改。
- **管理後台**：整合上述所有功能的 Vue 3 單頁應用程式。

## 快速開始

### 方式一：使用 Docker Compose 啟動完整服務

這是最快速的開發與測試啟動方式，僅需安裝 Docker 與 Compose。

> [!IMPORTANT]
> 首次啟動前，請先複製 `.env.example` 為 `.env` 並設定 `STRUO_ADMIN_PASSWORD`（建議同時更換 `STRUO_ADMIN_EMAIL` 預設值）。若未設定密碼，Compose 會拒絕啟動。

```bash
cp .env.example .env
# 編輯 .env，設定 STRUO_ADMIN_PASSWORD（並更換 STRUO_ADMIN_EMAIL）

docker compose up -d --build
docker compose ps   # 等待 postgres、redis 與 api 皆顯示 (healthy)
```

啟動完成後，開啟 `http://localhost:8080` 並使用 `STRUO_ADMIN_EMAIL`（預設為 `admin@admin.com`）與您設定的密碼登入；API 服務位於 `http://localhost:8081`。首次啟動時，系統會自動執行資料庫 migration 並建立此管理員帳號。

- **自訂連接埠**：若預設埠號已被佔用，可在 `.env` 中覆寫 `STRUO_ADMIN_PORT`、`STRUO_API_PORT`、`STRUO_PG_PORT` 或 `STRUO_REDIS_PORT`。
- **HTTPS 與 `Secure` Cookie**：此組態以正式環境（Production）模式執行，session cookie 帶有 `Secure` 屬性。本機透過 `http://localhost` 登入可正常運作；若以其他主機名稱連線，前方必須配置 HTTPS。
- **資料保留與清除**：`docker compose down` 會保留資料庫與上傳檔案的 volume；`docker compose down -v` 則會一併清除所有資料。

> [!WARNING]
> 預設情況下，所有連接埠僅綁定於 `127.0.0.1`。若設定 `STRUO_BIND_ADDRESS=0.0.0.0`，會將服務連同固定的開發密碼及未設密碼的 Redis 一併暴露於網路上。

### 方式二：僅啟動基礎服務，於本機執行 API 與後台

進行程式碼開發或有客製化需求時，可僅透過 Compose 啟動 PostgreSQL 與 Redis，並在本機執行後端與前端。

**先決條件**：.NET SDK 10.0.x、Node.js 24、pnpm 10.x、Docker 與 Compose。

> [!NOTE]
> Compose 執行任何指令都會解析整份 `docker-compose.yml`，因此即使不啟動 `api` 服務，仍須先在 `.env` 或環境變數中設定非空的 `STRUO_ADMIN_PASSWORD`。

```bash
# 1. 啟動 PostgreSQL 與 Redis
docker compose up -d postgres redis

# 2. 建立本機設定檔（已列入 .gitignore，不會提交）
cp src/Struo.Api/appsettings.Development.json.example src/Struo.Api/appsettings.Development.json

# 3. 建立資料表與初始資料（執行前需先於設定檔或環境變數設定管理員密碼）
./struo migrate    # Windows 上用 .\struo migrate

# 4. 啟動 API（監聽 http://localhost:5221）
./struo

# 5. 另開終端機，啟動管理後台（監聽 http://localhost:5173，並將 /api 代理至 :5221）
cd frontend
pnpm install
pnpm dev
```

開啟 `http://localhost:5173` 登入管理後台。管理員帳號由 `migrate` 指令植入，執行前須設定 `Auth__BootstrapAdmin__Password`（或設定檔內的對應鍵），並建議一併設定 `Auth__BootstrapAdmin__Email` 以替換預設值；未執行 `migrate` 前，API 會拒絕啟動。

完整操作步驟（包含連接埠覆寫與健康檢查確認）請參閱[第 3 章：快速開始](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/03-getting-started)。

## 系統架構

後端包含四個單向依賴的專案（`Struo.Domain`、`Struo.Application`、`Struo.Infrastructure`、`Struo.Api`），並搭配獨立的 `frontend/` workspace 與 `schema/` 契約快照。詳細分層與核心邊界說明請參閱[第 2 章：系統架構](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/02-architecture)。

## 文件

完整技術手冊發佈於[官方網站](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/)，提供英文與繁體中文逐章對照：

- **初次認識**：從[第 1 章：StruoCMS 是什麼](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/01-what-is-struocms)開始閱讀。
- **Fork 後初始化**：請依序完成[第 25 章：Fork 之後要做的事](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/25-after-forking)。
- **AI 開發協作**：使用 AI coding agent 開發前，請先閱讀 [`AGENTS.md`](AGENTS.md)。

## CI 與 SonarQube Cloud

`.github/workflows/ci.yml` 中的 `sonar-backend` 與 `sonar-frontend` 兩個 job 會將程式碼送至 SonarQube Cloud 進行分析。若要在 fork 中啟用，請設定儲存庫變數 `SONAR_ORGANIZATION`、`SONAR_BACKEND_PROJECT_KEY`、`SONAR_FRONTEND_PROJECT_KEY` 以及 secret `SONAR_TOKEN`；未設定 `SONAR_ORGANIZATION` 時，這兩個 job 會自動略過。

## 授權

StruoCMS 採用 [MIT 授權](LICENSE)。容器映像中宣告授權非 MIT、ISC、BSD 或 0BSD 的第三方元件，其授權條款列於 [`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md)（API 映像）與 [`frontend/THIRD-PARTY-NOTICES.md`](frontend/THIRD-PARTY-NOTICES.md)（管理後台映像）；上述檔案並非映像內容的完整清單。

---

[English](README.md)
