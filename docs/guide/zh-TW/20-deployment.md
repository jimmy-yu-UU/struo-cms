# 20. 部署

將 API 專案（`Struo.Api`）與後台 SPA 部署到正式環境時，必須清楚掌握哪些設定錯誤會被靜默忽略、哪些會導致啟動立即失敗。本章前半段整理正式環境的部署檢查清單與快速失敗機制，後半段說明兩個容器映像的打包內容、環境需求，以及維運人員需自行負責的基礎設施項目。

## 正式環境檢查清單

以下每一項都是正式環境中容易忽略、但後果嚴重的設定。各設定鍵的完整定義請參閱[第 4 章：設定參考](04-configuration.md)，這裡聚焦於部署時的實際影響。

### 新版 API 上線前先執行 `migrate`

`Database:MigrateOnStartup` 預設為 `false`。只要資料庫仍有待套用的 migration，API 就會拒絕啟動（詳見下方「啟動時會快速失敗的項目」）。標準部署流程應在新版 API 啟動前執行一次 `migrate`（透過一次性 job、init container，或 `docker run --rm … <image> migrate`）；若希望 API 啟動時自行套用，可將 `Database__MigrateOnStartup` 設為 `true`。

::: tip 多副本部署的建議做法
- **獨立執行一次 `migrate`**：當系統有一個以上副本時，建議將 `migrate` 設為獨立的部署前置步驟，完成後再啟動新版 API，避免多個副本同時開啟 `MigrateOnStartup`。開啟 `MigrateOnStartup` 時，Kestrel 要等到所有 migration 完成後才會開始監聽；若 migration 指令執行數分鐘，容器編排器的存活探測可能會在中途把容器重啟或殺掉，獨立執行會更安全。
- **多副本同時開啟 `MigrateOnStartup` 的行為**：各副本會在 migration 鎖上排隊，由單一副本負責套用；等待超過 `Database:MigrationLockTimeoutSeconds` 的副本會啟動失敗。SQLite 與 Oracle 不支援 migration 鎖，務必確保同一時間只有單一處執行 `migrate`。
- **PostgreSQL 與 MySQL／MariaDB 的鎖範圍**：PostgreSQL 的鎖屬於 session 層級的 advisory lock；若經過交易模式的連線池（例如 PgBouncer），取得鎖與釋放鎖可能被分配到不同的伺服器 session，因此 `migrate` 必須直接連線至資料庫。MySQL／MariaDB 的遷移鎖在同一台伺服器上是以鎖名稱（含 `TablePrefix`）區分，因此同一台伺服器上使用相同前綴的不同資料庫若同時執行 `migrate`，彼此會互相等待。
:::

::: danger Migration 無法自動回滾
Migration 只會向前推進，系統不提供回滾命令。每次執行 `migrate` 之前請務必備份資料庫。此外，正式環境啟動時不會執行結構比對檢查，建議在 `migrate` 完成後手動執行一次 `migrate:check`。命令與鎖的完整機制見[第 21 章：資料庫結構管理與升級](21-schema-and-upgrades.md)。
:::

命令列工具會從 content root 讀取設定檔（預設為目前工作目錄，可使用 `--contentRoot <目錄>` 指定）。請在包含 `appsettings.json` 的目錄執行 `migrate`，或明確加上 `--contentRoot`。執行植入（seed）migration 時，輸出的最後一行會明確指出是否建立了管理員帳號：

- `Bootstrap admin created: <email>.`
- `No bootstrap admin was created: Auth:BootstrapAdmin:Email is not set.`（後方會附上實際讀取設定檔的目錄路徑）

### SQL Server：開啟 `READ_COMMITTED_SNAPSHOT`

::: warning 避免多語內容並行寫入死結
使用 SQL Server 時，資料庫必須啟用 `READ_COMMITTED_SNAPSHOT`。若未啟用，並行寫入含有翻譯資料的集合（即使是不同項目）時，各交易的讀取會等待其他尚未提交的資料列，進而觸發死結循環（涉及兩個以上連線），導致 SQL Server 以錯誤碼 `1205` 中止其中一筆交易。
:::

請在沒有其他連線存取該資料庫時（API 啟動前或維護時段）執行一次以下指令：

```sql
ALTER DATABASE [your_database] SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE;
```

- `WITH ROLLBACK IMMEDIATE` 會立即回滾資料庫上所有未完成的交易。
- Azure SQL Database 預設已開啟此設定。
- API 不會自動修改此設定；在 migration 步驟完成後，主機會讀取一次該旗標，若為關閉狀態會記錄一筆包含 `READ_COMMITTED_SNAPSHOT` 與上述 SQL 語句的警告（不會中斷啟動）。其他資料庫後端不執行此檢查。

### 資料庫連線：TLS、連線池大小與密鑰管理

不同資料庫驅動程式的 TLS 憑證驗證設定各有差異：

| 資料庫 | 正式環境建議設定 | 僅驗證憑證（不比對主機名） | 不驗證憑證／明文 |
|---|---|---|---|
| PostgreSQL | `SSL Mode=VerifyFull` | `SSL Mode=VerifyCA` | `Require`、`Prefer`（預設）、`Disable` |
| SQL Server | `Encrypt=Mandatory;TrustServerCertificate=False` | — | `Encrypt=Optional`/`False`、`TrustServerCertificate=True` |
| MySQL／MariaDB | `SSL Mode=VerifyFull` | `SSL Mode=VerifyCA` | `Required`、`Preferred`（預設）、`None` |

- **PostgreSQL 補充說明**：
  - 若伺服器使用私有 CA 或託管服務專屬 CA，需加上 `Root Certificate=/path/to/ca.crt`。
  - `SSL Mode=Require` 僅加密而不驗證憑證（即使加上 `Root Certificate` 亦然），無法防範中間人攻擊；未設定時預設為 `Prefer`，若伺服器未提供 TLS 會靜默降級為明文；`Disable` 則為純明文，僅限於私有網路且伺服器允許非 TLS 連線時使用。
  - 若未使用 Kerberos，建議加上 `GSS Encryption Mode=Disable`，避免驅動程式每次建立新實體連線時先嘗試 GSS 加密而增加延遲（migration 鎖的連線不經連線池，因此每次 `migrate` 都會重複承受此延遲）。
- **SQL Server 補充說明**：`Encrypt=Mandatory` 為驅動程式預設值，搭配 `TrustServerCertificate=False` 可同時加密並驗證憑證；`Encrypt=Strict` 使用 TDS 8.0，效果相同並會忽略 `TrustServerCertificate`。
- **MySQL／MariaDB 補充說明**：連線字串必須維持驅動程式的預設值 `UseAffectedRows=false`（讓資料庫回報符合 `WHERE` 條件的列數），不要改為 `true`，否則沒有版本欄位的軟刪除集合在無異動更新時會誤判為找不到資料。

::: danger 保護連線字串與驗證伺服器憑證
- 連線字串包含資料庫密碼，請務必透過環境變數（`Database__ConnectionString`）或密鑰管理服務注入，切勿寫入容器映像或版控檔案中。
- 在正式環境中，若 PostgreSQL、SQL Server 或 MySQL／MariaDB 的連線字串未啟用伺服器憑證驗證，主機啟動時會記錄一筆警告（指出設定名稱與建議值，不會印出連線字串、主機或帳密）。
- 每個 API 服務行程最多會開啟 `Maximum Pool Size` 條連線（Npgsql 預設 `100`）。部署前請確認 `Maximum Pool Size × 副本數` 低於資料庫伺服器的 `max_connections`，並為 `migrate` job 與維運工具預留連線空間。
:::

::: details 進階細節：正式環境 TLS 警告的豁免條件
當連線字串中所有主機皆為本機位址時，主機不會記錄 TLS 警告，包括：`localhost`、`127.0.0.1`、`::1`、Unix socket，以及 SQL Server 的 `(local)`、`.` 與 `(localdb)`。SQL Server 的具名管道或共用記憶體連線，僅在主機為上述本機位址之一時才視為本機；連往其他機器的管道仍屬網路傳輸，依然會觸發警告。格式無法解析的連線字串會略過此檢查（由連線階段自行報錯）；SQLite 與 Oracle 不執行此檢查。

根目錄的 `docker-compose.yml` 會觸發此警告，因為資料庫位於同一個 Docker 網路的獨立容器中且未設定 TLS（這與未設密碼的 Redis 屬相同的本機開發取捨）。正式環境務必改用驗證憑證的模式。
:::

### 第一次 `migrate` 前設定 bootstrap 管理員密碼

`Auth:BootstrapAdmin:Password` 僅在核心的 seed migration **第一次**執行時用來建立初始管理員帳號；帳號建立後再修改此設定，不會影響已存在的帳號。若 `migrate` 以獨立 job 執行，`Auth__BootstrapAdmin__*` 必須設於該 job 的環境中，API 容器的環境變數不會參與植入流程。

