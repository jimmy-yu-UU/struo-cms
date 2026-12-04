# 15. 檔案、媒體與圖片轉換

本章說明檔案如何上傳、儲存與提供下載，以及圖片如何在下載當下完成即時轉換與快取。

## `file` 集合與多語翻譯

`File` 與 `MediaFolder` 是框架內建的系統集合，所有 StruoCMS 部署開箱即可使用媒體庫，不需額外設定或程式碼。

`File` 的寫入走專屬管線：`FilesController`（路由 `api/files`）、`FileService` 與 `IFileStorage`，而不經過其他集合共用的通用項目端點。上傳流程涉及位元組儲存、內容類型驗證、圖片尺寸偵測與即時轉換，這些細節都不需暴露在通用 CRUD 路徑中。

相對地，讀取、更新與刪除 `file` 的 metadata 仍走一般的 `api/items/file` 與 `api/items/mediaFolder` 端點——瀏覽、篩選與排序媒體庫就是一次標準查詢。各端點的權限與狀態碼請參閱[第 13 章：REST API 端點參考](13-rest-endpoints.md)。

::: info 說明
透過通用項目 API 建立 `file` 一律會被拒絕，因為 `File` 宣告了 `Creatable = false`。此檢查位於 REST 與 GraphQL 共用的用例層，因此即使輸入符合 schema，GraphQL 的 `createFile` mutation 也會收到相同錯誤（REST 回 `400`，GraphQL 回 `200`，錯誤代碼皆為 `BAD_USER_INPUT`）：

`Items cannot be created in collection 'file' through the generic items API.`

建立檔案的唯一方式是透過 `POST /api/files` 上傳。
:::

### 內建欄位與關聯

`File` 的集合名稱為 `file`，歸類於 `System` 群組，並宣告了集合層級的 `Hidden = true`（決定集合在後台的顯示方式，與[第 6 章：欄位型別與編輯介面](06-field-types.md)說明的欄位層級 `Hidden` 不同）。

| 欄位 | 介面 | 可寫 |
|---|---|---|
| `fileName` | Text | 否 |
| `contentType` | Text | 否 |
| `size` | Number | 否 |
| `width` | Number（可為 null） | 否 |
| `height` | Number（可為 null） | 否 |
| `status` | Select `draft`／`published` | 是 |

- **`fileName`**：上傳時記錄的原始檔名，也是集合本身唯一宣告 `Searchable` 的欄位。超過 255 個 UTF-16 編碼單位時會自動截斷至欄寬，同時保留副檔名且不切斷代理對（surrogate pair）。
- **`contentType` 與 `size`**：分別記錄驗證後的 MIME 類型與實際寫入的位元組數。
- **`width` 與 `height`**：僅在可從容器標頭讀出尺寸時填入，其餘上傳（不論是否為圖片）皆留空。JPEG 會依 Exif 方向調整（標記旋轉 90 度的相片會對調寬高，與實際顯示一致）；WebP 與 AVIF 則保留編碼尺寸。
- **`status`**：唯一可寫的自有欄位，決定誰能讀取這筆資料與檔案內容（詳見〈檔案存取與下載〉）。
- **`folderId`**：宣告為 `[CmsRelation]` 的多對一關聯（非 `[CmsField]`），指向 `mediaFolder`，使用 `TreeSelect` 介面並設定 `OnDelete.Restrict`（因此含有檔案的資料夾無法直接刪除）。此欄位刻意開放寫入，搬移檔案至其他資料夾只需執行一般項目更新。
- **`storageKey`**：未標記 `[CmsField]`，永遠不會出現在查詢投影中，也無法經由任何寫入路徑修改。

### 翻譯欄位與預設狀態

可翻譯的 `title` 與 `alt` 儲存在 sidecar 實體 `FileTranslation`（資料表 `struo_file_translations`，在 `(fileid, locale)` 上唯一），採用與[第 7 章：多語內容](07-i18n.md)相同的 `[CmsTranslations]` 機制：

- 上傳時會自動以「去除副檔名的檔名」填入預設 locale 的 `title`；若去除後為空字串（檔名僅含副檔名），則退回完整檔名。結果同樣截斷至 255 個 UTF-16 編碼單位，不切斷代理對。
- `alt` 不會自動填入，其他 locale 也不會自動建立翻譯列。
- `FileTranslation.Title` 同樣標記為 `Searchable`，因此對 `file` 執行 `search=` 時會同時比對檔名與各語言標題。

新上傳檔案的初始狀態取自 `Struo:Files:DefaultStatus`（鍵名見[第 4 章：設定參考](04-configuration.md)），預設為 `published`，亦可設為 `draft`（欄位本身宣告的預設值 `"draft"` 不套用於上傳）。預設為 `published` 時，剛上傳的檔案不需額外發布，任何取得其 id 的人都可直接讀取。

