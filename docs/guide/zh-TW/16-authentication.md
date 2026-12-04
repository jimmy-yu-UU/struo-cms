# 16. 認證與 SSO

用戶端可透過密碼登入、session cookie、bearer token 或外部身分提供者（OIDC）證明身分。何時選用 cookie 或 bearer、以及何時必須附帶 CSRF 標頭，請參閱[第 12 章：REST API 慣例](12-rest-conventions.md)；通過驗證後的授權規則則詳見[第 17 章：角色與權限](17-roles-and-permissions.md)。

本章說明各種憑證的底層機制：核發方式、儲存位置、有效期限、速率限制與撤銷流程。

## 第一個管理者

當 `struo_users` 資料表初次建立且為空時，種子資料會自動建立第一個管理者帳號：狀態為啟用、名稱固定為 `Administrator`，帳號與密碼取自 `Auth:BootstrapAdmin`。此流程只會執行一次；日後修改設定並重啟應用程式，不會影響既有資料庫。

::: warning 注意：必須提供安全的初始密碼
範本不附帶預設密碼，也不會自動產生。執行種子資料時必須設定 `Auth:BootstrapAdmin:Password`：密碼須符合下節的密碼原則，且不接受 `admin`（不分大小寫）。若密碼為空或強度不足，`migrate`、`migrate:preview` 與 `Database:MigrateOnStartup` 皆會拒絕執行，錯誤訊息會明確指出 `Auth__BootstrapAdmin__Password`。種子資料套用完成後即可安全移除該設定值。
:::

手冊示範中的登入皆以佔位符代替初始密碼。預設 email `admin@admin.com` 雖可接受，但建議於正式環境更換：在正式環境中，種子資料使用此預設 email 建立帳號時會記錄警告，且日後每次啟動只要仍有啟用中的帳號使用它，都會再次記錄警告（詳見[第 20 章：部署](20-deployment.md)）。

同一批種子資料也會建立 `admin` 與 `public` 兩個角色，並將第一個管理者加入 `admin`，細節見[第 17 章：角色與權限](17-roles-and-permissions.md)。

## 密碼與帳號管理

### 雜湊演算法與登入驗證

系統僅採用單一密碼雜湊實作：**Argon2id**，參數固定於程式碼中（時間成本 3、記憶體成本 65536 即 64 MiB、平行度 1、混合定址、輸出 32 位元組），產出自包含的 PHC 編碼字串。鹽值與參數均內嵌於雜湊字串內，`user` 集合不另設鹽值欄位。

- **單步驗證**：登入會將密碼與儲存的雜湊比對，通過後於同一次請求直接簽發 session cookie，不需額外「換取 token」步驟。
- **防時序推測**：查無此帳號、或該帳號未設本機密碼（例如僅透過 OIDC 建立的帳號）時，伺服器仍會對一組假雜湊執行完整的 Argon2id 驗證，使所有失敗回應耗時一致，防止攻擊者由回應速度推測 email 是否存在。
- **定序與逐字比對**：資料庫依自身定序尋找帳號（部分後端會將重音、全形或不可見字元視為相同）。找到資料列後，伺服器仍會將儲存的 email 去除前後空白並轉小寫，必須與請求值逐字相符才算命中；不符則視為查無帳號（回應、驗證成本與節流計數皆相同），避免以不同拼法繞過節流。建立或修改使用者時的重複檢查則採用資料庫定序，定序相同的 email 一律回傳 `409`。
- **登入回應**：
  - 密碼正確但帳號已停用：`401` `ACCOUNT_INACTIVE`。
  - 密碼錯誤或帳號不存在：`401` `UNAUTHORIZED` `Invalid credentials.`（刻意無法區分）。
  - 成功：`200` `{ id }`（無其他欄位）。

### 建立使用者

建立使用者走專屬端點 `POST /api/users`（須具備 `user` 寫入授權）：

- **成功回應**：`201 Created`，body 為 `{ id, email, name }`，`Location` 標頭指向通用項目路由 `/api/items/user/{id}`（系統不另設 `GET /api/users/{id}`）。
- **禁止走通用建立**：`POST /api/items/user` 一律回傳 `400`，確保密碼雜湊與密碼原則僅由專屬端點執行。
- **欄位檢查**：email 會先去除前後空白並轉小寫，再套用[第 6 章](06-field-types.md)的 `Email` 規則；不符回傳 `400` `BAD_USER_INPUT`（`Field 'email' must be a valid email address.`），重複則回傳 `409` `CONFLICT`（`Email already in use.`）。密碼長度上下限與設定鍵見[第 4 章：設定參考](04-configuration.md)的 `Auth` 一節。
- **更新 email 差異**：透過 `PUT /api/items/user/{id}` 修改既有使用者的 email 時，系統會在去除空白與轉小寫**之前**檢查原始字串，因此傳入 `" A@b.co "` 會回傳 `400`。