::: warning Bootstrap 帳號規則與預設 Email 警告
- 範本不內建預設密碼，也不會自動產生密碼。建立帳號時密碼不得為空，必須符合 `Auth:Password` 規則，且不可為 `admin`。
- 當 seed 即將執行且 `Auth:BootstrapAdmin:Email` 有值時，若密碼為空或強度不足，`migrate`、`migrate:preview` 與開啟 `Database:MigrateOnStartup` 的啟動都會拒絕執行，錯誤訊息會指出 `Auth__BootstrapAdmin__Password`。
- 若將 `Auth:BootstrapAdmin:Email` 清空，則不植入管理員帳號，也不檢查密碼。已完成植入的資料庫不受影響，帳號建立後即可移除密碼設定。
- 請一併修改預設的 `admin@admin.com`。在正式環境中，若 seed 使用 `admin@admin.com` 建立帳號，或每次啟動時偵測到仍有啟用中的帳號使用此 email（包含先前已建立的帳號），都會記錄警告（僅顯示地址，不印出密碼）。請於後台修改該帳號的 email，或建立新管理員後停用此帳號。
- 根目錄的 Compose 檔會讀取 `STRUO_ADMIN_PASSWORD`，未設定時將拒絕啟動。
:::

### 登入速率限制：帳號層預設開啟、IP 層視網路拓樸而定

- **帳號層節流（`RateLimiting:LoginAccount`）**：預設啟用，可直接阻擋針對單一帳號的暴力破解嘗試。
- **IP 層節流（`RateLimiting:Login`）**：預設關閉。由於它以 `Connection.RemoteIpAddress` 分桶，若位於反向代理後方卻未正確設定 `ForwardedHeaders`，所有用戶端看起來都會是代理伺服器的 IP；即使代理設定正確，共用單一對外 NAT 的辦公室也會落入同一個限流桶。
- **並行上限（`RateLimiting:LoginConcurrency`）**：屬於服務行程層級的 CPU 防護機制，用於過載保護（load shedding）。在大量密碼登入請求湧入時，正常登入也可能收到 `429`（SSO 流程不受影響）。實務上應由前置反向代理或 WAF 攔截異常流量，並依主機規格調整 `PermitLimit` 與 `QueueLimit`。

各層節流的詳細行為見[第 16 章：認證與 SSO](16-authentication.md)的「登入速率限制」一節。

### 反向代理後方必須啟用 `ForwardedHeaders`

除非將 `ForwardedHeaders:Enabled` 設為 `true`，否則 API 一律忽略 `X-Forwarded-For`、`X-Forwarded-Proto` 與 `X-Forwarded-Host`。在反向代理後方若未啟用，會導致：

- `Connection.RemoteIpAddress` 永遠是代理伺服器的位址，影響 IP 層登入限流及所有依賴用戶端 IP 的邏輯。
- 當 TLS 終結於代理伺服器時，請求 scheme 會停留在 `http`，導致 OIDC 組合出會被提供者拒絕的 `http` 重新導向網址。

設定步驟如下：

1. 設定 `ForwardedHeaders__Enabled=true`。
2. 在 `ForwardedHeaders__KnownProxies__0`（IP 位址）或 `ForwardedHeaders__KnownNetworks__0`（CIDR 範圍）中列出受信任的代理。若開啟旗標卻未填寫任何清單，或格式有誤，主機將拒絕啟動並於錯誤訊息中指出對應設定鍵。API 前方無代理時請維持關閉。
3. `ForwardedHeaders:ForwardLimit` 是用戶端與 API 之間的代理層數（預設 `1`）。負載平衡器 → nginx → API 時有兩層，請設 `ForwardedHeaders__ForwardLimit=2`，且鏈上每一層代理都必須列在 `KnownProxies` 或 `KnownNetworks` 中。若 `ForwardLimit` 過小或其中一層不受信任，API 會停在該層位址並誤將其視為用戶端 IP，導致 IP 層限流失效。

::: danger 避免標頭偽造與不當信任網段
- **勿信任共用 Docker 網路與直接暴露 API 埠**：當後台映像位於 API 前方時，API 的代理即為該 nginx 容器。請僅列出該容器的 IP，或將兩者置於專屬網路後信任該專屬網段，切勿信任共用 Docker 網路（它包含 bridge 閘道，經由已發布埠口進來的請求會透過閘道到達 API，進而可偽造 `X-Forwarded-*`）。當 API 位於 nginx 後方時，完全不要對外發布 API 連接埠。
- **當後台 nginx 直接面向用戶端（無前置 TLS 代理）**：
  - **預設轉發行為與風險**：後台映像的 nginx 預設會原樣轉送前置代理傳來的 `X-Forwarded-Proto`，未收到時才改用自身連線的 `$scheme`。若無前置 TLS 代理而由用戶端直連此 nginx，用戶端就能自行偽造 `X-Forwarded-Proto: https`。
  - **建議改法**：修改 `frontend/nginx/default.conf.template`，將全部四處 `proxy_set_header X-Forwarded-Proto` 中的 `$struo_forwarded_proto` 改為 `$scheme`，如此才可安全地將此容器列入 `KnownProxies`／`KnownNetworks`。
  - **未修改時的後果**：請勿將此容器列入受信任代理；此時 API 會一併忽略 `X-Forwarded-For`，所有用戶端皆顯示為 nginx 容器 IP，若啟用 `RateLimiting:Login` 會全部共用同一個限流桶。
:::

### `Redis:ConnectionString`：多副本或需保留 session 時必設

留空時，session 狀態（cookie 對應的 ticket 與 `RateLimiting:LoginAccount` 計數器）會退回應用程式行程內的記憶體快取。這僅適用於單一副本且不介意重啟後全員重新登入的情境。

若部署多個副本，或希望 session 在服務重啟後繼續有效，就必須設定 `Redis:ConnectionString`：

- **多副本一致的 session 與登入節流**：設定 Redis 後，登入嘗試計數改由跨副本共用的 Redis 原子計數器維護（Redis 無法連線時，登入請求會回傳 `5xx`）。未設 Redis 時，各副本各自在帳號層級鎖內先計數再驗證密碼，單一副本不會漏算，但副本間彼此不可見。
- **共用 DataProtection 金鑰圈**：設定 Redis 後，金鑰圈也會一併存入 Redis（詳見下方「DataProtection 金鑰」）。

::: danger Redis 必須設定密碼、啟用 TLS 並隔離網路
啟用 Redis 後，所有使用者的 session ticket 與 DataProtection 金鑰圈都存放在其中。任何能連上無密碼 Redis 的人都能直接接管所有 session。請務必在連線字串中包含密碼、在跨主機連線時啟用 TLS，並將 Redis 限制於 API 所在的私有網路內。

啟動時會檢查三項設定並記錄警告（不印出連線字串、主機或密碼）：
- **正式環境未設密碼**：在 Production 下若 `Redis:ConnectionString` 未包含密碼會記錄警告。
- **正式環境跨主機未啟用 TLS**：在 Production 下若 Redis 不在本機且未加 `ssl=true` 會記錄警告（本機 Compose 中的 `redis:6379` 同樣會觸發，屬預期現象）。
- **寫成 URI 形式**：若連線字串寫成 `redis://` 或 `rediss://`，**所有環境**都會記錄警告，提醒用戶端無法使用 URI 形式，應改寫為 `host:port,ssl=true`（不加密時為 `host:port`）。
:::

### `Struo:Files:Backend`：多副本必須使用 `s3`

預設的 `local` 後端會將上傳檔案寫入各副本本機磁碟（`Struo:Files:Local:RootPath`，預設 `App_Data/uploads`），僅適用於單一副本。

::: warning 多副本與單副本持久化注意事項
- **多副本必用 `s3`**：API 無法自動偵測副本數量，多副本若誤用 `local`，檔案只會存在接收上傳的那個副本，導向其他副本的請求會讀取失敗。
- **`s3` 與 `PresignTtlSeconds` 啟動驗證**：使用 `s3` 時，`Endpoint`、`Bucket`、`AccessKey` 與 `SecretKey` 都必須填入實際值（留空或保留預設的 `REPLACE_ME` 佔位值皆會啟動失敗），且 `Endpoint` 須為絕對的 `http`／`https` URI 且不含帳密。`PresignTtlSeconds` 須介於 `1`–`604800` 秒（對 `s3` 與 `custom` 後端都會檢查）。
- **單副本使用 `local` 須掛載具名 volume**：請將持久化的 volume 掛載於 `/app/App_Data`。雖然映像已宣告 `VOLUME`，但未明確掛載時只會配發匿名 volume；使用 `docker run` 重建容器時，新容器會取得全新的空匿名 volume，導致原本檔案遺留在舊容器的 volume 上。
:::

另外，圖片變體快取不會跟隨檔案後端存放，詳見[第 15 章](15-files-and-media.md)「變體快取」；存放敏感檔案的部署另須評估 `Struo:Files:DefaultStatus`，取捨同樣見[第 15 章](15-files-and-media.md)。

### S3 相容儲存：`ChecksumMode` 與 `UseChunkEncoding`

