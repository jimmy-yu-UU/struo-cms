# 12. REST API 慣例

所有 REST 端點共用同一套回應格式、HTTP 狀態碼、錯誤代碼、認證機制與寫入規則。本章說明這些共通規範，各端點的完整清單則收錄於[第 13 章：REST API 端點參考](13-rest-endpoints.md)。

## 統一回應格式 {#回應信封}

無論成功或失敗，所有 JSON 回應皆採用一致的外層結構。

成功回應：

```json
{ "success": true, "data": … }
```

失敗回應：

```json
{ "success": false, "error": { "code": "…", "message": "…", "details": …, "traceId": "…" } }
```

各選填欄位的出現時機如下：

- **`meta`**：僅出現於分頁清單回應；單筆讀取、建立與更新一律省略此鍵（而非回傳 `null`）。當請求指定了 `facets` 或 `aggregate` 時，對應結果會各自附加於 `meta` 中。
- **`details`**：僅出現於三種情境：
  1. `VALIDATION`（模型繫結或資料註記驗證失敗）。
  2. 三類翻譯相關的 `BAD_USER_INPUT`（缺必填翻譯、翻譯值無效——包含型別錯誤、格式不符或超過 `MaxLength`——以及翻譯 locale 重複）。
  3. 檔案上傳超過上限時的 `PAYLOAD_TOO_LARGE`（包含一筆帶有 `maxBytes` 上限值的項目）。
  其餘錯誤代碼一律省略 `details`。
- **`traceId`**：所有錯誤回應皆包含此鍵，為 32 位十六進位字元的請求追蹤 ID，與伺服器主控台及檔案日誌中該請求（及錯誤日誌）前綴印出的 ID 完全一致，方便直接比對排錯。本手冊各章範例為求簡潔均省略此鍵。

### 一致性保證與預設訊息

不論回應來自一般控制器、框架攔截的例外，或在驗證／授權階段即提早終止的請求（例如缺少 CSRF 標頭），系統一律輸出上述統一格式，用戶端無須分辨來源：

- 已符合統一格式的控制器回應會原樣放行；分頁結果自動加上 `meta`；`201 Created` 會重新包裝 body 並保留 `Location` 標頭；`204 No Content` 一律原樣放行且不含 body。
- 控制器未提供自訂訊息的錯誤回應會套用狀態碼預設訊息：`400` 為 `Bad request.`、`401` 為 `Authentication required.`、`403` 為 `Forbidden.`、`404` 為 `Resource not found.`、`409` 為 `Conflict.`，其餘皆為 `An error occurred.`。控制器若有提供訊息則取代預設值。
- 未處理的例外及認證階段內部失敗皆會寫入伺服器日誌，但回傳給用戶端的一律是固定遮罩訊息 `An internal error occurred.`，絕不洩漏內部細節。

以下為 `201 Created` 建立資源時的完整標頭與回應範例：

<!-- capture: ch12-create-tag-201 -->
```text
$ POST /api/items/tag
body:
{"name":"launch"}
HTTP/1.1 201 Created
Content-Type: application/json; charset=utf-8
Date: Mon, 23 Nov 2026 08:53:47 GMT
Server: Kestrel
Location: /api/items/tag/01a2079c-8257-72e8-8261-b4e0d17db394
Transfer-Encoding: chunked
X-Content-Type-Options: nosniff

{"success":true,"data":{"id":"01a2079c-8257-72e8-8261-b4e0d17db394","version":0,"name":"launch","createdAt":"2026-11-23T08:53:47.2237499Z","createdBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","updatedAt":"2026-11-23T08:53:47.2238284Z","updatedBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b"}}
HTTP_STATUS:201
```

`Location` 標頭指向新建資源的標準讀取路由，`id`、`version` 與 `createdAt` 皆由伺服器自動指派（範例 ID 依測試資料而異）。

::: info 說明：GraphQL 不套用 REST 統一回應格式
`/graphql` 是唯一例外，一律回傳原生 GraphQL 結構（`data`／`errors`），詳見[第 14 章：GraphQL API](14-graphql.md)。即使請求在進入 GraphQL 執行前即遭攔截（例如缺少 CSRF 標頭或認證階段失敗），HTTP 狀態碼、錯誤代碼與訊息仍與本章一致，但外層改以 GraphQL `errors` 陣列呈現。
:::