在管理介面中，具備 `user` 寫入授權者可由使用者清單的「新增」按鈕呼叫此端點。對話框輸入 email、選填顯示名稱與兩次密碼（不包含角色）；建立完成後將自動跳轉至該使用者編輯頁以指派角色。

### 修改與重設密碼

變更密碼統一透過 `PUT /api/users/{id}/password`，分為兩種情境：

- **本人修改密碼**：唯一不需任何集合授權的身分寫入操作，但必須提供 `currentPassword` 進行驗證。
  - 目前密碼錯誤：`400` `INVALID_CURRENT_PASSWORD`。
  - 帳號僅經 OIDC 登入、未曾設定本機密碼：於驗證目前密碼前即擋下，回傳 `400` `NO_LOCAL_PASSWORD`。
- **管理者重設他人密碼**：不需驗證目前密碼，且可替 OIDC 無密碼帳號新增本機密碼。
  - 缺少 `user` 寫入授權：`403` `Write permission on the user collection is required.`。
  - 非超級管理員試圖重設超級管理員密碼：`403` `Only a super-admin can reset the password of a super-admin account.`。
- **密碼原則不符**：皆回傳 `400` 並附帶欄位級錯誤訊息。

管理介面在兩處提供此功能：一般使用者於後台頂列的帳號選單修改自己的密碼；具備 `user` 寫入授權者則於使用者表單執行重設（一般角色通常無 `user` 讀取授權，不會進入使用者表單）。

::: info 說明：密碼變更速率限制的額度計算方式
`PUT /api/users/{id}/password` 設有獨立速率限制，依**操作者自己的 user id** 個別計算額度（非目標使用者或來源 IP）。管理者連續協助多位使用者重設密碼時只消耗自身額度，不會誤鎖目標帳號。設定鍵見[第 4 章：設定參考](04-configuration.md)的 `RateLimiting` 一節。
:::

## 登入與 Session Cookie

### Cookie 屬性與跨來源限制

未附帶 `Authorization: Bearer …` 標頭的請求一律採用 session cookie：

- **名稱與旗標**：一律要求 `Secure` 時預設命名為 `__Host-struo.session`，否則為 `struo.session`（可透過 `Auth:Cookie:Name` 自訂）；附帶 `HttpOnly`，`SameSite` 固定為 `Lax`。
- **`Secure` 政策**：取決於 `Auth:Cookie:RequireSecure`。留空時，除 `Development` 環境跟隨請求協議外，其餘環境一律為 `Always`。
- **OIDC 專屬 cookie**：OIDC 流程使用的 correlation 與 nonce cookie 獨立於 session cookie，採用 `SameSite=None; Secure`，以配合外部提供者的跨站 `form_post` 回呼。

::: danger 重要安全提醒：CORS 與同站（Same-Site）網域限制
一旦設定了任何 `Struo:Cors:AllowedOrigins`，session cookie 的 `Secure` 政策將強制改為 `Always`，後台與 API 雙方都必須使用 HTTPS。

由於 `SameSite` 維持 `Lax`，前後端分離部署**僅支援同一個主網域下的兄弟子網域**（例如 `admin.example.com` 與 `api.example.com`）。若後台與 API 分屬不同主網域，瀏覽器會將 SPA 請求視為跨站而不傳送 `SameSite=Lax` cookie，此拓樸不受支援。
:::

### 伺服器端 Session 儲存與請求驗證

Cookie 本身只是一把不透明的鑰匙，實際的 session 狀態存放於分散式快取中：

- 設定 `Redis:ConnectionString` 時存入 Redis，可跨副本共享並在服務重啟後保留；未設定時退回應用程式記憶體快取，重啟即清空且無法跨副本共用（鍵名見[第 4 章](04-configuration.md)的 `Redis` 一節）。
- Cookie、快取項目與索引表共用同一組 **8 小時滑動視窗**，三者期限保持一致。

每次攜帶 cookie 的請求都會重新驗證帳號是否存在且處於啟用狀態。一旦帳號已被移除或停用，cookie 處理器會在進入 MVC 動作前直接拒絕請求、強制登出並自快取刪除該 session（驗證處理器的標準 `401` `Authentication required.` 與 `403` `Forbidden.` 亦於此層發出；集合授權失敗的 `403` 則由權限層回傳 `Read not permitted.`、`Write not permitted.` 等訊息）。

驗證方案的選擇採**轉發 scheme** 設計：