::: tip 提示：存放敏感檔案的建議
檔案 id 雖為隨機 GUID，但只要連結被分享或寫入紀錄檔，id 就可能外流。若部署環境會存放敏感檔案，建議將 `Struo:Files:DefaultStatus` 設為 `draft`，代價是公開檔案需逐一手動發布。
:::

## 上傳檔案

透過 `POST /api/files` 上傳檔案，請求須使用 `Content-Type: multipart/form-data`，包含必填的 `file` 分段與選填的 `folderId`（GUID）分段。

- 權限要求：須具備 `file` 寫入授權（缺少時回傳 `Write not permitted.`）。若帶有 `folderId`，另須具備 `mediaFolder` 讀取授權（缺少時回傳 `Read not permitted on 'mediaFolder'.`）。
- 根目錄規則：傳入全為零的 GUID 不指向任何資料夾；具備 `mediaFolder` 讀取授權時，檔案會落在根目錄。

上傳成功回傳 `201 Created`，`Location` 標頭指向新建檔案，回應 body 為投影後的檔案列：

<!-- capture: ch15-upload-swatch-201 -->
```text
$ POST /api/files (multipart: file=@swatch.png; type=image/png)
HTTP/1.1 201 Created
Content-Type: application/json; charset=utf-8
Date: Mon, 23 Nov 2026 08:53:47 GMT
Server: Kestrel
Location: /api/files/760cd82c-5181-4a01-87f0-13a6756e19fc
Transfer-Encoding: chunked
X-Content-Type-Options: nosniff

{"success":true,"data":{"id":"760cd82c-5181-4a01-87f0-13a6756e19fc","fileName":"swatch.png","contentType":"image/png","size":6325,"width":64,"height":48,"status":"published","folderId":null}}
HTTP_STATUS:201
```

即使呼叫方未提供 `width` 與 `height`，伺服器仍會在上傳當下從標頭偵測並填入。

### 驗證與儲存規則

**1. 請求格式檢查（皆回傳 `400`／`BAD_USER_INPUT`）**

- 非 multipart 請求：`Expected multipart/form-data.`
- 缺少 `file` 分段：`Missing 'file' part.`
- `folderId` 非合法 GUID：`Invalid 'folderId'.`
- `folderId` 指向不存在的資料夾：`Folder '{id}' does not exist.`（由應用層查詢驗證，非資料庫外鍵錯誤）
- 檔案內容為空：`Empty file.`

**2. 大小限制與緩衝**

- **兩道獨立檢查**：檔案大小受 `Struo:Files:MaxUploadBytes`（見[第 4 章：設定參考](04-configuration.md)）管制——先比對請求宣告的 `Content-Length`，再由緩衝串流於實際讀取時把關，避免低報大小時檔案遭靜默截斷。
- **超限回應**：任一道檢查超限皆回傳 `413`／`PAYLOAD_TOO_LARGE`，訊息為 `File exceeds the maximum size of {n} bytes.`，`error.details` 包含 `{"field":"file","message":"…","maxBytes":n}`。
- **記憶體緩衝**：緩衝串流的記憶體門檻為 64 KB，超過即溢出至暫存檔，避免多個大檔同時上傳耗盡記憶體。

::: details 進階細節：整個請求 body 上限與表單讀取失敗狀態碼
- 僅此端點對整個請求 body 套用額外上限：`Struo:Files:MaxUploadBytes` 加 64 KiB（multipart 外框）。宣告長度超限時於讀取 body 前直接拒絕；未宣告長度（chunked）則讀取至超限為止（最多緩衝至上限大小）。兩者皆回傳與上述相同的 `413`／`PAYLOAD_TOO_LARGE`、訊息與 `details`。
- 無法解析的表單（缺少 boundary、body 截斷或表單值數量超限）回傳 `400`／`BAD_USER_INPUT`，訊息為 `The request form could not be read.`。
- 讀取表單時請求逾時回傳 `408`／`BAD_USER_INPUT`，訊息為 `The request body could not be read.`；因其他原因被伺服器拒絕時，回傳 `BAD_USER_INPUT` 與對應狀態碼（例如 `400`）。
- 未登入（`401`）或缺少 `file` 寫入授權（`403`）的呼叫方，會在讀取表單前就被拒絕。
- 後台容器映像的 nginx 另有獨立的大小上限，超限時會先回傳 HTML 錯誤頁，詳見[第 20 章：部署](20-deployment.md)。
:::

