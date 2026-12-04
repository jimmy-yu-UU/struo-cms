# 13. REST API 端點參考

本章依控制器整理所有 REST 端點的方法、路徑、權限需求與個別行為細節。共通的回應格式、狀態碼、認證方式與 CSRF 規範請見[第 12 章：REST API 慣例](12-rest-conventions.md)。

## 權限標示與路由規則

各端點表格的「權限」欄採以下五種定義：

- **匿名**：不檢查身分，也不檢查任何集合權限。
- **登入**：僅要求通過 cookie 或 bearer token 認證，不檢查特定集合權限。
- **讀／寫／刪**：檢查用戶端在該集合上的對應 RBAC 權限；寫入、刪除與還原操作另須先完成登入。
- **超級管理員**：須已登入且具備超級管理員身分，不受委派集合權限影響。
- **`user` 寫入或本人**：具備 `user` 集合寫入權限（若目標為超級管理員，則必須由超級管理員操作），或路徑指定的使用者本人（無須管理員身分，但必須驗證目前密碼）。

::: info 說明：路由型別約束與 `?purge=` 差異
- **路由約束先於權限檢查**：項目端點的 `{id}` 不限型別，其餘端點的 `{id}` 限定為 GUID，修訂版號 `{n}` 限定為整數。型別不符時無法比對路由，會直接回傳空 body 的一般 `404`（不走統一錯誤回應格式）。集合名稱比對不分大小寫。
- **`purge` 參數解讀不同**：項目端點僅認得 `?purge=true`（不分大小寫），其餘值一律視為 `false`；檔案端點則將 `purge` 繫結為布林值，拼寫錯誤會直接回傳 `400 VALIDATION`。
:::

## Items（`api/items/{collection}`）

查詢的篩選、排序、投影與分頁語法請見[第 10 章](10-query-basics.md)與[第 11 章](11-query-advanced.md)。

| 方法與路徑 | 權限 | 用途 |
|---|---|---|
| `GET api/items/{collection}` | 讀 | 列出項目 |
| `POST api/items/{collection}/query` | 讀 | 以 JSON body 查詢清單 |
| `GET api/items/{collection}/{id}` | 讀 | 讀取單一項目 |
| `POST api/items/{collection}` | 寫 | 建立新項目 |
| `PUT api/items/{collection}/{id}` | 寫 | 更新項目 |
| `DELETE api/items/{collection}/{id}` | 刪 | 丟入垃圾桶或依 `?purge=` 清除 |
| `POST api/items/{collection}/{id}/restore` | 刪 | 從垃圾桶復原（回 `200` 帶項目） |
| `GET api/items/{collection}/{id}/revisions` | 讀 | 列出版本紀錄 |
| `GET api/items/{collection}/{id}/revisions/{n}` | 讀 | 讀取單筆版本快照 |
| `POST api/items/{collection}/{id}/revisions/{n}/revert` | 寫 | 還原至指定版本 |

### 行為細節

