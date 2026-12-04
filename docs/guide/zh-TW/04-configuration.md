# 4. 設定參考

需要調整系統設定，但不確定設定鍵名稱、預設值，或填錯是否會導致啟動失敗時，皆可在本章查詢。

## 設定來源與載入規則

設定會依下列順序疊加，後方來源會覆寫前方：

`src/Struo.Api/appsettings.json` → `appsettings.{Environment}.json` → 環境變數 → 命令列參數

- **預設檔案未列出的區段**：隨附的 `appsettings.json` 未包含 `Struo:Cors` 與 `GraphQl` 兩個區段；`Query` 區段在預設檔中僅含 `MaxOffset`，其餘 `Query` 鍵與上述兩個區段如需調整，請自行加入。
- **環境變數覆寫**：所有設定鍵皆可透過環境變數覆寫，只需將 `:` 替換為 `__`（例如 `Database__ConnectionString`）。唯一的例外是 `Testing` 區段的四個測試連線鍵，詳見本章最後一節。
- **重啟生效**：修改任何設定鍵都必須重新啟動應用程式行程才會生效。
- **相對路徑解析**：所有檔案與目錄路徑設定若填寫相對路徑，一律以應用程式的 content root（而非行程當前工作目錄）為基準解析——透過 systemd 等服務管理工具從其他目錄啟動時須留意此差異。Windows 磁碟機相對路徑（例如 `C:uploads`、`C:certs/key.pfx`）會在啟動驗證時被拒絕並指出對應設定鍵。
- **型別與驗證規則**：文中若註明某鍵「無額外驗證規則」，代表型別正確的值不會再接受範圍或內容檢查；但型別錯誤（例如 `Database:DbType` 拼錯、數值欄位填入文字）仍會造成錯誤——透過 `ValidateOnStart` 綁定的區段會在啟動時立即中止，其餘區段多於首次讀取時拋出例外。

::: warning 注意：陣列型設定的覆寫方式
在高優先層級中只設定陣列的前幾個元素，**不會縮短**預設設定檔中已填滿的陣列——未被覆寫的索引仍會保留原值。若要縮短陣列，請直接編輯設定檔本身；使用環境變數覆寫個別元素時，請加上索引（例如 `Oidc__Providers__google__Scopes__0=openid`）。

預設 `appsettings.json` 已預先填滿以下五個陣列：
- `Oidc:Providers:{id}:Scopes`
- `Struo:Files:ImageTransform:AllowedFormats`
- `Struo:Files:ImageTransform:SizeSteps`
- `Struo:Files:ImageTransform:TransformableContentTypes`
- `Struo:Files:AllowedContentTypes`

其中前四個陣列即使整段刪除，啟動時仍會自動補回內建預設值。
:::

### 執行環境（`ASPNETCORE_ENVIRONMENT`）

| 鍵 | 型別 | 預設值 |
|---|---|---|
| `ASPNETCORE_ENVIRONMENT` | 環境變數 | 未設定時為 `Production` |

`launchSettings.json` 的兩個 profile 皆將其設為 `Development`，因此第 3 章的 `./struo`（實際執行 `dotnet run` 並套用同一個啟動設定檔）預設以開發環境（`Development`）執行。

`ASPNETCORE_ENVIRONMENT` 除了決定要載入哪一份 `appsettings.{Environment}.json`，也會切換以下環境相依行為：

- **僅於 `Development` 啟用**：`GraphQl:ExposeSchema` 預設值、Nitro IDE、啟動時結構檢查（與 `migrate:check` 相同，發現錯誤即中止啟動）。
- **預設僅於 `Development` 啟用**：`/scalar` 與 `/openapi/v1.json`（可透過 `OpenApi:Enabled` 覆寫）。
- **預設於 `Development` 以外的所有環境生效**：Cookie 的 `SecurePolicy` 為 `Always`（可透過 `Auth:Cookie:RequireSecure` 覆寫）。

::: details 進階細節：Docker Compose 主機端環境變數
以下八個變數僅供 `docker-compose.yml` 控制主機端對應，不會傳遞至 API 的組態中：

- `STRUO_PG_PORT`、`STRUO_REDIS_PORT`、`STRUO_ADMIN_PORT`、`STRUO_API_PORT`
- `STRUO_MINIO_PORT`、`STRUO_MINIO_CONSOLE_PORT`（修改 `STRUO_MINIO_PORT` 時，需自行同步更新 `Struo:Files:S3:Endpoint`）
- `STRUO_BIND_ADDRESS`：各連接埠綁定的主機位址，預設為 `127.0.0.1`。
- `STRUO_CLIENT_MAX_BODY_SIZE`：管理後台映像中 nginx 允許的上傳請求 body 上限，預設 `32m`（見[第 20 章](20-deployment.md)）。

另有兩個變數與上述不同：`STRUO_ADMIN_EMAIL` 與 `STRUO_ADMIN_PASSWORD`。Compose 會將兩者映射為 `Auth__BootstrapAdmin__Email` 與 `Auth__BootstrapAdmin__Password` 傳給 `api` 服務，僅影響 Compose 啟動的 API，不影響本機直接執行的 API。`STRUO_ADMIN_PASSWORD` 沒有預設值且為必填（留空時 Compose 會拒絕啟動），`STRUO_ADMIN_EMAIL` 亦建議改掉預設值。
:::

## Database

| 鍵 | 型別 | 預設值 |
|---|---|---|
| `Database:DbType` | 列舉 | `PostgreSQL` |
| `Database:ConnectionString` | 字串 | 見下文 |
| `Database:TablePrefix` | 字串（可留空） | `struo_` |
| `Database:MigrateOnStartup` | 布林 | `false` |
| `Database:MigrationLockTimeoutSeconds` | 整數（秒） | `60` |
| `Database:MigrationCommandTimeoutSeconds` | 整數（秒） | `300` |
| `Database:ReadinessTimeoutSeconds` | 整數（秒） | `3` |
| `Database:CommandTimeoutSeconds` | 整數（秒） | `300` |
| `Database:UnavailableRetryAfterSeconds` | 整數（秒） | `5` |

`Database:ConnectionString` 的預設值如下（此為實際展開值，非 `appsettings.json` 的巢狀格式）：

```text
Database:ConnectionString = Host=localhost;Port=5432;Database=struo;Username=REPLACE_ME;Password=REPLACE_ME
```

- **`ConnectionString`**：留空或省略會導致啟動立即失敗，不會等到首次查詢才報錯。API 本身不主動建表，資料表須由 `migrate` 命令建立，或於 `MigrateOnStartup` 為 `true` 時在啟動階段建立（詳見[第 21 章：資料庫結構管理與升級](21-schema-and-upgrades.md)）。
- **`TablePrefix`**：加在框架自帶十二張資料表的基底名稱之前（`FrameworkEntityTypes.All` 的十一個 entity 加上版本表 `schema_versions`）。僅允許小寫字母、數字與底線，首字須為字母，最長 16 字元；空字串代表不加前綴。部落格範例與你的自訂集合不受影響。
- **`MigrateOnStartup`**：為 `false`（所有環境的預設）時，資料庫有待套用的 migration 就拒絕啟動，由部署流程先執行 `migrate`；設為 `true` 則在開始服務請求前自動套用。
- **`MigrationLockTimeoutSeconds`**：`migrate`、`migrate:baseline` 與 `MigrateOnStartup` 等待 migration 鎖的逾時秒數，範圍 `1`–`3600`（超出範圍將導致啟動失敗）。
- **`MigrationCommandTimeoutSeconds`**：FluentMigrator 處理器執行每一個 migration 指令的逾時秒數，範圍 `0`–`86400`（`0` 表示無上限，超出範圍將導致啟動失敗）。此值優先於連線字串裡寫明的 command timeout；若自訂 migration 透過 `Execute.WithConnection` 自行開啟指令，則由該 migration 自行設定逾時。
- **`ReadinessTimeoutSeconds`**：`/health/ready` 等待資料庫回應的秒數上限，逾時則回傳 `503`；範圍 `1`–`60`，建議設為小於負載平衡器的探測逾時時間。
- **`CommandTimeoutSeconds`**：單一請求資料庫命令的最長執行秒數，超過即由驅動程式中止；範圍 `1`–`86400`（超出範圍將導致啟動失敗）。
  - 此值只管一般請求的資料庫指令，`/health/ready` 由 `ReadinessTimeoutSeconds` 控制，migration 則由 `MigrationCommandTimeoutSeconds` 控制。
  - 當資料庫停止回應時，等待中的請求會阻塞此秒數加上驅動程式額外等待時間；設定代理伺服器讀取逾時請依[第 20 章](20-deployment.md)的公式計算，不要只填此鍵的值。