**3. 內容類型與標頭簽章檢查**

- **格式與正規化**：宣告的 content type 若缺漏、無法解析、為媒體範圍（如 `image/*`）或超過 255 字元，直接回傳 `400`、`The content type is missing or malformed.`。通過後會去掉參數並轉為小寫純媒體類型（例如 `image/png`），用於白名單比對、寫入資料庫與回傳。
- **白名單**：以正規化後的純媒體類型比對 `Struo:Files:AllowedContentTypes`。編譯預設值為空（不限制）；隨附的 `appsettings.json` 另行定義預設白名單（完整內容見[第 4 章](04-configuration.md)），若 fork 移除此鍵即恢復不限制。不在白名單內回傳 `400`，訊息為 `Content type '{x}' is not allowed.`。
- **檔頭位元組比對**：通過白名單後，宣告為 PNG、JPEG（含 `image/jpg`）、GIF、WebP、AVIF 或 PDF 的檔案會驗證檔頭簽章，不符回傳 `400`、`File contents do not match the declared content type '{x}'.`；無已知簽章的類型（如 `text/plain`）直接放行。
  - AVIF 會檢查 `ftyp` box：接受主品牌為 `avif` 或 `avis`，或主品牌為 `mif1`／`msf1` 且相容品牌包含 `avif` 或 `avis`。
- **點陣尺寸偵測**：僅讀取容器標頭位元組而不解碼像素，依開頭位元組辨識 PNG、GIF、WebP 與 JPEG（與宣告的 MIME 類型無關）；其他類型（含 `image/svg+xml`）寬高留空。

**4. 儲存 key 與交易一致性**

- 儲存 key 完全由伺服器產生，格式為 `{yyyy}/{MM}/{guid:N}{副檔名}`（取當時 UTC 年月加新 GUID），原始檔名不會出現在儲存路徑中，呼叫方也無法指定。原始檔名的副檔名只有在符合 `.` 加 1–16 個 ASCII 英數字元時才會保留，否則儲存 key 不帶副檔名。
- 資料庫記錄的 `size` 是緩衝串流實際讀完的位元組數，而非呼叫方宣告的 `Content-Length`；串流會完整讀畢才交給儲存後端，防止錯誤體積或截斷物件寫入儲存後端。
- 檔案列與自動建立的預設翻譯列於同一筆交易中寫入，不會出現「有檔案但缺少標題」的中間狀態。

## 儲存後端：`local`、`s3` 與 `custom`

`Struo:Files:Backend` 用於指定已註冊的 `IFileStorage` 實作，允許值為 `"local"`（預設）、`"s3"` 或 `"custom"`；填寫其他值會導致主機啟動失敗。各後端的設定鍵與驗證規則見[第 4 章：設定參考](04-configuration.md)，本節說明行為差異。

| 項目 | `local` | `s3` |
|---|---|---|
| 儲存方式 | `Local:RootPath` 下的本機檔案 | 物件儲存桶中的物件 |
| 儲存時記錄 `Content-Type` | 否（下載時依資料庫欄位回應） | 是（寫入物件 metadata） |
| Presigned URL 支援 | 不支援 | 支援 |
| 缺檔錯誤處理 | 缺檔或目錄 → `404` | `NoSuchKey` → `404`；缺桶 → `500` |

- **`local` 路徑安全**：每次解析路徑都會驗證結果是否落在 `Struo:Files:Local:RootPath` 內，試圖跳脫根目錄的 key 會在執行 I/O 前直接拋出例外。
- **`s3` presigned 行為**：`s3` 的 presigned `GET` 會透過回應標頭覆寫強制帶上 `Content-Disposition: attachment`，即使面對 SVG 等類型，瀏覽器跟隨重新導向後仍會下載而非直接渲染。presigned 網址的 scheme 跟隨設定的端點：端點以 `http://` 開頭即使用 `http://`，否則使用 `https://`。
- **缺檔回應**：資料列存在但底層位元組遺失時，兩個後端都會拋出同一個框架例外，統一轉為乾淨的 `404`（而非 `500`）。在 `s3` 上僅限 `NoSuchKey`；整個 bucket 不存在屬設定錯誤，仍為 `500`。

::: info 說明：相對路徑的解析基準
`Struo:Files:Local:RootPath` 與圖片變體快取路徑 `Struo:Files:ImageTransform:CachePath` 的相對路徑，都以**應用程式的內容根目錄（content root）**為基準解析，不受啟動時的工作目錄影響；在 Windows 上寫成磁碟機相對路徑（例如 `C:uploads`）會在啟動驗證時直接被拒絕。
:::

### 自訂儲存後端：`custom`