- **寫入回應的讀取權限控管**：建立、更新、復原與版本還原僅在用戶端同時擁有該集合**讀取權限**時回傳完整項目；僅有寫入（或復原所需的刪除）權限而無讀取權限時，只回傳 `{ id, version }`（無 `version` 欄位的集合僅回 `{ id }`），HTTP 狀態碼與 `Location` 標頭維持一致。
- **重複鍵與 `version` 檢查**：建立與更新的 JSON body 頂層若出現完全同名的重複鍵，回傳 `400 BAD_USER_INPUT`；僅大小寫不同的鍵視為不同屬性，同一欄位若以兩種大小寫出現只取最後一個（指向關聯集合的鍵，每種拼法皆須通過[第 8 章](08-relations.md#連結的寫入要求)的讀取檢查）。`version` 格式與重複鍵規則見[第 12 章](12-rest-conventions.md)（不符回傳 `400 INVALID_VERSION`）。
- **權限邊界**：
  - 單筆與清單查詢若指定非預設的 `deleted=` 模式，皆須具備刪除權限（未知集合一律回 `404`）。
  - 寫入或刪除標記為 `AdminOnly` 的 junction 須為超級管理員（委派權限不適用）。
  - 內建的 `user`、`role`、`permission`、`userRole` 為一般集合：兩個隱藏 junction 沿用 `user` 與 `role` 權限，凡異動超級管理員帳號／角色或 `public` 角色皆限超級管理員執行（見[第 17 章](17-roles-and-permissions.md)）。
- **不可透過通用端點建立的集合**：`file` 與 `user` 標註了 `Creatable = false`（見[第 5 章](05-collections.md#cmscollection-選項)），呼叫 `POST api/items/{collection}` 會在任何 body 檢查前直接回傳 `400 BAD_USER_INPUT`（例如重複 Email 亦回 `400` 而非 `409`）。請分別改用 `POST api/files` 與 `POST api/users`；讀取、更新與刪除仍走通用路由。
  - GraphQL 的 `createFile`／`createUser` 若輸入通過 schema 驗證，會回傳相同代碼與訊息（HTTP `200`）；含未知欄位則為無代碼的 request 層級錯誤（見[第 14 章](14-graphql.md)）。
- **版本與垃圾桶**：完整規則見[第 9 章](09-revisions-and-trash.md)。未啟用版本紀錄的集合列出版本時回傳空陣列（非 `404`）；未知 ID 或無刪除權限存取的垃圾桶項目皆回傳 `404`。

以下示範刪除（`204`）與復原（`200` 附復原後項目）的差異（範例 ID 依測試資料而異）：

<!-- capture: ch13-trash-and-restore -->
```text
$ DELETE /api/items/article/01a2079c-7f48-70b5-918e-8342d5dfebc0

HTTP_STATUS:204

$ POST /api/items/article/01a2079c-7f48-70b5-918e-8342d5dfebc0/restore
{"success":true,"data":{"id":"01a2079c-7f48-70b5-918e-8342d5dfebc0","version":2,"status":"draft","publishedAt":null,"heroImageId":null,"regions":[],"audiences":[],"keywords":[],"attributes":null,"meta":{},"gallery":[],"faqs":[],"createdAt":"2026-11-23T08:53:46.440681Z","createdBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","updatedAt":"2026-11-23T08:53:46.440782Z","updatedBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b"}}
HTTP_STATUS:200
```

## Files（`api/files`）

| 方法與路徑 | 權限 | 用途 |
|---|---|---|
| `POST api/files` | 寫 | 上傳檔案，回 `201` |
| `GET api/files/{id}` | 匿名 | 讀取檔案 metadata |
| `GET api/files/{id}/content` | 匿名 | 讀取檔案內容（可附轉檔參數） |
| `DELETE api/files/{id}` | 刪 | 刪除檔案（預設丟入垃圾桶） |
| `POST api/files/{id}/restore` | 刪 | 從垃圾桶復原，回 `204` |

- **上傳（`POST`）**：成功回傳 `201`、`Location` 指向新建檔案，body 為 `{ id, fileName, contentType, size, width, height, status, folderId }`。Multipart 格式不正確會回傳 `400 BAD_USER_INPUT`——缺少名為 `file` 的區段回傳 `Missing 'file' part.`，`folderId` 非合法 GUID 回傳 `Invalid 'folderId'.`。
- **內容與轉檔（`GET .../content`）**：預設直接串流檔案位元組；設定為 presigned 儲存時改回 `302`。支援 `width`、`height`、`format`、`fit`、`quality` 轉檔參數；若轉檔失敗會自動回退傳回原始檔案，不會使整個請求失敗（完整規則見第 15 章）。
- **刪除與復原**：皆須具備 `file` 刪除權限，回傳 `204` 或 `404`。

::: warning 注意：已發布與未發布檔案的可見性
`GET api/files/{id}` 與 `/content` 不檢查 `file` 集合的讀取授權：
- **已發布檔案**：永遠開放所有人讀取——即使 fork 收回 `file` 的公開讀取權限亦然。
- **未發布檔案**：僅限已登入且具備 `file` 寫入權限的用戶端讀取，其餘一律回傳 `404`（而非 `403`）。
:::

## Users（`api/users`）

| 方法與路徑 | 權限 | 用途 |
|---|---|---|
| `POST api/users` | `user` 寫入 | 建立使用者，回 `201` |
| `PUT api/users/{id}/password` | `user` 寫入或本人 | 變更密碼（本人須驗證目前密碼） |
| `POST api/users/{id}/access-token` | `user` 寫入 | 核發存取 token（僅顯示一次） |
| `GET api/users/{id}/access-token` | `user` 讀取 | 查詢 token 核發與最後使用時間 |
| `DELETE api/users/{id}/access-token` | `user` 寫入 | 撤銷存取 token |
| `GET api/users/{id}/effective-permissions` | `user` 讀取（註） | 預覽有效權限，支援 `?roles=` |

> 註：`effective-permissions` 帶 `?roles=` 時須具備 `user` 寫入權限。

- **建立使用者（`POST`）**：回傳 `201`、`Location` 指向 `api/items/user/{id}`，body 為 `{ id, email, name }`。空白 Email、不符合密碼原則或重複 Email（`409 CONFLICT`）皆會被拒。使用者的清單、更新與刪除均走通用項目 API 的 `user` 集合；若嘗試於該處建立使用者會回傳 `400`（`Items cannot be created in collection 'user' through the generic items API.`）。
- **權限與超級管理員保護**：缺乏權限時回傳 `403`（`Write permission on the user collection is required.` 或 `Read permission …`）。非超級管理員不可重設超級管理員帳號密碼，或核發／撤銷其 token（`403 Only a super-admin can …`）。
- **變更密碼（`PUT .../password`）**：除登入外唯一設有頻率限制的端點（依呼叫者自己的 user ID 個別計算額度）。成功後會自動撤銷該使用者其他 session 與存取 token；若撤銷失敗仍回傳 `SESSION_REVOCATION_FAILED`（因密碼本身已變更成功）。
- **存取 Token（`.../access-token`）**：核發的 token 僅於回應時顯示一次，伺服器只儲存雜湊值；撤銷回傳 `204` 或 `404`。
- **有效權限預覽（`GET .../effective-permissions`）**：不帶 `?roles=` 時僅須 `user` 讀取權限；加上 `?roles=` 可預覽尚未儲存的角色組合，因此需要 `user` 寫入權限（僅有讀取權限回 `403 Write permission on the user collection is required.`）。傳入空字串 `?roles=` 代表預覽 `public` 角色的權限下限（與完全省略不同）；格式錯誤或不存在的角色 ID 一律拒絕。

## Roles（`api/roles`）

| 方法與路徑 | 權限 | 用途 |
|---|---|---|
| `GET api/roles/{id}/permissions` | `role` 讀取 | 讀取該角色目前的權限列 |
| `PUT api/roles/{id}/permissions` | `role` 寫入 | 整組覆寫角色權限（可帶 `?version=`） |

- **讀取與覆寫**：`GET` 依集合名稱排序回傳 `{ collection, canRead, canWrite, canDelete }` 陣列。角色不存在（或儲存途中被刪除）皆回 `404`。`PUT` 採**整組覆寫**而非逐筆合併：三個旗標全為 `false` 的列不會寫入資料庫，回應僅列出實際保留的權限列；非 JSON 陣列、重複集合或不存在的集合一律被拒（集合名稱大小寫會自動正規化）。
- **樂觀並行控制（`?version=`）**：`PUT` 支援選填查詢參數 `version`（取自 `GET api/items/role/{id}`）。與現值不符回傳 `409 VERSION_CONFLICT` 且不做修改；非整數或重複傳遞回傳 `400 INVALID_VERSION`；省略則直接覆寫。每次成功儲存皆會遞增角色的 `version` 並於回應的 `meta.version` 傳回（不會更動角色的 `updatedAt` 與 `updatedBy`）。
- **角色保護**：
  - 無權限時回傳 `403`（`Read/Write permission on the role collection is required.`）；修改超級管理員角色或 `public` 角色權限僅限超級管理員（`403 Only a super-admin can change the grants of a super-admin role.`／`… of the public role.`）。
  - 新建角色透過 `POST api/items/role`（body 中的 `isSuperAdmin` 會被忽略）；任何人都無法刪除 `public` 角色（`409 CONFLICT`）。

## Login Locks（`api/login-locks`）

| 方法與路徑 | 權限 | 用途 |
|---|---|---|
| `POST api/login-locks/query` | `user` 讀取 | 批次查詢最多 100 個帳號的登入鎖定狀態 |
| `DELETE api/login-locks?email=…` | `user` 寫入 | 解除帳號登入鎖定，回 `204` |

`POST` 接收 `{ "emails": [...] }`（1 至 100 個非空白位址，每個最長 255 字元，其餘回 `400 BAD_USER_INPUT`），並依送出順序逐筆回傳（重複送出則重複回傳）：

<!-- capture: ch13-login-locks-query -->
```text
$ POST /api/login-locks/query
body:
{"emails":["admin@admin.com","nobody@example.com"]}
{"success":true,"data":[{"email":"admin@admin.com","locked":false,"retryAfterSeconds":0,"clearable":true},{"email":"nobody@example.com","locked":false,"retryAfterSeconds":0,"clearable":true}]}
HTTP_STATUS:200
```

- **回應欄位與查詢方式**：
  - `locked` 為 `true` 代表該帳號在目前時間窗內已用盡登入嘗試額度，`retryAfterSeconds` 為剩餘秒數（未鎖定為 `0`）。當目標為超級管理員帳號而呼叫者非超級管理員時，`clearable` 為 `false`，其餘為 `true`。
  - Email 會比照登入規則去除前後空白並轉小寫查詢，回應則原樣回傳輸入值。查詢不計入登入嘗試，且整個清單僅執行一次帳號查詢、對每個相異位址詢問一次節流器（沒有單一位址的 `GET` 端點）。
- **解除鎖定（`DELETE`）**：
  - 缺少、空白或超過 255 字元的 `email` 回傳 `400`；使用 cookie 認證時須附帶 CSRF 標頭。
  - 無論該 Email 是否對應真實帳號，查詢皆回傳相同結構、`DELETE` 皆回傳 `204`；唯獨非超級管理員嘗試解鎖超級管理員帳號（無論是否啟用）會回傳 `403`（`Only a super-admin can clear the lock on a super-admin account.`）且維持鎖定。
  - 每次 `DELETE` 皆記錄一筆 `Information` 日誌（含操作者與目標使用者 ID，或註明查無帳號）；遭拒時記錄 `Warning` 日誌。詳見[第 16 章](16-authentication.md)與[第 17 章](17-roles-and-permissions.md)。

::: warning 注意：反向代理存取日誌中的 Email
`POST api/login-locks/query` 將 Email 置於請求 body 中，不進入網址日誌；但 `DELETE api/login-locks?email=…` 的 Email 位於查詢字串中。API 本身不會記錄 Email（僅記錄使用者 ID），但位於前方的反向代理存取日誌可能會留下網址中的 Email——若有隱私合規需求，維運人員應在代理層過濾 `login-locks` 路徑的查詢字串。
:::

## Languages（`api/languages`）

| 方法與路徑 | 權限 | 用途 |
|---|---|---|
| `GET api/languages` | 登入 | 列出已啟用的語言 |

回傳 `{ code, name, isDefault }` 陣列。

## Settings（`api/settings`）

| 方法與路徑 | 權限 | 用途 |
|---|---|---|
| `PUT api/settings/branding` | 超級管理員 | 更新品牌名稱與 logo |

Body 為 `{ brandName, logoFileId? }`，回應 `{ brandName, brandLogoUrl }`。空白或超過 100 字元的品牌名稱，以及不存在或未發布的 logo 檔案皆會被拒。本控制器無對應 `GET`，讀取請改用 `GET api/config`。

儲存後會立即清除處理該請求的伺服器節點快取，下一次 `GET api/config` 無須等待 30 秒 TTL 即可取得最新值（其他副本則於 30 秒 TTL 到期後更新）。

## Schema（`api/schema`）

| 方法與路徑 | 權限 | 用途 |
|---|---|---|
| `GET api/schema` | 登入 | 列出所有集合的完整 schema |
| `GET api/schema/{collection}` | 登入 | 讀取單一集合 schema（未知回 `404`） |

兩個端點均排除 `Hidden` 欄位。每個集合皆附帶 `creatable` 旗標（對應 `[CmsCollection(Creatable = false)]`），管理後台據此決定是否顯示「新增」按鈕。

## Auth（`api/auth`）

| 方法與路徑 | 權限 | 用途 |
|---|---|---|
| `POST api/auth/login` | 匿名 | 登入並設定 session cookie |
| `POST api/auth/logout` | 登入 | 登出，回 `204` |
| `GET api/auth/me` | 登入 | 讀取目前登入者的身分與權限 |
| `GET api/auth/login/oidc/{provider}` | 匿名 | 導向指定的 OIDC 提供者 |

- **登入（`POST api/auth/login`）**：接收 `{ email, password }`，成功回 `200` 附 `{ id }` 並設定 session cookie，失敗回 `401`。具備兩道獨立節流：依帳號節流（預設啟用，先於密碼驗證檢查）與依來源 IP 節流（預設關閉）；兩者回傳相同狀態碼、錯誤代碼與訊息，僅 `Retry-After` 依各自時間窗而異。
- **登出（`POST api/auth/logout`）**：登出後呼叫 `GET api/auth/me` 會立即回傳 `401`，不必等待 cookie 過期。
- **OIDC 轉址（`GET api/auth/login/oidc/{provider}`）**：接受 `Oidc:Providers` 中的提供者 ID——不存在或已停用回 `404`，啟用則回 `302` 轉址。`?returnUrl=` 僅在屬於站內相對路徑，或來源列於 `Struo:Cors:AllowedOrigins` 的絕對網址時採納，否則改用 `Oidc:ReturnUrlDefault`（OIDC 回呼細節見[第 16 章](16-authentication.md)）。

登入並緊接著讀取 `me` 的實際回應：

<!-- capture: ch13-login-and-me -->
```text
$ POST /api/auth/login
body:
{"email":"admin@admin.com","password":"<your-admin-password>"}
HTTP/1.1 200 OK
Content-Type: application/json; charset=utf-8
Date: Mon, 23 Nov 2026 08:53:47 GMT
Server: Kestrel
Cache-Control: no-cache,no-store
Expires: Thu, 01 Jan 1970 00:00:00 GMT
Pragma: no-cache
Set-Cookie: struo.session=…; path=/; samesite=lax; httponly
Transfer-Encoding: chunked
X-Content-Type-Options: nosniff

{"success":true,"data":{"id":"01a2079c-556b-7ef5-8f54-b890ea6ae21b"}}
HTTP_STATUS:200

$ GET /api/auth/me
{"success":true,"data":{"id":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","email":"admin@admin.com","name":"Administrator","isSuperAdmin":true,"permissions":{}}}
HTTP_STATUS:200
```

上例取自未強制要求 `Secure` cookie 的主機；在要求 `Secure` 的環境下，cookie 名稱會改為 `__Host-struo.session` 並附帶 `secure` 屬性。超級管理員的 `me` 回應中 `permissions` 為空物件，因該身分已隱含所有權限。

## Config（`api/config`）

| 方法與路徑 | 權限 | 用途 |
|---|---|---|
| `GET api/config` | 匿名 | 讀取公開設定（快取 30 秒） |

- 回傳 `{ oidcProviders, brandName, brandLogoUrl, passwordMinLength }`（各節點於記憶體快取 30 秒）。`oidcProviders` 為 `{ id, displayName, icon }` 陣列，依按鈕順序排列啟用的提供者（未設定圖示時 `icon` 為 `null`）。
- **Logo 異動即時失效**：當設定為 logo 的檔案有任何已提交的變更（丟進垃圾桶、永久刪除、還原、編輯或換檔）時，處理該請求的伺服器節點會立即清除快取；僅在檔案不再是 `published`（草稿）或不存在時才會退回設定檔的預設 logo，避免匿名登入頁出現失效連結（其他副本於 30 秒 TTL 到期後更新）。

## Ping（`api/ping`）

| 方法與路徑 | 權限 | 用途 |
|---|---|---|
| `GET api/Ping` | 匿名 | 簡易探測，回 `{ status, service, utc }` |

路由樣板為 `api/[controller]`（寫作 `api/Ping`），比對不分大小寫，呼叫 `api/ping` 效果相同。

## GraphQL、OpenAPI 與健康檢查

以下非控制器路由於框架啟動時掛載：

| 路由 | 權限／開關 | 用途 |
|---|---|---|
| `POST /graphql` | 查詢匿名，mutation 須登入 | GraphQL 查詢與 mutation 入口 |
| `GET /graphql?sdl` | 受 `GraphQl:ExposeSchema` 控制 | 讀取 SDL 文字（預設僅開發環境） |
| `GET /health/live` | 匿名 | 純文字存活探測 |
| `GET /health/ready` | 匿名 | 純文字就緒探測 |
| `GET /openapi/v1.json`、`/scalar` | 受 `OpenApi:Enabled` 控制 | OpenAPI 文件與 Scalar（預設僅開發環境） |

::: info 說明：非統一格式路由與閘道設定
`/health/live` 與 `/health/ready` 回傳純文字（例如 `Healthy`），不套用 JSON 統一回應格式。GraphQL 的完整說明見[第 14 章](14-graphql.md)；`OpenApi:Enabled` 的閘道控制細節見[第 3 章](03-getting-started.md)與[第 4 章](04-configuration.md)。
:::

## 接下來

掌握所有 REST 端點後，下一章將介紹如何透過 GraphQL 使用同一套查詢與寫入能力，詳見[第 14 章：GraphQL API](14-graphql.md)。