- **預設路由**：請求帶有 `Authorization: Bearer …` 就交給 bearer 處理，否則交給 cookie，因此連未明確指定 scheme 的端點（一般讀取、`/graphql`、檔案讀取）也能識別 bearer 用戶端。
- **無效 bearer 不退回 cookie**：在未指定 scheme 的端點上，無效或已撤銷的 bearer token 會一律降級為匿名，**不會**退回嘗試 cookie（即使請求同時附帶兩者）。
- **要求登入的寫入端點**：會同時驗證並合併兩種 scheme，詳見[第 12 章：REST API 慣例](12-rest-conventions.md)。

### 登入時的 Session 輪替

- **核發新鑰匙**：每次登入（`POST /api/auth/login` 與 OIDC 回呼）皆產生全新的 session 鑰匙。請求原本附帶的 session cookie 會在進入 cookie 處理器前先被移除，避免既有鑰匙被延續給新身分。
- **成功後撤銷舊 Session**：登入成功後，伺服器會撤銷該請求原本攜帶的舊 session（刪除其快取票證與索引列；若舊 cookie 無法解密或不含鑰匙則略過）。因此在同一瀏覽器切換帳號登入會自動結束前一個帳號的 session。
- **失敗時保留現狀**：登入失敗（密碼錯誤、觸發 `429` 節流、登入途中密碼遭異動或 OIDC 回呼被拒）時，原本的 session 保持有效，回應也不會設定或清除 session cookie。

::: details 進階細節：登入途中密碼異動競爭檢查與滑動續期
- **登入後覆核**：密碼登入將新 session 寫入快取後，會重新讀取一次使用者列，核對帳號仍存在且啟用、且密碼雜湊與剛驗證時一致。若不一致（代表登入途中密碼遭更改或帳號遭停用／移除），會立即撤銷剛建立的快取票證與索引列、不回傳 session cookie，並回傳與密碼錯誤相同的 `401` `UNAUTHORIZED` `Invalid credentials.`（節流計數照常保留）。此覆核僅比對啟用旗標與密碼雜湊，其他欄位異動不影響登入；OIDC 登入不驗證密碼，不執行此檢查。
- **盡力而為的滑動續期**：當 session 經過超過一半的滑動視窗時，後續請求會嘗試延長其到期時間。此續期採盡力而為（best-effort）策略：若續期過程快取發生錯誤，系統僅記錄一則包含票證 key 的警告並正常回應請求；session 維持原到期時間，留待下一次請求再試。
:::

## 登出與撤銷

由於 session 狀態存於伺服器端，登出能立即生效：`POST /api/auth/logout` 會登出 cookie 驗證（SignOut）、自快取刪除該 session 並清除瀏覽器 cookie。此動作**僅影響 cookie**——同一帳號持有的 bearer token 完全不受影響；僅以 bearer 呼叫登出端點亦回傳 `204` 且 token 持續有效。

### Session 索引表與批次撤銷

分散式快取不支援掃描或列舉所有鍵，因此系統維護 `struo_user_sessions` 索引表，記錄每個使用者目前存活的 session 鑰匙。該表不屬於可透過項目 API 瀏覽的集合，採實體刪除（不軟刪除）；過期索引列會於該使用者下次登入時自動清理，不另設排程全表掃描。

以下操作會觸發目標使用者的全數 session 撤銷：

1. **密碼變更成功**：立即查詢索引表、逐一自快取移除票證，並只刪除該次查得的索引列（確保列舉之後才新建的 session 索引不被誤刪，留待下次撤銷處理）。若撤銷過程發生錯誤，密碼變更**不會**回滾，而是回傳專屬錯誤代碼 `SESSION_REVOCATION_FAILED` 提醒呼叫方可能尚有存活 session。
2. **刪除使用者**：使用者不可軟刪除，每次刪除皆為永久清除，並於服務層執行同一套撤銷邏輯（GraphQL 刪除 mutation 亦受涵蓋）。

### 管理介面的登入、登出與逾時行為

在後台點選「登出」一律會導向登入頁（即使表單有未儲存變更）。若伺服器無法確認登出，登入頁會顯示提示；收到 `401` 代表已無存活 session，視為登出成功。若已登入狀態下有請求被 `401` 拒絕，後台會捨棄未儲存變更、導向登入頁並顯示「登入已逾時」提示，重新登入後將自動返回原頁面。

若登入請求本身成功，但緊接著確認工作階段的請求（`GET /api/auth/me`）沒有帶上 session（收到 `401`），登入頁會維持表單可用並顯示專屬錯誤訊息，提示以下常見原因：

- 瀏覽器未接受 session cookie（例如以純 HTTP 開啟頁面卻啟用 `Secure` cookie，或跨網站時受 `SameSite` 限制）。
- 多個 API 節點沒有共用同一組資料保護金鑰圈。

## Bearer Token

Bearer token 是替單一使用者額外核發的長效憑證，每個使用者最多擁有一支：