將 `Struo:Files:Backend` 設為 `custom` 時，核心不會建立任何內建儲存實作，也不會驗證 Local 或 S3 的連線設定鍵（僅仍驗證共用的 `PresignTtlSeconds`）。fork 須自行實作 `IFileStorage` 並在 `Program.cs` 的 `AddStruoCms()` 之後註冊；若設為 `custom` 卻未註冊任何 `IFileStorage`，主機啟動時會失敗並在錯誤訊息中指出該設定鍵。

若維持使用 `local` 或 `s3`，fork 依然可透過註冊自己的 `IFileStorage` 覆蓋預設實作——核心預設採用 `TryAdd`，無論寫在 `AddStruoCms()` 之前或之後，fork 的註冊都會優先。

- **`IFileStorage.Describe()`**：回傳 `files:sweep` 印在 `storage:` 後方的說明文字（預設為型別名稱）。建議覆寫為容器名稱或根目錄路徑，**切勿包含任何金鑰或連線字串**。最小的 Azure Blob 範例見[第 18 章：擴充點](18-extension-points.md)。
- **Presigned URL 效期**：若自訂儲存支援回傳 presigned URL，其有效時間沿用 `Struo:Files:S3:PresignTtlSeconds`；該鍵在 `custom` 後端同樣會於啟動時檢查是否介於 `1`–`604800` 秒之間。

### S3 相容服務：檢查碼與分塊上傳

串接第三方 S3 相容服務時，可視服務要求調整兩個設定鍵（詳見[第 4 章](04-configuration.md)）：

- **`Struo:Files:S3:ChecksumMode`**：控制請求與回應的檢查碼行為。預設 `WhenRequired` 僅在操作要求時附加檢查碼；若服務要求所有操作皆附帶檢查碼，請改設 `WhenSupported`。
- **`Struo:Files:S3:UseChunkEncoding`**：控制串流簽章方式。預設 `true` 會以 `aws-chunked` 串流簽章上傳；部分 S3 相容服務不支援此模式導致上傳失敗時，改設 `false` 即可改用整個 payload 的 SHA-256 簽章。

## 檔案存取與下載

`GET /api/files/{id}` 與 `GET /api/files/{id}/content` 皆不掛 `[Authorize]`，匿名請求可直接存取，方便將已發布檔案的 metadata 與位元組直接嵌入公開頁面，不需建立 session。

### 可見性規則

檔案存取採「不公開連結（unlisted link）」模型：

- **`status == published`**：任何持有 id 的呼叫方皆可讀取，id 即唯一憑證。
- **`status != published`**：必須同時滿足「已登入」與「具備 `file` 寫入授權」。系統不另設「讀取未發布」旗標，而是沿用集合既有的三組授權。
- **列出媒體庫（`GET /api/items/file`）**：屬於一般集合查詢，需要 `file` 讀取授權。若授予唯讀角色或 `public` 對 `file` 的讀取權限，`/api/items/file` 與 GraphQL 會回傳草稿檔的 metadata（檔名、標題、UUID 等），但檔案內容與 `/api/files/{id}` 對草稿檔依然回傳 `404`。

以下示範同一筆草稿檔案分別由匿名用戶端與管理者讀取的回應差異：

<!-- capture: ch15-get-draft-anon-404 -->
```text
$ GET /api/files/6ee78e4c-c929-495a-976c-2e2738cf54a5
{"success":false,"error":{"code":"NOT_FOUND","message":"Resource not found."}}
HTTP_STATUS:404
```