- **`UnavailableRetryAfterSeconds`**：`503` `DATABASE_UNAVAILABLE` 回應中 `Retry-After` 標頭的秒數（見[第 12 章](12-rest-conventions.md)）；範圍 `1`–`3600`（超出範圍將導致啟動失敗）。

::: warning 注意：切勿對既有資料庫直接變更 `TablePrefix`
若對已存在框架資料表的資料庫修改 `TablePrefix`，新前綴底下將找不到任何資料表或版本紀錄：執行 `migrate` 會在新前綴下建立一整套空白框架資料表並重新植入初始資料，既有資料表不會被讀取；若 `MigrateOnStartup` 為 `false`，啟動時則會以「有待套用的 migration」為由拒絕啟動。如需更換前綴，必須先將所有既有框架資料表（包含版本表）更名為新前綴。
:::

::: info 說明：未使用的設定鍵
API 不會使用 `Database:MigrationsPath` 與 `Database:AutoSyncSchema`。若組態中留有這兩個鍵，系統不會套用其值，並於啟動時各自記錄一筆警告：

```text
[07:39:45 WRN]  The configuration key Database:MigrationsPath is not used: migrations are code in the scanned assemblies and are applied with the 'migrate' command. <s:Struo.Startup>
```
:::

::: details 進階細節：啟動時的資料庫驗證與初始化順序
透過 `ValidateOnStart` 綁定的設定會先於資料庫階段完成驗證；若有無效設定，主機在嘗試連線資料庫之前即會中止啟動，`MigrateOnStartup` 也不會套用任何 migration。CLI 命令不執行完整主機驗證，僅驗證其自身讀取的設定。