- **核發與儲存**：具備 `user` 寫入授權者可透過 `POST /api/users/{id}/access-token` 核發（替超級管理員帳號核發僅限超級管理員）。原值為 256 位元亂數經無補位 base64url 編碼，僅於核發回應顯示這一次；資料庫只保存其大寫十六進位 SHA-256 摘要。
- **生命週期**：token **不會自動過期**，持續有效直到被明確撤銷（`DELETE /api/users/{id}/access-token`）、該使用者密碼變更（無論本人或管理者操作），或重新核發新 token 覆寫原雜湊（舊 token 立即失效）。
- **停用檢查與使用時間**：每次以 bearer 驗證都會重新確認帳號是否仍為啟用狀態；最後使用時間（`lastUsedAt`）最多每分鐘寫入一次，避免高頻整合造成過多資料庫寫入。
- **查詢狀態**：具備 `user` 讀取授權者可透過 `GET /api/users/{id}/access-token` 取得 `{ hasToken, createdAt, lastUsedAt }`（UTC 時間；無 token 時兩者為 `null`，尚未使用則 `lastUsedAt` 為 `null`）。回應永不含 token 原文或雜湊；由於寫入節流，`lastUsedAt` 適合用來辨識久未使用的閒置 token，而非即時活動日誌。
- **適用範圍**：bearer 於所有端點皆有效（包含未標明 scheme 的讀取端點），權限依所屬角色計算，且不需 CSRF 標頭（詳見[第 12 章](12-rest-conventions.md)）。

管理介面在使用者編輯頁提供「API 存取權杖」區塊：具備 `user` 寫入授權者可執行產生／重新產生與撤銷（對超級管理員目標僅超級管理員可用），僅有讀取授權者則檢視狀態。原值僅於核發後彈窗顯示一次並附複製鈕；重新產生與撤銷前皆會二次確認。

::: tip 提示：自動化整合的最佳實務
由於 bearer token 不會自動過期，建議為自動化腳本或外部系統建立專屬服務帳號，並僅授予所需的最小權限角色，避免使用真人或超級管理員帳號核發。如此即使 token 外流，影響範圍也限縮在該角色內，且撤銷時不干擾任何人員登入。
:::

以下示範替 `editor@example.com` 核發 token、讀取資料、撤銷後再次讀取的完整流程：

<!-- capture: ch16-token-flow -->
```text
$ POST /api/users/01a2079c-80bd-75ec-8985-2edb2034f245/access-token
{"success":true,"data":{"token":"<token>"}}
HTTP_STATUS:200

$ GET /api/items/article?limit=1 (Authorization: Bearer <token>, no cookie)
{"success":true,"data":[{"id":"01a2079c-7f48-70b5-918e-8342d5dfebc0","version":2,"status":"draft","publishedAt":null,"heroImageId":null,"regions":[],"audiences":[],"keywords":[],"attributes":null,"meta":{},"gallery":[],"faqs":[],"createdAt":"2026-11-23T08:53:46.440681Z","createdBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","updatedAt":"2026-11-23T08:53:46.440782Z","updatedBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","translations":{"en":{"title":"Draft piece","body":null,"seoTitle":null,"seoMetaDescription":null,"seoOgImageId":null,"seoOgImage":null}}}],"meta":{"total":3,"limit":1,"offset":0}}
HTTP_STATUS:200

$ DELETE /api/users/01a2079c-80bd-75ec-8985-2edb2034f245/access-token

HTTP_STATUS:204

$ GET /api/items/article?limit=1 (Authorization: Bearer <token>, no cookie)
{"success":false,"error":{"code":"UNAUTHORIZED","message":"Read not permitted."}}
HTTP_STATUS:401
```