本手冊的錯誤範例省略了每個錯誤回應皆會附帶的 `traceId`，詳見[第 12 章](12-rest-conventions.md#回應信封)。

<!-- capture: ch15-get-draft-admin -->
```text
$ GET /api/files/6ee78e4c-c929-495a-976c-2e2738cf54a5
{"success":true,"data":{"id":"6ee78e4c-c929-495a-976c-2e2738cf54a5","fileName":"note.txt","contentType":"text/plain","size":19,"width":null,"height":null,"status":"draft","folderId":null}}
HTTP_STATUS:200
```

草稿權限檢查失敗時一律回傳 `404` 而非 `403`，避免洩漏草稿是否存在；已移至垃圾桶的檔案同樣受軟刪除過濾影響，兩個讀取端點皆回傳 `404`。

::: warning 注意：為何草稿門檻設為寫入授權
`public` 角色是所有呼叫方的權限下限：一旦 `file` 開放公開讀取，`CanRead("file")` 對匿名與已登入呼叫方皆為真，無法用來區分編輯者。草稿屬於編輯狀態，因此以寫入授權作為門檻。若超級管理員授予 `public` 對 `file` 的寫入授權，所有已登入使用者都將看得到草稿（匿名請求仍為 `404`）。
:::

### 下載標頭與 `PresignedRedirect`

- **一般下載（無轉換）**：以附件形式送出，回應帶有包含原始檔名的 `Content-Disposition`。若既有資料中存有無法正規化的 `contentType`，下載時會改以 `application/octet-stream` 送出。成功轉換的圖片則不帶 `Content-Disposition`，僅附帶轉換後的 `Content-Type`（轉換失敗退回原始檔的情況見下文）。
- **`Struo:Files:PresignedRedirect`**：預設關閉，確保後台縮圖開箱即可顯示且底層儲存端點可維持私有。開啟且未要求圖片轉換時，下載會改以 `302` 重新導向至儲存後端的 presigned URL；在 `local` 後端此設定無效，照常由 API 串流輸出。
- **安全標頭**：所有 API 回應皆附帶 `X-Content-Type-Options: nosniff`，搭配下載端點的附件下載標頭（`Content-Disposition: attachment`）形成雙層防護。但啟用 `PresignedRedirect` 後，瀏覽器跟隨 `302` 取得的是儲存服務的直接回應，標頭由儲存服務決定——presigned URL 只能覆寫 `Content-Disposition: attachment`，無法附加 `nosniff`。

### 將檔案設為私有

若要將檔案改為私有，只要把 `status` 設為 `draft`：在後台媒體庫開啟該檔案並關閉「已發布」開關後儲存，或透過通用項目 API 更新：

```text
PUT /api/items/file/{id}
{"status":"draft","version":3}
```

此操作需要 `file` 寫入授權，且須帶上樂觀並行控制的 `version`；傳入 `published` 與 `draft` 以外的值一律回傳 `400`。改回 `published` 後即恢復公開讀取。若希望所有新上傳檔案預設私有，請將 `Struo:Files:DefaultStatus` 設為 `draft`。

::: warning 注意：品牌 Logo 必須為已發布狀態
站台設定頁會拒絕儲存非 `published` 的 Logo（回傳 `400`）；已儲存的 Logo 若日後被改為 `draft`，公開設定端點將不再解析該檔案並退回預設 Logo。草稿檔案對匿名頁面與唯讀媒體庫使用者皆回傳 `404`，因此當 `DefaultStatus` 設為 `draft` 時，從設定頁上傳的 Logo 必須先到媒體庫發布才能儲存。
:::

## 媒體資料夾

`MediaFolder` 是第二個框架內建集合：一棵單純用於分類的自我參照樹狀結構，與儲存層 key 完全脫鉤，並因與 `File` 相同的原因設為集合層級 `Hidden`。資料夾的 CRUD 全部透過通用端點 `api/items/mediaFolder` 進行，不經過 `FilesController`。

- **刪除保護**：資料夾內若仍有存活的檔案或子資料夾，刪除會被標準的 `OnDelete.Restrict` 擋下，回傳 `409`／`CONFLICT`，訊息為 `Cannot delete 'mediaFolder/{id}': referenced by 'file'.`。
- **垃圾桶檔案不阻擋刪除**：若資料夾內僅剩已丟進垃圾桶的檔案，不會阻擋刪除；清除資料夾時會將這些檔案的 `folderId` 設為 `null`，日後復原會出現在媒體庫根目錄。
- **循環保護**：將資料夾搬移至自身子孫節點底下會被循環守衛拒絕（`400`），詳見[第 8 章：關聯](08-relations.md)。
- **後台媒體庫權限**：若登入者沒有 `mediaFolder` 的讀取權限，管理後台媒體庫會改以平面清單顯示檔案，隱藏資料夾介面與「移動到…」選單項目。具備 `mediaFolder` 權限的非超級管理員則可依其授權檢視與管理資料夾。

## 即時圖片轉換

圖片轉換透過下載端點加上查詢參數觸發：`GET /api/files/{id}/content?width=&height=&format=&fit=&quality=`。

以下三個條件必須**同時成立**才會執行轉換，缺少任一項都會直接退回原始串流或轉址（例如對 SVG 帶 `?width=50` 會直接回傳原始 SVG）：

1. 轉換功能已啟用（`Struo:Files:ImageTransform:Enabled`，預設 `true`）。
2. `width`、`height`、`format` 至少提供一項。
3. 檔案的 `contentType` 位於 `TransformableContentTypes` 中（預設為 JPEG、PNG、WebP、AVIF、GIF）。

### 轉換參數

| 參數 | 值 | 超出範圍或省略時 |
|---|---|---|
| `width` | 整數 | 夾至 1–`MaxWidth`，再對齊至尺寸階梯 |
| `height` | 整數 | 夾至 1–`MaxHeight`，再對齊至尺寸階梯 |
| `format` | `AllowedFormats` 之一 | 其他值回 `400`；省略時一律輸出 WebP |
| `fit` | `inside` 或 `cover` | 其他值回 `400`；省略時為 `inside` |
| `quality` | 整數 | 四捨五入至 10 的倍數（10–100） |

`MaxWidth`、`MaxHeight`、`AllowedFormats`、`DefaultQuality`、`SizeSteps` 等上限設定鍵見[第 4 章：設定參考](04-configuration.md)。

以下是超出上限的實際範例：

<!-- capture: ch15-content-width5000-png -->
```text
$ GET /api/files/760cd82c-5181-4a01-87f0-13a6756e19fc/content?width=5000&format=png
HTTP/1.1 200 OK
Content-Length: 6538
Content-Type: image/png

# decoded PNG IHDR: width=64, height=48
# body: 6538 bytes (binary, not shown)
HTTP_STATUS:200
```

`width=5000` 雖超過 `MaxWidth`，請求不會被拒絕，而是被夾至上限；由於上限仍大於 64×48 的原圖且縮圖絕不放大，最終輸出維持來源尺寸。

### 尺寸對齊、格式與錯誤退回

- **格式比對**：僅當呼叫方明確指定 `format` 時才比對 `AllowedFormats`（不分大小寫，`?format=WEBP` 亦合法）；不在清單中回傳 `400`、`Unsupported format '{x}'.`。省略 `format` 時一律輸出 WebP（`Content-Type: image/webp`），不會沿用來源格式。
- **品質參數**：呼叫方傳入的 `quality` 會四捨五入至 10 的倍數（10–100）；省略時則直接使用設定的 `DefaultQuality` 原值。
- **尺寸階梯（`SizeSteps`）**：為避免惡意產生大量變體，尺寸會向上對齊至最接近的階梯（預設下 `width=100` 會對齊至 128px 寬，`width=65` 與 `width=128` 共用同一變體；超過最後一階取最後一階）。
- **`fit=cover` 與 `fit=inside`**：
  - `fit=cover` 必須同時提供寬與高才會裁切；寬度向上對齊至階梯，高度依請求的寬高比推算並四捨五入至 8 像素的倍數（例如 `width=300&height=200&fit=cover` 輸出 320×216）。只提供單邊時改為等比縮至框內且不放大。
  - `fit=inside` 將提供的每一邊各自對齊至階梯。
  - 僅提供 `height` 時，會先從標頭讀取來源寬度（不解碼像素）以維持正確比例。
  - 寬高皆未提供（只調整格式或品質）時，跳過縮圖直接以原解析度重新編碼。
- **解碼最佳化**：縮圖由 libvips 執行；支援載入時縮小的格式（JPEG、WebP）會邊讀邊縮，記憶體用量與輸出尺寸成正比；PNG 則須完整解碼。
- **失敗退回**：來源損毀、編碼不支援或 libvips 發生例外時，伺服器會以 Warning 等級記錄例外與檔案 id，並退回一般下載流程送出原始位元組（附帶原始 `Content-Type` 與附件 `Content-Disposition`），請求依然成功，從標頭即可辨識未經轉換。

::: warning 注意：來源像素上限與並行保護
- **像素上限（`MaxSourcePixels`）**：解碼前會先從標頭讀取寬高（GIF 取影格所需畫布，AVIF 取標頭宣告的最大影像尺寸）。超過 `MaxSourcePixels`、標頭無法解析，或屬衍生 AVIF（網格 grid／疊圖 overlay）的圖片皆直接送出原始位元組，避免小檔宣告巨圖耗盡記憶體。libvips 開啟檔案後、解碼任何像素前也會再次核對 `MaxSourcePixels`。
- **並行與排隊上限**：同時最多執行 `MaxConcurrentTransforms` 個轉換，其中匿名請求最多僅能占用「總數減 1」個名額，確保已驗證請求（session cookie 或 bearer token）隨時保有可用名額。等待超過 `QueueTimeoutSeconds` 秒仍無可用名額時，回傳 `503`、`IMAGE_TRANSFORM_BUSY` 並附帶 `Retry-After` 標頭。
:::

### 變體快取

轉換結果會快取於本機磁碟 `Struo:Files:ImageTransform:CachePath`（鍵名見[第 4 章](04-configuration.md)；相對路徑依上方 content root 規則解析）。

- **目錄結構與快取鍵**：存放於 `<檔案 id>/<version 雜湊>/<SHA-256>`。快取鍵由檔案 id、樂觀並行 `version` 計數器的雜湊（非 `UpdatedAt`，任何資料列更新皆會推進），以及對齊與四捨五入後的參數（檔案 id、`version`、`width`、`height`、`format`、`fit`、`quality` 各佔一行）之小寫十六進位 SHA-256 組成。
- **跨版本清理**：寫入某 `version` 的變體時，會一併刪除同一檔案其他 `version` 的變體。
- **原子寫入與過期暫存檔**：先寫入同目錄下的暫存檔（`.` 開頭、`.tmp` 結尾）再搬移就位，確保並行讀取不會讀到半成品（讀取在寫入競爭中落敗時視為未命中快取而非錯誤）。暫存檔不計入快取容量；若行程中斷遺留暫存檔，超過 1 小時即視為過期。
- **永久刪除連動**：
  - 透過媒體庫或項目 API 執行永久刪除（`?purge=true`）時，資料列刪除後會同步刪除該檔案的所有變體（失敗僅記一則警告，不讓刪除失敗）；丟進垃圾桶與復原不動變體。
  - 若轉換進行中檔案遭永久刪除，寫入完成後會再次確認資料列是否仍存在，不存在即刪除變體（垃圾桶中的資料列仍在，因此不受影響）。
- **容量上限與淘汰**：上限由 `CacheMaxBytes` 控制（預設 2 GB；設為 `0` 或負數表示不設上限、不執行容量淘汰）。每次命中都會更新最近使用時間；寫入超過上限時，從最久未讀取的變體開始淘汰，直至降至上限的 90%。若變體在另一請求讀取中途被淘汰，視為未命中並重新轉換。

不同容量策略下的清理時機如下：

| 清理項目 | 有容量上限 | 無容量上限 |
|---|---|---|
| 任意檔案的過期暫存檔 | 啟動時、每次容量清理 | 僅啟動時 |
| 正在寫入檔案的過期暫存檔 | 每次寫入 | 每次寫入 |
| 空置超過 1 小時的檔案／版本目錄 | 啟動時、每次容量清理 | 僅啟動時 |
| 永久刪除遺留的變體 | 超限時依 LRU 淘汰 | 永久保留，須手動清理 |

::: details 進階細節：目錄清理、重試機制與啟動整理
- **空目錄規則**：僅清理 `<檔案 id>` 與 `<檔案 id>/<version 雜湊>` 兩種結構且空置（最後異動）超過 1 小時的目錄，絕不刪除 `CachePath` 本身，也不會誤刪剛建好正準備寫入的目錄。寫入時無法刪除的其他 `version` 變體，會留待後續寫入、永久刪除或容量淘汰處理。
- **寫入重試**：初次寫入會建立缺少的目錄；若寫入中途目錄被移除，最多重試 5 次：
  - 僅 `<version 雜湊>` 目錄遺失（例如其他版本的寫入將其清空）：重建目錄再試；5 次皆失敗則視為未命中快取、記錄一則警告，回應仍正常送出轉換後的圖片。
  - 連 `<檔案 id>` 目錄都遺失（檔案被永久刪除或空目錄被清理）：不重建目錄，視為未命中快取、不記錄警告，回應仍正常送出圖片。
- **啟動背景整理**：API 啟動時會在背景整理一次 `CachePath`，先清理兩字元分層目錄樣式（`<2 位十六進位>/<64 位十六進位>`，目錄名為檔名前兩字元）與同目錄下 `.<64 位十六進位>.<32 位十六進位>.tmp` 的檔案及其空外層目錄，再依上表處理過期暫存檔與空目錄。其餘樣式的檔案與目錄一概不碰，符號連結與目錄接合點（junction）也不會跟隨或刪除。
- **命名空間保留**：名稱為標準小寫 GUID（檔案 id）的目錄歸快取專用，該檔案永久刪除時會整目錄移除，請勿在其中存放其他資料。
:::

::: info 說明：多副本環境的快取獨立性
變體快取一律存放於各 API 副本自己的本機磁碟（即使 `Backend` 為 `s3` 亦同），副本之間不共用。因此永久刪除或新 `version` 寫入僅清除處理該請求的副本快取，其餘副本的舊變體會留至容量淘汰（無上限時則常駐）。整體磁碟占用上限為 `CacheMaxBytes × 副本數`，磁碟吃緊的環境請酌降上限。快取資料隨時可重建，使用臨時儲存空間即可。
:::

## NetVips 與 LGPL

圖片轉換管線建構於 MIT 授權的託管封裝 NetVips 之上，StruoCMS 透過 NetVips 在執行期動態載入原生 libvips，不靜態連結也不直接連結。

libvips 以二進位檔形式隨 `NetVips.Native` 系列套件提供，套件宣告授權為 LGPL-3.0-or-later。在 API 容器映像中，該二進位檔為 `/app/libvips.so.42`（依映像平台獨立存在），StruoCMS 未內嵌 libvips 原始碼。同系列套件附帶的選用相依元件各自適用其授權，詳列於 `THIRD-PARTY-NOTICES.md`。

`THIRD-PARTY-NOTICES.md` 列出映像中授權非 MIT、ISC、BSD 或 0BSD 的第三方元件與條款（並非映像內所有元件的完整清冊，也不等同於再散佈時所需的全部法遵文件）。API 映像將其置於 `/app/THIRD-PARTY-NOTICES.md`，後台映像則另附前端 bundle 專屬檔案（見[第 20 章：部署](20-deployment.md)）。鎖定版本號集中記錄於 `Directory.Packages.props`。

::: warning 注意：啟動時即載入原生 libvips
主機在註冊檔案服務時就會設定 `NetVips.BlockUntrusted`，因此**即使停用圖片轉換功能，啟動時仍會載入原生 libvips**。若執行環境缺少可用的 libvips，主機會於啟動階段立即失敗，不會延後至第一次轉換才報錯。
:::

## 檔案的垃圾桶與永久刪除

軟刪除的通用機制（查詢過濾、`deleted=` 篩選與版本紀錄互動）請參閱[第 9 章：版本紀錄與軟刪除](09-revisions-and-trash.md)，本節僅說明檔案專屬行為。

### 丟進垃圾桶與復原

- **`DELETE /api/files/{id}`**：預設將檔案移至垃圾桶，與其他可軟刪除集合使用相同的原子操作；底層 blob 與翻譯列均保留於原地。若被丟進垃圾桶的檔案正作為目前品牌 Logo，同一筆交易會一併清除該參照，避免公開設定端點解析出失效網址。
- **`POST /api/files/{id}/restore`**：清除刪除戳記，將檔案從垃圾桶復原。
- **權限與狀態碼**：兩個動作皆要求 `file` 的**刪除授權**（非寫入授權，缺少時回傳 `Delete not permitted.`），成功回傳 `204`，對象不存在回傳 `404`。僅 `DELETE`（含丟進垃圾桶與永久刪除）會在有項目以 `OnDelete.Restrict` 關聯參照該檔案時回傳 `409` `CONFLICT`；`restore` 不檢查關聯參照。

### 永久刪除（`?purge=true`）

`DELETE /api/files/{id}?purge=true` 會一併移除檔案列、翻譯列、快取圖片變體（見上文〈變體快取〉）與儲存層 blob：

- **關聯規則**：與其他集合相同——`Restrict` 參照會阻擋清除，`OnDelete.SetNull` 參照會設為 `null`，指向該檔案的多對多 junction 資料列會被移除。品牌 Logo 參照同樣於交易內清除。
- **先丟垃圾桶再清除**：清除動作會先忽略軟刪除過濾再重新查詢資料列，因此支援標準的「先丟垃圾桶，再永久刪除」流程。
- **Blob 清理**：底層 blob 的刪除於交易外盡力執行；若儲存層失敗，資料列仍已刪除，遺留的孤兒位元組可透過 [`files:sweep`](20-deployment.md#清除孤兒-blob) 清理。

`purge` 查詢參數綁定為布林值，僅接受 `true`（不分大小寫）；傳入 `?purge=1` 等寫法會導致參數綁定失敗：

<!-- capture: ch15-delete-purge-1-400 -->
```text
$ DELETE /api/files/6ee78e4c-c929-495a-976c-2e2738cf54a5?purge=1
{"success":false,"error":{"code":"VALIDATION","message":"One or more validation errors occurred.","details":[{"field":"purge","message":"The value '1' is not valid."}]}}
HTTP_STATUS:400
```

### 寫入通知與通用路徑一致性

- 上傳、丟進垃圾桶、復原與清除四條路徑由 `FileService` 親自處理，會各自發出對應的寫入通知（見[第 18 章：擴充點](18-extension-points.md)）。一次清除僅回報單一批次：檔案本身為 `Purged`，參照被設為 `null` 的存活項目以及失去 junction 列的父項皆為 `Updated`。清除品牌 Logo 參照不另計為站台設定變更。
- 透過通用項目 API（`DELETE /api/items/file/{id}`）或 GraphQL 刪除檔案，會直接轉交至同一套檔案生命週期處理，行為（含 `409` 檢查）完全一致。

## 接下來

了解檔案與媒體管理後，請前往[第 16 章：認證與 SSO](16-authentication.md) 了解各種身分驗證憑證的運作機制。