## 狀態碼

多數讀取與寫入成功時回傳 `200 OK` 並附帶結果 body，例外如下：

- **`201 Created`**：僅用於三個建立端點——建立項目、建立使用者、上傳檔案——皆附帶指向新建資源標準讀取路由的相對 `Location` 標頭。
- **`204 No Content`**：用於六個端點——刪除項目、刪除檔案、復原檔案、登出、變更密碼、撤銷存取 token——一律不含 body。
- **垃圾桶復原的差異**：項目復原（`POST /api/items/{collection}/{id}/restore`）回傳 `200 OK` 與復原後的項目內容；檔案復原則回傳 `204 No Content`。

其餘錯誤狀態碼皆與下方錯誤代碼一一對應。

## 錯誤代碼

REST 與 GraphQL 共用同一份錯誤代碼表，相同字串在兩種協定中具備相同語意：

| 代碼 | HTTP | 觸發情境 |
|---|---|---|
| `BAD_USER_INPUT` | 400 | 查詢參數或寫入內容有誤 |
| `VALIDATION` | 400 | 模型繫結或資料註記驗證失敗 |
| `INVALID_VERSION` | 400 | 更新 body 或還原 `?version=` 的 `version` 無效或重複 |
| `INVALID_CURRENT_PASSWORD` | 400 | 自助改密碼時目前密碼錯誤 |
| `NO_LOCAL_PASSWORD` | 400 | 外部 OIDC 帳號未設定本地密碼 |
| `UNAUTHORIZED` | 401 | 憑證缺失或無效；未認證時的權限拒絕 |
| `ACCOUNT_INACTIVE` | 401 | 密碼正確，但帳號已停用 |
| `FORBIDDEN` | 403 | 已認證但無權限；缺少 CSRF 標頭 |
| `NOT_FOUND` | 404 | 未知集合、找不到資源或一般 404 |
| `CONFLICT` | 409 | 版本不符以外的衝突（詳見下方） |
| `VERSION_CONFLICT` | 409 | 樂觀並行控制的 `version` 不符 |
| `LAST_SUPER_ADMIN` | 409 | 寫入將導致 super-admin 無任何啟用帳號 |
| `PAYLOAD_TOO_LARGE` | 413 | 檔案上傳或 JSON body 超過上限 |
| `TOO_MANY_REQUESTS` | 429 | 登入或改密碼觸發頻率限制 |
| `INTERNAL_SERVER_ERROR` | 500 | 未分類例外，訊息一律遮罩 |
| `SESSION_REVOCATION_FAILED` | 500 | 改密碼或刪帳號後撤銷其他 session 失敗 |
| `DATABASE_UNAVAILABLE` | 503 | 資料庫暫時無法處理請求 |
| `SEARCH_UNAVAILABLE` | 503 | 已註冊的搜尋提供者回應失敗 |
| `IMAGE_TRANSFORM_BUSY` | 503 | 圖片轉換佇列在逾時內無可用名額 |

### 特殊錯誤代碼說明

- **`CONFLICT`（含資料庫死結）**：涵蓋受關聯阻擋的刪除、使用者 Email 重複、資料庫唯一鍵衝突與一般 409。當資料庫將請求選為死結犧牲者時亦回傳 `409` 與固定訊息 `The request lost a database deadlock.`（對應錯誤碼：PostgreSQL `40P01`、MySQL／MariaDB `1213`、SQL Server `1205`，MariaDB 另含 `1020`；鎖等待逾時不包含在內）。
- **`LAST_SUPER_ADMIN`**：禁止透過停用、刪除或移出角色移除 super-admin 角色中最後一個啟用帳號（見[第 17 章](17-roles-and-permissions.md)）。使用獨立的 `409` 代碼，方便前端清楚提示原因。
- **`TOO_MANY_REQUESTS`**：由三處節流機制直接寫出，不經由通用錯誤對照——依帳號的登入節流、依來源 IP 的登入節流，以及改密碼節流。
- **`DATABASE_UNAVAILABLE`**：回應訊息固定為 `The database is temporarily unavailable.`（驅動程式原始錯誤僅以 Warning 層級記於伺服器日誌），附帶 `Retry-After` 標頭（值為 `Database:UnavailableRetryAfterSeconds`，預設 `5`），API 本身不自動重試：
  - 無法開啟連線（伺服器停機、拒絕連線、連線數達上限、帳密遭拒）、命令執行中斷線或驅動程式標記暫時性錯誤，在所有資料庫上皆回傳 `503`。
  - 觸及 `Database:CommandTimeoutSeconds` 的逾時行為依驅動程式而異：PostgreSQL 回傳 `503`，MySQL、MariaDB 與 SQL Server 回傳 `500`（各資料庫完整行為見[第 20 章](20-deployment.md)）。
  - 資料表／欄位不存在或資料庫權限不足回傳 `500`；唯一鍵衝突與死結回傳 `409`。