本手冊的錯誤範例省略了每個錯誤回應皆附帶的 `traceId`，詳見[第 12 章](12-rest-conventions.md#回應信封)。

因請求未帶 session cookie，最後一步撤銷後的 token 降級為匿名，而此環境的 `article` 未開放匿名讀取，故回傳 `401`（見[第 17 章：角色與權限](17-roles-and-permissions.md)）。

## 登入速率限制

每次匿名密碼登入（不論成敗）均須執行一次完整的 Argon2id 運算，若缺乏防護，暴力破解同時會演變為 CPU 耗盡攻擊。系統提供三道彼此獨立的防線，各自解決不同風險：

| 防護層 | 設定鍵 | 預設狀態 | 分桶依據與機制 |
|---|---|---|---|
| 依帳號節流 | `RateLimiting:LoginAccount` | 啟用 | email 雜湊；固定視窗；驗證前即計數 |
| 行程並行上限 | `RateLimiting:LoginConcurrency` | 啟用 | 全服務行程共用；4 執行＋32 排隊 |
| 依 IP 限流 | `RateLimiting:Login` | 停用 | 用戶端 IP；僅套用於登入端點 |

### 三道防線的運作細節

1. **依帳號節流（`RateLimiting:LoginAccount`）**：
   - 依請求 body 中 email 的雜湊分桶（不記明文），在執行 Argon2id **之前**即計數，避免並行請求繞過上限，且被擋下的請求零 Argon2id 成本。
   - 採固定視窗（非滑動）：視窗內重複嘗試不會延長鎖定時間；登入成功會清空該帳號計數。
   - 帳號不存在、密碼錯誤或帳號已停用皆同等計數，超限一律回傳 `429`，避免洩漏帳號存在與否。
   - 設定 `Redis:ConnectionString` 時跨副本共用計數（Redis 無法連線時登入回傳 5xx）；未設定時各副本各自於記憶體計數。
   - **查詢與提早解除（API）**：鎖定會在視窗結束時自動解除。具備 `user` 讀取授權者可透過 `POST api/login-locks/query` 查詢狀態，具備 `user` 寫入授權者可透過 `DELETE api/login-locks?email=…` 提早解鎖（不變更密碼，詳見[第 13 章](13-rest-endpoints.md)）。**超級管理員帳號的鎖定僅超級管理員可解除**（對其他人回 `403`，查詢結果的 `clearable` 為 `false`）。
   - **管理介面「登入鎖定」欄**：使用者清單的「登入鎖定」欄在未鎖定時顯示停用的「未鎖定」；鎖定時每秒倒數剩餘時間 `m:ss`（一小時以上為 `h:mm:ss`），可解除者顯示「解除鎖定 (m:ss)」（點擊前二次確認），不可解除者顯示停用的「已鎖定 (m:ss)」並附提示說明；倒數歸零時自動重查該頁。

2. **服務行程並行上限（`RateLimiting:LoginConcurrency`）**：
   - 限制同一時間驗證密碼的數量（預設同時執行 4 個、排隊 32 個，超額回傳 `429` 並附 `Retry-After`），保護 CPU 與記憶體不被洪流拖垮。
   - 此分桶由整個服務行程共用，不區分攻擊者與正常使用者：密碼登入洪流期間正常使用者的密碼登入也可能收到 `429`（SSO 登入不受影響）。建議在前方反向代理或 WAF 設速率限制，於用戶端 IP 可信時搭配 `ForwardedHeaders` 開啟 `RateLimiting:Login`，並依主機算力調整 `PermitLimit` 與 `QueueLimit`（見[第 4 章](04-configuration.md)與[第 20 章](20-deployment.md)）。

3. **依 IP 限流（`RateLimiting:Login`）**：
   - 預設關閉，僅保護登入端點（不影響登出、`me` 與 OIDC 挑戰）。預設關閉原因與適用條件見[第 4 章](04-configuration.md)的 `RateLimiting` 一節。

::: warning 注意：帳號鎖定取捨
由於每一次嘗試皆計入帳號額度，知悉特定 email 的人可在視窗期間耗盡其密碼登入額度。這是防止暴力破解下的刻意取捨；SSO 外部登入完全不受此限制影響。
:::

三層任一被觸發均回傳相同的 `429`、`TOO_MANY_REQUESTS` 與 `Retry-After`，使外部無法分辨觸發哪一層。以下對從未使用過的 email（`$TW`）連續送出十次失敗登入，第十一次觸發節流；顯示的是節流生效後再送出的一次請求：

<!-- capture: ch16-login-429-after-lock -->
```text
$ POST /api/auth/login (-i, the attempt after the first 429)
body:
{"email":"$TW","password":"nope"}
HTTP/1.1 429 Too Many Requests
Content-Type: application/json; charset=utf-8
Date: Mon, 23 Nov 2026 08:53:50 GMT
Server: Kestrel
Retry-After: 898
Transfer-Encoding: chunked
X-Content-Type-Options: nosniff

{"success":false,"error":{"code":"TOO_MANY_REQUESTS","message":"Too many login attempts. Please try again later."}}
HTTP_STATUS:429
```

此鎖定僅針對該帳號：同一期間對其他帳號的正確登入仍可立即通過，因為分桶鍵為帳號而非來源 IP。

## 帳號被鎖住時怎麼恢復

若被鎖定的正是唯一的超級管理員，即使等待幾分鐘仍會造成維運中斷。提早恢復有三種方式：

1. **由另一位超級管理員解鎖**：依上節方式透過後台或 API 解除（僅具備 `user` 寫入授權但非超級管理員者無法解除超級管理員帳號的鎖定）。
2. **改用 SSO 登入**：若已啟用 OIDC 外部登入，可直接以 SSO 登入（超級管理員帳號須該提供者開啟 `AllowSuperAdminSignIn`）——依帳號節流僅套用於密碼登入。
3. **於伺服器執行 `auth:unlock` 命令**：當所有人都無法登入時的最終恢復手段。

<!-- capture: ch16-cli-unlock-cleared -->
```text
$ dotnet Struo.Api.dll auth:unlock --email Admin@Example.com
auth:unlock: cleared the login lock for the given account, if it had one.
```

`auth:unlock` 的執行細節：

- 讀取與 API 相同的設定來源，因此必須具備與 API 一致的 `Redis:ConnectionString`（CLI 設定載入規則見[第 21 章](21-schema-and-upgrades.md)）。
- 傳入的 email 會比照登入流程去除前後空白並轉小寫。若缺少 `--email`、為空白或超過 255 字元，印出 `Usage: auth:unlock --email <email>` 並以結束碼 `2` 離開。
- 命令永不回顯 email；輸出寫著「if it had one」是因為它不會揭露帳號是否存在或曾被鎖定（API 端點亦同，僅非超級管理員試圖解鎖超級管理員時回 `403`）。
- 若 `RateLimiting:LoginAccount` 已停用，命令會說明無鎖定並以 `0` 結束；若重設失敗（例如無法連線 Redis），僅印出錯誤型別（不印連線字串）並以 `1` 結束。

未設定 Redis 時，計數存於各 API 服務行程自己的記憶體中，外部 CLI 命令無法存取；此時命令會說明原因並以 `1` 結束，避免自動化腳本誤判成功：

<!-- capture: ch16-cli-unlock-no-redis -->
```text
$ dotnet Struo.Api.dll auth:unlock --email Admin@Example.com
auth:unlock: no Redis is configured, so the login attempt count lives in the memory of the API process, which this command cannot reach. Restart the API to clear every login lock.
```

在無 Redis 環境中，重啟 API 會清除所有帳號的登入失敗計數（無論是否已被鎖定）。

## OIDC 外部登入

每個外部身分提供者皆設定於 `Oidc:Providers:{id}` 之下（完整設定鍵見[第 4 章：設定參考](04-configuration.md)的 `Oidc` 一節）。停用的提供者不會註冊認證 scheme，`GET /api/auth/login/oidc/{provider}` 對不存在或已停用的 id 一律回傳 `404`。直接寫在 `Oidc` 根層級的單一提供者鍵（如 `Oidc:Authority`）會被忽略，並於啟動日誌中以警告列出。

匿名呼叫 `GET /api/config` 會取得 `oidcProviders`（`{ id, displayName, icon }` 陣列，依 `Order` 遞增、同序依 `id` 排序，不含任何密鑰）。登入頁會依序為每筆項目繪製「使用 {displayName} 登入」的滿版按鈕；陣列為空則隱藏 SSO 區塊。

### 流程與回呼路徑

- 採用 **Authorization Code + PKCE** 流程，不儲存外部提供者核發的 token，使用精簡 claim 名稱並另呼叫 userinfo 端點補齊資訊。
- **登入回呼路徑**：隨附 `microsoft` 項目設為 `/signin-oidc`，隨附 `google` 項目設為 `/signin-oidc-google`，未指定 `CallbackPath` 者預設為 `/signin-oidc-{id}`。啟用中的提供者不可共用路徑。
- **登出回呼路徑**：固定依 id 推導為 `/signout-callback-oidc-{id}`。系統**不提供** `/signout-oidc-{id}`（API 回 `404` 不結束任何 session；經由後台映像時 nginx 會交由 SPA 處理），切勿向提供者登記前端通道登出（front-channel logout）網址。
- **帳號挑選提示**：預設 `Prompt` 為 `select_account`（其他值或不送 `prompt` 見[第 4 章](04-configuration.md)）。

### 按鈕圖示

`Icon` 欄位接受內建圖示代號（**不接受網址**），後台於 `frontend/src/lib/ssoIcons.ts` 對應至內嵌 SVG。內建代號有 `microsoft` 與 `google`（不分大小寫）；留空或無法辨識時顯示通用鑰匙圖示。fork 若需新增品牌圖示，請在該檔的 `ICONS` 表加入小寫鍵名與 SVG 元件、將 `Icon` 設為該鍵名，並重新建置後台。

### 常見提供者設定

- **Microsoft Entra**：使用單一租用戶 authority `https://login.microsoftonline.com/<tenant-id>/v2.0`，並將同一 tenant id 填入 `AllowedTenantId`。於應用程式註冊新增 Web 重新導向 URI（管理介面來源＋回呼路徑，隨附項目為 `https://cms.example.com/signin-oidc`；自訂路徑或 id 則登記對應的 `/signin-oidc-<id>`）。
- **Google**：於 Google Cloud 主控台建立「網頁應用程式」OAuth 用戶端，加入已授權重新導向 URI `https://cms.example.com/signin-oidc-google`。`Authority` 設為 `https://accounts.google.com`，透過環境變數或 user-secrets 提供 `ClientSecret`，`AllowedTenantId` 留空，保留隨附設定中的 `RequireEmailVerified`。啟用 Google 前**必須設定 `AllowedEmailDomains` 為公司網域**，避免任意 Google 帳號都能登入並取得無角色的本機帳號（留空會直接拒絕啟動，見下方安全提醒）。
- **其他 OpenID Connect 提供者**：以符合 `[a-z0-9-]` 的 id 新增設定，填入 `Authority`、`ClientId`、`ClientSecret`、`DisplayName`，並登記 `https://cms.example.com/signin-oidc-<id>`。由於系統以 email 連結既有帳號，若提供者可能核發未驗證 email 的 token，務必啟用 `RequireEmailVerified` 或設定 `AllowedEmailDomains` 以防帳號接管（三項皆未設限會在啟動時記錄警告，見下方安全提醒）。

### 重新導向網址與反向代理

向提供者登記的重新導向 URI 為**使用者開啟管理介面的來源加上回呼路徑**（例如 `https://cms.example.com/signin-oidc-google`，或 Compose 本機環境 `http://localhost:8080/signin-oidc-google`）。純 `http` 僅適用於 `localhost`（Entra 拒絕非本機 `http`，且 OIDC 關聯 cookie 要求 `Secure`），其餘來源皆須使用 `https`。若有使用登出回呼，亦須比照登記 `/signout-callback-oidc-{id}`。

- **本機開發（`pnpm dev`）**：登記 `http://localhost:5173/signin-oidc`（Entra）、`http://localhost:5173/signin-oidc-google`（Google）與必要時的 `http://localhost:5173/signout-callback-oidc-{id}`。Vite 開發伺服器會轉發這些路徑並保留瀏覽器 `Host`，請以 `http://localhost:5173`（而非 `127.0.0.1:5173`）開啟頁面。
- **代理轉發規則**：管理映像的 nginx 與 Vite 開發伺服器皆會將 `/signin-oidc-{id}` 與 `/signout-callback-oidc-{id}` 連同 `/api/` 一併代理至 API。自訂 `CallbackPath` 若位於 `/api/` 下（如 `/api/signin-oidc-acme`）即自動涵蓋；其他自訂路徑則須於 `frontend/nginx/default.conf.template` 或自建反向代理中補加規則。
- **對外 HTTPS 與 `ForwardedHeaders`**（API 依收到請求的 scheme 與 host 組合重新導向網址）：
  - **前置代理標頭**：當 TLS 於管理容器前方的反向代理終結時，前方代理必須以**覆寫**（而非附加）方式設定 `X-Forwarded-Proto: https`（管理映像的 nginx 會原樣轉發收到的標頭，未收到才帶入自身 scheme）。
  - **API 信任代理範圍**：於 API 啟用 `ForwardedHeaders` 並僅將 nginx 容器位址或專用網路列為已知代理——切勿信任整段共用 Docker 網段，也勿對外公開 API 連接埠（見[第 20 章](20-deployment.md)），否則 API 可能忽略標頭或採信偽造值。

### 身分解析與安全防護

外部登入要求的 scope 取自該提供者的 `Scopes`（預設為 `openid`、`email`、`profile`；留空或空陣列均退回此預設）。讀取的 claim 包含 `email`（缺失時依序退回完整 URI 形式的 email claim 與 `preferred_username`）、`name`（同樣有完整 URI 形式備援）、`iss`、`tid` 與 `email_verified`。請注意，`email_verified` 僅套用於真正的 `email` claim；從 `preferred_username` 取得的信箱永遠不會視為已驗證。

通過驗證的外部身分不會直接登入，而是先解析並對應（或即時建立）本機使用者，再換發與密碼登入完全相同的本機 session cookie。解析流程依序執行下列檢查，任一項失敗即拒絕登入：

1. **Tenant 比對**：比對 `AllowedTenantId`（不分大小寫；留空則略過。啟用中的提供者若留著佔位字串，會直接導致啟動失敗）。
2. **Email 驗證狀態**：若啟用 `RequireEmailVerified`（預設關閉），claim 缺失、無法解析，或信箱僅來自 `preferred_username`，皆視為未驗證。
3. **可用 Email**：身分必須提供有效 email，作為對應本機帳號的唯一鍵。
4. **網域白名單**：若設定 `AllowedEmailDomains`，email 網域必須列於其中（空清單代表不限制）。
5. **帳號啟用狀態**：對應到的本機帳號必須仍為啟用狀態；已停用帳號不會因外部驗證通過而重新啟用。
6. **超級管理員外部登入保護**：若對應到的既有帳號為超級管理員，登入會被拒絕（`external_login_SuperAdminNotAllowed`），除非該提供者明確設定 `AllowSuperAdminSignIn = true`。

比對採不分大小寫查詢，但找到的帳號仍須在去除前後空白並轉小寫後與外部 email 逐字相同；不符即拒絕（`external_login_AccountMismatch`），既不連結也不新建。若查無既有帳號，系統會執行**即時建立（JIT provisioning）**：新建一個啟用、無本機密碼（修改密碼端點回 `400` `NO_LOCAL_PASSWORD`）且**無任何角色**的帳號——外部登入僅處理身分驗證而非授權，新帳號預設僅持有 `public` 權限下限（詳見[第 17 章](17-roles-and-permissions.md)）。

::: warning 注意：超級管理員外部登入規則的適用範圍
- **僅在登入當下檢查**：已在效期內的既有 session 仍維持有效；若某帳號在尚未成為超級管理員時已遭外部帳號綁定接管、之後才被提升為超級管理員，此規則無法事後防範。
- **僅使用外部登入的超級管理員**：若超級管理員帳號沒有設定本機密碼、全靠 OIDC 登入，必須為該提供者設定 `Oidc__Providers__<id>__AllowSuperAdminSignIn=true`（或替該帳號建立本機密碼），否則將無法登入。
:::

::: danger 重要安全提醒：以 Email 連結帳號的風險與啟動防呆
以 email 相等自動連結本機帳號是一項刻意設計的取捨：若未加設 tenant 或網域防線，外部提供者中任何持相同 email 的身分理論上皆可能接管既有密碼帳號（正式環境防護建議見[第 4 章](04-configuration.md)的 `Oidc` 一節）。

系統於啟動階段會直接拒絕兩種高風險設定組合（單一 tenant 或停用的提供者不受影響），並對未設限的提供者發出警告：
1. **Entra 多租用戶端點未設防**：啟用中的提供者若 `Authority` 路徑包含 `common`、`organizations`、`consumers` 或 consumers tenant GUID，必須設定非空白的 `AllowedTenantId` 或 `AllowedEmailDomains`，否則啟動失敗並於錯誤訊息中指出這兩個鍵。若僅設定 `AllowedEmailDomains` 而不鎖定 `AllowedTenantId`，主機雖可啟動，但會記錄警告指出該提供者未綁定單一租用戶。
2. **Google 未設網域白名單**：啟用中的提供者若 `Authority` 為 `https://accounts.google.com`（不分大小寫與結尾斜線），必須設定非空的 `AllowedEmailDomains`，否則啟動失敗並指出該鍵。
3. **未設任何限制的啟用提供者**：若啟用中的提供者同時未要求已驗證信箱、未設定 `AllowedTenantId` 且未設定 `AllowedEmailDomains`，系統仍會啟動，但會在啟動時記錄警告。
:::

### 錯誤代碼與 `returnUrl`

外部登入失敗時，瀏覽器會導向管理介面登入頁 `/login?error=<code>`（頁面顯示對應語系的錯誤訊息並從網址列清除該參數）。導向來源的決定順序為：已核准的 `returnUrl` 來源（有設 CORS 時）→ 絕對網址 `Oidc:ReturnUrlDefault` 的來源 → 相對路徑 `/login`。錯誤代碼為固定集合，絕不夾帶例外詳情：

| 代碼 | 原因 |
|---|---|
| `external_login_failed` | 提供者或回呼失敗 |
| `external_login_denied` | 使用者於提供者端取消授權 |
| `external_login_NoEmail` | 外部身分缺少可用 email |
| `external_login_EmailNotVerified` | email 未驗證且已啟用 `RequireEmailVerified` |
| `external_login_DomainNotAllowed` | email 網域不在 `AllowedEmailDomains` 內 |
| `external_login_TenantNotAllowed` | tenant 不符 `AllowedTenantId` |
| `external_login_Inactive` | 對應的本機帳號已停用 |
| `external_login_SuperAdminNotAllowed` | 超級管理員帳號未開放該提供者外部登入 |
| `external_login_AccountMismatch` | 找到的帳號與外部 email 拼法不同 |

收到 `external_login_SuperAdminNotAllowed` 時，登入頁顯示：「此帳號未開放外部登入，請改用密碼登入或聯絡管理者。」遇到未列出的代碼以及 `external_login_AccountMismatch`（後台未另設專屬文案）時，登入頁一律顯示通用失敗訊息。

`GET /api/auth/login/oidc/{provider}` 可接受選填的 `returnUrl`：僅當其為站內相對路徑，或來源列於 `Struo:Cors:AllowedOrigins` 的絕對網址時才會採用，否則一律退回 `Oidc:ReturnUrlDefault`（當 SPA 的 API base URL 指向不同來源時，SPA 會自動帶上自身完整網址）。登出端點一律回傳 `204` 且不執行重新導向。

## 接下來

了解認證機制後，請前往[第 17 章：角色與權限](17-roles-and-permissions.md) 深入認識授權與 RBAC 規則。