部分 S3 相容服務對 AWS SDK 預設的 checksum 或串流簽章支援不完整，可透過以下兩個獨立的設定鍵調整（相關錯誤症狀見[第 15 章](15-files-and-media.md)）：

- **`Struo:Files:S3:ChecksumMode`**（預設 `WhenRequired`）：僅在操作強制要求時才附加請求 checksum 與驗證回應 checksum，避免部分儲存服務拒絕預設 checksum 而導致上傳失敗。若確認服務支援，可改為 `WhenSupported` 以對所有支援的操作啟用。當 `Backend` 為 `s3` 時，填入這兩者以外的值會導致啟動失敗。
- **`Struo:Files:S3:UseChunkEncoding`**（預設 `true`）：預設以 `aws-chunked` 串流簽章上傳。若儲存服務不支援分塊上傳，請設為 `false`，改以整份 payload 的 SHA-256 進行簽章。

### 設定 `AllowedHosts`

範本預設未設定 `AllowedHosts`，此時 ASP.NET Core 會接受任何 `Host` 標頭。正式環境請設定為實際對外的主機名稱，例如 `AllowedHosts=cms.example.com`（多個名稱以 `;` 分隔）。後台映像的 nginx 會轉送用戶端的 `Host` 標頭，因此請填寫公開網域名稱。

::: warning 健康檢查探針的 `Host` 標頭
不在 `AllowedHosts` 清單內的請求會收到 `400` 回應，包括使用 Pod IP 或其他主機名呼叫 API 的探針。若使用 API 映像內建的 `HEALTHCHECK`，清單中需包含 `localhost`；編排系統的探針則應設定傳送允許的 `Host` 標頭。
:::

### Cookie 僅透過 HTTPS 傳送

在開發環境以外的環境，認證 cookie 預設加上 `Secure` 屬性，僅透過 HTTPS 傳送（可透過 `Auth:Cookie:RequireSecure` 覆寫，僅應於無前置 TLS 的主機設為 `false`）。唯一例外是 `http://localhost`，瀏覽器將其視為安全來源而正常送回 cookie，本章末尾的本機 Compose 環境正是依此運作。安全策略判斷與啟用 CORS 後的規則詳見[第 16 章](16-authentication.md)。

::: warning 缺少 TLS 終結會導致無限登入迴圈
若在未終結 TLS 的情況下以純 HTTP 傳送流量，登入回應看似成功（附帶 `Set-Cookie`），但瀏覽器後續請求不會攜帶該 cookie，導致使用者陷入重複要求登入的迴圈。
:::

### Scalar／OpenAPI 與 GraphQL Schema 在正式環境預設關閉

- `GET /scalar` 與 `/openapi/v1.json` 僅在開發環境註冊（除非明確將 `OpenApi:Enabled` 設為 `true`）；在正式環境中這兩個路由完全不存在。
- GraphQL schema 揭露路由由 `GraphQl:ExposeSchema` 獨立控制，預設值為 `null`，同樣僅在開發環境開放。細節見[第 14 章：GraphQL API](14-graphql.md)。

### 鎖定 OIDC 安全檢查

在 `Oidc:Providers:{id}` 底下，有幾項依提供者個別設定的安全檢查：

- **`AllowedTenantId`**：隨附範例中的 `microsoft` 項目帶有 `REPLACE_TENANT_ID` 與 `REPLACE_ME` 佔位值；啟用前未替換會直接導致啟動失敗。
- **`AllowedEmailDomains`**：預設為空清單（不限制）。`google` 項目沒有 tenant 可鎖定，隨附設定已開啟 `RequireEmailVerified`，啟用前必須填妥 `AllowedEmailDomains`；若啟用 Google 提供者卻留空清單，主機將拒絕啟動。
- **`RequireEmailVerified`**：預設為 `false`（不強制要求）。
- **`AllowSuperAdminSignIn`**：預設為 `false`。既有的超級管理員帳號預設不能透過外部提供者登入，僅在刻意允許時才對該提供者設為 `true`（詳見[第 16 章](16-authentication.md)）。

::: warning 正式環境務必鎖定所有適用的 OIDC 檢查
`RequireEmailVerified` 與 `AllowedEmailDomains` 預設皆為放行；若啟用中的提供者同時未開啟 `RequireEmailVerified`、未設定 `AllowedTenantId` 且未設定 `AllowedEmailDomains`，系統會在啟動時記錄一則警告。正式環境中，每個啟用的 OIDC 提供者都應鎖定所有適用的檢查（支援 tenant 的提供者鎖定 tenant，並搭配這兩項設定），否則系統將只剩 email 比對這一道防線。檢查執行順序見[第 16 章](16-authentication.md)。
:::

### 安全回應標頭：API 僅輸出 `nosniff`

API 本身只負責在所有回應（包含錯誤回應、CORS 預檢與裸 404）加上 `X-Content-Type-Options: nosniff`。其餘安全標頭（`Strict-Transport-Security`、`X-Frame-Options`／CSP `frame-ancestors`、`Referrer-Policy`）應由反向代理負責。`frontend/nginx/default.conf.template` 提供了一份完整的參考設定，但並不強制要求使用 nginx。

## 啟動時會快速失敗的項目

`Program.cs` 在最外層以 `try`／`catch`／`finally` 包覆整個啟動流程。任何階段拋出未處理例外時，都會以 `Log.Fatal` 記錄並將 `Environment.ExitCode` 設為 `1` 後結束。如此可確保編排系統正確辨識為啟動失敗，觸發重啟與告警，而非誤判為正常結束（exit code `0`）。

以下情形皆會在主機開始接受請求前立即中止啟動：

1. **設定驗證失敗（`ValidateOnStart`，拋出 `OptionsValidationException`）**：`Database`、`Struo:Files`、`Oidc`、`Query`、`Auth:Password` 與 CORS 允許來源皆於啟動時驗證。例如缺少 `Database:ConnectionString`、啟用的 `Oidc:Providers:{id}` 缺少 `ClientId`、S3 或啟用中的 OIDC 提供者留著 `REPLACE_ME`／`REPLACE_TENANT_ID`、`S3:Endpoint` 非絕對 `http(s)` URI、`PresignTtlSeconds` 超出 `1`–`604800`、`AllowedOrigins` 含無效項目，或 `Query:MaxLimit` 超出允許範圍，都會立即中止啟動。
2. **尚有待套用的 Migration**：當 `Database:MigrateOnStartup` 為 `false` 且資料庫仍有未套用的 migration 時，主機立即失敗並提示所需執行的命令與設定鍵。例如對空白 SQLite 資料庫啟動 API 映像時：

```
…
[03:59:46 FTL]  StruoCMS host terminated unexpectedly <s:>
System.InvalidOperationException: 7 migration(s) pending, the lowest is 202610080000; run the 'migrate' command, or set Database:MigrateOnStartup to true.
…
```