- **`SESSION_REVOCATION_FAILED`**：表示改密碼或刪除使用者本身**已成功**，但後續撤銷該使用者其他 session 時失敗（部分舊 session 可能仍有效）。因無專屬 HTTP 狀態碼而歸為 `500`，但保留專屬代碼與訊息。
- **`SEARCH_UNAVAILABLE`**：固定回傳 `Search is temporarily unavailable.`，提供者錯誤細節僅以 Warning 記於伺服器日誌（該筆 `503` 請求日誌亦為 Warning）。
- **`IMAGE_TRANSFORM_BUSY`**：出自 `GET /api/files/{id}/content`，當 `Struo:Files:ImageTransform:QueueTimeoutSeconds` 內無可用轉換名額時回傳，並附帶同秒數的 `Retry-After` 標頭（見[第 15 章](15-files-and-media.md)）。

其餘的 `PAYLOAD_TOO_LARGE`、`SEARCH_UNAVAILABLE` 與 `INTERNAL_SERVER_ERROR` 在正常操作下不會出現（除非超過請求大小上限、外部搜尋故障或發生未處理例外）。

::: warning 注意：寫入收到 `409`（死結）或 `503` 時的重試安全
- **死結發生於寫入交易內**：交易已完全回滾，未寫入任何資料，可直接重送。
- **死結發生於提交後工作（例如寫入攔截器的 `AfterCommitAsync`）**：主資料寫入**已生效**，重送前請先查詢確認狀態。
- **寫入回傳 `503 DATABASE_UNAVAILABLE`**：連線可能在提交過程中斷，或提交後的攔截器失敗，寫入可能已生效；重送前務必先確認資料狀態。
:::

### JSON body 大小

所有接收 JSON body 的端點（含各 REST 端點與 `POST /graphql`）均受 `Api:MaxJsonBodyBytes`（預設 4 MB，見[第 4 章](04-configuration.md)）限制；multipart 檔案上傳則沿用獨立上限 `Struo:Files:MaxUploadBytes`。

| 失敗情境 | HTTP | 錯誤代碼與訊息 |
|---|---|---|
| 超過 `Api:MaxJsonBodyBytes` | `413` | `PAYLOAD_TOO_LARGE`：`Request body is too large.` |
| 用戶端中途中斷導致讀取逾時 | `408` | `BAD_USER_INPUT`：`The request body could not be read.` |
| 封包或 chunk 大小損毀 | `400` | `BAD_USER_INPUT`：`The request body could not be read.` |
| body 完整但非合法 JSON | `400` | `VALIDATION`（`details` 附帶剖析器訊息） |