資料庫階段的啟動順序如下：
1. 若組態中出現 `Database:MigrationsPath` 或 `Database:AutoSyncSchema`，各自記錄警告。
2. 若 `MigrateOnStartup` 為 `true`，取得鎖並套用待執行的 migration；若為 `false`，檢查資料庫狀態，凡框架資料表已存在卻缺少版本表，或仍有待套用的 migration，皆拒絕啟動。
3. 在 `Development` 環境執行結構檢查，若有錯誤則拒絕啟動。
4. 當 `DbType` 為 `SqlServer` 時，查詢資料庫是否已啟用 `READ_COMMITTED_SNAPSHOT`；若未啟用則記錄警告（此設定為必要項目，詳見[第 20 章：部署](20-deployment.md#sql-server-開啟-read-committed-snapshot)）。
:::

## Struo:ContentAssemblies

| 鍵 | 型別 | 預設值 |
|---|---|---|
| `Struo:ContentAssemblies` | 字串陣列 | `[]` |

直接放在主機專案 `src/Struo.Api` 的 `Content/` 中的內容類別會隨主機組件自動掃描，不需要這個設定；只有在你將內容模型抽成獨立類別庫（例如 `Acme.Content`）時才需要填寫。清單中的每個組件名稱都必須能透過 `Assembly.Load` 解析（實務上代表 `Struo.Api` 專案直接參照該組件）。無法解析的名稱會立即導致啟動失敗，不會靜默略過。

對於每個被掃描的組件（包含內容組件、框架組件與宿主組件），只要有任何型別無法載入（例如缺少依賴套件），啟動同樣會中止，並於錯誤訊息中列出組件名稱、失敗的型別數量與載入錯誤，確保帶有 `[CmsCollection]` 的型別不會被悄悄忽略。

::: warning 注意：組態讀取時機
此鍵會在 `builder.Build()` 之前直接從 `builder.Configuration` 讀取，不經由 `IOptions<T>`。因此它能讀取啟動前已註冊的所有標準組態來源，但若你在 `CreateBuilder` 之後才加入自訂組態提供者，該提供者中的設定將不會被此鍵讀取，且系統不會報錯。
:::

## Struo:Files

| 鍵 | 型別 | 預設值 |
|---|---|---|
| `Struo:Files:Backend` | 字串 | `"local"` |
| `Struo:Files:MaxUploadBytes` | 長整數（bytes） | `26214400` |
| `Struo:Files:AllowedContentTypes` | 字串陣列 | 程式為 `[]`；預設檔預填 18 種 |
| `Struo:Files:DefaultStatus` | 字串 | `"published"` |
| `Struo:Files:PresignedRedirect` | 布林 | `false` |

在此頂層區段中，`Backend`、`DefaultStatus`、`MaxUploadBytes`、`AllowedContentTypes` 與所選儲存後端的驗證項目都會在啟動時檢查；`PresignedRedirect` 以及未於 [ImageTransform](#imagetransform) 標註驗證的鍵沒有額外驗證規則。

- **`Backend`**：可設為 `local`、`s3` 或 `custom`；無法辨識的值會導致啟動失敗。選擇 `custom` 時，核心不建立內建儲存，也不會檢查 `Local` 或 `S3` 的連線鍵（僅驗證共用的 `S3:PresignTtlSeconds`）；fork 必須自行註冊 `IFileStorage`（見[第 15 章](15-files-and-media.md)），否則啟動失敗。
- **`MaxUploadBytes`**：範圍必須介於 `1` 至 `9223372036854710271`（保留 64 KiB multipart 封裝空間的最大值），超出範圍會導致啟動失敗並指出該鍵與範圍。此上限同時檢核請求宣告的長度與實際讀取的位元組數，即使偽造 `Content-Length` 仍受限制。
- **`AllowedContentTypes`**：
  - 留空（`[]`）代表不限制上傳檔案格式，可正常啟動；預設的 `appsettings.json` 已預填 18 種常見 MIME 類型。比對時不分大小寫。
  - 啟動時會逐項檢查清單，拒絕無法與上傳請求比對的寫法：帶參數（如 `text/plain; charset=utf-8`）、前後有空白、無法解析的字串，以及媒體範圍萬用字元（如 `image/*`）。
  - 錯誤訊息會列出設定鍵、環境變數寫法與問題項目；帶參數或空白的項目會提示應改用的格式（`Use '…'`），無法解析或萬用字元項目則說明不支援萬用字元與清單。
- **`DefaultStatus`**：新上傳檔案的預設狀態，僅接受 `"published"` 或 `"draft"`（其他值將導致啟動失敗，並指出 `Struo:Files:DefaultStatus`）。已發布檔案可供任何持有 id 的用戶端讀取；草稿僅供已登入且具備 `file` 寫入權限的用戶端讀取，編輯者可於上傳後切換狀態（見[第 15 章](15-files-and-media.md)）。若設為 `draft`，從網站設定頁上傳的 Logo 必須先發布才能儲存（否則回傳 `400`），且匿名頁面與唯讀媒體庫使用者存取該檔案時會收到 `404`。
- **`PresignedRedirect`**：設為 `true` 時，檔案下載會回傳 `302` 導向儲存後端的預簽章網址；預設 `false` 由 API 直接串流檔案內容，適用於瀏覽器無法直接連線儲存後端的架構。

不同類型請求的 body 大小上限如下：

| 請求類型 | 上限 | 控制設定 |
|---|---|---|
| 上傳 `POST /api/files` | `MaxUploadBytes` + 64 KiB | `Struo:Files:MaxUploadBytes` |
| JSON body 與 `POST /graphql` | 4 MiB | `Api:MaxJsonBodyBytes` |
| 其他請求 body | 30,000,000 bytes | 伺服器預設值 |

::: tip 提示
管理後台容器的 nginx 另有獨立的請求大小限制（`CLIENT_MAX_BODY_SIZE`）。調高 `MaxUploadBytes` 時，請記得同步調高 nginx 上限，詳見[第 20 章](20-deployment.md)。
:::

### Local

| 鍵 | 型別 | 預設值 |
|---|---|---|
| `Struo:Files:Local:RootPath` | 字串 | `"App_Data/uploads"` |

當 `Backend="local"` 時，`RootPath` 為唯一於啟動時驗證的本機設定欄位。相對路徑依「設定來源與載入規則」所述的 content root 規則解析，且不接受 Windows 磁碟機相對路徑。

### S3

| 鍵 | 型別 | 預設值 |
|---|---|---|
| `Struo:Files:S3:Endpoint` | 字串（可留空） | `"REPLACE_ME"` |
| `Struo:Files:S3:Bucket` | 字串（可留空） | `"REPLACE_ME"` |
| `Struo:Files:S3:AccessKey` | 字串（可留空） | `"REPLACE_ME"` |
| `Struo:Files:S3:SecretKey` | 字串（可留空） | `"REPLACE_ME"` |
| `Struo:Files:S3:Region` | 字串 | `"us-east-1"` |
| `Struo:Files:S3:ForcePathStyle` | 布林 | `true` |
| `Struo:Files:S3:PresignTtlSeconds` | 整數（秒） | `300` |
| `Struo:Files:S3:ChecksumMode` | 列舉字串 | `"WhenRequired"` |
| `Struo:Files:S3:UseChunkEncoding` | 布林 | `true` |

- **必填欄位與位址驗證**：當 `Backend="s3"` 時，`Endpoint`、`Bucket`、`AccessKey` 與 `SecretKey` 都必須填入實際值；留空或保留預設的 `"REPLACE_ME"` 佔位值皆會導致啟動失敗。`Endpoint` 必須是絕對的 `http` 或 `https` URI，前後不可有空白，也不可包含帳號密碼（認證資訊請填在 `AccessKey` 與 `SecretKey`）。`Region` 與 `ForcePathStyle` 不會阻擋啟動。
- **`PresignTtlSeconds`**：預簽章網址的有效秒數，合法範圍為 `1`–`604800`（7 天）。當 `Backend` 為 `s3` 或 `custom` 時都會在啟動時檢查範圍（超出範圍即中止啟動），因為 `custom` 儲存後端同樣使用此鍵決定預簽章網址的有效期限。
- **`ChecksumMode`**：可設為 `"WhenRequired"`（僅在操作要求時附加與驗證檢查碼）或 `"WhenSupported"`（對所有支援檢查碼的操作皆啟用）。當 `Backend="s3"` 時，設定其他值會導致啟動失敗。
- **`UseChunkEncoding`**：控制上傳請求的簽章模式（與 `ChecksumMode` 獨立）。`true` 會使用 `aws-chunked` 串流逐塊簽章；`false` 則以整份內容的 SHA-256 簽章且不使用分塊格式。若使用的 S3 相容服務不支援分塊上傳，請設為 `false`。

### ImageTransform

| 鍵 | 型別與驗證範圍 | 預設值 |
|---|---|---|
| `Struo:Files:ImageTransform:Enabled` | 布林 | `true` |
| `Struo:Files:ImageTransform:MaxWidth` | 整數（px，≥ `1`） | `4096` |
| `Struo:Files:ImageTransform:MaxHeight` | 整數（px，≥ `1`） | `4096` |
| `Struo:Files:ImageTransform:AllowedFormats` | 字串陣列 | 見下文 |
| `Struo:Files:ImageTransform:DefaultQuality` | 整數（`1`–`100`） | `82` |
| `Struo:Files:ImageTransform:CachePath` | 字串 | `"App_Data/image-cache"` |
| `Struo:Files:ImageTransform:SizeSteps` | 整數陣列（皆 > `0`） | 見下文 |
| `Struo:Files:ImageTransform:TransformableContentTypes` | 字串陣列 | 見下文 |
| `Struo:Files:ImageTransform:MaxConcurrentTransforms` | 整數（≥ `2`） | `2` |
| `Struo:Files:ImageTransform:QueueTimeoutSeconds` | 整數（秒，≥ `0`） | `10` |
| `Struo:Files:ImageTransform:CacheMaxBytes` | 長整數（bytes） | `2147483648` |
| `Struo:Files:ImageTransform:MaxSourcePixels` | 整數（≥ `1`） | `50000000` |

上表標註數值範圍的鍵以及 `SizeSteps` 中的每個元素都會在啟動時檢查；超出範圍會直接中止啟動並指出對應設定鍵。`AllowedFormats` 預設值如下（此為實際展開值，非 `appsettings.json` 巢狀格式）：

```text
Struo:Files:ImageTransform:AllowedFormats = ["webp", "jpeg", "png", "avif"]
```

- **觸發條件與格式限制**：僅在 `Enabled=true`、用戶端明確指定寬度、高度或輸出格式其中之一，且來源檔案的 MIME 類型位於 `TransformableContentTypes` 時才會執行轉換，否則直接串流原始檔案。`AllowedFormats` 留空或整段刪除時，啟動會自動補回內建四種格式，無法設成「完全不允許任何格式」，且僅於用戶端明確要求 `format` 時檢查；要停用轉換功能請設 `Enabled=false`。
- **快取路徑（`CachePath`）**：
  - **路徑解析與驗證**：相對路徑依 content root 解析，不接受 Windows 磁碟機相對路徑（見「設定來源與載入規則」）。目錄結構、永久刪除清理與啟動整理機制見[第 15 章](15-files-and-media.md)「變體快取」。
  - **目錄共用與刪除範圍**：StruoCMS 不會動用非標準格式的檔案或目錄，但名稱為標準小寫 GUID（檔案 id）的目錄屬於快取範圍，會在該檔案永久刪除時連同其中所有內容一併移除。只要不把其他檔案放進以 GUID 命名的子目錄，此路徑可安全共用。

以下設定用於限制單一用戶端可耗用的運算與磁碟資源：

- **`SizeSteps`**：允許輸出的寬高階梯，預設為 `[64, 128, 256, 320, 480, 640, 768, 1024, 1280, 1600, 1920, 2560, 3840, 4096]`。請求的寬高會向上對齊至最接近的階梯；超過最大階梯時取最後一階（同時仍受 `MaxWidth`／`MaxHeight` 封頂）。階梯越精簡，產生的快取變體越少；留空會補回預設值。
- **`TransformableContentTypes`**：允許進行轉換的來源類型，預設為 `image/jpeg`、`image/png`、`image/webp`、`image/avif` 與 `image/gif`。其他格式（包括 SVG）即使附帶轉換參數，也一律回傳原始位元組。
- **`MaxConcurrentTransforms` 與 `QueueTimeoutSeconds`**：`MaxConcurrentTransforms` 限制同時執行的轉換數量；匿名請求最多只能占用總數減一個名額，確保已驗證請求（session cookie 或 bearer token）永遠保留至少一個可用名額。無可用名額時，請求最多等待 `QueueTimeoutSeconds` 秒（`0` 代表立即拒絕），逾時則回傳 `503` `IMAGE_TRANSFORM_BUSY` 並附帶 `Retry-After` 標頭。
- **`CacheMaxBytes`**：磁碟上變體快取的容量上限。當寫入後超出上限時，系統會依最久未讀取（LRU）順序清除變體，直到容量降至上限的 90%，避免後續寫入立即再次觸發清理。設為 `0` 或負數代表不設上限。僅變體檔案計入容量（不含暫存檔）；刪除失敗僅記錄日誌，不會導致請求失敗。
- **`MaxSourcePixels`**：允許解碼的來源圖片最大總像素數（寬 × 高）。系統僅讀取檔案標頭即可取得尺寸（不進行完整解碼）：GIF 取影格所需畫布大小，AVIF 取標頭宣告的最大影像尺寸。超出上限或標頭無法解析的檔案會直接回傳原始位元組。

## Struo:Cors

| 鍵 | 型別 | 預設值 |
|---|---|---|
| `Struo:Cors:AllowedOrigins` | 字串陣列 | `[]` |

留空（`[]`）時仍可正常啟動，系統不會呼叫 `UseCors`，任何回應都不帶 CORS 標頭；同源部署（例如 Vite 開發代理，或管理後台與 API 同網域部署）皆應保持留空。

::: warning 注意：跨來源設定的 HTTPS 與 `SameSite=Lax` 限制
一旦設定任何允許來源，系統便會強制將 session cookie 設為 `SecurePolicy=Always`（`SameSite` 維持 `Lax`），並對清單中的來源啟用 `AllowCredentials`、任意標頭與任意 HTTP 方法。

- **前後端皆須使用 HTTPS**：帶有 `Secure` 屬性的 cookie 僅透過 HTTPS 傳送，否則登入驗證會靜默失效。
- **僅支援同主網域的兄弟子網域**：由於 cookie 維持 `SameSite=Lax`，僅支援例如 `https://admin.example.com` 搭配 `https://api.example.com` 的部署模式。不支援管理後台與 API 分屬不同主網域的架構（瀏覽器將視為跨站請求而不傳送 cookie）。
:::

每個項目都必須填寫精確來源（例如 `https://admin.example.com`），比對時採小寫並將非 ASCII 主機名稱轉為 punycode，比對規則與 ASP.NET Core CORS 政策一致。只要清單中出現以下任一種無效寫法，主機啟動就會失敗，錯誤訊息會指出項目索引與環境變數寫法（例如 `Struo__Cors__AllowedOrigins__0`），且不會回顯原設定值：

- 裸 `*` 或萬用子網域（例如 `https://*.example.com`）
- 空白項目、缺少協定，或協定不是 `http`／`https`
- 帶有路徑、結尾斜線、查詢字串、片段（`#`）或帳密（`@`）
- 明寫協定預設連接埠（例如 `https://admin.example.com:443` 或 `http://admin.example.com:80`），或連接埠留空、帶有前導零（例如 `:08080`）

同一份清單亦決定 OIDC 登入所接受的絕對 `returnUrl`（見[第 16 章](16-authentication.md)）；靜態託管後台的部署方式見[第 20 章](20-deployment.md)。

## Api

| 鍵 | 型別 | 預設值 |
|---|---|---|
| `Api:MaxJsonBodyBytes` | 整數（bytes） | `4194304`（4 MB） |

限制所有接收 JSON 的 REST 端點以及 `POST /graphql` 的請求 body 大小。超過上限時回傳 `413` 與錯誤代碼 `PAYLOAD_TOO_LARGE`（見[第 12 章](12-rest-conventions.md)）。設定值必須大於 `0`，否則啟動失敗。

檔案上傳不屬於 JSON 請求，改受 `Struo:Files:MaxUploadBytes` 管控，因此調整大檔上傳上限時無須更動此鍵。

## Query

| 鍵 | 型別 | 預設值 |
|---|---|---|
| `Query:MaxLimit` | 整數 | `100` |
| `Query:MaxOffset` | 整數 | `100000` |
| `Query:DefaultLimit` | 整數 | `25` |
| `Query:MaxFilterConditions` | 整數 | `50` |
| `Query:MaxRelationDepth` | 整數 | `6` |
| `Query:MaxSortFields` | 整數 | `5` |
| `Query:MaxDeepRelations` | 整數 | `20` |
| `Query:MaxExpandRows` | 整數 | `1000` |
| `Query:MaxFacets` | 整數 | `10` |
| `Query:MaxFacetValues` | 整數 | `50` |
| `Query:MaxAggregates` | 整數 | `10` |
| `Query:MaxSearchCandidates` | 整數 | `1000` |
| `Query:MaxInValues` | 整數 | `500` |
| `Query:MaxRelationLinks` | 整數 | `1000` |

所有十四個鍵皆透過 `ValidateOnStart` 綁定：除 `MaxInValues` 驗證範圍為 `[Range(1, 900)]` 之外，其餘十三個鍵皆為 `[Range(1, int.MaxValue)]`。此外，`DefaultLimit` 不可大於 `MaxLimit`（違反時啟動失敗，錯誤訊息會同時列出這兩個鍵）。任何超出範圍的值皆會直接中止啟動；未宣告的鍵名（例如拼錯字）則會被靜默忽略。

### 各項查詢上限的執行行為

- **`MaxLimit` 與 `DefaultLimit`**：請求的 `limit` 超過 `MaxLimit` 時會自動夾緊至上限（不會報錯）；省略 `limit` 或傳入非正值時則改用 `DefaultLimit`。
- **`MaxOffset`**：限制頂層與 `deep` 巢狀清單的 `offset`（適用於 REST、`POST .../query` 與 GraphQL）。等於 `MaxOffset` 時正常回傳；超過上限時，REST 與 `POST .../query` 回傳 `400`，GraphQL 回傳 `200` 附帶 `BAD_USER_INPUT` 錯誤，訊息會指出上限並建議改以篩選條件縮小範圍。
- **`MaxFilterConditions`**：超過時查詢在執行前即被拒絕並指出上限名稱。在 REST 中為整筆請求共用的額度（根層 `filter` 與所有巢狀 `deep` 篩選合併計算）；在 GraphQL 中則由同一個 operation 內的每個集合查詢欄位各自獨立計算。
- **`MaxInValues`**：
  - 累計 `_in` 與 `_nin` 中的值總數（查詢字串清單依逗號切分計數，JSON 陣列逐元素計數）。REST 由根層 `filter`、關聯量詞與所有巢狀 `deep` 篩選共用額度；GraphQL 則依每個集合查詢欄位分別計算。
  - 超過上限時不執行查詢，REST 回傳 `400`，GraphQL 回傳 `200` 附帶 `BAD_USER_INPUT` 錯誤（訊息列出上限與鍵名）。
  - 文字欄位的 `_in`／`_nin` 每個值都會綁定一個參數，將上限定於 `900` 以內是為了避開 SQLite 的 1000 層運算式深度上限與 SQL Server 單一命令 2100 個參數限制。
- **`MaxFacets`、`MaxAggregates`、`MaxSortFields` 與 `MaxDeepRelations`**：任一超限皆在執行前直接拒絕並指出上限名稱。`MaxSortFields` 對頂層 `sort` 與每個巢狀清單的 `sort` 分別計算欄位數；`MaxDeepRelations` 累計單次請求的 `deep` 樹中所有關聯節點總數。
- **`MaxRelationDepth`**：計算路徑中的關聯跳轉次數，最終欄位名稱本身與 `_junction` 虛擬區段皆不計入。
- **`MaxExpandRows`**：限制 `deep` 展開一頁資料時，單次關聯查詢最多讀取的列數；超出即回傳 `400` 並指出該關聯名稱，絕不靜默截斷結果。唯一例外是展開單一父列的一對多關聯且巢狀清單帶有 `limit` 時，因由資料庫直接套用視窗而不受此上限限制。
- **`MaxRelationLinks`**：限制單次寫入（REST 與 GraphQL）時，單一多對多關聯可接受的 id 數量。超限時不寫入任何資料，REST 回傳 `400`，GraphQL 回傳 `200` 附帶 `BAD_USER_INPUT` 錯誤（訊息指出關聯名稱與設定鍵）。還原版本紀錄不受此限，因快照屬系統內部保存資料。
- **`MaxSearchCandidates`**：超過上限時不會截斷結果，而是視為 `ISearchProvider` 回傳了異常數量，直接拋出 `500` 例外。

## Auth

| 鍵 | 型別 | 預設值 |
|---|---|---|
| `Auth:BootstrapAdmin:Email` | 字串 | `"admin@admin.com"` |
| `Auth:BootstrapAdmin:Password` | 字串 | `""` |
| `Auth:Password:MinLength` | 整數 | `8` |
| `Auth:Password:MaxLength` | 整數 | `128` |
| `Auth:Cookie:RequireSecure` | 布林（可留空） | 無（依環境判斷） |
| `Auth:Cookie:Name` | 字串（可留空） | 無（依 `Secure` 判斷） |

### 初始管理員帳號（Bootstrap Admin）

`Auth:BootstrapAdmin:Email` 與 `Auth:BootstrapAdmin:Password` 由核心種子 migration（`SeedCoreData`）在空資料庫上套用一次，不會回補至既有資料庫。這兩個鍵沒有對應的選項類別，而是由種子 migration 直接從組態讀取字串，因此執行 `migrate` 的環境中必須提供它們。

- 範本出貨時密碼留空，系統不會自動產生也不會輸出任何隨機密碼；預設信箱 `admin@admin.com` 雖可運作，仍建議更改。
- 指定的密碼必須通過 `Auth:Password` 原則，且不可為 `admin`（不分大小寫）。
- 種子 migration 執行時若密碼為空或不符合原則，`migrate`、`migrate:preview` 與 `Database:MigrateOnStartup` 皆會拒絕執行，並於錯誤訊息中指出 `Auth__BootstrapAdmin__Password`。
- 初始資料植入完成後即無須再保留此密碼設定，可直接移除。

### 密碼原則

`Auth:Password:MinLength` 與 `Auth:Password:MaxLength` 共用於 `POST /api/users` 與 `PUT /api/users/{id}/password` 驗證。啟動時會檢核 `MinLength >= 1 && MinLength <= MaxLength`，設定錯誤會中止啟動。前端僅透過 `GET /api/config` 取得 `MinLength`。

### Session Cookie 設定

- **`Auth:Cookie:RequireSecure`**：控制 session cookie 是否一律帶有 `Secure` 屬性。留空時，`Development` 以外的環境預設為 `Always`，`Development` 則跟隨請求協定；設為 `true` 在所有環境強制啟用；設為 `false` 則允許透過純 HTTP 傳送（例如前方尚未配置 TLS 的類 Staging 環境）。請注意，只要 `Struo:Cors:AllowedOrigins` 設有任何來源，不論此鍵為何，都會強制設為 `Secure`。
- **`Auth:Cookie:Name`**：Session cookie 名稱；CSRF 防護與 session 輪替皆自動跟隨此名稱。留空時，凡 cookie 一律帶 `Secure` 的環境（非 `Development` 預設、已設定 CORS 來源、或 `RequireSecure=true`）會自動採用 `__Host-struo.session`，其餘環境採用 `struo.session`。

::: warning 注意：Cookie 名稱與安全前綴的啟動驗證
若 `Auth:Cookie:Name` 包含無效的 cookie 字元（僅允許字母、數字與 ``! # $ % & ' * + - . ^ _ ` | ~``），或使用 `__Secure-`／`__Host-` 前綴但 cookie 並非一律 `Secure`，又或使用 `__Host-` 前綴但 cookie 帶有 `Domain` 或 `Path` 非 `/`，主機啟動時會立即中止並指出該設定鍵。StruoCMS 不送 `Domain`，也不送 `/` 以外的 `Path`。詳見[第 25 章](25-after-forking.md)關於 `__Host-` 前綴的說明。
:::

## OpenApi

| 鍵 | 型別 | 預設值 |
|---|---|---|
| `OpenApi:Enabled` | 布林（可留空） | 無（依環境判斷） |

留空時，`/openapi/v1.json` 與 `/scalar` 僅於 `Development` 環境開放，其餘環境（含正式環境）一律回傳 `404`。設為 `true` 在所有環境皆開放，設為 `false` 則全面關閉。

::: danger 重要安全提醒
`/openapi/v1.json` 與 `/scalar` 皆未經身分驗證即公開完整的 API 規格。若需在 `Development` 以外的環境啟用，請務必於前方自行建置驗證保護層。
:::

## Rbac

| 鍵 | 型別 | 預設值 |
|---|---|---|
| `Rbac:PublicReadCollections` | 字串陣列 | `[]` |

::: info 說明
此設定僅在核心種子 migration 首次執行時套用一次。事後修改並重啟服務不會回溯授予既有資料庫的公開讀取權限；請在首次執行 `migrate` 前設定妥當，或於系統運作後透過管理後台與 API 補授權限。
:::

## GraphQl

| 鍵 | 型別與範圍 | 預設值 | 說明 |
|---|---|---|---|
| `GraphQl:ExposeSchema` | 布林（可留空） | 依環境判斷 | 開放 schema 探索 |
| `GraphQl:MaxExecutionDepth` | 整數（≥ 1） | `12` | 單次選擇集最大深度 |
| `GraphQl:MaxFieldCost` | 數值（> 0） | `150` | 單次查詢欄位成本上限 |
| `GraphQl:MaxTypeCost` | 數值（> 0） | `150` | 單次查詢型別成本上限 |
| `GraphQl:MaxFieldCycleDepth` | 整數（1–65535） | `3` | 單一路徑同欄位重複上限 |
| `GraphQl:MaxBatchSize` | 整數（1–1024） | `50` | 單次請求變數批次上限 |

- **`ExposeSchema`**：留空時僅在 `Development` 環境預設開放，其餘環境（含正式環境）預設關閉。此鍵僅控制 schema 探索能力（introspection 與 `GET /graphql?sdl`），不影響 `POST /graphql` 查詢本身。內建的 Nitro 瀏覽器 IDE 僅依 `Development` 環境獨立判斷，不受此鍵控制。
- **啟動驗證與讀取方式**：其餘五個上限鍵超出表列合法範圍皆會導致啟動失敗並指出該鍵。這五個鍵僅從組態讀取，在程式碼中修改 `GraphQlOptions` 不具作用。
- **調整成本上限**：預設上限是以核心 schema 測得；若 fork 加入較複雜的查詢，請依需求調高，詳見[第 14 章：GraphQL API](14-graphql.md#深度上限)。

## ForwardedHeaders

| 鍵 | 型別 | 預設值 |
|---|---|---|
| `ForwardedHeaders:Enabled` | 布林 | `false` |
| `ForwardedHeaders:KnownProxies` | 字串陣列（IP） | `[]` |
| `ForwardedHeaders:KnownNetworks` | 字串陣列（CIDR） | `[]` |
| `ForwardedHeaders:ForwardLimit` | 整數（≥ 1） | `1` |

預設關閉，系統會忽略 `X-Forwarded-For`、`X-Forwarded-Proto` 與 `X-Forwarded-Host`，僅採用實際 TCP 連線的來源位址、協定與主機名稱。當 API 部署於反向代理後方，且需辨識真實用戶端資訊（例如依 IP 進行登入限流，或讓 OIDC 組出正確的重新導向網址）時，請啟用此區段。

此中介軟體排列於請求紀錄、身分驗證、session 輪替與速率限制之前，並依 `ForwardLimit` 採信代理層數。透過環境變數指定陣列時請使用索引格式，例如 `ForwardedHeaders__KnownNetworks__0=172.16.0.0/12`。

- **`ForwardLimit`**：用戶端與 API 之間的代理層數。預設 `1` 適用於單層反向代理；若架構為「負載平衡器 → nginx → API」，請設為 `2` 並將兩層代理皆加入信任清單（若維持 `1`，API 會誤將負載平衡器 IP 視為真實用戶端）。

::: warning 注意：`Enabled=true` 時的啟動驗證
啟用後，系統僅信任 TCP 來源符合 `KnownProxies`（單一 IP）或落在 `KnownNetworks`（CIDR 範圍，例如 `172.16.0.0/12`）的請求，其餘來源的轉發標頭一律忽略。

以下任一情況皆會導致主機啟動失敗並指出對應鍵（例如 `ForwardedHeaders:KnownNetworks:0`）：
- `KnownProxies` 與 `KnownNetworks` 兩者皆為空。
- 清單中包含無效的 IP 位址或 CIDR 格式。
- `ForwardLimit` 小於 `1`。

當 `Enabled=false` 時，不會讀取上述兩個清單。
:::

## RateLimiting

| 鍵 | 型別 | 預設值 |
|---|---|---|
| `RateLimiting:Login:Enabled` | 布林 | `false` |
| `RateLimiting:Login:PermitLimit` | 整數 | `5` |
| `RateLimiting:Login:WindowSeconds` | 整數（秒） | `60` |
| `RateLimiting:LoginAccount:Enabled` | 布林 | `true` |
| `RateLimiting:LoginAccount:PermitLimit` | 整數 | `10` |
| `RateLimiting:LoginAccount:WindowSeconds` | 整數（秒） | `900` |
| `RateLimiting:LoginConcurrency:Enabled` | 布林 | `true` |
| `RateLimiting:LoginConcurrency:PermitLimit` | 整數 | `4` |
| `RateLimiting:LoginConcurrency:QueueLimit` | 整數 | `32` |
| `RateLimiting:Password:Enabled` | 布林 | `true` |
| `RateLimiting:Password:PermitLimit` | 整數 | `5` |
| `RateLimiting:Password:WindowSeconds` | 整數（秒） | `60` |

::: warning 注意：數值範圍於啟動時一律驗證
全部八個數值鍵在主機啟動時皆會接受驗證（不論其所屬政策是否啟用）；超出範圍將直接中止啟動，並列出完整鍵名與合法範圍。系統不提供代表「無上限」的數值，若要停用某項限流請將對應的 `Enabled` 設為 `false`。

- `Login`、`LoginAccount`、`Password`：`PermitLimit` 為 `1`–`1000000`，`WindowSeconds` 為 `1`–`86400`。
- `LoginConcurrency`：`PermitLimit` 為 `1`–`1000`，`QueueLimit` 為 `0`–`10000`。
:::

當 `Login:*`、`LoginConcurrency:*` 或 `Password:*` 觸發限流時，系統回傳 `429`、標示政策名稱的錯誤訊息與 `Retry-After` 標頭；`LoginAccount` 的 `429` 則由登入端點直接回傳固定訊息。

### 各項限流政策說明

- **`Login:*`（依 IP 限流）**：保護 `POST /api/auth/login` 的固定視窗限制。預設關閉，因為後台使用者常共用同一對外 IP，啟用後即便正確設定 `ForwardedHeaders`，仍可能導致整個辦公室同時遭到封鎖。若要在反向代理後方啟用，必須一併設定 `ForwardedHeaders:Enabled` 與信任代理清單，否則所有流量都會被歸入代理 IP 的同一個計數桶。此狀態僅存於各節點記憶體中；若需跨副本的 IP 限流，請配置於前方的 API Gateway 或 WAF。
- **`LoginAccount:*`（依帳號限流）**：依請求中的 email 分桶，並於密碼驗證**之前**遞增計數，使遭攔截的請求不會耗費 Argon2id 運算，也能防堵併發猜測繞過上限；登入成功後會清除該帳號計數。不論帳號是否存在、密碼錯誤或帳號已停用，皆計為一次嘗試並回傳一致的 `429`，藉此防止帳號列舉。預設 900 秒長視窗旨在防範針對單一帳號的持續密碼噴灑。
  - 設定 `Redis:ConnectionString` 時，每個帳號採用跨副本共用的 Redis 原子計數器；Redis 無法連線時登入將回傳 `5xx`，不會跳過檢查。
  - 未設定 Redis 時，計數存於單一節點的記憶體快取（搭配每帳號鎖序列化），各副本獨立計算。
- **`LoginConcurrency:*`（登入併發上限）**：限制單一節點內同時執行密碼雜湊驗證的登入請求數——同時執行 `PermitLimit` 個，最多另允許 `QueueLimit` 個排隊等待，其餘立即回傳 `429`。此機制能不問來源 IP 或帳號，有效控管 Argon2id 的 CPU 與記憶體用量；各副本獨立執行。
- **`Password:*`（修改密碼限流）**：保護 `PUT /api/users/{id}/password`，以操作者自身的 user id 分桶（僅在無法取得 user id 時退回 IP，但因該端點需登入，實務上不會發生）。因此 super-admin 批次替其他使用者重設密碼時，消耗的是自身額度，不會鎖定目標使用者。

::: info 說明：`LoginAccount` 的設計取捨
由於每次嘗試皆會計數，知曉特定帳號 email 的人可將該帳號的額度耗盡，使其在剩餘視窗時間內暫時無法使用密碼登入。這是刻意接受的取捨；SSO 登入不受此限制影響。
:::

## Branding

| 鍵 | 型別 | 預設值 |
|---|---|---|
| `Branding:Name` | 字串 | `"StruoCMS"` |
| `Branding:LogoUrl` | 字串（可留空） | 無 |

品牌名稱與 Logo 日常應於管理後台修改，而非透過設定檔。這兩個鍵僅作為資料庫 `struo_site_settings` 尚無儲存值時的備援預設值：`GET /api/config` 會分別檢視這兩個欄位，僅在資料庫尚未設定（或 Logo 檔案已下架）時退回此處設定。

## Localization

| 鍵 | 型別 | 預設值 |
|---|---|---|
| `Localization:Languages` | 物件陣列（`Code`、`Name`） | `en`、`zh-TW` |
| `Localization:DefaultLanguage` | 字串 | `en` |

此區段僅為 `struo_languages` 資料表的**初始種子來源**：核心種子 migration 執行時（透過 `migrate` 或 `MigrateOnStartup`），會依清單順序植入語系資料（`sort` 遞增、`enabled` 為 `true`，並於符合 `DefaultLanguage` 的列標記 `isDefault`）。

- 種子 migration 只執行一次，透過 `migrate:baseline` 接軌的既有資料庫不會重新植入；後續語系異動請在後台「System › Language」管理。
- **啟動驗證**：清單至少須包含一個語系、每個 `Code` 必須符合 `[A-Za-z0-9_-]{1,35}` 且不分大小寫唯一、`Name` 不可空白、`DefaultLanguage` 必須存在於清單內；任一不符皆會中止啟動。
- 環境變數與 `appsettings.{Environment}.json` 依索引合併陣列，可修改單項或於尾端追加（例如 `Localization__Languages__2__Code=ja`），但無法刪除既有項目；若要移除預先定義的語系，請直接修改你專案維護的 `appsettings.json`。

## Redis

| 鍵 | 型別 | 預設值 |
|---|---|---|
| `Redis:ConnectionString` | 字串（可留空） | `""` |

留空（或完全省略該鍵使值為 `null`）時，系統會退回記憶體內的分散式快取，每次重啟應用程式行程後所有 session 皆會遺失，僅適用於短暫本機測試。凡部署多個副本，或需要讓登入 session 在重啟後保留，皆必須設定此連線字串。

此鍵同時決定 `RateLimiting:LoginAccount` 的計數儲存位置：留空時使用本機記憶體快取，設定後則直接使用 Redis 原子計數。

## DataProtection

| 鍵 | 型別 | 預設值 |
|---|---|---|
| `DataProtection:ApplicationName` | 字串（不可空白） | `"StruoCMS"` |
| `DataProtection:RequireKeyProtection` | 布林 | `false` |
| `DataProtection:Certificate:Path` | 字串（PFX 路徑） | 空 |
| `DataProtection:Certificate:Password` | 字串 | 空 |
| `DataProtection:Certificate:Previous` | `Path`／`Password` 清單 | 空 |

DataProtection 金鑰負責簽章與加密身分驗證 cookie、antiforgery token 以及 OpenID Connect 的 correlation cookie。設定 `Redis:ConnectionString` 時，金鑰圈會儲存於 Redis 的 `DataProtection-Keys` 鍵下，讓所有副本共享同一組金鑰；未設定 Redis 時，金鑰圈保存於預設本機檔案路徑。

- **`ApplicationName`**：不論是否使用 Redis 皆會套用。共享同一金鑰圈的所有副本必須設定相同的值；留空會導致主機啟動失敗；變更此值會使所有已登入使用者登出一次。
- **`Certificate:Path`**：指向用來加密金鑰圈中每一把金鑰的 PFX 憑證（無論金鑰存於 Redis 或本機檔案）。相對路徑（包含 `Previous:*:Path`）依 content root 解析，且不接受 Windows 磁碟機相對路徑。檔案不存在或無法開啟時，啟動會立即中止，錯誤訊息僅指出檔案名稱，不會暴露密碼。
- **`Certificate:Password`**：若 PFX 憑證未設密碼可留空；有密碼時請透過環境變數（`DataProtection__Certificate__Password`）或密鑰管理系統提供，切勿提交至版本庫。
- **`Certificate:Previous`**：列出舊版憑證（每筆包含 `Path` 與 `Password`），僅用於解密先前以舊憑證寫入的金鑰；新金鑰一律使用 `Certificate:Path` 加密。若只設定 `Previous` 而未設定 `Certificate:Path`，主機啟動會失敗。憑證輪替流程見[第 20 章](20-deployment.md)。
- **`RequireKeyProtection`**：設為 `true` 時，只要 `Certificate:Path` 為空，主機在任何環境下都會拒絕啟動。

## Oidc

外部單一登入以身分提供者（provider）為單位設定。`Oidc:ReturnUrlDefault` 為全域共用設定，每個提供者則定義於 `Oidc:Providers:{id}` 之下。提供者 `id` 會出現於 URL 路徑中，因此僅允許小寫字母、數字與連字號（`[a-z0-9-]`），例如 `microsoft`、`google`、`acme-sso` 為合法值，而 `Google`、`acme_sso` 不合法。

| 鍵 | 型別 | 預設值 |
|---|---|---|
| `Oidc:ReturnUrlDefault` | 字串 | `"/"` |
| `Oidc:Providers:{id}:Enabled` | 布林 | `false` |
| `Oidc:Providers:{id}:DisplayName` | 字串 | 無 |
| `Oidc:Providers:{id}:Icon` | 字串 | 無 |
| `Oidc:Providers:{id}:Order` | 整數 | `0` |
| `Oidc:Providers:{id}:Authority` | 字串 | 無 |
| `Oidc:Providers:{id}:ClientId` | 字串 | 無 |
| `Oidc:Providers:{id}:ClientSecret` | 字串 | 無 |
| `Oidc:Providers:{id}:CallbackPath` | 字串 | `"/signin-oidc-{id}"` |
| `Oidc:Providers:{id}:Scopes` | 字串陣列 | `["openid", "email", "profile"]` |
| `Oidc:Providers:{id}:Prompt` | 字串（可留空） | `"select_account"` |
| `Oidc:Providers:{id}:RequireEmailVerified` | 布林 | `false` |
| `Oidc:Providers:{id}:AllowedTenantId` | 字串 | 無 |
| `Oidc:Providers:{id}:AllowedEmailDomains` | 字串陣列 | `[]` |
| `Oidc:Providers:{id}:AllowSuperAdminSignIn` | 布林 | `false` |

上表預設值指鍵不存在時的行為。隨附的 `appsettings.json` 內建兩筆預設停用的範例項目（`microsoft` 與 `google`）：

```json
"Oidc": {
  "ReturnUrlDefault": "/",
  "Providers": {
    "microsoft": {
      "Enabled": false,
      "DisplayName": "Microsoft 365",
      "Icon": "microsoft",
      "Order": 1,
      "Authority": "https://login.microsoftonline.com/REPLACE_TENANT_ID/v2.0",
      "ClientId": "REPLACE_ME",
      "CallbackPath": "/signin-oidc",
      "AllowedTenantId": "REPLACE_TENANT_ID"
    },
    "google": {
      "Enabled": false,
      "DisplayName": "Google",
      "Icon": "google",
      "Order": 2,
      "Authority": "https://accounts.google.com",
      "ClientId": "REPLACE_ME",
      "CallbackPath": "/signin-oidc-google",
      "RequireEmailVerified": true
    }
  }
}
```

設定檔中另包含與預設值相同的鍵（`Scopes`、`Prompt`、`AllowedEmailDomains`、`AllowSuperAdminSignIn`，以及 `microsoft` 的 `RequireEmailVerified` 與 `google` 的 `AllowedTenantId`），上述範例予以略過。

### 啟動驗證規則

停用的提供者不進行驗證，因此佔位項目可保留在設定檔中；但若提供者 `id` 違反命名規則，不論是否啟用都會導致啟動失敗。存取已停用或不存在的提供者時，`/api/auth/login/oidc/{provider}` 會回傳 `404`（不屬設定錯誤）。

啟用中的提供者若違反以下任一規則，啟動皆會失敗並指出對應鍵名：

- 必須設定 `DisplayName`、`Authority`、`ClientId` 與 `ClientSecret`；上述四個欄位加上 `AllowedTenantId`，只要值等於 `REPLACE_ME` 或包含 `REPLACE_TENANT_ID` 佔位值皆會導致啟動失敗。
- 若有設定 `AllowedTenantId`，不得只包含空白字元；`AllowedEmailDomains` 清單中不可有空白項目。
- 若設定了 `CallbackPath`，必須以 `/` 開頭。
- `Prompt` 須為空字串或合法值（見下方細節）。
- 多租戶 Entra `Authority`（`common`、`organizations`、`consumers` 或 consumers tenant GUID）必須搭配 `AllowedTenantId` 或 `AllowedEmailDomains`。
- Google `Authority`（`https://accounts.google.com`）必須搭配非空的 `AllowedEmailDomains`（因 Google 無 tenant 可限定，未設將允許任何 Google 帳號登入）。
- 啟用中的提供者不可共用路徑；每個提供者亦保有不可設定的登出回呼路徑 `/signout-callback-oidc-{id}`，自訂 `CallbackPath` 不可與其衝突。

若啟用中的提供者同時沒有要求已驗證信箱（`RequireEmailVerified=false`）、沒有設定 `AllowedTenantId`，也沒有設定 `AllowedEmailDomains`，系統仍會啟動，但會記錄一則啟動警告。

`Oidc:ReturnUrlDefault` 不論是否有提供者啟用都會檢查：必須是以 `/` 開頭的站內相對路徑，或來源列於 `Struo:Cors:AllowedOrigins` 的絕對網址；其他值會讓啟動失敗並指出該鍵（未設定 CORS 時僅接受相對路徑）。

::: danger 重要安全提醒：帳號綁定安全與 `ClientSecret` 管理
**防止帳號接管**：首次以 OIDC 登入時，StruoCMS 會以 email 比對既有的本機密碼帳號進行綁定，但僅在 `AllowedTenantId`、`RequireEmailVerified` 與 `AllowedEmailDomains` 三項檢查全數通過後才會執行。若放寬這些限制，該提供者中任何持有相同 email 的使用者都可能接管既有帳號：
- `RequireEmailVerified` 與 `AllowedEmailDomains` 的程式預設值皆為放行；`AllowedTenantId` 留空會略過 tenant 檢查。隨附設定中 `google` 已開啟 `RequireEmailVerified`，但仍須填入 `AllowedEmailDomains`。
- 既有的 super-admin 帳號預設無法透過外部提供者登入；除非該提供者明確設定 `AllowSuperAdminSignIn=true`，否則登入會被拒絕（詳見[第 16 章](16-authentication.md)）。
- 正式環境啟用任何提供者時，請務必針對該提供者明確設定所有適用的檢查條件，切勿依賴寬鬆預設值。

**密鑰管理**：`ClientSecret` 刻意未出現在 `appsettings.json` 中，也絕不可提交至版本庫。請使用環境變數 `Oidc__Providers__<id>__ClientSecret`（例如 `Oidc__Providers__google__ClientSecret`）、user-secrets（`dotnet user-secrets set "Oidc:Providers:google:ClientSecret" <值> --project src/Struo.Api`）或未納入版控的 `appsettings.Development.json` 提供；其他鍵亦採相同覆寫方式（例如 `Oidc__Providers__google__Enabled=true`）。
:::

::: details 進階細節：`DisplayName`、`Icon`、`Order`、`Prompt` 與 `CallbackPath`
- **`DisplayName`、`Icon` 與 `Order`**：`DisplayName` 為登入按鈕文字；`Icon` 為對應後台圖示的代號（內建代號與擴充方式見[第 16 章](16-authentication.md)）。登入按鈕依 `Order` 遞增排序，相同時再依 `id` 排序（因設定讀取不保留檔案中的鍵順序）。
- **`Prompt`**：原樣帶入授權請求的 `prompt` 參數。預設 `select_account` 會強制顯示帳號選擇器，避免瀏覽器自動以現有帳號靜默登入；亦支援 `login`（強制重新輸入帳密）、`consent`（重新要求同意）、`none`（不顯示頁面，未登入即失敗），以及以空格組合的多個值（例如 `login consent`）。設為空字串 `""` 表示不送出 `prompt`（由提供者決定）；JSON 的 `null` 則維持預設值。啟用提供者時填入其他值會導致啟動失敗，並指出 `Oidc:Providers:<id>:Prompt`。
- **`CallbackPath`**：身分提供者導回瀏覽器的路徑。隨附項目分別明確指定為 `/signin-oidc`（`microsoft`）與 `/signin-oidc-google`（`google`）；未指定時預設為 `/signin-oidc-{id}`。每個提供者必須使用獨立路徑，否則第一個處理程序會攔截所有回呼。向身分提供者登記的重新導向網址為「使用者存取管理後台的來源 + `CallbackPath`」；反向代理設定詳見[第 16 章](16-authentication.md)。
:::

## Serilog

| 鍵 | 型別 | 預設值 |
|---|---|---|
| `Serilog:MinimumLevel:Default` | 字串 | `"Information"` |
| `Serilog:MinimumLevel:Override` | 對照表 | `{"Microsoft.AspNetCore":"Warning"}` |
| `Serilog:WriteTo` | 陣列 | 無 |
| `Struo:Logging:ConsoleEnabled` | 布林 | `true` |
| `Struo:Logging:ConsoleFormat` | 字串 | `"Text"` |
| `Struo:Logging:FileEnabled` | 布林 | `true` |
| `Struo:Logging:FileSizeLimitBytes` | 長整數（bytes） | `1073741824` |
| `Struo:Logging:RetainedFileCountLimit` | 整數 | `31` |

- **內建 Sink**：程式會依 `Struo:Logging` 自動加入兩個 sink——主控台（`Text` 或 `Json` 格式）與檔案 sink（`logs/struo-.log`，`shared: true`），可分別透過 `ConsoleEnabled` 與 `FileEnabled` 關閉。內建日誌目錄 `logs` 依 content root 解析。列於 `Serilog:WriteTo` 下的自訂 sink 會額外疊加在兩者之上。正式環境建議組態見[第 20 章](20-deployment.md)。
- **檔案大小與保留數量**：檔案 sink 除了每日輪替（`struo-YYYYMMDD.log`），當單檔達到 `FileSizeLimitBytes` 上限時會在同一天內自動切出新檔繼續寫入（例如 `struo-YYYYMMDD_001.log`）。`RetainedFileCountLimit` 限制最多保留的檔案總數，包含當日檔案與依大小切出的檔案。這兩個鍵皆會在啟動時驗證範圍（即使 `FileEnabled=false`）：`FileSizeLimitBytes` 須介於 `1048576`（1 MiB）至 `10737418240`（10 GiB），`RetainedFileCountLimit` 須介於 `2` 至 `3650`。
- **Trace ID 關聯**：兩個內建 sink 皆會輸出請求的 trace id——`Text` 格式顯示於每則訊息前，`Json` 格式則輸出於 `@tr` 屬性（若有值）。此 id 與錯誤回應中的 `traceId` 一致，便於依據用戶端回報迅速定位對應日誌（見[第 12 章](12-rest-conventions.md)）。
- **載入特性**：`Serilog:*` 不綁定自訂選項類別，直接交由 Serilog 組態讀取器解析。主機與啟動兩個 logger 皆於啟動時建立一次，變更等級或 `Struo:Logging` 設定後皆須重啟行程；主機 logger 建立前最初幾筆啟動日誌只會輸出至主控台。

## Testing

| 鍵 | 覆寫環境變數 |
|---|---|
| `Testing:PostgresConnection` | `STRUO_TEST_PG_CONNECTION` |
| `Testing:SqlServerConnection` | `STRUO_TEST_SQLSERVER_CONNECTION` |
| `Testing:MySqlConnection` | `STRUO_TEST_MYSQL_CONNECTION` |
| `Testing:MariaDbConnection` | `STRUO_TEST_MARIADB_CONNECTION` |

這四個鍵預設皆為 `""`，執行中的 API 服務完全不會讀取此區段，僅由測試專案自身的 `ConfigurationBuilder` 讀取：優先檢查上表對應的環境變數，未設定時才回頭讀取 `appsettings.json` 與 `appsettings.Development.json`。

::: warning 注意：不適用 `__` 環境變數規則
這四個鍵是整個設定系統中唯一不適用 `:` → `__` 覆寫慣例的項目，例如 `Testing__PostgresConnection` 不會生效，請務必使用上表所列的 `STRUO_TEST_*_CONNECTION` 環境變數名稱。
:::

- **開啟實機測試**：每個連線設定會啟用對應資料庫後端的實機測試（migration 測試、`LiveRepositoryTests`、`TestDatabaseLiveTests`，PostgreSQL 另含 `PostgresOnlyTests`）。目標資料庫名稱必須包含 `test` 字樣且已事先建立，連線帳號亦須具備建立與刪除資料庫的權限。
- **留空行為**：未設定連線字串時，該後端的實機測試會標記為略過（Skipped）並於原因欄指出缺少的環境變數；SQLite 測試群組不受影響，仍會正常執行。
- **切換測試後端（`STRUO_TEST_BACKEND`）**：可設為 `Sqlite`（預設）、`PostgreSQL`、`SqlServer`、`MySql` 或 `MariaDb`。指定實機後端時，API 測試主機與單元測試資料庫皆會切換至該後端；若對應連線未設定，整輪測試會直接失敗而不會靜默通過。完整測試分層請參閱[第 22 章：測試與 CI](22-testing.md)。

## 接下來

完成組態設定後，前往[第 5 章：定義集合](05-collections.md)定義你的第一個內容集合。