3. **MySQL／MariaDB 預設字元集非 `utf8mb4`**：在 MySQL 與 MariaDB 上開啟 `Database:MigrateOnStartup=true` 時，若資料庫或框架資料表的預設字元集不是 `utf8mb4`，主機在套用任何 migration 之前就會中止，並列出待轉換的項目與對應 SQL 語句（詳見[第 21 章](21-schema-and-upgrades.md#啟動時的檢查)）。以下為在 MySQL 8.4 上面對 `latin1` 空資料庫啟動時的輸出範例：

```
…
[15:56:45 FTL]  StruoCMS host terminated unexpectedly <s:>
Struo.Infrastructure.Migrations.MigrationFailedException: migrations on MySQL and MariaDB need utf8mb4 as the default character set of the database and the framework tables, and the items below do not have it, so nothing was applied or changed.
Database `struo` has the default character set latin1.
Run these statements, then run 'migrate' again:
ALTER DATABASE `struo` CHARACTER SET utf8mb4;
Convert tables of your own that do not default to utf8mb4 with ALTER TABLE ... CONVERT TO CHARACTER SET utf8mb4;
'migrate:check' lists their columns.
…
```

4. **DataProtection 憑證設定錯誤**：`DataProtection:RequireKeyProtection` 為 `true` 卻未設 `DataProtection:Certificate:Path`、憑證檔不存在或無法開啟，或僅設定 `Certificate:Previous` 而未設 `Certificate:Path`。

::: info 行程語系固定為 InvariantCulture
應用程式在啟動最前端便會將整個服務行程的預設語系固定為 `InvariantCulture`，維運人員無須另外設定 `LANG` 或 `DOTNET_SYSTEM_GLOBALIZATION_*`。這可確保查詢篩選器產生的字面值與 SqlSugar 重新解析字面值時採用完全一致的格式規則。
:::

## 日誌

主機會依據 `Struo:Logging` 自動加入 Console 與 File 兩個內建 sink；日誌等級與其他自訂 sink 則由 `Serilog:*` 控制。

| 設定鍵 | 允許值 | 預設值 |
|---|---|---|
| `Struo:Logging:ConsoleEnabled` | `true`、`false` | `true` |
| `Struo:Logging:ConsoleFormat` | `Text`、`Json` | `Text` |
| `Struo:Logging:FileEnabled` | `true`、`false` | `true` |
| `Struo:Logging:FileSizeLimitBytes` | `1048576`–`10737418240` | `1073741824` |
| `Struo:Logging:RetainedFileCountLimit` | `2`–`3650` | `31` |

- **`Text` 格式**：每筆事件輸出一行可讀文字，並在訊息前置 trace id。
- **`Json` 格式**：每筆事件輸出單行精簡 JSON 物件（包含 `@t` 時間戳、`@m` 格式化後的訊息、非 `Information` 等級才輸出的 `@l`，以及存在時才輸出的 `@tr` trace id），便於日誌收集器直接解析。
- **`ConsoleFormat` 驗證**：格式比對不分大小寫，填入 `Text`／`Json` 以外的任何值（包含未定義數字如 `5`）皆會使啟動失敗。
- **`FileEnabled` 與滾動保留**：開啟時寫入位於應用程式 content root 底下的 `logs/struo-.log`，每日滾動為 `struo-YYYYMMDD.log`，並支援多行程共享讀寫。當單檔達到 `FileSizeLimitBytes`（預設 1 GiB）上限時，會在同一天內滾出 `struo-YYYYMMDD_001.log` 等檔名繼續寫入；`RetainedFileCountLimit`（預設 `31`）計算的是檔案總數，包含當日檔與依大小滾出的檔案。關閉 `FileEnabled` 時不加入 File sink，也不會建立 `logs/` 目錄。

::: tip 容器平台的建議日誌設定
容器平台通常透過標準輸出收集日誌，正式環境建議改用 JSON Console 輸出並關閉檔案寫入：

```
Struo__Logging__ConsoleFormat=Json
Struo__Logging__FileEnabled=false
```
:::

- **自訂 sink**：在 `Serilog:WriteTo` 下設定的 sink 會疊加於兩個內建 sink 之上。若要自訂輸出路徑或樣板，請關閉對應的內建 sink 並在 `Serilog:WriteTo` 加入自訂設定。若 `Serilog:WriteTo` 下出現缺少 `Name` 的項目（例如僅設了 `Serilog__WriteTo__0__Args__path`），啟動會失敗並顯示 `The configuration value in Serilog:WriteTo:<n>:Name has no 'Name' element`。
- **生效時機與 DI Enricher**：日誌設定僅於啟動時建置一次，變更 `Serilog:*` 或 `Struo:Logging:*` 需重啟服務行程才會生效（不受 `appsettings.json` 檔案監看影響）。`UseSerilog` 會同時讀取 `IConfiguration` 與 DI 容器，因此透過 DI 註冊的 enricher 也會自動生效。

## 兩個容器映像

### 建置映像

儲存庫提供兩份獨立的 Dockerfile：根目錄的 `Dockerfile` 建置 API 映像，`frontend/Dockerfile` 建置後台 SPA 映像。本機建置與 CI 的 `docker` job 使用相同的指令（本機習慣加上 `:local` 標籤，CI 則為 `:ci`）：

```
docker build --tag struo-api:local .
docker build --tag struo-admin:local frontend
```

根目錄的 `docker-compose.yml` 會透過這兩份 Dockerfile 啟動一套供本機快速試用的完整環境，但並非正式部署範本（詳見「本機的 Compose 環境」）。

- **API 映像的建置上下文**：必須在儲存庫根目錄建置，而非僅 `src/Struo.Api/`。Fork 的內容專案透過 `ProjectReference` 加入，建置時需要所有相依專案以及根目錄的 `Directory.Build.props`／`Directory.Packages.props`。
- **`.dockerignore` 排除規則**：根目錄的 `.dockerignore` 除了排除 `frontend/`、`docs/` 與一般建置產物，也排除了 `appsettings.Production.json` 與 `*.db`、`*.db-shm`、`*.db-wal` 檔案——`appsettings.Production.json` 不會被包進映像，初始管理員密碼等設定請以環境變數（例如 `Auth__BootstrapAdmin__Password`）或密鑰管理服務提供（其他環境設定檔如 `appsettings.Staging.json` 不受影響）。
- **目標平台發布**：建置階段僅針對目標平台（`linux-x64` 或 `linux-arm64`）進行 framework-dependent 發布（架構取自 `TARGETARCH`，未提供時回退至 `uname -m`；不支援其他架構），同時支援 BuildKit 與傳統 builder（`DOCKER_BUILDKIT=0`）。.NET 執行階段由基底映像提供，映像內僅包含目標平台的 SQLite 與 libvips 原生函式庫並置於 `/app` 組件旁，不含 Windows、macOS 或其他 CPU 架構檔案，也沒有 `/app/runtimes/` 目錄。
- **原生相依檢查**：Runtime 階段會自動檢查 `/app` 內所有原生函式庫是否皆能在基底映像上解析（例如誤換 musl 基底映像或架構不符時，建置會立即報錯停止）。

### API 映像

API 映像監聽 `8080` 埠並以非 root 使用者 `app` 執行。

- **進入點與 Migration**：進入點為 `dotnet Struo.Api.dll`，啟動時預設不套用 migration。可直接以 `docker run --rm … struo-api:local migrate` 執行 migration，或傳入 `Database__MigrateOnStartup=true`。由於進入點採用相對路徑，仰賴工作目錄 `/app` 定位組件與設定檔；若使用 `--workdir` 變更工作目錄，需改以絕對路徑執行 `dotnet /app/Struo.Api.dll` 並加上 `--contentRoot /app`。
- **目錄權限與 Volume**：使用者 `app` 擁有三個可寫目錄，掛載具名 volume 後即可直接寫入：
  - `/app/App_Data`：本機檔案後端的上傳檔案與圖片變體快取（唯一額外宣告為 `VOLUME` 的路徑，未掛載時會建立匿名 volume）。
  - `/app/logs`：Serilog File sink 輸出目錄。
  - `/home/app/.aspnet/DataProtection-Keys`：本機 DataProtection 金鑰圈目錄。
- **內建 `HEALTHCHECK`**：每 30 秒呼叫一次 `localhost` 的 `/health/live`（逾時 5 秒、啟動寬限 30 秒、重試 3 次）。埠號讀取自 `ASPNETCORE_HTTP_PORTS`（若為 `;` 分隔清單則取第一個，預設 `8080`），不讀取 `ASPNETCORE_URLS`。請注意，此探測僅檢查 liveness（服務行程仍可回應），並非 `/health/ready`，因此 `docker ps`／`docker inspect` 顯示健康並不代表資料庫或快取可用。

### 啟動 API 映像的最少必要環境變數

以下五個環境變數決定 API 映像能否正常啟動與運作模式（其餘設定見[第 4 章](04-configuration.md)）：

- **`Database__DbType`**：資料庫後端（`PostgreSQL`、`Sqlite`、`MySql`、`SqlServer`、`Oracle`）。
- **`Database__ConnectionString`**：必填。映像內建的預設值為含有 `REPLACE_ME` 佔位字串的 PostgreSQL 連線字串，無法直接使用。
- **`Database__MigrateOnStartup`**（選填）：未設時為 `false`，需於部署流程另行執行 `migrate`；設為 `true` 則於啟動時自行套用。
- **`Redis__ConnectionString`**：留空表示單副本模式（行程內快取與容器內金鑰圈，不跨副本共享）。
- **`Struo__Files__Backend`**：預設 `local`（寫入 `/app/App_Data`，僅適用單副本）；多副本須設為 `s3` 並補齊四個 `Struo__Files__S3__*` 設定鍵。

API 映像未預先設定 `ASPNETCORE_ENVIRONMENT`，因此預設為 ASP.NET Core 的 `Production`（此環境會啟用認證 cookie 的 `Secure` 政策與上述各項正式環境警告）。

### DataProtection 金鑰

DataProtection 金鑰圈用於簽章與加密認證 cookie 及 antiforgery token。其存放位置取決於是否設定 Redis：

- **已設定 `Redis:ConnectionString`**：金鑰圈存於 Redis 的 `DataProtection-Keys` 鍵，所有副本共用同一份金鑰，請求可由任意副本處理，重建容器也不會讓使用者登出（容器內的金鑰目錄不會被使用）。在金鑰圈完成載入前，Redis 必須可連線；若啟動時 Redis 不可用，登入將會失敗，既有 session 的 cookie 也因無法解密而被視為未登入，直到 Redis 恢復。
- **未設定 Redis**：金鑰寫入容器內的 `/home/app/.aspnet/DataProtection-Keys`（映像未宣告為 volume）。若不掛載持久化 volume，重建容器會導致所有認證 cookie 與 antiforgery token 失效；若執行多副本，各副本持有不同金鑰圈，導致跨副本請求的 cookie 或 antiforgery 驗證直接失敗。單副本掛載此路徑即可在容器重建後保留金鑰；多副本則必須設定 Redis。
- **應用程式隔離（`DataProtection:ApplicationName`）**：預設為 `StruoCMS`。同一部署的所有副本必須使用相同名稱；共用同一 Redis 的不同部署則必須使用不同名稱（或不同 Redis 資料庫），避免誤讀彼此的金鑰。變更此名稱會使所有使用者登出一次。

#### 使用憑證加密金鑰圈

未設定憑證時，金鑰圈在 Redis 或檔案系統中均以明文靜態存放。在正式環境中，若已設 `Redis:ConnectionString` 但 `DataProtection:Certificate:Path` 為空，啟動時會記錄警告（僅列出鍵名，不印出連線字串）。

設定 `DataProtection:Certificate:Path` 與 `DataProtection:Certificate:Password` 指定 PFX 憑證與密碼後，所有新金鑰在寫出前都會先以該憑證加密（無論存放於 Redis 或本機目錄）。將 `DataProtection:RequireKeyProtection` 設為 `true` 可強制要求在任何環境下未設定憑證即啟動失敗。請透過 `DataProtection__Certificate__Password` 或密鑰管理系統注入密碼，並以唯讀方式將 PFX 檔案掛載進容器。

::: danger 憑證加密的防護範圍與外洩處理
- 憑證加密可防範**唯讀外洩**（例如外流的 Redis 備份或快照），但**無法防範具 Redis 寫入權限的攻擊者**：攻擊者仍可寫入未加密的自訂金鑰（系統會接受未加密金鑰）或直接偽造 session ticket。因此 Redis 的密碼驗證與網路隔離依然不可或缺。
- 啟用憑證後，金鑰圈內既有的明文金鑰會保留至自然到期（預設 90 天）。若懷疑金鑰外洩，請一併刪除 Redis 的 `DataProtection-Keys` 鍵（或金鑰圈目錄檔案），強制所有使用者重新登入。
- 金鑰已加密後，若直接移除 `DataProtection:Certificate:Path`，既有金鑰將無法讀取，導致所有使用者被登出。
:::

::: tip 憑證輪替步驟
1. 將 `DataProtection:Certificate:Path` 與 `Password` 更新為新憑證，並將舊憑證移至 `DataProtection:Certificate:Previous:0:Path` 與 `:Password`。
2. 以此設定部署所有副本。新產生的金鑰會以新憑證加密，而既有金鑰仍可透過 `Previous` 正常解密。
3. 切換後，舊憑證需於 `Previous` 中保留至少 **90 天加上最長 session 存活時間（8 小時）**。金鑰預設有效 90 天，切換當下的現行金鑰在到期前仍受舊憑證保護；過早移除不會讓主機停止，但受該金鑰保護的 session 會被拒絕而須重新登入。
:::

::: details 進階細節：解密器組件版本鎖定與自訂金鑰保護
啟用憑證加密時，每把加密金鑰都會記錄解密器型別 `Struo.Api.Auth.CertificateKeyDecryptor`（位於 `Struo.Api` 組件，其 `AssemblyVersion` 固定為 `1.0.0.0`）。Fork 務必保持組件名稱、該類別名稱與命名空間，以及 `src/Struo.Api/Struo.Api.csproj` 中的 `AssemblyVersion` 不變；否則已存放的金鑰將無法讀取，導致所有使用者被登出。產品版本（`Directory.Build.props` 的 `Version`，亦決定檔案版本）則可照常遞增。

若 fork 計畫改用其他金鑰保護機制，請參閱[第 18 章：擴充點](18-extension-points.md)。
:::

### 後台 SPA 映像

後台映像監聽 `8080` 埠，以非 root 使用者 `nginx` 執行並提供 Vite 的 production build。由於無下游相依性可探測，映像未內建 `HEALTHCHECK`，探測時直接請求 `/` 即可。

- **連接埠**：映像中繼資料同時列出 `80`（繼承自基底映像，無任何服務監聽）與 `8080`。若代理或編排系統依映像中繼資料自動偵測埠號，請明確指定 `8080`。
- **編譯期環境變數**：SPA 的 API 位址與預設介面語言（`VITE_API_BASE_URL`、`VITE_DEFAULT_UI_LOCALE`）於建置期編譯寫入映像。`vite build` 在 production 模式會讀取 `frontend/.env.production`（若存在），`frontend/.dockerignore` 刻意保留此檔案並僅排除 `.env`／`.env.local`／`.env.*.local`。儲存庫本身僅附 `frontend/.env.example`，修改這些值必須重新建置映像。若計畫將 SPA 部署在與 API 不同的來源，`VITE_API_BASE_URL` 的用法請見[第 19 章：後台客製化](19-admin-customization.md)與下方「後台放在靜態託管服務」。
- **快取策略**：`/assets/` 輸出 `Cache-Control: public, max-age=31536000, immutable`（Vite 檔名含內容雜湊）；`index.html` 與其他檔案（如 `theme-init.js`、`favicon.svg`）輸出 `Cache-Control: no-cache`。
- **第三方套件授權**：映像將 bundle 的第三方授權清單放在網頁根目錄之外的 `/usr/share/licenses/struo-admin/THIRD-PARTY-NOTICES.md`（nginx 不對外提供）。建置時會複製 `frontend/THIRD-PARTY-NOTICES.md`，若檔案不存在將導致建置失敗；fork 請保留該檔案或從 `frontend/Dockerfile` 移除對應指令。

#### 反向代理路由與 `API_UPSTREAM`

`API_UPSTREAM`（預設 `http://api:8080`）必須寫為 `scheme://host:port`，**不可包含路徑或結尾斜線**。由於範本的 `proxy_pass` 使用 nginx 變數（讓容器在 API 尚未就緒時也能先啟動），變數中的任何路徑片段都會取代整個請求 URI，而非作為前綴拼接。

映像會將以下路徑轉送給 API，其餘路徑一律由自身靜態檔案回應：

| 路徑 | 目標 | 說明 |
|---|---|---|
| `/api/*` | API | 所有 HTTP 方法 |
| `/graphql`、`/graphql/schema`、`/graphql/schema.graphql` | API | GraphQL 端點與 schema 路由 |
| `/signin-oidc`、`/signin-oidc-{id}` | API | OIDC 登入回呼 |
| `/signout-callback-oidc`、`/signout-callback-oidc-{id}` | API | OIDC 登出回呼 |
| 其他路徑 | SPA 檔案 | 找不到實體檔案時回傳 `index.html` |

- `/graphql` 相關路徑與 API 路由相同皆不分大小寫，保留查詢字串，並涵蓋結尾帶斜線的 `/graphql/` 與 `/graphql/schema/`。Schema 路由、`GET /graphql?sdl` 與 introspection 均受 `GraphQl:ExposeSchema` 控制（見[第 14 章](14-graphql.md)）；關閉時映像原樣回傳 API 的結果（schema 路由回 `404`，introspection 回錯誤）。其他以 `/graphql` 開頭的路徑會回傳 SPA 頁面。
- API 在開發環境於 `/graphql/` 提供的 GraphQL IDE 資源檔不經此映像轉送，請直接於 API 埠開啟。
- 轉送請求時會將用戶端的 `Host` 標頭（含埠號）同時帶入 `Host` 與 `X-Forwarded-Host`，讓 API 取得瀏覽器實際存取的來源。若設定了位於 `/api/` 之外的自訂 OIDC `CallbackPath`，需於 nginx 範本另加 `location` 區塊（重新導向網址登記見[第 16 章](16-authentication.md)）。

#### 安全標頭與 CSP 設定

- **固定標頭**：映像在所有回應上送出 `X-Content-Type-Options: nosniff`、`X-Frame-Options: DENY` 與 `Referrer-Policy: strict-origin-when-cross-origin`，並隱藏 API 回應原有的 `nosniff` 以免重複出現。
- **HSTS（`HSTS_VALUE`）**：預設空字串（nginx 遇到空值的 `add_header` 會略過不送）。請在確定所有可觸達請求皆已終結 TLS 後，於正式環境設定（例如 `max-age=31536000`），因為 API 本身不送 HSTS。
- **CSP 與 Permissions-Policy**：映像在每個回應都會加上 `Content-Security-Policy` 與 `Permissions-Policy`：

```
Content-Security-Policy: default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline';
  img-src 'self' data: blob: ${CSP_IMG_EXTRA}; connect-src 'self' ${CSP_CONNECT_EXTRA};
  frame-ancestors 'none'; base-uri 'self'; form-action 'self'; object-src 'none'
Permissions-Policy: camera=(), microphone=(), geolocation=(), payment=(), usb=()
```

所有 script 僅能由同來源載入（主題初始化由外部檔案 `theme-init.js` 執行，非內嵌 script），並禁止嵌入框架與外掛。轉送給 API 的回應則改送 `Content-Security-Policy: default-src 'none'; frame-ancestors 'none'; sandbox`（並丟棄 API 自行送出的 CSP）。

- **`CSP_IMG_EXTRA` 與 `CSP_CONNECT_EXTRA`**（預設皆為空）：接受空白分隔的來源清單（例如 `https://cdn.example.com`），分別附加至 `img-src` 與 `connect-src`。
  - 當圖片來自其他來源（例如 CDN、`Struo:Files:PresignedRedirect=true` 產生的 presigned URL，或位於他處主機的 `Branding:LogoUrl`）時，請設定 `CSP_IMG_EXTRA`。
  - 當瀏覽器需呼叫其他來源（例如以 `VITE_API_BASE_URL` 指向不同主機的 API）時，請設定 `CSP_CONNECT_EXTRA`。被阻擋的請求會在瀏覽器主控台顯示 `Content-Security-Policy` 違規訊息。

#### 請求 body 上限與超時行為

請求 body 大小在 API 與 nginx 兩處各有上限：

| 請求類型 | 預設上限 | 設定來源 |
|---|---|---|
| 上傳 `POST /api/files`（API） | `MaxUploadBytes` + 64 KiB | `Struo:Files:MaxUploadBytes` |
| JSON body 與 `/graphql`（API） | 4 MiB | `Api:MaxJsonBodyBytes` |
| 其他請求 body（API） | 30,000,000 bytes | 伺服器預設值 |
| 經後台映像上傳（nginx） | `32m` | `CLIENT_MAX_BODY_SIZE` |
| 經映像其他請求（nginx） | `32m` | 範本固定值 |

::: warning 同步調整上傳上限與容器 `/tmp` 空間
- **`CLIENT_MAX_BODY_SIZE`** 使用 nginx 大小格式（如 `32m`、`128m`），僅套用於 `POST /api/files`（其他路徑維持固定 `32m`）。若為空或格式錯誤（例如 `32MB`），nginx 會拒絕啟動並輸出 `[emerg] "client_max_body_size" directive invalid value`。Compose 檔透過 `STRUO_CLIENT_MAX_BODY_SIZE`（預設 `32m`）傳入。
- **同步調高兩處上限**：API 上傳端點允許 `Struo:Files:MaxUploadBytes` 加上 64 KiB 的 multipart 外框，超限時回傳 JSON 錯誤回應（`413`、`PAYLOAD_TOO_LARGE`，上限位於 `error.details[0].maxBytes`，見[第 15 章](15-files-and-media.md)）；超過 nginx 上限的請求則不會到達 API，直接由 nginx 回傳 HTML 格式的 `413` 頁面。例如將 `Struo__Files__MaxUploadBytes` 設為 `104857600`（100 MiB）時，請同步將 `CLIENT_MAX_BODY_SIZE` 設為 `128m`。若只調高 API 的鍵，31,000,000 bytes 的上傳可以通過，40,000,000 bytes 的上傳則會被 nginx 以 `413` 擋下；若只調高 `CLIENT_MAX_BODY_SIZE`，超過 API 上限的檔案仍會由 API 拒絕。
- **預留 `/tmp` 空間**：nginx 轉送前會先將整個請求 body 暫存於容器的 `/tmp/client_temp`。在上傳路徑上，無論用戶端是否已登入，nginx 都會先收完最多 `CLIENT_MAX_BODY_SIZE` 大小的 body，API 才有機會回傳 `401`、`403` 或 `413`。請依設定的上限為容器 `/tmp` 保留足夠磁碟空間。
:::

::: details 進階細節：慢速請求 body 經 nginx 與直連 API 的差異
由於 nginx 會收齊整份請求 body 才轉交給 API，直連 API 時因傳送過慢而觸發的 `408`（見[第 12 章](12-rest-conventions.md)）不會出現在經映像轉送的路徑上：

- 當用戶端宣告了 `Content-Length` 卻停止傳送時，nginx 會在 60 秒後（nginx `client_body_timeout` 預設值，範本未修改）直接關閉連線，不回傳狀態列與 body，僅於 access log 記錄 `408`。
- 若用戶端持續分批傳送且每段間隔小於 60 秒，nginx 不會中斷連線，收齊後才轉交 API。
- 同樣的請求若直接傳送至 API，API 會依最低資料速率於約 10 秒內回傳 `408`／`BAD_USER_INPUT`。
:::

#### DNS 解析器（`NGINX_RESOLVER`）

- **Docker 網路**：`NGINX_RESOLVER` 預設為 `127.0.0.11`（Docker 內建 DNS，逾時 5 秒），僅在**使用者自訂的 Docker network** 上有效；若容器掛在預設 bridge network，所有 `/api/*` 請求都會在解析逾時後收到 `502`。
- **Kubernetes**：請設為叢集 DNS（例如 `NGINX_RESOLVER=kube-dns.kube-system.svc.cluster.local`），因為 Pod 內沒有服務監聽 `127.0.0.11`。此外，nginx 的 `resolver` 不會套用 Pod 的搜尋網域，因此 `API_UPSTREAM` 必須填寫完整的服務 FQDN（例如 `http://api.<namespace>.svc.cluster.local:8080`）。

### 容器映像之外的維運責任

兩個容器映像僅負責執行應用程式本身。TLS 終結、反向代理與 `ForwardedHeaders` 設定、重啟策略、水平擴展、密鑰注入，以及將 `/health/live` 與 `/health/ready` 串接至編排系統的探針，均需由維運人員於基礎設施層自行規劃與設定。

### 後台放在靜態託管服務

後台 SPA 建置後即為一組靜態檔案，可獨立部署至靜態託管服務（如 Cloudflare Pages），並將 API 部署於另一處。

::: warning 同主網域與根路徑前提
- **僅支援部署在網域根目錄**：管理後台不支援子路徑部署（例如 `https://example.com/cms/`），請直接部署於網域根目錄（例如 `https://admin.example.com/`）。
- **支援兄弟子網域**：後台與 API 位於相同主網域下、僅子網域不同，例如 `https://admin.example.com` 與 `https://api.example.com`。兩者屬同一個 site，`SameSite=Lax` 的 session cookie 會隨 SPA 請求正常送出。
- **不支援跨主網域**：後台與 API 分屬不同主網域（例如後台使用託管服務配發的 `*.pages.dev`，API 位於 `example.com`）。此時請求屬跨站（cross-site），瀏覽器不會傳送 `SameSite=Lax` cookie，導致登入失敗且 `<img>` 載入的媒體與縮圖全部失效。請為後台綁定與 API 同主網域的自訂網域。
:::

設定步驟如下：

1. **指定建置期 API 位址**：建置後台時設定 `VITE_API_BASE_URL=https://api.example.com/api`（API 路由位於 `/api` 下，因此結尾須包含 `/api`；詳見[第 19 章：後台客製化](19-admin-customization.md)）。
2. **於 API 設定 CORS**：將後台來源加入 `Struo:Cors:AllowedOrigins`（例如 `["https://admin.example.com"]`）。每一項必須為精確來源（scheme、主機，非預設埠才加埠號）；包含結尾斜線、路徑、萬用字元或明寫預設連接埠等無效項目會直接導致啟動失敗。啟用此鍵後 cookie 一律強制 `Secure`，雙方皆須使用 HTTPS（見[第 4 章：設定參考](04-configuration.md)）。
3. **登記 OIDC 重新導向網址**：向 OIDC 提供者登記 API 網域加上回呼路徑（`CallbackPath`，預設為 `/signin-oidc-{id}`，例如 `https://api.example.com/signin-oidc-google`）。後台網域無須登記（詳見[第 16 章](16-authentication.md)）。
4. **單一登入的 `returnUrl`**：只要來源列於 `Struo:Cors:AllowedOrigins`，`returnUrl` 即可為後台的完整網址。當 SPA 偵測到 API 與自身不同來源時會自動傳送此網址，登入失敗時也會導回後台的 `/login`。

靜態託管服務預設不會附帶 nginx 映像所送的安全標頭，請自行補齊。以下以 Cloudflare Pages 的 `_headers` 檔案為例（請放於建置輸出根目錄；使用 Vite 時放置於 `public/` 即可自動複製）：

```text
# _headers
/*
  X-Content-Type-Options: nosniff
  X-Frame-Options: DENY
  Referrer-Policy: strict-origin-when-cross-origin
  Strict-Transport-Security: max-age=31536000
  Content-Security-Policy: default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob: https://api.example.com; connect-src 'self' https://api.example.com; frame-ancestors 'none'; base-uri 'self'; form-action 'self'; object-src 'none'
  Permissions-Policy: camera=(), microphone=(), geolocation=(), payment=(), usb=()
/assets/*
  Cache-Control: public, max-age=31536000, immutable
```

- 上述標頭與 nginx 映像範本一致，差別在於 CSP 的 `img-src` 與 `connect-src` 加入了 API 來源。請將 `https://api.example.com` 換成實際 API 來源；若有 CDN 或 `Struo:Files:PresignedRedirect` 的 presigned URL，也請加入 `img-src`。HSTS 應在確認兩邊網域皆強制走 HTTPS 後再啟用。
- `/assets/` 以外的檔案（HTML、`theme-init.js` 與 SPA 路由）在 Cloudflare Pages 預設會送出 `public, max-age=0, must-revalidate`（每次重新驗證，效果同 `no-cache`）；若使用其他託管服務，請務必確認 HTML 不會被長期快取。
- 由於 SPA 採用前端路由，直接開啟 `/collections/posts` 等路徑時伺服器必須回傳 `index.html`。Cloudflare Pages 只要輸出目錄不含 `404.html` 就會自動啟用此行為；其他服務請依其 SPA 設定調整。

### 兩個映像一起驗證

以下五道指令建立一個使用者自訂網路與具名 volume，先對 volume 中的 SQLite 資料庫執行 `migrate`，再啟動兩個容器進行本機整合驗證（僅供驗證映像，並非建議的正式拓樸；完整的本機開發環境請見文末的 Compose 章節）：

```
docker network create struo-verify
docker volume create struo-verify-data
docker run --rm --volume struo-verify-data:/app/App_Data --env Database__DbType=Sqlite --env 'Database__ConnectionString=Data Source=/app/App_Data/struo.db' --env 'Auth__BootstrapAdmin__Password=<your-admin-password>' struo-api:local migrate
docker run --detach --name api --network struo-verify --volume struo-verify-data:/app/App_Data --env Database__DbType=Sqlite --env 'Database__ConnectionString=Data Source=/app/App_Data/struo.db' struo-api:local
docker run --detach --name admin --network struo-verify --publish 8081:8080 struo-admin:local
```

- 第三道指令成功時會依序套用 7 支核心 migration（從 `202610080000  CreateCoreSchema` 到 `202612030000  AddFileStorageKeyIndex`），最後印出 `Bootstrap admin created: admin@admin.com.`。
- 若省略 bootstrap 密碼，植入 migration 會以 `Auth__BootstrapAdmin__Password is required` 失敗；若跳過 `migrate` 步驟，`api` 容器會以「啟動時會快速失敗的項目」所示訊息中止。
- `admin` 容器預設的 `API_UPSTREAM=http://api:8080` 可直接解析，因為兩者同處使用者自訂網路且 API 容器名為 `api`。若 API 容器需連線至 Docker 主機上的資料庫，請使用 `host.docker.internal`（Docker Desktop 預設支援；Linux 需在 `docker run` 加上 `--add-host=host.docker.internal:host-gateway`）。

## 健康檢查探針

- **`/health/live`（Liveness）**：不執行任何檢查（`Predicate = _ => false`），僅確認服務行程仍可接受請求。編排系統應於此端點無回應時重啟容器或 Pod。
- **`/health/ready`（Readiness）**：執行兩項標記為 `ready` 的檢查——資料庫檢查會對資料庫發起實際查詢（讀取 `struo_languages` 資料表一筆資料），快取檢查則對設定的 `IDistributedCache`（Redis 或行程內快取）執行寫入並讀回。編排系統應等兩項均通過後才導入流量。
  - 資料庫檢查不會等待驅動程式的連線逾時。只要在 `Database:ReadinessTimeoutSeconds`（預設 `3`，範圍 `1` 到 `60`）內未獲回應即回傳 `503`；查詢指令逾時同樣使用此值。若資料庫停機或缺少 `struo_languages` 資料表，首次呼叫即回傳 `503`。
  - 並行的就緒檢查請求會共用同一筆進行中的資料庫探測；若某次探測耗時超過 `ReadinessTimeoutSeconds` 的 4 倍仍未結束，系統會放棄該次探測並由後續請求另起新的探測。

兩個端點的呼叫方式見[第 3 章：快速開始](03-getting-started.md)。以下為匿名呼叫 `/health/live` 的完整回應（`/health/ready` 通過時回傳完全相同的狀態碼、body 與標頭）：

```
$ curl -i http://localhost:5221/health/live
HTTP/1.1 200 OK
Content-Type: text/plain
Date: Thu, 17 Sep 2026 03:24:31 GMT
Server: Kestrel
Cache-Control: no-store, no-cache
Expires: Thu, 01 Jan 1970 00:00:00 GMT
Pragma: no-cache
Transfer-Encoding: chunked
X-Content-Type-Options: nosniff

Healthy
```

## 資料庫不可用時

當資料庫無法處理請求時，REST API 回傳 `503`、錯誤碼 `DATABASE_UNAVAILABLE` 並附帶 `Retry-After` 標頭（[第 12 章](12-rest-conventions.md)）；`/graphql` 亦回傳相同狀態碼。每次發生都會記錄一筆 Warning 日誌 `The database is unavailable`（含驅動程式錯誤），該請求的請求日誌等級同樣為 Warning。`/health/ready` 則透過自身健康檢查回報失敗，不附帶 `Retry-After`，且其請求日誌等級為 Error。

::: warning 監控告警設定提醒
僅統計 HTTP `500` 或僅監控 `Error` 等級日誌的告警規則，無法偵測資料庫中斷。請務必同時將 `503` 搭配 `DATABASE_UNAVAILABLE`，或 Warning 訊息 `The database is unavailable` 納入告警條件。
:::

哪些異常會歸類為 `503`，部分取決於各資料庫驅動程式對「暫時性錯誤（transient error）」的判定。下表為透過 API 在 PostgreSQL 17、MySQL 8.4、MariaDB 11.8 與 SQL Server 2025 上實測的結果：

| 情形 | PostgreSQL | MySQL／MariaDB | SQL Server |
|---|---|---|---|
| 伺服器停機或拒絕連線 | 503 | 503 | 503 |
| 伺服器連線數達上限 | 503 | 503 | 503 |
| 執行途中 session 被伺服器終止 | 503 | 503 | 503 |
| 資料庫重啟後第一個請求 | 503 | 200 | 200 |
| 指令觸及 `CommandTimeoutSeconds` | 503 | 500 | 500 |
| 伺服器凍結（使用池中連線） | 503 | 503 | 500 |
| 伺服器凍結（開啟新連線） | 503 | 503 | 503 |
| 缺資料表／欄位、權限不足 | 500 | 500 | 500 |
| 唯一鍵衝突、死結 | 409 | 409 | 409 |

- **重啟後首個請求**：PostgreSQL 驅動程式會將已被伺服器終止的池中連線發配給請求，因此重啟後（或伺服器清理閒置 session 後）的第一個請求會回 `503`，後續請求即恢復 `200`；其他驅動程式會自行替換失效連線。
- **逾時分類**：僅 PostgreSQL 驅動程式將指令逾時標記為暫時性錯誤；在 MySQL／MariaDB 上，伺服器主動放棄的資料列鎖等待（錯誤 1205）會標記為暫時性而回 `503`，指令逾時則回 `500`。
- **中途斷線不影響後續請求**：四種資料庫上，伺服器於單一請求執行途中終止 session 後，後續請求皆正常回傳 `200`。
- **更新與軟刪除的併發競爭**：沒有版本欄位的軟刪除集合在更新時若遇上剛被移至垃圾桶的資料列，會回傳找不到（`404`）；在開啟 `innodb_snapshot_isolation` 的 MariaDB 上，同一種競爭會回傳可重試的 `409`。

::: details 進階細節：伺服器凍結等待時間、連線池行為與 SQLite 差異
- **伺服器凍結（無回應但未關閉連線，如容器暫停或網路分區）**：
  - 使用池中連線的請求會等待「`Database:CommandTimeoutSeconds` + 驅動程式額外等待時間」：PostgreSQL 為連線逾時（預設 15 秒）的兩倍（30 秒），若連線字串含 `GSS Encryption Mode=Disable`（本章建議的設定）或 `SSL Mode=Disable` 則為一倍（15 秒）；SQL Server 固定多 5 秒（與連線逾時無關）。
  - 開啟新連線的請求僅等待連線逾時（PostgreSQL `Timeout`、SQL Server `Connect Timeout`，預設 15 秒）；MySQL 與 MariaDB 上所有請求皆走此路徑。
  - 若 `Database:CommandTimeoutSeconds` 維持預設 `300`，凍結期間請求可能阻塞數分鐘；調低該值雖可縮短等待，但也會中斷原本合理執行較久的指令（[第 4 章](04-configuration.md)）。
- **PostgreSQL 池中連線生命週期**：API 啟動完成後連線池內即持有一條連線，因此啟動後的第一個請求會使用池中連線。連線閒置超過 `Connection Idle Lifetime`（預設 300 秒）後會由驅動程式關閉，之後的第一個請求則會開啟新連線。
- **SQL Server 連線封鎖期**：SQL Server 驅動程式在連線失敗後約 5 秒內會立即拒絕新連線嘗試，因此資料庫恢復後的數秒內仍可能回傳 `503`。在連線字串中加入 `Pool Blocking Period=NeverBlock` 可讓每次請求立即重試。
- **SQLite 行為**：資料庫檔案無法開啟時回傳 `503`；若資料庫遭其他行程鎖定直至指令逾時，則回傳 `500`。
:::

## 重新部署與已開啟的分頁

後台 SPA 重新部署後，使用者瀏覽器中原本開著的分頁仍持有舊版 `index.html`，請求動態 chunk 時會遇到 404。後台對此情境內建自動復原機制：偵測到 chunk 404 時會自動重新載入頁面，並透過僅生效一次的 `sessionStorage` 標記防止無窮重整。若為真正缺失的 chunk，系統會呈現錯誤而非無限重新整理。

## 備份

- **資料庫**：除了上傳檔案之外，資料庫是所有資料的權威來源。StruoCMS 不內建備份機制，請使用所選資料庫的標準工具（如 PostgreSQL 的 `pg_dump`，或託管服務的快照與 PITR）。由於 migration 無回滾命令，每次 `migrate` 前皆應先備份。
- **上傳檔案**：存放於資料庫之外，須依 `Struo:Files:Backend` 額外備份——`local` 模式備份 `Local:RootPath` 目錄、`s3` 模式仰賴儲存桶的版本控制或跨區複寫、`custom` 模式備份自訂後端的實際儲存位置。若只備份資料庫，將會漏掉所有上傳檔案。
- **Redis 不需備份**：Redis（或行程內快取）僅存放短生命週期狀態（cookie session ticket、帳號登入計數、session 撤銷紀錄）。資料遺失只會要求使用者重新登入並重設登入計數，不具資料權威性。
- **Migration 與設定檔**：Fork 的 migration 類別、`appsettings.*`，以及環境變數與密鑰管理內容，隨原始碼與部署管線一併備份即可。

## 清除孤兒 blob

當沒有任何 `files` 資料列指向某個儲存鍵時（例如清除檔案過程中儲存層失敗而殘留資料），該檔案即為孤兒 blob。`files:sweep` 會掃描目前 `Struo:Files:Backend` 所指向的儲存後端並視需要刪除：

```text
$ dotnet run --project src/Struo.Api -- files:sweep
storage:  local, root /srv/struo/uploads
database: PostgreSQL, database struo
orphan 2026/10/00000000000000000000000000000001.png
1 of 4 eligible blobs (25%) are orphans; 1 younger than 24 hour(s) skipped. Dry run: nothing was deleted; pass --apply to delete.
```

::: warning 加上 `--apply` 前，務必核對兩個目標
此命令會直接操作目前設定指向的儲存後端與資料庫，包括可能遺忘仍生效的 `appsettings.Development.json` 或環境變數。請仔細檢查最前面印出的 `storage:` 與 `database:` 兩行，確認為預期清理的組合。自訂儲存會顯示該實作提供的描述；憑證與連線字串一律不會印出。
:::

若 `Local:RootPath` 採用相對路徑，會以應用程式的 content root 為基準解析；當部署環境的 content root 與工作目錄不同時，可對照主機啟動日誌中的 `Content root path:` 與 `files:sweep` 印出的 `storage: local, root <絕對路徑>` 確認實際目錄。

預設不加 `--apply` 為試跑模式（dry run）：逐行列出 `orphan <key>` 與摘要，不刪除任何資料。確認清單無誤後再加上 `--apply` 執行刪除。

| 選項 | 說明 |
|---|---|
| `--apply` | 實際刪除孤兒 blob；未加時僅試跑 |
| `--force` | 孤兒比例超過 50% 時強制允許 `--apply` 刪除 |
| `--min-age-hours N` | 略過未滿 `N` 小時的 blob（預設 `24`） |

- `N` 為 `0` 至 `87600` 的整數。寬限期用於保護「blob 已寫入儲存體但資料庫紀錄尚未寫入」的進行中上傳。
- 凡是被任何 `files` 資料列（包含垃圾桶內的軟刪除列）參照的 blob 都不算孤兒，必須先永久清除資料列才會成為孤兒。若儲存端未回報修改時間，該 blob 會視為剛上傳而永不刪除。

::: details 進階細節：50% 防呆機制、鍵值篩選、串流列舉與結束代碼
- **50% 防呆機制**：當符合資格（格式相符且超過寬限期）的 blob 中有超過 50% 為孤兒時，`--apply` 會拒絕刪除並以代碼 `3` 結束（同時印出數量與兩個目標），防止因誤指儲存體或資料庫而大量誤刪。確認無誤後加上 `--force` 即可刪除；試跑模式同樣會顯示比例並提示何時需要 `--force`。
- **鍵值篩選與串流處理**：僅處理符合 `{yyyy}/{MM}/{32 位十六進位}{副檔名}` 格式的鍵，不會波及變體快取或共置於儲存根目錄的其他檔案。列舉採串流方式（S3 使用 `ListObjectsV2` 分頁、本機後端惰性走訪）且資料庫查詢分批執行，大容量儲存體無須一次載入記憶體。未加 `--force` 的 `--apply` 會列舉兩次（第一次計算防呆比例，第二次實際刪除）。
- **設定與結束代碼**：與 migration 命令相同，執行前須備妥檔案儲存與資料庫設定。結束代碼：`0` 成功、`1` 執行失敗（儲存或資料庫無法連線，或部分刪除失敗——其餘項目仍會繼續刪除）、`2` 用法錯誤、`3` 觸發 50% 防呆拒絕。
:::

## 本機的 Compose 環境

執行 `docker compose up -d --build` 會透過前述兩份 Dockerfile 啟動 `postgres`、`redis`、`api` 與 `admin` 四個服務（啟動與登入方式見[第 3 章：快速開始](03-getting-started.md)）。

此 Compose 檔案僅供本機快速檢視效果與試用功能，**不是正式部署範本**。其中 `api` 以 `Production` 模式執行並開啟 `Database__MigrateOnStartup`，正式部署請依本章前面的檢查清單自行組裝環境。

::: danger 切勿將本機 Compose 預設設定直接暴露於不受信任網路
- PostgreSQL 使用固定的開發密碼，Redis 沒有設定密碼。預設所有埠口僅綁定於 `127.0.0.1`（僅本機可存取）。若將 `STRUO_BIND_ADDRESS` 改為 `0.0.0.0`，上述服務連同固定開發密碼與無密碼 Redis 都會暴露於所有網路介面，僅限在完全受信任的網路中使用。
- `api` 服務預設開出 `STRUO_API_PORT`（預設 `8081`）僅供本機除錯。若將 `STRUO_BIND_ADDRESS` 改為非 loopback 位址，請一併移除 `docker-compose.yml` 中 `api` 的 `ports` 對應，改由後台 nginx 的 `/api/` 轉送。
:::

- **健康檢查端點**：`/health/live` 與 `/health/ready` 位於 API 埠（預設 `http://localhost:8081/health/live`，可由 `STRUO_API_PORT` 調整）；從後台埠存取 `/health/...` 會得到 SPA 頁面（因 nginx 僅轉發前述清單的路徑）。Compose 為 `api` 額外設定了每 5 秒一次的健康檢查（埠號讀取方式同上方 API 映像說明），讓 `docker compose up --wait` 無須等待映像預設的 30 秒間隔。
- **Redis 與暫時性金鑰圈**：此環境已設 `Redis__ConnectionString`，因此 DataProtection 金鑰圈以未加密方式存於 `redis` 服務中（掛載給檔案路徑的 `struo-dpkeys` volume 不會被使用）。由於 `redis` 服務未掛載 volume，重建它會遺失金鑰圈與所有 session。
- **預期啟動警告**：`api` 每次啟動皆會記下三則 Redis 警告（金鑰未加密、Redis 無密碼、非本機 Redis 未啟用 TLS）與一則資料庫 TLS 警告，這在本機快速試用環境中屬預期現象。

### 本機 S3 相容儲存（MinIO）

`docker-compose.yml` 中的 `minio` 與 `createbuckets` 服務皆位於 `profiles: ["s3"]` 底下，預設執行 `docker compose up -d` 不會拉取這兩個映像，也不會等待其健康檢查。

Compose 啟動的 `api` 服務維持使用 `local` 後端，MinIO 主要供本機自行啟動、且將 `Struo:Files:Backend` 設為 `s3` 的 API 測試使用。由於 Compose 每次執行都會解析整份檔案，請先於 `.env` 或環境變數設定 `STRUO_ADMIN_PASSWORD`，再執行：

```
docker compose --profile s3 up -d postgres redis minio createbuckets
```

- `createbuckets` 為一次性服務，建立 `struo-media` bucket 後即以代碼 `0` 結束（`docker compose ps` 預設會過濾，需執行 `docker compose ps -a` 才會看到 `Exited (0)`）。
- 埠號由 `STRUO_MINIO_PORT`（預設 `9000`，API）與 `STRUO_MINIO_CONSOLE_PORT`（預設 `9001`，主控台）決定；修改 `STRUO_MINIO_PORT` 時，請同步更新 `appsettings.Development.json` 中的 `Struo:Files:S3:Endpoint`。

## 接下來

部署配置到此告一段落。接下來請參閱[第 21 章：資料庫結構管理與升級](21-schema-and-upgrades.md)，了解 migration 如何建立與演進資料表結構，以及如何將核心結構更新帶入你的 fork。