- **截斷時機與上限隱藏**：`Content-Length` 已超限時會在讀取前直接拒絕；未宣告長度時則在讀過上限瞬間中止。JSON `413` 不透露上限數值（僅超過 `Struo:Files:MaxUploadBytes` 的檔案上傳會在 `details` 的 `maxBytes` 回報上限）。
- **傳輸錯誤與 GraphQL 格式**：`408`／`400` 傳輸讀取失敗會寫入 Warning 日誌；`/graphql` 發生上述 `413`、`408` 或 `400` 時使用相同狀態碼但改以 GraphQL 錯誤格式回傳（見[第 14 章](14-graphql.md#錯誤形狀)）。

### 自訂錯誤代碼 {#自己的錯誤代碼}

Fork 若需定義回傳給用戶端的領域錯誤，可繼承 `Struo.Domain` 中的 `StruoDomainException`，指定錯誤代碼、HTTP 狀態碼與訊息：

```csharp
using Struo.Domain;

public sealed class QuotaExceededException(string message)
    : StruoDomainException("ACME_QUOTA_EXCEEDED", 429, message);
```

在 controller、minimal API 端點或 GraphQL resolver 中拋出此例外時，REST 會以指定的狀態碼與統一錯誤格式回傳該代碼與訊息；GraphQL 則將相同的代碼與訊息填入錯誤物件（resolver 拋出的錯誤回傳 HTTP `200`，執行前即失敗的情況見[第 14 章](14-graphql.md)）。設計自訂錯誤時請遵守三項原則：

1. **避免洩漏內部資訊**：`message` 會原樣回傳給用戶端，切勿放入主機名稱、內部 ID 或 SQL 片段。
2. **狀態碼限定 `400`–`499`**：超出範圍或空白代碼會在建構例外時即拋錯。伺服器錯誤不屬於領域錯誤（未處理例外一律遮罩為 `INTERNAL_SERVER_ERROR`）；`401` 僅用於登入狀態失效，管理後台收到任何 `401` 皆會強制登出使用者。
3. **加上專屬前綴**：例如 `ACME_`，避免與內建代碼（如 `NOT_FOUND`、`CONFLICT`）衝突（系統不自動檢查代碼唯一性）。

## 驗證錯誤的 `details`

`details` 陣列主要出現於 `VALIDATION` 錯誤，代表模型繫結或資料註記驗證在控制器動作執行前即已失敗。陣列中每筆項目對應**一項驗證失敗**而非一個欄位——同一欄位若違反兩項規則，會出現兩筆相同 `field` 的項目。ASP.NET Core 未提供訊息時則回退為 `Invalid value.`。

<!-- capture: ch12-users-validation-400 -->
```text
$ POST /api/users
body:
{"password":"whatever123"}
{
  "success": false,
  "error": {
    "code": "VALIDATION",
    "message": "One or more validation errors occurred.",
    "details": [
      {
        "field": "Email",
        "message": "The Email field is required."
      }
    ]
  }
}
HTTP_STATUS:400
```

上例因缺少必填的 `Email` 而在進入動作前遭到攔截。相對地，由應用層檢出的規則錯誤會回傳 `BAD_USER_INPUT` 且不帶 `details`（例外為下方三類翻譯錯誤）：

<!-- capture: ch12-users-short-password-400 -->
```text
$ POST /api/users
body:
{"email":"nobody@example.com","password":"short"}
{"success":false,"error":{"code":"BAD_USER_INPUT","message":"Password must be at least 8 characters."}}
HTTP_STATUS:400
```

### 翻譯錯誤與局部更新驗證規則

三種翻譯錯誤（缺必填翻譯、翻譯值無效——含型別錯誤、格式違規與超過 `MaxLength`——以及 locale 重複）回傳 `400 BAD_USER_INPUT`，並於 `details` 中逐筆列出失敗欄位與 `locale` 鍵（`locale` 鍵僅出現於這三類錯誤；GraphQL 置於 `extensions.details`）。完整規則見[第 7 章](07-i18n.md#預設語言與寫入規則)：

```json
{"success":false,"error":{"code":"BAD_USER_INPUT","message":"Required translation field 'title' is missing for locale 'zh-TW'.","details":[{"field":"title","message":"Required translation field 'title' is missing for locale 'zh-TW'.","locale":"zh-TW"}]}}
```

- **局部更新的必填檢查**：更新時可省略必填欄位（或必填清單／map 欄位）以保留原值；一旦明確傳入 `null`、空白、空陣列或空物件，合併後的整筆項目仍須通過完整驗證（建立時因無既有資料可合併，一律須提供）。
- **可翻譯欄位更新的檢查順序**：逐 locale 將送入欄位與已存翻譯列合併後驗證。更新時，欄位層級檢查（如長度上限）會先於合併後的必填檢查執行；若同時違反兩者，會回報先觸發的錯誤（建立時則是先檢查必填）。
- **欄位與 body 解析訊息**：能指出欄位時回傳 `Field 'weight' has an invalid value.`；無法指出特定欄位的解析失敗回傳 `Request body could not be parsed.`；頂層非 JSON 物件時直接回傳 `Request body must be a JSON object.`。

## 認證：Cookie 與 Bearer Token

用戶端可透過兩種憑證進行認證：登入端點核發的 **session cookie**，或透過 `Authorization: Bearer <token>` 標頭傳遞的 **bearer token**（SSO 與密碼規則詳見認證章節）。

- **不強制登入的端點**（多數讀取、`/graphql`、`GET /api/files/{id}` 與 `/content`）：只要 `Authorization` 標頭以 `Bearer ` 開頭，系統一律認定為 bearer 身分；若 token 無效或格式錯誤，會**直接降級為匿名身分**，絕不回退改用 cookie。此設計刻意避免在 token 失效時靜悄悄切換成另一個 cookie 身分通過驗證。僅當未帶 `Bearer ` 標頭時才會檢查 cookie。
- **要求登入的寫入端點**：同時接受 cookie 或 bearer，兩者皆會進行驗證並整合為用戶端身分。

以下示範替帳號核發存取 token、以 Bearer 標頭讀取資料，再立即撤銷的完整流程：

<!-- capture: ch12-token-flow -->
```text
$ POST /api/users/01a2079c-556b-7ef5-8f54-b890ea6ae21b/access-token
{"success":true,"data":{"token":"<token>"}}
HTTP_STATUS:200

$ GET /api/items/article?limit=1 (Authorization: Bearer <token>)
{"success":true,"data":[{"id":"01a2079c-7f48-70b5-918e-8342d5dfebc0","version":0,"status":"draft","publishedAt":null,"heroImageId":null,"regions":[],"audiences":[],"keywords":[],"attributes":null,"meta":{},"gallery":[],"faqs":[],"createdAt":"2026-11-23T08:53:46.440681Z","createdBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","updatedAt":"2026-11-23T08:53:46.440782Z","updatedBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","translations":{"en":{"title":"Draft piece","body":null,"seoTitle":null,"seoMetaDescription":null,"seoOgImageId":null,"seoOgImage":null}}}],"meta":{"total":3,"limit":1,"offset":0}}
HTTP_STATUS:200

$ DELETE /api/users/01a2079c-556b-7ef5-8f54-b890ea6ae21b/access-token

HTTP_STATUS:204

$ GET /api/items/article?limit=1 (Authorization: Bearer <revoked token>)
{"success":false,"error":{"code":"UNAUTHORIZED","message":"Read not permitted."}}
HTTP_STATUS:401
```

Token 僅於核發當下顯示一次，伺服器端僅儲存其雜湊值；撤銷後立即失效，無任何延遲。

## CSRF 防護：`X-Struo-CSRF`

凡是以 **session cookie** 認證並呼叫非安全 HTTP 方法（`GET`、`HEAD`、`OPTIONS`、`TRACE` 以外的方法），皆必須附帶 `X-Struo-CSRF` 標頭。伺服器僅檢查該標頭是否存在，不驗證其值（任意字串皆可）。

- **豁免條件**：使用 bearer token 的請求，或完全未帶 session cookie 的請求（例如登入本身）免附此標頭；若同時攜帶 bearer 標頭與 cookie，優先套用 bearer 豁免。
- **適用範圍涵蓋所有路徑**：包含 `POST /api/items/{collection}/query` 與 `POST /graphql`（無論是查詢或 mutation）——CSRF 檢查只看 HTTP 方法，不區分是否實際寫入資料。

缺少標頭時回傳 `403`：

<!-- capture: ch12-query-no-csrf-403 -->
```text
$ POST /api/items/article/query (no CSRF header)
body:
{}
{"success":false,"error":{"code":"FORBIDDEN","message":"Missing required \u0027X-Struo-CSRF\u0027 header."}}
HTTP_STATUS:403
```

::: danger 重要安全提醒：切勿對未知來源放寬 CORS
`X-Struo-CSRF` 之所以能有效防禦 CSRF，仰賴的是瀏覽器的同源限制：跨站頁面無法對攜帶憑證的請求附加自訂標頭，除非目標網站的 CORS 政策明確允許該來源。StruoCMS 預設關閉 CORS 並僅信任白名單來源；若 fork 將 CORS 放寬至未知來源，這道 CSRF 防線也會隨之失效。
:::

## 樂觀並行控制：`version`

繼承自稽核基底（`AuditableEntity`）的集合每筆資料皆帶有整數欄位 `version`（僅實作基礎稽核介面者無此欄位，見[第 11 章](11-query-advanced.md)）。讀取與清單回應都會回傳目前的版本號；更新時可將其原樣送回，伺服器會比對資料庫現值，相符才寫入，不符則整筆拒絕：

<!-- capture: ch12-put-version-conflict-409 -->
```text
$ PUT /api/items/article/01a2079c-7ee6-749b-95b0-b8a92cfca896
body:
{"status":"published","version":0}
{"success":false,"error":{"code":"VERSION_CONFLICT","message":"The record was modified by someone else since you loaded it. Reload and try again."}}
HTTP_STATUS:409
```

::: tip 提示：省略 `version` 等同後寫覆蓋前寫
更新 body 若未傳入 `version`（或傳入 JSON `null`），伺服器會自動採用剛讀出的現值比對，採後寫覆蓋前寫（last-write-wins）策略。需要防止並行編輯互蓋的用戶端，務必帶上先前讀到的 `version`；收到 `409 VERSION_CONFLICT` 後再引導使用者重新載入資料。
:::

`version` 的格式與邊界規則如下：

- **合法格式**：必須為 64 位元整數範圍內的整數字面值（不含小數或指數），或整數字串如 `"3"`（可帶正負號，前後不可有空白）。傳入 `1.5`、`3.0`、`1e3`、`"abc"`、`" 3"`、`true`、物件、陣列或超出 64 位元的數值，一律回傳 `400 INVALID_VERSION` 且不寫入任何資料。
- **大小寫與重複鍵**：鍵名不分大小寫（`Version`、`VERSION` 皆視為 `version`）。同一 body 以不同大小寫重複帶入回傳 `400 INVALID_VERSION`；完全同名重複則與一般重複鍵相同，回傳 `400 BAD_USER_INPUT`。
- **唯讀性與無版本集合**：沒有 `version` 欄位的集合會忽略此鍵；建立請求永遠不讀取它，且更新時也無法直接指定目標版本號（僅作比對用途）。
- **還原快照（Revert）**：還原操作會先移除快照內的舊 `version` 再套用，避免誤觸衝突（見[第 9 章](09-revisions-and-trash.md)）。若需對還原本身做並行保護，請改以 `?version=` 查詢參數傳遞；未帶即為後寫覆蓋，空字串、非 64 位元整數（如 `abc`、`1.5`、`1e2`、`null`、超界值）或重複傳遞一律回傳 `400 INVALID_VERSION`。

## `POST`／`PUT` 的 body 寫入規則

建立與更新只會繫結集合宣告的可寫欄位與多對一外鍵，其餘鍵一律靜默忽略、不報錯——包含 `id`、`version`、唯讀欄位與系統管理欄位（即使該唯讀或系統欄位同時是多對一外鍵）。用戶端無法在建立或更新時自行指定 `id`。唯讀欄位在建立時寫入類別屬性的預設值，更新時維持已存的值（見[第 6 章](06-field-types.md)）。

- **局部更新（Partial `PUT`）**：更新僅覆蓋 body 中實際出現的鍵（比對不分大小寫），涵蓋自有欄位與多對一外鍵，不會誤清未傳送的欄位。
- **翻譯與多對多關聯**：`translations` 與多對多關聯由伺服器從原始 body 另外讀取，並於同一筆交易內套用。
- **`Json` 欄位**：直接讀取原始 JSON 文字，接受任意合法 JSON 結構。
- **`RichText` 伺服器端消毒**：非可翻譯的 `RichText` 欄位會在驗證前先經伺服器端 HTML 消毒（可翻譯者則在逐 locale 同步時消毒），`MaxLength` 計算與實際儲存的皆為消毒後的 HTML。
- **`file` 集合不可走通用建立端點**：上傳檔案必須透過專屬檔案端點（詳見[第 15 章](15-files-and-media.md)）；對 `file` 集合呼叫 `POST /api/items/file` 一律被拒，但讀取、更新與刪除仍適用通用項目規則。

常見 body 錯誤回應：

<!-- capture: ch12-put-published-at-empty-400 -->
```text
{"success":false,"error":{"code":"BAD_USER_INPUT","message":"Field 'publishedAt' has an invalid value."}}
HTTP_STATUS:400
```

上例為送入 `{"publishedAt":""}` 的回應；若頂層 body 非物件（如 `[]`）會回傳 `Request body must be a JSON object.`；若對必填欄位送入 `{"name":null}` 則回傳 `Field 'name' is required.`。對 `file` 集合送出通用建立請求的拒絕回應如下：

<!-- capture: ch12-post-file-collection-400 -->
```text
{"success":false,"error":{"code":"BAD_USER_INPUT","message":"Items cannot be created in collection 'file' through the generic items API."}}
HTTP_STATUS:400
```

### 多對多關聯的寫入格式

純 ID 與帶 payload 物件的混合去重規則、物件優先於純 ID、以及 junction 集合的寫入權限，均詳述於[第 8 章：關聯](08-relations.md)。以下為在 `PUT` body 中同時寫入純 ID 與帶 payload 物件的實際回應：

<!-- capture: ch12-put-tags-mixed-200 -->
```text
$ PUT /api/items/article/01a2079c-7ee6-749b-95b0-b8a92cfca896
body:
{"tags":["01a2079c-7ed1-7d66-b800-7ed99f652340",{"id":"01a2079c-7eda-7db8-be61-b1683556f728","note":"editor pick"}]}
{"success":true,"data":{"id":"01a2079c-7ee6-749b-95b0-b8a92cfca896","version":2,"status":"published","publishedAt":"2026-03-01T00:00:00Z","heroImageId":null,"regions":[],"audiences":[],"keywords":[],"attributes":null,"meta":{},"gallery":[],"faqs":[],"createdAt":"2026-11-23T08:53:46.343476Z","createdBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","updatedAt":"2026-11-23T08:53:47.338987Z","updatedBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b"}}
HTTP_STATUS:200
```

回應的 `data` 為更新後的項目本身（`version` 由 1 遞增為 2）：第一個標籤僅維持連結，原有的備註 `hero` 不變；第二個標籤為新建連結並寫入備註 `editor pick`。物件中未宣告為 payload 的鍵（包含 junction 自身的外鍵與結構欄位）一律忽略。

多對多寫入的驗證與權限檢查規則如下。

**Payload 欄位驗證錯誤**會明確標示關聯名稱與目標 ID，方便多筆編輯表單精準定位錯誤列：

<!-- capture: ch12-put-tag-note-too-long-400 -->
```text
{"success":false,"error":{"code":"BAD_USER_INPUT","message":"Relation 'tags', target '01a2079c-7eda-7db8-be61-b1683556f728': Field 'note' exceeds maximum length 200."}}
HTTP_STATUS:400
```

**無效元素或 ID 格式錯誤**（將物件送給未宣告 payload 的關聯，或陣列中出現布林、陣列、`null`、非整數或與目標主鍵型別不符的值）一律回傳泛用錯誤，不單獨點名個別元素：

<!-- capture: ch12-put-tags-invalid-ids-400 -->
```text
{"success":false,"error":{"code":"BAD_USER_INPUT","message":"One or more ids in 'tags' are not valid."}}
HTTP_STATUS:400
```

其餘驗證與授權規則：

- **物件缺少 `id`**：傳給具 payload 關聯的物件若漏掉 `id` 鍵，會在綁定任何 payload 欄位前直接回傳 `Each object in '<relation>' must carry an 'id'.`。
- **讀取授權與存在性檢查**：寫入關聯前須先具備目標集合的讀取權限（先於檢查任何 ID，詳見[第 8 章](08-relations.md#連結的寫入要求)）。所有目標 ID 皆必須真實存在，否則回傳 `One or more ids in '<relation>' do not exist in '<target>'.`；唯有還原（revert）操作例外，允許連結已進入垃圾桶的目標（因快照擷取當下該目標可能尚未刪除，見[第 9 章](09-revisions-and-trash.md)）。

## 接下來

了解共用慣例後，請前往[第 13 章：REST API 端點參考](13-rest-endpoints.md)查閱所有控制器的端點清單與路由細節。
