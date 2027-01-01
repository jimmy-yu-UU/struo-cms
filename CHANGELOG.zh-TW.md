# 版本紀錄

## 1.3.0 — 尚未發布

這一版沒有新的 migration，也沒有破壞性變更。

### 新增

- fork 自己的按鈕現在可以下載檔案。`apiClient.getFile(path)` 會向回傳檔案內容的端點取檔，
  結果是 `{ blob, fileName }`；`@/lib/saveFile` 的 `saveFile(file, fallbackName)` 負責觸發瀏覽器下載。
  請求失敗時和 `apiClient` 的其他方法一樣丟出 `ApiError`；回傳 204，或是沒有 `Content-Disposition`
  的 HTML 頁面，都會被視為非預期的回應。`/files/{id}/content` 不要用 `getFile`：開啟
  `Struo:Files:PresignedRedirect` 且儲存服務能簽發網址時，它會轉址到儲存服務，瀏覽器可能因為儲存服務的
  CORS 規則或後台的 Content-Security-Policy 而擋下這次轉址。
- 設定了 `Struo:Cors:AllowedOrigins` 時，API 會對這些來源公開 `Content-Disposition` 與 `Retry-After`
  標頭，讓放在其他來源的後台讀得到下載檔的檔名，以及被限流時該等多久。

- 後台在手機和平板上也能完整操作，寬度 320px 以上都適用，觸控、滑鼠、鍵盤都可以：
  - 寬度不到 768px 時，新增頁與編輯頁的「儲存」固定在畫面底部。
  - 游標在表格裡時，任何寬度下，編輯器的表格按鈕都會列出表格操作（列、欄、刪除），不再是插入表格的格子；
    選取圖片時會出現「編輯替代文字」按鈕。在儲存格或圖片上長按會打開對應的選單，圖片也能用手指拖拉調整大小。
  - 媒體庫多了「選取」按鈕：點選檔案和資料夾後，可以一次搬移。Ctrl、⌘、Shift 點選照舊。
    清單往下捲時，選取工具列會留在畫面上。
  - 寬度 520px 以下，可以從帳號選單切換介面語言。
  - 登入頁的卡片下方有「介面語言」選單，任何寬度都看得到。畫面上已出現的訊息會跟著換語言，已輸入的內容也會保留。
  - 在有觸控螢幕的裝置上，勾選框、關閉鈕、排序鈕等小按鈕的可點範圍變大，外觀不變。
- `pnpm e2e:layout` 用模擬的 API，在七種視窗尺寸下檢查已列入的頁面和對話框是否都操作得到。CI 有獨立的
  `layout` 工作：Chromium、Firefox、WebKit 各跑一個，只啟動後台映像檔，不需要 API 和資料庫。`e2e` 工作
  只用 Chromium 跑 `core` 測試。`pnpm e2e:typecheck` 檢查 `core` 和 `layout` 的 Playwright 測試型別（不含 `e2e/sample`），`pnpm build` 不含這項檢查。

### 變更

- 欄位多的清單改在自己的區塊裡捲動，不再撐寬整個頁面，頁首的按鈕會留在畫面內。
- 編輯頁、對話框、訊息和媒體庫裡的長 JSON、表格、連結和名稱，會在自己的區塊裡捲動、換行或以刪節號
  截短，旁邊的按鈕都操作得到。
- 媒體庫的清單檢視寬度不到 840px 時，會隱藏類型、大小、尺寸和上傳日期。這些資訊在檔案的詳細視窗裡。
- 在媒體庫切換檢視或搜尋時，會清除已選的項目。檔案或資料夾因其他原因離開清單（例如刪除或搬移），也會一併取消選取。
- 搬移時如果只有部分檔案失敗，會顯示成功幾個、失敗幾個。

### 修正

- 收合的側邊欄在集合多到放不下時，可以捲動。
- 介面語言清單開著時登入失敗，清單關閉後訊息會取得焦點，螢幕閱讀器才會朗讀。
- 在 Safari 和 Android 上，內容以程式碼區塊或表格結尾、又還沒點進編輯器時，按工具列沒有反應。
- 點一下圖片的縮放控制點、沒有拖拉，也會把圖片當下的寬度存進內容。
- 清單往下捲之後重新載入時，載入中的遮罩會蓋住頂端列。
- 在 Safari 上儲存失敗後，有錯誤的欄位可能被頂端列蓋住。

## 1.2.0 — 2027-01-01

這一版沒有新的 migration，也沒有破壞性變更。

### 新增

- fork 可以在後台的清單頁與編輯頁加上自己的按鈕。註冊的地方是 `frontend/src/extensions/index.ts`，
  範本附的是空的，之後歸 fork 所有：`listActions` 放清單頁頂端、`rowActions` 放清單的每一列、
  `formActions` 放編輯頁頂端。按鈕可以開啟對話框或執行一個函式，並指定適用的集合。回收桶與新增頁
  沒有這些按鈕。
  - 沒設 `visible` 時，按鈕只給對該集合有寫入權限的使用者看到；`visible: () => true` 則讓所有能
    開啟該頁的人都看得到。隱藏按鈕不等於保護：按鈕呼叫的 API 必須自己檢查權限。
  - 動作改了資料後要自己呼叫 `context.refresh()`，頁面不會自動重新載入。
  - fork 的請求與後台其他程式碼一樣，使用 `apiClient` 並以 `apiPath` 組出路徑。註冊內容有誤時會直接
    丟出錯誤：同一個陣列內 id 重複、沒有指定集合、清單列按鈕沒有圖示，或同時指定（或都沒指定）
    對話框與函式。
  - 清單頁的 `context.query` 是 `URLSearchParams`，內容是清單請求送出的篩選、排序與語系參數，
    不含分頁。

### 變更

- 頁面頂端的操作按鈕在窄螢幕上會換行。
- 套件：HtmlSanitizer 為 11.0.103、Scalar.AspNetCore 為 3.6.0、TanStack Table 為 9.3.8。前端的測試與
  建置工具更新到 `postcss-selector-parser`、`minimatch` 與 `glob` 已公布安全公告的修正版；這三個套件都不會進入
  建置後的後台。

## 1.1.0 — 2026-12-31

這一版沒有新的 migration，也沒有破壞性變更。

### 新增

- 媒體庫的檔案可以原地替換內容。後台在檔案詳情視窗多了「替換檔案」；API 是
  `PUT /api/files/{id}/content`，以 `multipart/form-data` 送 `file`，可另送 `version`（檔案目前的
  版本，不符時回 `409` `VERSION_CONFLICT`）。需要 `file` 的寫入權限，回應欄位與上傳相同，再加
  `version`。
  - 不變的有 id、網址、content type、狀態、資料夾、各語言的標題與替代文字，以及所有引用；檔名、
    大小與尺寸改成新檔的。
  - 只接受同一種檔案：副檔名相同（不分大小寫），或 content type 相同且不是
    `application/octet-stream`；兩邊都沒有副檔名時，content type 相同即可。其他情況回 `400`。
    內容以原檔的 content type 檢查與存放。
  - 舊內容不保留，替換後無法復原。替換失敗時原檔照常可讀。
  - 項目寫入攔截器（`IItemWriteInterceptor`）不會執行；`IItemChangeListener` 收到該檔案的
    `Updated`。
- `FileService.ReplaceContentAsync` 供 fork 的程式碼使用。它不能在已開啟的交易裡呼叫，會丟
  `InvalidOperationException`。

### 變更

- 後台映像的 nginx 把 `CLIENT_MAX_BODY_SIZE` 同時套用在 `/api/files/{id}/content`。自備反向代理、
  而且只對 `/api/files` 放寬請求大小的部署，要把這個路徑一起加入，否則大檔替換會被代理擋下。
- 後台的檔案預覽與縮圖網址帶 `?v=<version>`，檔案換過內容後瀏覽器會重新抓取。複製出來的檔案網址
  與 RichText 內的圖片網址不帶這個參數。

## 1.0.1 — 2026-12-28

維護版本：更新套件與基底映像。核心自身的程式碼與資料庫結構和 1.0.0 相同，不需要執行 migration。

### 變更

- HotChocolate 為 16.8.3。GraphQL 接受空的 selection set，1.0.0 則以驗證錯誤拒絕：
  `{ articles { } }` 回應 `{ "data": { "articles": {} } }`。自行加入 GraphQL 型別、directive 或
  type interceptor 的 fork，請參閱 HotChocolate 的 16.7 至 16.8 遷移指南。
- 提供 API 瀏覽頁面的 Scalar.AspNetCore 由 2.21.0 升至 3.5.2。
- 其他後端套件：`Microsoft.AspNetCore.*`、`Microsoft.Extensions.*`、`Microsoft.Data.Sqlite` 與
  `System.Security.Cryptography.Pkcs` 為 10.0.16，HtmlSanitizer 為 11.0.90，AWSSDK.S3 為 4.1.100.2。
- 後台：Vue 為 3.5.48、vue-i18n 為 11.4.29、Pinia 為 4.1.1、TanStack Table 為 9.3.3、TipTap 為
  3.35.3。
- 前端映像以 `node:24.24.0-alpine` 建置，以 `nginx:1.30.9-alpine` 執行。
- 專案以 .NET 10 為目標期間，Dependabot 不對隨 .NET 發行的套件、`Npgsql` 與 `Serilog.AspNetCore`
  提出 11.x 主版本更新。原因見 `docs/ai/decisions/dotnet-versioned-packages-stay-on-10x.md`。

## 1.0.0 — 2026-12-10

以下是 1.0.0-rc.4 之後的變更。v0.41.0 之後的破壞性變更列在各個 `1.0.0-rc` 區段。

### 變更

- 移除使用者的 API 存取權杖、以及變更使用者的密碼時，權杖的簽發時間與最後使用時間會和權杖一起
  清除，與讓使用者成為超級管理員時相同。
- HtmlSanitizer 為 11.0.26。核心的清理器以明列的標籤與屬性清單運作，清理結果不變。

### 安全性

- `Microsoft.Bcl.Cryptography` 固定在 10.0.16。GHSA-jhxf-6qff-p2jg（CVE-2026-128145，嚴重程度
  high，.NET 的阻斷服務）涵蓋由 `Microsoft.IdentityModel.Tokens` 間接帶入的 10.0.2，NuGet 稽核因此
  以 `NU1903` 讓套件還原失敗。1.0.0-rc.4 與更早的版本沒有這個固定，`dotnet restore`、`dotnet build`
  與映像建置都會失敗；合併 1.0.0 之後即可還原。

## 1.0.0-rc.4 — 2026-12-10

### 變更

- 讓使用者成為超級管理員角色成員的寫入，會在結束其 cookie session 的同一個交易內清除該使用者的
  API 存取權杖。升權之前簽發的權杖回應 `401`；之後由超級管理員為該帳號重新簽發。原本就是超級管理員
  的使用者、加入其他角色、以及移出超級管理員角色，權杖都保留。以被升權帳號的權杖運作的整合，需要
  換成新的權杖。
- 驗證錯誤的明細可以帶 `kind`。明細的 `field` 就是缺少值的那個欄位時，`kind` 為 `"required"`
  （項目自身的欄位與必填的翻譯）；其他明細不帶這個屬性。REST 的 `error.details[]` 與 GraphQL 的
  `details` 錯誤 extension 都會帶。fork 的攔截器自行回報明細時，原本的建構方式仍可編譯。它對表單
  沒有輸入欄的欄位回報缺值時，明細帶上 `Kind = QueryErrorKinds.Required`，後台才以缺值的句子
  說明；不帶 `Kind` 的明細，儲存橫幅顯示伺服器的訊息。
- `QueryErrorDetail` 與 `ValidationDetail` 的 `Kind` 是加在尾端的位置參數。以位置解構或位置樣式
  比對這兩個型別的程式碼（例如 `var (field, locale, message) = detail;`）要補上這個位置。

### 修正

- 後台：儲存被拒絕、而原因是表單沒有輸入欄的欄位時，只有伺服器標示為缺值（`kind: "required"`）
  才以缺值的句子說明。點名這類欄位的其他拒絕（例如 fork 的攔截器回報超出範圍或格式錯誤），儲存
  橫幅顯示伺服器的訊息，不會要求操作者補值。
- 以先前讀到的副本儲存 `user` 項目時，API 存取權杖與它的時間戳維持資料庫中的值，不會把期間被
  改密碼、移除權杖或升權清掉的權杖寫回去。

## 1.0.0-rc.3 — 2026-12-09

> [!CAUTION]
> **破壞性變更**
>
> - 非超級管理員只能把使用者加進「授權自己都持有」的角色。建立 `userRole` 項目、把它移到另一個角色
>   或使用者、以及在 `user` 寫入的 `roles` 中加入角色時，若該角色對某個集合開啟了呼叫者沒有的讀取、
>   寫入或刪除旗標，回應 `403 FORBIDDEN`。GraphQL 的 `createUserRole`、`updateUserRole` 與
>   `updateUser` mutation 適用同一規則。經由 `public` 角色持有的旗標視為持有。移除成員、送出使用者
>   原本就有的角色、指派沒有任何授權的角色都不受限制，超級管理員也不受限制。原本會指派高於自身權限
>   之角色的使用者管理員會得到 `403`：改由超級管理員指派，或先把那些授權給該管理員。
> - `UserRoleWriteInterceptor` 的建構式參數為
>   `(IEntityRegistry, SuperAdminGuard, ISuperAdminPromotionSessions, RoleAssignmentCeiling)`，
>   `UserWriteInterceptor` 的建構式參數為
>   `(IEntityRegistry, IUserSessionRevocationService, SuperAdminGuard, RoleAssignmentCeiling, ISuperAdminPromotionSessions, IUserCredentialStore?)`。
>   自行建構 `UserRoleWriteInterceptor` 的 fork，把 `IUserSessionRevocationService` 換成
>   `ISuperAdminPromotionSessions`，並加上 `RoleAssignmentCeiling`；自行建構 `UserWriteInterceptor`
>   的 fork，在 `SuperAdminGuard` 之後加上 `RoleAssignmentCeiling` 與 `ISuperAdminPromotionSessions`。
>   從 v0.40.0 之前升級、且自行建構
>   `PermissionWriteInterceptor` 的 fork，參數為
>   `(IEntityRegistry, SuperAdminGuard, IMetadataProvider, GrantCeiling)`。
> - 核心 migration `202612090000` 在使用者資料表加上 `sessiongeneration` 欄位。新版開始服務請求之前
>   先執行 `./struo migrate`：每次登入與每個 cookie 請求都會讀這個欄位。

### 變更

- 讓使用者成為超級管理員角色成員的寫入，改以 session 世代結束該使用者的 session。使用者資料表保存一個
  計數，cookie session 帶著簽發當時的值，每個 cookie 請求在原本就會做的使用者讀取上比對兩者。升權在
  自己的交易內遞增計數，所以升權之前簽發的 session 會在下一個請求被拒絕，即使移除已儲存的 session
  失敗也一樣；在升權之前讀取帳號、升權之後才完成的登入也會被拒絕。移除已儲存的 session 屬於清理：
  失敗只記錄日誌，寫入回報成功，不回 `SESSION_REVOCATION_FAILED`。升級本身不會結束任何 session：
  升級之前簽發的 session 視為世代零。沒有設定 `Redis:ConnectionString` 時 session 存在行程內，
  任何升級都會伴隨的重啟會讓它們失效。Bearer 權杖不受影響。
- 啟用的 OIDC 提供者在 Development 環境、且 Authority 主機為 loopback（`localhost`、`127.0.0.1`、
  `[::1]`）時可以使用 `http`，本機的身分提供者不需要 TLS。其他的 `http` Authority，以及
  Development 以外環境的任何 `http` Authority，主機啟動時失敗。
- 後台：儲存被拒絕、而原因是表單沒有輸入欄且 schema 未列出的欄位（例如必填的 `Hidden` 欄位）時，
  儲存橫幅以介面語言說明並點名該欄位，不顯示伺服器的英文句子。

### 修正

- 讀取請求中的 `U+0000` 字元在所有資料庫都是用戶端錯誤，在 PostgreSQL 不回 `500`。REST 與
  GraphQL 的 `filter` 路徑與值、`search`、`sort`、`fields`、facets、aggregate 與 deep 樹、項目 id，
  以及登入鎖定端點的 `email` 輸入，回應 `400 BAD_USER_INPUT`，不回顯該值。email 含此字元的密碼登入
  與未知 email 的結果相同（`401`，計入鎖定次數）。email 或 name 含此字元的外部登入，在查詢帳號之前
  就被拒絕。

## 1.0.0-rc.2 — 2026-12-09

> [!CAUTION]
> **破壞性變更**
>
> - 啟用的 OIDC 提供者，若 `Oidc:Providers:<id>:AllowedEmailDomains` 的某個項目永遠比對不到，
>   主機啟動時失敗：項目前後有空白、中間有空白、含有 `@` 或 `*`。`AllowedTenantId` 前後有空白
>   也一樣。訊息點名設定鍵與它的環境變數（`Oidc__Providers__<id>__AllowedEmailDomains__<索引>`）。
>   網域寫成 `example.com` 這樣的單純網域，租戶 id 不要帶空白。停用的提供者不檢查。
> - 啟用的 OIDC 提供者，若 `Oidc:Providers:<id>:Authority` 不是絕對的 `https` 網址，主機啟動時失敗。
>   把 `Oidc__Providers__<id>__Authority` 設為提供者的 `https` 位址；以 `http` 提供服務的提供者
>   （例如本機的 Keycloak）要在前面接一個 `https` 位址。
> - `UserRoleWriteInterceptor` 的建構式多收一個 `IUserSessionRevocationService`。自己建構這個攔截器的
>   fork 要把這個服務傳進去。
> - 不是超級管理員的呼叫者，只能把自己擁有的權限授予角色。`PUT /api/roles/{id}/permissions`、
>   REST 對 `permission` 項目的建立與更新、GraphQL 的 `createPermission` 與 `updatePermission`，
>   只要打開了呼叫者自己在該集合上沒有的讀取、寫入或刪除旗標，就回 `403 FORBIDDEN`。授權原本就
>   打開的旗標可以保留，關掉旗標或移除授權不受限制；授權移到別的角色或集合時視為新的授權。
>   原本把自己沒有的權限發給別人的角色編輯者會收到 `403`：由超級管理員來做這項變更，或先把
>   那項權限授予編輯者。
> - `RolesController` 與 `PermissionWriteInterceptor` 的建構式多收一個 `GrantCeiling`。自己建構這兩者的
>   fork 要把它傳進去。
> - `Interface = FieldInterface.Password` 的欄位只能寫入。REST 一律不回傳它的值：項目的讀取與列表、
>   建立與更新的回應、展開的關聯、junction 的附帶欄位、翻譯對照表、修訂快照都不含。`filter`、`sort`、
>   `fields`、`facets`、`aggregate` 或關聯路徑點名這個欄位時，會像 `Hidden` 欄位一樣被拒絕。欄位
>   仍然列在 `/api/schema`，也仍然可以寫入；還原修訂會把已存的值放回去。原本透過 REST 把值讀回來的
>   用戶端要自己保存一份，或把欄位改宣告成別的介面。
> - `Password` 介面的欄位設了 `Searchable = true`，主機啟動時失敗。把這個旗標拿掉。
> - 下列設定原本能啟動主機，現在會在啟動時失敗，訊息點名設定鍵：
>   - `DataProtection:Certificate:Path` 的檔案，或 `DataProtection:Certificate:Previous` 的項目，裡面
>     沒有私鑰。這種檔案加密出來的金鑰圈之後沒有任何金鑰能解開；匯出 PKCS#12 檔時要包含私鑰。
>   - `Database:DbType` 是 `MySql`（含 MariaDB）時，`Database:ConnectionString` 設了
>     `UseAffectedRows=true`。更新要靠連接器回報符合的列數；把這個選項拿掉，或設成 `false`。
>     `migrate` 系列指令同樣拒絕。
> - GraphQL 請求在同一個父節點下（透過別名）多次選取同一個關聯，而 `filter`、`sort`、`limit` 或
>   `offset` 不同時，回 `BAD_USER_INPUT`。原本每個選取拿到的都是第一個選取的資料。引數相同的選取
>   照舊回應；需要兩段不同資料的用戶端改送兩個查詢。

### 新增

- Production 的啟動警告：S3 的 `Struo:Files:S3:Endpoint` 是 `http://` 網址且主機不在本機；
  `DataProtection:ApplicationName` 仍是範本預設的專案名稱，這會和每個沿用它的專案共用資料保護金鑰
  （執行 `./struo project:init <Name>` 或設定這個鍵）；主機組件仍帶著範本的 user-secrets id。
- 後台表單沒有輸入框的 `Required` 欄位會有啟動警告：`Uuid` 介面、又不是關聯或 junction 集合外鍵的欄位，
  或 `Hidden` 且型別是不可為 null 的值型別的欄位。除非由 API 用戶端或寫入攔截器提供值，否則從後台
  建立會失敗。值應該由伺服器產生時，把欄位宣告成 `ReadOnly = true`，並給屬性一個初始值。

### 變更

- `make:migration --entity <Type>` 用於帶有翻譯 sidecar 的集合實體時，產生的單一 migration 會先建立實體
  的資料表，再建立 sidecar 的資料表（含 `(fk, locale)` 唯一索引）；`Down` 先刪除 sidecar。指令會印出
  一行列出這兩張資料表。升級後若腳本仍對 sidecar 型別再跑一次 `make:migration`，會產生第二個建立同一張
  資料表的 migration，`migrate` 會在該處失敗：請移除第二次執行。直接指定 sidecar 型別時只產生 sidecar
  的資料表。
- `make:migration --entity <Type>` 會為該集合的每個多對多 junction 型別印出一行，說明其資料表不在這個
  migration 內，並列出所需的 `make:migration --entity <junction 型別>` 指令。
- 一次寫入讓使用者加入原本不屬於的超級管理員角色，提交之後該使用者的所有 session 一律結束，
  以較小權限簽發的 session 不會沿用；使用者重新登入。範圍是 `user` 更新的 `roles`，以及建立或
  移動的 `userRole` 列。原本就屬於超級管理員角色的使用者保留 session，移除成員資格不會
  撤銷任何 session。撤銷 session 失敗時，回應是 `500`、代碼 `SESSION_REVOCATION_FAILED`，變更
  仍然保留。
- 後台的 `Password` 輸入框一開始是空的。更新時，編輯者沒有輸入的欄位不會放進請求，已存的值保留；
  必填的 `Password` 欄位也不會擋住這樣的更新。透過 API 更新時省略這個鍵同樣保留已存的值；送 `null`
  會清掉可為 null 的欄位。
- 缺少必填欄位、欄位值格式不對的 `400`，在 REST 與 GraphQL 都帶有點名欄位的 `details`。Repeater 的列
  點名的是 Repeater 欄位。訊息與狀態碼不變。
- 請求字串含有 U+0000 字元時，在每一種資料庫上都回 `400 BAD_USER_INPUT` 並點名欄位：項目寫入（自身
  欄位、翻譯、Repeater 的列、鍵值項目、標籤、junction 附帶欄位）、上傳檔案的檔名、品牌名稱，以及
  透過 `POST /api/users` 建立的使用者。這種請求原本在 PostgreSQL 上回 `500`，其他資料庫則把這個字元
  存進去。`Json` 介面的欄位不檢查。
- 品牌名稱與應用程式名稱預設值的測試改由測試自己設定數值，不再依賴 `src/Struo.Api/appsettings.json`。
  在這個檔案設了 `Branding:Name` 或 `DataProtection:ApplicationName` 的 fork，`Struo.Tests` 照樣通過。
  「範本本身不出貨這兩個鍵」的檢查放在 `Struo.Tests.Template`，也就是範本自己的防護測試；它在這樣的
  fork 裡會失敗，fork 把這個專案刪掉。
- 後台：角色權限矩陣會停用登入的編輯者不能打開的讀取、寫入、刪除核取方塊，也就是編輯者自己在該集合上
  沒有的旗標。角色原本就有的旗標可以關掉。超級管理員看到的每個方塊都可以操作。
- 後台：點名欄位的 `400` 會顯示在編輯者能處理的位置。點名關聯外鍵的拒絕顯示在關聯輸入框上；點名表單
  沒有輸入框的欄位時，在儲存橫幅顯示一句點名該欄位的在地化訊息；必填欄位送出空白時，顯示後台自己的
  在地化訊息。
- 後台：編輯既有項目時，`Password` 輸入框會註明留空即保留已存的值。

### 修正

- `AllowedEmailDomains` 的限制，對剛好有一個 `@` 且前面有本機部分的位址，比對整個網域。含有第二個
  `@` 的位址（`a@evil.com@example.com`）會被拒絕；它原本能通過 `example.com` 的限制。
- 未受限 OIDC 登入的啟動警告，點名的 `AllowedEmailDomains` 環境變數改為能綁定的形式
  `Oidc__Providers__<id>__AllowedEmailDomains__0`。`appsettings.json` 的註解說明陣列鍵每個元素
  一個變數。
- Repeater 的列，只要請求能設定的子欄位都是空的，就當成空白列丟掉。列型別帶有 `ReadOnly` 值型別
  子欄位時，原本永遠不算空白。
- 以關聯路徑排序、路徑結尾是可翻譯欄位時（`sort=category.name`），依查詢語系的值排序。原本回 `500`。
- 以關聯路徑排序、路徑結尾是 `id`，而目標主鍵的屬性不叫 `Id` 時，依目標宣告的主鍵排序。原本回 `500`。
- GraphQL：`create…` 與 `update…` mutation 的 `locale` 會套用到回傳節點的檔案欄位；`locale` 是未知、
  已停用或格式不對的語系時，在寫入之前就拒絕。原本會先寫入再回錯誤。
- GraphQL：巢狀一對多欄位的引數接受物件或清單字面值裡的變數（`filter: { status: { eq: $s } }`），
  也接受請求沒有提供的選用變數。
- GraphQL：清單欄位每個 `items` 別名底下選取的巢狀關聯都會展開。
- 呼叫 `FileService.UploadAsync` 時 `length` 小於串流實際長度，而串流超過 `MaxUploadBytes`，會被拒絕
  （`413`）。原本某些影像類型會存入缺了尾端的檔案。
- `./struo make:migration <Name> --output <dir>` 會建立 `<dir>` 與缺少的上層目錄。新的 fork 沒有
  `src/Struo.Api/Migrations` 目錄，第一次執行時原本以 `2` 結束。`--output` 指向檔案時仍以 `2` 結束。
- 後台：建立時留空的多對一關聯不放進請求。後台原本對它的外鍵送 `null`，不可為 null 的外鍵會以 `400`
  拒絕；外鍵改用預設值。

### 移除

- `Password` 介面欄位沒有設 `Hidden` 時的啟動警告。

## 1.0.0-rc.1 — 2026-12-07

### 新增

- `./struo project:init <名稱>` 讓以範本建立的專案有自己的識別。它把儲存庫根目錄的 solution 檔
  改名為 `<名稱>.slnx`，把專案名稱寫進 `struo.project.props`，並把其中範本的 user-secrets id
  換成新的，同一台機器上的兩個專案因此不會共用 user secrets。已經是專案自己的 id 會保留。
  `<名稱>` 為 1 到 64 個 ASCII 英數字、`.`、`_` 或 `-`，開頭與結尾必須是英數字。這個指令只改
  檔案，不需要資料庫；任何一步失敗都會還原前面已完成的步驟。這些值編譯進組件，下次建置時生效。
  執行後要重新設定專案的 user secrets。
- 儲存庫根目錄的 `struo.project.props` 存放專案名稱（`StruoProjectName`）與 user-secrets id
  （`StruoUserSecretsId`）。這個檔案屬於 fork：範本維持自己的兩個值不變，合併上游不會動到
  fork 的值。

### 變更

- `appsettings.json` 不設定 `Branding:Name` 與 `DataProtection:ApplicationName`；兩者預設為
  專案名稱，在 `project:init` 變更之前是 `StruoCMS`。設定值，以及 fork 在 `AddStruoCms()` 之後
  以程式碼設定的值，照舊優先。曾在 `appsettings.json` 改過這兩個鍵的 fork，合併時那一行會衝突：
  保留 fork 的值即可。已有使用者登入的部署變更專案名稱時，使用者會被登出一次；把
  `DataProtection__ApplicationName` 設為原本的名稱可以避免。
- `src/Struo.Api/Struo.Api.csproj` 的 `UserSecretsId` 取自 `struo.project.props`。曾在專案檔
  改過這個 id 的 fork，改把自己的 id 放進 `StruoUserSecretsId`。
- 沒有任何東西依賴 solution 檔的檔名。測試輔助類別 `RepoRoot` 以 `struo.project.props` 尋找
  儲存庫根目錄。

### 修正

- `<Version>` 帶有預發行後綴（例如 `1.0.0-rc.1`）時可以正常建置。主機的檔案版本取版本號的數字部分。

## 0.41.0 — 2026-12-06

> [!CAUTION]
> **破壞性變更**
>
> - 命令列的第一個參數是單純的字詞時，不會啟動主機：不是指令的字詞（`migrat`、`migrate-status`、
>   `bogus:cmd`）會在 stderr 印出 `Unknown command`，並以代碼 2 結束。原本這個參數會被忽略，
>   網站主機照常啟動。以 `-` 或 `/` 開頭、或含有 `=` 的參數（`--urls …`、`--Key:Sub=v`、
>   `Key:Sub=v`）和原本一樣是主機設定。fork 若把自己的字詞當第一個參數，要在 `Program.cs` 的
>   `MigrationCli.Parse` 之前處理。保留自己的 `Program.cs` 的 fork，比照範本加上
>   `StruoCmsCommands.TryRejectUnknownCommand` 這一行，指令才會在建立主機之前被拒絕。
> - 部落格範例不再是一個專案。`samples/Struo.Sample.Blog` 與 `samples/Struo.Sample.Blog.Tests` 已從
>   repo 與 `StruoCMS.slnx` 移除；範例改以範本檔的形式放在 `templates/samples/blog/`，由
>   `./struo sample:install` 複製進主機專案。沒有改過 `samples/` 底下任何檔案的 fork，合併這個版本不會
>   有衝突：合併會刪除兩個範例專案與它們在方案檔的項目，並加入 `templates/samples/blog/`，沒有東西
>   需要處理，`./struo sample:install` 會把範例以原始碼檔案的形式放回來。改過 `samples/` 底下檔案的
>   fork，改動會被帶到改名後 `templates/samples/blog/` 與 `tests/Struo.Tests.SampleTemplate/` 底下的
>   檔案裡，或在那裡出現衝突，專案檔則出現 modify/delete 衝突。要把範例繼續當專案用，就從自己這一邊
>   還原 `samples/` 目錄（合併進行中執行 `git checkout HEAD -- samples`），`templates/samples/blog/`
>   與 `tests/Struo.Tests.SampleTemplate/` 底下的檔案取這個版本的內容，並把兩個專案加回方案檔，因為
>   合併會把它們移除；`ProjectReference` 與 `Struo:ContentAssemblies` 的設定不變，照常運作。或把實體檔
>   與 migration 搬進 `src/Struo.Api/Content/` 與 `src/Struo.Api/Migrations/`，migration 的版號維持
>   不變，資料庫看到的就是同一支 migration。資料庫已經有範例的資料表時，不要執行 `sample:install`。
> - 範本守門測試 `Host_project_has_no_project_reference_into_samples` 與測試專案的對應測試改名為
>   `…_into_templates`，檢查的是 `templates/`。
> - 手冊不再放在這個 repo。`docs/guide/`、`docs/scripts/`、`docs/.vitepress/` 與 `docs/` 的套件檔都已移除，
>   `docs/` 只剩 `ai/`。手冊發佈在 <https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/>，
>   在 `struo-cms-official-site` 這個 repo 撰寫，擷取工具與手冊的建置檢查也在那裡。合併這個版本時，
>   fork 沒改過的檔案會被刪除；改過的檔案會出現 modify/delete 衝突，由 fork 決定是否保留。
> - 保留自己手冊的 fork：文件守門測試只從 `STRUO_MANUAL_ROOT` 指定的目錄讀取手冊，沒有設定這個變數時
>   不會檢查 `docs/guide/`。請在執行 `dotnet test` 的地方設定 `STRUO_MANUAL_ROOT=docs/guide`。設定後
>   該目錄底下每一個 `.md` 檔都會被檢查，`changelog.md` 也包含在內。
> - `.github/dependabot.yml` 沒有 `/docs` 的項目。在那裡保留 VitePress 專案的 fork，要把這個項目加回去，
>   相依套件才會繼續自動更新。
> - `.github/workflows/ci.yml` 的 `docs` job 已移除。fork 的分支保護若要求名為 `docs` 的檢查，
>   請拿掉這項要求，或保留自己的 job。
> - 版本紀錄檔是 repo 根目錄的 `CHANGELOG.md` 與 `CHANGELOG.zh-TW.md`。
> - 常設關卡是四道：`dotnet build`、`dotnet test`，以及 `frontend/` 的 `pnpm test` 與 `pnpm build`。
>   `docs/` 的 `pnpm build` 不在其中。

### 新增

- 在 repo 根目錄用 `./struo <指令>`（Windows 用 `.\struo <指令>`）執行指令，不必指定主機專案；
  只打 `./struo` 則啟動主機。它執行的是 `dotnet run --project src/Struo.Api -- <指令>`，這個寫法
  照常可用。主機專案改過名稱或位置時設定 `STRUO_HOST_PROJECT`；`STRUO_RUN_OPTIONS` 可加上
  `--no-build` 這類 `dotnet run` 選項。
- 透過 `./struo` 執行時，`make:migration --output` 的相對路徑以下指令時所在的目錄為基準。
- `./struo sample:install` 把部落格範例（六個實體檔與一支 migration）複製到主機專案的
  `Content/Blog/` 與 `Migrations/` 目錄，命名空間跟著主機專案。複製之後這些檔案就是 fork 自己的。
  它不覆寫任何東西：已經存在的檔案、集合、實體型別、資料表名稱或 `CreateBlogSchema` migration 都會
  讓它停下來，結束代碼為 2。
- `src/Struo.Api` 裡的 `Content/` 與 `Migrations/` 目錄和 `Program.cs` 一樣屬於 fork。範本讓這兩個
  目錄保持空的，合併上游更新不會動到它們。另開內容類別庫並列在 `Struo:ContentAssemblies` 的做法
  照常可用。

### 變更

- `AGENTS.md`、`docs/ai/` 與程式註解以章節標題稱呼手冊章節，agent 需要的規則直接寫在這些文件裡，
  所以在沒有手冊的 fork 裡讀起來一樣完整。`AGENTS.md` 的「Where to read more」列出手冊網址、
  停在較舊核心的 fork 該用的快照網址格式，以及 `llms.txt`。
- `STRUO_MANUAL_ROOT` 指定的值不是目錄時，文件守門測試失敗。沒有設定這個變數時，檢查的是 `AGENTS.md`、
  `CLAUDE.md`、`docs/ai/` 與程式碼。
- CI `backend` job 有一個只在範本 repo 執行的步驟：兩份版本紀錄以外的已追蹤檔案出現 `docs/guide`
  路徑即失敗。
- `DatabaseTlsWarnings` 與 `ColumnDeclarationCheck` 的啟動訊息以章節標題稱呼手冊章節。
- `make:migration` 的輸出目錄不存在時，訊息會寫出完整路徑。

### 修正

- `make:migration --output ""` 是用法錯誤，結束代碼為 2。

## 0.40.0 — 2026-12-04

> [!CAUTION]
> **破壞性變更**
>
> - 已經存在、而且屬於超級管理員角色的本機帳號，預設不能透過外部提供者（OIDC）登入。
>   被拒絕的是新的登入；升級當下已存在的 session 會繼續有效到過期為止。只靠 SSO 登入、沒有設定密碼的
>   超級管理員，session 結束後就無法再登入：升級前先設定
>   `Oidc__Providers__<id>__AllowSuperAdminSignIn=true`，或先替這個帳號設好密碼。
> - 從 `preferred_username` claim 取得的位址（沒有 `email` claim 時）一律不算已驗證的 email。
>   `RequireEmailVerified` 為 `true` 的提供者不再讓這種登入對應到既有的本機帳號。
> - 下列設定原本能啟動主機，現在讓主機在啟動時失敗，訊息點名設定鍵（[第 4 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/04-configuration)）：
>   - 出貨設定裡的 `REPLACE_ME` 佔位值沒有換掉。
>   - `Struo:Cors:AllowedOrigins` 的項目不是明確的來源：萬用字元 `*`、帶路徑、連接埠是空的、
>     補零的，或寫出該協定的預設連接埠（`https://example.com:443`）。改成瀏覽器送出的 `Origin` 的
>     寫法。
>   - S3 的 `Endpoint` 不是 `http`/`https` 的絕對網址、前後有空白，或帶帳號密碼；`PresignTtlSeconds`
>     超出範圍。
>   - `Struo:Files:AllowedContentTypes` 的項目永遠對不到任何上傳：帶參數（`text/plain; charset=utf-8`）、
>     前後有空白，或是媒體範圍（`image/*`）。改成不帶參數的媒體類型。
>   - 啟用的 OIDC 提供者的 `AllowedTenantId` 是空白或佔位值，或 `AllowedEmailDomains` 裡有空白的項目。
>   - 儲存、圖片快取、紀錄檔、憑證的路徑寫成磁碟機相對路徑（`C:uploads`）。
> - 儲存、圖片快取、紀錄檔、憑證的相對路徑以內容根目錄（content root）為基準解析，不再以行程的
>   工作目錄為基準。從別的目錄啟動主機的部署，把這些路徑改成絕對路徑，或把既有的檔案搬到內容根目錄
>   底下。
> - Repeater 子型別的 `[CmsField]` 屬性宣告成不可為 null 的值型別（`int`、`bool`、`DateTime`、
>   `Guid`⋯⋯），主機在啟動時失敗，訊息點名那個屬性。改成可為 null 的型別（`int?`）；Repeater 存成
>   JSON，不需要 migration（[第 5 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/05-collections)）。
> - 建立項目時，`Required` 而且是不可為 null 的值型別的欄位，請求沒有送這個鍵就回 `400`。原本存下
>   型別的預設值（`0`、`false`）。由伺服器填的欄位與唯讀欄位不檢查。用戶端補上這個鍵
>   （[第 5 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/05-collections)）。
> - 篩選、排序或彙總用到多對一的外鍵欄位時，呼叫者需要目標集合的讀取權限，否則回 `403`。原本只看
>   外鍵所在集合的權限。替需要這種查詢的角色補上目標集合的讀取權限
>   （[第 17 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/17-roles-and-permissions)）。
> - 透過項目 API 寫入 `permission` 列時，`collection` 必須是已知的集合，否則回 `400`；名稱存成集合
>   宣告的大小寫。
> - 上傳的 `Content-Type` 解析不了時回 `400`；存下來的是不帶參數的媒體類型。下載時，存下來的類型
>   不是合法的媒體類型就以 `application/octet-stream` 送出（[第 15 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/15-files-and-media)）。
> - 一個 GraphQL 請求能帶的變數組數受 `GraphQl:MaxBatchSize` 限制（預設 50）。超過的請求被拒絕；
>   需要更大批次的 fork 調高這個鍵（[第 14 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/14-graphql)）。
> - 後台的 `Date` 介面存的是日曆上的那一天（`YYYY-MM-DDT00:00:00Z`），`Time` 介面存的是時鐘時間
>   （`1970-01-01THH:mm:00Z`），都跟編輯者的時區無關。原本存的值會隨編輯者的時區而不同。既有的值
>   不會被改寫；用這兩個介面的 fork 要自己判斷舊資料是否需要校正。
> - Docker 建置內容排除 `appsettings.Production.json` 與 SQLite 資料庫檔。把正式環境設定放在這個檔案
>   再建進映像的部署，改用環境變數或掛載的設定檔；啟動管理員的密碼用
>   `Auth__BootstrapAdmin__Password` 或秘密管理服務提供（[第 20 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/20-deployment)）。
> - 新增的 migration `AddFileStorageKeyIndex` 在 `files` 的 `storagekey` 欄位上建索引。資料表很大時，
>   建索引期間寫入可能被擋住；安排在離峰時間升級（[第 21 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/21-schema-and-upgrades)）。
> - migration 的每一道命令受 `Database:MigrationCommandTimeoutSeconds` 限制（預設 300 秒，`0` 表示
>   不限），而且優先於連線字串裡寫的命令逾時。需要跑更久的 migration，調高這個鍵。
> - 內建的紀錄檔在 `Struo:Logging:FileSizeLimitBytes`（預設 1 GiB）滿了之後換新檔，並只保留
>   `Struo:Logging:RetainedFileCountLimit` 個檔案（預設 31）。需要保留更多的部署調高這個鍵。
> - `ExternalLoginService` 的建構式需要 `SuperAdminGuard`；只收 `IExternalUserStore` 的建構式移除了。
>   自己建立這個服務的 fork 補上這個參數。

### 新增

- `Oidc:Providers:{id}:AllowSuperAdminSignIn`、`GraphQl:MaxBatchSize`、
  `Database:MigrationCommandTimeoutSeconds`、`Struo:Logging:FileSizeLimitBytes`、
  `Struo:Logging:RetainedFileCountLimit`（[第 4 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/04-configuration)）。
- 啟動時的警告：啟用的 OIDC 提供者不要求已驗證的 email、也沒有限制租戶或網域；Production 下
  `Redis:ConnectionString` 連到非本機的伺服器卻沒有 TLS；任何環境下 `Redis:ConnectionString` 寫成 URI 形式；`Password` 介面的欄位沒有
  標 `Hidden`。
- 後台的 `Password` 介面顯示遮罩的輸入框。
- 後台對不存在的網址顯示「找不到頁面」。

### 變更

- 速率限制在權限解析之前執行。
- `/health/ready` 的並行檢查共用同一次資料庫探測；卡住超過四倍逾時的探測會被放棄，下一次檢查重新
  開始。
- 移到垃圾桶時先執行軟刪除的 `UPDATE`，再讀 `Restrict` 的參照。purge 只讀需要的欄位，`IN` 清單以
  900 個為一批。
- 巢狀的一對多清單可以用可翻譯欄位排序；展開、排序與連結檢查都用集合宣告的主鍵。
- 後台的樹狀關聯選擇器會載入每一頁（上限 1,000 列），可以清除已選的值，已選項目的標籤以一次批次
  查詢取得。

### 修正

- 沒有版本欄位的軟刪除集合，更新不會寫到已經在垃圾桶裡的列；這種更新回「找不到」。在開啟
  `innodb_snapshot_isolation` 的 MariaDB 上，同一種競爭回可重試的 `409`。
- 兩個同時的首次外部登入不會因為其中一個建立帳號失敗而回錯誤；輸掉的那一個以贏的那一個建立的
  帳號登入。
- 並行的語言寫入在交易內先鎖住語言列，再檢查語言的不變條件。
- 檔案型別的 GraphQL 欄位以查詢的語系載入檔案，並帶出巢狀選取的欄位。
- 換掉品牌 Logo 的檔案之後，公開設定的快取會更新。
- 建立使用者時，email 或名稱超過宣告的長度回 `400`。
- 儲存鍵與副檔名不接受結尾的換行。內容不是 AVIF 卻宣稱是 `image/avif` 的上傳被拒絕。
- 後台的媒體庫用伺服器的集合名稱 `mediaFolder` 讀資料夾權限；沒有資料夾讀取權限的人看到的是不分
  資料夾的檔案清單。
- 後台表單的必填檢查略過使用者不能編輯的欄位，並檢查 Repeater 每一列的必填與長度上限。Repeater
  的列不送值為 null 的鍵。
- 後台：項目載入失敗時顯示錯誤與重試，不顯示空白表單；schema 載入失敗不再顯示成「找不到集合」；
  chunk 載入失敗在 `sessionStorage` 不能用時不會重新整理；登入後 session cookie 沒有被保留時顯示
  訊息；API 的基底網址只正規化一次，品牌 Logo 也經過它載入。
- 後台：在輸入框或富文字編輯器裡按 Ctrl/Cmd+B 不會開合側邊欄。
- 後台的無障礙：麵包屑是帶真正網址的連結；資料夾卡片以一個有名稱的按鈕開啟；上傳的檔案輸入框
  可以用鍵盤聚焦；版本歷史抽屜有說明，並標出選中的版本；密碼與檔案網址的標籤不再包住旁邊的按鈕。

## 0.39.0 — 2026-12-02

### 變更

- 手冊在複核找到與程式不符的地方改成與程式一致。行為沒有變。
  - [第 20 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/20-deployment#資料庫不可用時)：PostgreSQL 伺服器凍結時，使用
    池中連線的請求等待命令逾時加上連線逾時；連線字串帶 `GSS Encryption Mode=Disable` 或
    `SSL Mode=Disable` 時加一倍，其餘加兩倍。原本只寫了第一個鍵。伺服器開與不開 SSL 都量過；
    連線有沒有用 SSL 不影響倍數。
  - [第 20 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/20-deployment)：nginx 範本有四處設定 `X-Forwarded-Proto`，後台 nginx 直接面向
    用戶端時四處都要改成 `$scheme`。原本寫兩處。
  - [第 4 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/04-configuration)：出貨的 `appsettings.json` 有 `Query` 區段與 `MaxOffset`，
    `Struo:Files:AllowedContentTypes` 預填 18 種類型，程式的預設則是空的。資料庫停止回應時，
    請求等待的是 `Database:CommandTimeoutSeconds` 加上第 20 章的驅動程式餘裕，不是只有這個鍵。
  - [第 17 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/17-roles-and-permissions)：垃圾桶內項目的版本歷史另外需要 `canDelete`。
  - [第 19 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/19-admin-customization)：只有 `apiClient.ts` 讀取 `VITE_API_BASE_URL`。
  - [第 21 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/21-schema-and-upgrades)：出貨設定下 `migrate:status` 列出六支 migration；
    列入範例組件時才有 `CreateBlogSchema`。

## 0.38.0 — 2026-12-01

### 變更

- `POST /api/items/{collection}` 在交易內讀不回自己剛寫入的那一列時回 `500`，而且什麼都不存；原本
  回 `201`，內容是從請求組出來的值。內建的路徑不會走到這裡，會把交到手上的那一列刪掉的寫入攔截器
  才會。攔截器在交易內把這一列移到垃圾桶時，仍然讀得回來，回應就是存進去的那一列。
- 手冊為了好讀而全面改寫：25 章與兩份 README、兩種語言都改用較短的小節、清單與表格。描述的行為
  沒有變。

## 0.37.0 — 2026-12-01

### 變更

- 回報資料庫或搜尋提供者不可用的 `503`，它的請求紀錄那一行是 Warning。原本是 Error，跟失敗本身寫
  的那筆 Warning 並列。只看 Error 等級的告警不會再算到這些；`/health/ready` 的 `503` 與其他
  `5xx` 仍然是 Error（[第 20 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/20-deployment#資料庫不可用時)）。
- `/graphql` 對沒有任何 GraphQL 處理器接的請求回 `404`，內容是 `errors` 形狀的一則 `NOT_FOUND`
  錯誤：GraphQL 伺服器不讀的媒體類型（例如 `text/plain`）的 `POST`、沒有 `query` 的 `GET`、
  schema 沒有開放時的 schema 路由。原本這個 `404` 沒有 body
  （[第 14 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/14-graphql#錯誤形狀)）。
- `POST /api/items/{collection}` 對沒有欄位的屬性（`[SugarColumn(IsIgnore = true)]`）回的是屬性自己
  的值，跟讀取與更新一樣。原本回的是送進來的值，而那個值並沒有存下來
  （[第 5 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/05-collections)）。
- 上傳時 `folderId` 是全為零的 GUID，檔案會落在根目錄，跟不帶 `folderId` 的上傳一樣。原本回 `400`
  與 `Folder '{id}' does not exist.`。`mediaFolder` 的讀取授權仍然先檢查
  （[第 15 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/15-files-and-media)）。
- 後台的項目表單在開不了表單時顯示的頁面（找不到集合、找不到項目、網址裡的 id 不是這個集合能有的
  id、沒有建立權限）都有頁面標題。id 不合法的那一頁把伺服器的句子收進折疊的「詳細資訊」；原本直接
  印在頁面自己的句子下面。
- 繁體中文介面一律以「您」稱呼使用者，括號一律用全形。
- 在後台，能在某個集合建立項目、卻讀不到這個集合的人，存檔後留在表單：表單會清空，並顯示項目已
  建立的訊息。原本存檔後會被帶到清單，而清單告訴他沒有存取權。
- 在項目表單上按下衝突通知的「重新載入最新版本」之後，會顯示已載入最新版本的訊息。

### 修正

- `POST /api/items/{collection}` 回的是資料庫存下來的那一列，`IItemUseCases.CreateAsync` 的回傳值
  也是。原本回應裡 `createdAt` 的小數位數比 SQLite 以外的資料庫存得下的多，所以跟下一次讀到的不
  一樣（在 PostgreSQL 17、MySQL 8.4、MariaDB 11.8 與 SQL Server 2025 上量到的）。
- 後台遇到資料庫或搜尋索引沒辦法處理的請求時，顯示介面語言的句子，並帶上 `Retry-After` 給的等待
  秒數。原本清單、存檔與媒體庫顯示伺服器的英文句，登入頁只顯示一般的失敗訊息、焦點留在頁面的
  body；登入失敗後焦點會落在訊息上（在 Chromium、Firefox 與 WebKit 上，讓資料庫連不上之後量到的）。
- JSON 欄位的文字無法解析時，顯示介面語言的句子並點名欄位。原本顯示瀏覽器剖析器的英文訊息。
- 麵包屑與通知區域給輔助技術的名稱使用介面語言。原本叫「breadcrumb」與「Notifications」。
- 媒體庫已經顯示檔案時重新整理，會顯示載入狀態。原本只設了 `aria-busy`，畫面上看不到任何指示。
- 在角色的表單上，權限重讀失敗時會丟掉尚未儲存的勾選，表單的「儲存」不會送出權限。原本表格從畫面
  上消失、勾選卻還留著，按「儲存」會把它們送出去（在 Chromium 上量到的）。失敗的句子會取得焦點，
  並附上「重試」按鈕。
- 在媒體檔案對話框，「重新載入最新版本」執行期間焦點留在衝突通知上，失敗時移到錯誤訊息；存檔遇到
  衝突時，通知一出現就取得焦點。原本這幾種情形焦點都落在頁面的 body（在 Chromium 上量到的）。

## 0.36.0 — 2026-11-30

### 修正

- 在 MySQL 與 MariaDB 上，交易外的寫入執行到一半、伺服器結束了工作階段之後，同一個非同步流程的
  `ISqlSugarClient` 仍然可以用。原本連線會停在 Broken，這個流程之後的每個命令都失敗，訊息是
  `Cannot Open when State is Broken`（在 MySQL 8.4 與 MariaDB 11.8 上量到的）。每個請求有自己的
  流程，所以下一個請求不受影響；受影響的是一個流程跑很多命令的工作，例如 fork 自己的背景工作。
- 在項目表單上，按下衝突通知（儲存衝突、權限衝突、被拒絕的還原）的「重新載入最新版本」之後，鍵盤
  焦點會移到頁面標題。原本按鈕隨通知一起消失，焦點落到頁面的 body（在 Chromium、Firefox 與 WebKit
  上量到的）。

## 0.35.0 — 2026-11-30

> [!CAUTION]
> **破壞性變更**
>
> - `[CmsField]` 掛在不是 public 的屬性上（private、protected、internal，或明確實作介面的屬性），
>   或掛在 static 屬性上，主機在啟動時失敗，丟出 `MetadataException`，訊息點名那個屬性。集合類別、
>   翻譯類別、Repeater 的子型別，以及它們的基底類別都檢查。非 public 的屬性原本不會被讀到，欄位
>   無聲地不存在；static 屬性原本在建立項目時丟例外。這兩項是在 SQLite 上、HTTP 層之下量到的。
>   改成 public 的 instance 屬性，或拿掉 `[CmsField]`（[第 5 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/05-collections)）。
> - fork 自己以 `ValidateOnStart()` 註冊的設定驗證，在啟動時的 migration 之前執行。會讀資料庫的
>   驗證器要改成不依賴已經 migrate 過的資料表。
> - 後台的 `DataTablePagination` 元件，`ready` 是必填的 prop。自己的畫面用到這個元件的 fork 要傳
>   `:ready`：總筆數已知時是 `true`，還沒拿到第一次的總筆數時是 `false`。沒傳的話，`pnpm build`
>   的型別檢查會失敗。
> - 自己加了介面語言目錄的 fork，要在那份目錄補上 `core` 命名空間（核心集合、欄位、關聯、選項與群組
>   的標籤），鍵結構照 `en.ts`。沒補的話，`pnpm build` 的型別檢查與鍵集合對稱的測試都會失敗
>   （[第 19 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/19-admin-customization#ui-語言)）。
> - 覆寫基底類別的屬性時，基底的宣告帶 `[SugarColumn]`、覆寫沒有重複標，主機在啟動時失敗，丟出
>   `MetadataException`，訊息點名覆寫與帶著標記的那個基底宣告。集合類別、翻譯類別與多對多的
>   junction 型別都檢查。ORM 只讀覆寫自己的 `[SugarColumn]`，原本兩邊對欄位的認定因此不同：基底標
>   `IsNullable = true` 時欄位其實是 `NOT NULL`，送 `null` 的建立在資料庫失敗；基底標
>   `IsIgnore = true` 時 ORM 有建欄位，API 卻當它沒有欄位。在覆寫上重複標 `[SugarColumn(...)]`。
>   用 `new` 重新宣告的屬性不算覆寫（[第 5 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/05-collections)）。
> - 基底類別上帶 `[CmsField]` 的屬性，被衍生類別覆寫而沒有重複標 `[CmsField]`，或被沒有
>   `[CmsField]` 的 `new` 成員遮住，主機在啟動時失敗。`[CmsField]` 不會繼承，原本這個欄位無聲地不
>   存在，送來的值被忽略。在覆寫或 `new` 成員上重複標 `[CmsField(...)]`；不想要這個欄位的集合，
>   不要繼承宣告它的基底類別（[第 5 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/05-collections)）。
> - 可寫的 `[CmsField]`（沒有標 `ReadOnly = true`）寫入時綁不到值，主機在啟動時失敗。集合類別的
>   欄位要有 public 的 setter（`set` 或 `init`），或帶 `[JsonInclude]` 的非 public setter；
>   Repeater 子型別的欄位要有 public 的 setter，或由該型別唯一的 public 建構式裡同名、同型別的參數
>   設值；翻譯類別的欄位要有 setter。原本這種欄位照樣列為可寫，送來的值卻沒有存進去；翻譯類別沒有
>   setter 的欄位則在寫入時丟例外。加上 public 的 setter；不是翻譯類別的欄位，也可以在伺服器自己算出
>   這個值時標 `[CmsField(ReadOnly = true)]`（[第 5 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/05-collections)）。
> - 基底類別上帶 `[CmsRelation]` 的 navigation 屬性，被衍生類別覆寫而沒有重複標 `[CmsRelation]`，
>   或被沒有 `[CmsRelation]` 的 `new` 成員遮住，主機在啟動時失敗。`[CmsRelation]` 不會繼承，原本這個
>   關聯無聲地不存在：schema 沒有它，寫入不會建立連結，讀取時指名它會出錯（在 SQLite 上、HTTP 層之下
>   量到的）。在覆寫或 `new` 成員上重複標 `[CmsRelation(...)]`、`[Navigate(...)]` 與
>   `[SugarColumn(IsIgnore = true)]`；不想要這個關聯的集合，不要繼承宣告它的基底類別
>   （[第 8 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/08-relations)）。
> - 翻譯類別的欄位標 `[CmsField(ReadOnly = true)]`，主機在啟動時失敗。原本 `translations` 的 payload
>   在建立與更新時照樣把值寫進去，只有 GraphQL 的 input 型別不含它（在 SQLite 上、HTTP 層之下
>   量到的）。拿掉 `ReadOnly = true`；值由伺服器程式掌管時，把屬性宣告在上層 entity
>   （[第 7 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/07-i18n)）。
> - 建立時，集合類別的 `ReadOnly` 欄位存的是類別給這個屬性的值：
>   `public string Source { get; set; } = "import";` 存的是 `import`。原本只要型別可以是 `null`，
>   值就被換成 `null`，不可為 `null` 的 `string` 欄位因此在資料庫建立失敗（在 SQLite 上、HTTP 層
>   之下量到的）。寫入攔截器設定的值照樣生效。攔截器若以「是不是 `null`」判斷要不要填這種欄位，看到的
>   會是初始值：改成判斷那個初始值，或拿掉屬性的初始值（[第 6 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/06-field-types)）。
> - 帶 `[CmsField(ReadOnly = true)]`、同時又是多對一關聯外鍵的屬性，更新與還原都不會改到它，GraphQL
>   的建立與更新 input 也不列這個鍵。原本更新時 body 送這個鍵，可為 `null` 的外鍵被清成 `NULL`，
>   不可為 `null` 的被寫成送來的值；還原到舊版本時，可為 `null` 的外鍵也被清成 `NULL`（在 SQLite 上、
>   HTTP 層之下量到的）。要讓用戶端設定這個外鍵，拿掉 `ReadOnly = true`；值由伺服器掌管時，在寫入
>   攔截器裡設定（[第 6 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/06-field-types)）。拿稽核欄位（例如 `CreatedBy`）當多對一外鍵的關聯
>   也一樣：原本更新與還原都把它清成 `NULL`。這兩種關聯在 schema 裡回報為不可編輯，後台的關聯選擇器
>   因此停用（[第 8 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/08-relations)）。
> - Repeater 子欄位標了 `[CmsField(ReadOnly = true)]`，請求卻仍寫得進去時（有 public 的 `set` 或
>   `init`、有對應的建構式參數，或帶 `[JsonInclude]`），主機在啟動時失敗。原本 REST 的建立與更新照樣
>   把送來的值存進去，GraphQL 的項目輸入卻不列這個子欄位（在 SQLite 上、HTTP 層之下量到的）。拿掉
>   `ReadOnly = true`；值由型別自己算出時，把屬性改成只有 getter（[第 6 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/06-field-types)）。
> - junction 集合的鍵是 `ReadOnly`、稽核欄位或軟刪除欄位時，主機在啟動時失敗。原本只要 junction 上有
>   多對一關聯以這個鍵為外鍵，就能通過啟動檢查，但請求的 body 永遠設定不了它。兩個鍵都要用 body 設定
>   得了的屬性，並宣告成可寫入的 `[CmsField]`（[第 8 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/08-relations)）。
> - 在可軟刪除類別的 `DeletedAt` 或 `DeletedBy` 上掛 `[CmsField]`，主機在啟動時失敗：這兩個欄位由刪除
>   與復原的操作掌管。拿掉 `[CmsField]`（[第 9 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/09-revisions-and-trash)）。
> - 建立或更新時指名一個連結，需要連結所指集合的讀取授權：多對多關聯（包含空的 `[]`）、多對一的外鍵
>   （包含 `null`）、junction 列的任一個鍵、`File`／`Image`／`Files` 欄位（`translations` 裡的
>   也算），以及上傳時的 `folderId`。沒有授權的寫入回 `403` 與 `Read not permitted on '{target}'.`，
>   而且在看任何 id 之前就拒絕。原本連結的寫入只看寫入授權，呼叫端因此可以連結、也可以解除自己讀不到
>   的集合裡的列。更新時，檔案欄位、junction 的鍵，以及同時是宣告欄位且不是 `Hidden` 的外鍵，送來的
>   值跟已存的一樣就放行；伺服器不會寫入的鍵（`ReadOnly` 或系統欄位、軟刪除欄位）不檢查。還原會略過
>   呼叫端寫不了的連結、其餘照常套用，後台的確認對話框會列出被略過的欄位。會寫這類連結的角色要補上
>   目標的讀取授權；替使用者指派角色需要 `role` 的讀取
>   （[第 8 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/08-relations#連結的寫入要求)）。
> - 多對一的外鍵、junction 的鍵、檔案 id 指向不存在的列或垃圾桶裡的列，回 `400` `BAD_USER_INPUT`：
>   `The id in '{key}' does not exist in '{target}'.`。原本這種 id 照樣存進去。更新時只檢查已存的值裡
>   沒有的 id，還原不檢查。GUID 鍵裡全為零的 GUID、字串鍵裡的空字串，以及不可為 `null` 的數字鍵
>   裡的 `0` 表示「沒有連結」，不檢查。會先寫 id、之後才建立那一列的用戶端，要改成先建立那一列
>   （[第 8 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/08-relations#連結的寫入要求)）。
> - `GET /api/items/{collection}/{id}/revisions/{n}` 與 GraphQL 的版本查詢，露出的連結不會比項目讀取給
>   這個呼叫端的多：呼叫端讀不到目標時，多對多關聯與不是宣告欄位的多對一外鍵不在回應裡；讀不到
>   junction 集合時，帶 payload 的關聯縮成純 id。原本快照整份回傳。會檢視版本紀錄的角色要補上目標的
>   讀取授權（[第 9 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/09-revisions-and-trash)）。
> - 欄位標了 `[CmsField(Hidden = true)]` 的外鍵，讀取端不能用名稱指到它：`filter`、`sort`、`fields`、
>   `facets`、`aggregate` 回 `400` `Unknown field '{key}' on collection '{collection}'.`，GraphQL 的
>   建立、更新與篩選輸入也不列它。原本這些地方都接受它，跟不是外鍵的隱藏欄位不一樣（在 SQLite 上、經
>   HTTP 管線量到的）。唯一的 GraphQL 輸入就是這種鍵的集合，主機會啟動失敗。改成經關聯查詢
>   （`filter[relation.field]`、`facets=relation`），或拿掉 `Hidden = true`
>   （[第 6 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/06-field-types)）。
> - 一對多關聯的子項外鍵欄位標了 `Hidden = true`，而子集合沒有在這個鍵上宣告指回父集合的多對一關聯時，
>   主機在啟動時失敗：後台的關聯清單沒辦法用隱藏的鍵篩選。在子集合宣告那個關聯，或拿掉
>   `Hidden = true`（[第 8 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/08-relations)）。
> - junction 集合的鍵欄位標了 `Hidden = true` 時，主機在啟動時失敗。原本 GraphQL 的輸入不列這種鍵，
>   經 GraphQL 建立的列存進空的鍵（在 SQLite 上量到的）。拿掉鍵上的 `Hidden = true`；要讓 junction 不
>   出現在側邊欄，用集合層的 `Hidden`（[第 8 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/08-relations)）。
> - `File` 或 `Image` 欄位同時又是關聯的鍵時，主機在啟動時失敗，丟出 `MetadataException`，訊息點名
>   那個關聯與鍵。原本關聯的名稱等於欄位名去掉 `Id` 時，主機就已經因為 GraphQL 函式庫的
>   `The following field ... is declared multiple times` 而停下；關聯用別的名稱、或欄位標了
>   `Hidden = true` 時，主機起得來（在 SQLite 上量到的）。拿掉關聯（這種欄位本身就會解析成檔案），
>   或把鍵改成非檔案的介面（[第 8 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/08-relations)）。
> - `api/items/{collection}` 的 `POST`、`PUT`、`restore` 與 `revert`，回應只有在呼叫端讀得到這個集合時
>   才帶項目內容。只有寫入授權（復原是刪除授權）、沒有讀取授權的呼叫端拿到 `{ id, version }`，集合沒有
>   `version` 時只有 `{ id }`；狀態碼與 `Location` 標頭不變。這些寫入先前一律回項目自己的欄位，body 是
>   空物件的更新也一樣，所以光有寫入授權就讀得到集合裡的任何一筆。GraphQL 的 `create<X>`、
>   `update<X>`、`restore<X>` 與 `revert<X>` 對這種呼叫端回 `id` 與 `version`，其他欄位一律是
>   `null`，不帶 `errors`；先前會回項目的純量欄位。從寫入回應讀欄位的用戶端需要讀取授權
>   （[第 13 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/13-rest-endpoints)、[第 14 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/14-graphql)）。
> - 資料庫沒辦法處理的請求回 `503`，代碼 `DATABASE_UNAVAILABLE`，訊息
>   `The database is temporarily unavailable.`，並帶 `Retry-After` 標頭；REST 與 `/graphql` 都一樣。
>   這些請求原本回 `500` 與 `INTERNAL_SERVER_ERROR`。涵蓋的情形是開不了連線、命令執行到一半連線
>   斷掉，以及驅動程式標成暫時性的錯誤（在 PostgreSQL 上包含命令逾時）。在 MySQL、MariaDB 與
>   SQL Server 上，撞到命令逾時的命令仍然回 `500`。只計算 `500` 的告警不會再看到其餘這些，`503`
>   也要算進去。遇到 `503` 會重試的用戶端要等 `Retry-After`；回 `503` 的寫入可能
>   已經生效（[第 12 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/12-rest-conventions)、[第 20 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/20-deployment#資料庫不可用時)）。
> - `StruoExceptionHandler` 的建構式多收一個 `IOptions<DatabaseOptions>`。自己建構這個 handler 的
>   fork 要傳進去；容器的註冊不用改。

### 新增

- `CollectionMetadata.ServerOwnedKeyNames()`：請求的 body 永遠設定不了的名稱，也就是系統欄位與
  `ReadOnly` 欄位，以及可軟刪除集合的 `deletedAt` 與 `deletedBy`。
- `IM2MDescriptorSource.JunctionKeyLinks(junctionCollection)` 與 record `JunctionKeyLink`：junction
  集合的兩個鍵，以及各自所指的集合。介面成員有預設實作，回傳空清單。
- `RelationTargetReadGuard`（`Require`、`ReadDenied`）：連結寫入要通過的讀取檢查
  （[第 8 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/08-relations#連結的寫入要求)），以及常數 `FileCollection.FolderName`。
- `CollectionMetadata.OffersForeignKey(relation)`：讀取端能不能用名稱指到多對一關聯的外鍵；有
  `Hidden = true` 的欄位用這個名稱時不能。
- `WriteResponse.ForCaller`（`Struo.Application.Query`）把項目寫入的結果，對讀不到這個集合的呼叫端
  縮成 id 與 version；`WriteResponse.Identity` 是縮減後的形式本身。fork 自己的控制器若回傳
  `IItemUseCases` 寫入的結果，要經過 `ForCaller`。
- `Database:CommandTimeoutSeconds`（預設 `300`，範圍 1 到 86400）是一個資料庫命令最多能跑多久；
  `Database:UnavailableRetryAfterSeconds`（預設 `5`，範圍 1 到 3600）是 `503`
  `DATABASE_UNAVAILABLE` 回應的 `Retry-After`。設在範圍外會讓啟動失敗
  （[第 4 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/04-configuration)）。
- `DatabaseUnavailableException`、`DatabaseUnavailable.IsMatch(exception)`、
  `ErrorCodes.DatabaseUnavailable`、`DomainErrorMap.DatabaseUnavailableMessage` 與
  `DomainErrorMap.IsDatabaseUnavailable(exception)`。

### 變更

- `/graphql` 的請求在進到 GraphQL 伺服器之前、伺服器自己出錯時（例如認證階段查不到憑證儲存），回
  HTTP `500` 與 GraphQL 的 `errors` 形狀，代碼是 `INTERNAL_SERVER_ERROR`，訊息是遮罩過的那一句；
  原本回的是 REST 的錯誤信封。狀態、代碼、訊息與 error 等級的記錄都不變
  （[第 14 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/14-graphql#錯誤形狀)）。
- 表單裡的關聯清單在第一次拿到總筆數之前不顯示筆數範圍；上層項目換了之後，清單先清空再重新載入。
- 後台介面語言是 `zh-TW` 時，七個核心集合（`file`、`language`、`mediaFolder`、`permission`、
  `role`、`user`、`userRole`）的名稱、欄位與關聯的標籤、`file.status` 的選項與 `System` 群組名稱
  顯示中文，每個集合的四個稽核欄位也是；原本這些一律顯示伺服器送來的英文。fork 改過的標籤與 fork
  自己集合的其他標籤，照伺服器送來的文字顯示。API 的回應不變
  （[第 19 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/19-admin-customization#ui-語言)）。
- 項目表單遇到登入者讀不到目標的關聯或檔案欄位，顯示停用的輸入框與一句說明，存檔時不送出這個欄位。
- 集合的同一個 GraphQL 型別裡，欄位名稱宣告了兩次時，主機在啟動時失敗，丟出 `MetadataException`，
  訊息點名集合、型別、欄位名稱與兩個宣告。原本主機是因為 GraphQL 函式庫的
  `The following field ... is declared multiple times` 而停下（[第 14 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/14-graphql)）。
- 後台的一對多關聯清單，在子集合宣告了指回父集合的多對一關聯時透過它篩選，沒有就依子項的外鍵篩選。

### 修正

- 可軟刪除集合的 `deletedAt` 與 `deletedBy` 不會由請求的 body 設定。原本集合若宣告了以 `DeletedBy`
  為外鍵的多對一關聯，建立或更新時送來的值會被存進去（在 SQLite 上、經 HTTP 管線量到的）。這種關聯
  在 schema 裡回報為不可編輯，GraphQL 的 input 也不列這個鍵
  （[第 9 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/09-revisions-and-trash)）。
- 多對一的外鍵同時帶可寫、且沒有標 `Hidden = true` 的 `[CmsField]` 時，GraphQL 的建立、更新與篩選
  輸入只列這個鍵一次，型別照欄位的宣告。原本這個鍵被宣告兩次，主機啟動失敗，錯誤是
  `The following field ... is declared multiple times`；量到的鍵型別是 `Guid?`、`int?`、`long?` 與
  `string?`（[第 8 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/08-relations)）。
- `Database:MigrateOnStartup` 為 `true`、而以 `ValidateOnStart` 綁定的設定有無效值時，主機在
  連資料庫之前就啟動失敗，不套用任何 migration。先前是先套用 migration，主機才因為那個設定值
  啟動失敗；量到的鍵是 `RateLimiting:Login:PermitLimit`、
  `RateLimiting:LoginConcurrency:PermitLimit`、`Query:MaxLimit` 與 `Api:MaxJsonBodyBytes`
  （[第 4 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/04-configuration)）。
- 用 cookie 認證、少了 `X-Struo-CSRF` 標頭的 `POST /graphql`，回的是 GraphQL 的 `errors` 形狀：
  `{"errors":[{"message":…,"extensions":{"code":"FORBIDDEN","traceId":…}}]}`。先前回的是 REST 的
  錯誤信封。狀態 `403`、代碼與訊息都不變（[第 14 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/14-graphql#錯誤形狀)）。
- 角色表單上停用的「刪除」按鈕，停用的理由顯示成頁面上的一則說明，按鈕以 `aria-describedby` 指向
  它。先前理由只放在按鈕的 `title`，而停用的按鈕不接收滑鼠事件，所以看不到。
- 儲存權限時，別人已經改過這個角色（`409`）：表單沒有未儲存的編輯時，表單換成最新的內容，並顯示
  一則講權限的提示，權限儲存成功或重新載入後提示就消失。先前顯示的是「此項目已被他人變更」，權限
  儲存成功之後還留著。表單有未儲存的編輯時，維持項目的衝突提示。
- 儲存遇到衝突時，衝突提示會取得鍵盤焦點（項目表單、權限、還原、媒體檔案對話框）。先前在項目表單
  與媒體檔案對話框，焦點落在頁面本體。
- 網址裡的項目 id 不是合法的 id 時，表單頁顯示一句說明、伺服器回的訊息與返回列表的按鈕。先前顯示
  「編輯」的表頭與伺服器的英文句子。找不到集合、找不到項目的頁面也各有一個返回的按鈕。
- 使用者表單的權杖區塊與它的訊息一律稱「API 存取權杖」（英文介面是 `API access token`），和密碼
  區塊一致（[第 16 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/16-authentication)）。
- 媒體庫載入時，結果區標示 `aria-busy`，第一次載入顯示載入中的文字。
- 媒體縮圖旁邊已經有檔名時，圖片的替代文字留空，不重複檔名。
- 繁體中文介面的句子一律用全形標點，共 40 個字串。
- 還原因為項目已經被別人改過而被拒絕（`VERSION_CONFLICT`）時，鍵盤焦點留在表單顯示的那則通知上。
  原本焦點先到了通知，等確認對話框與修訂抽屜關完之後卻落到頁面的 body（在 Chromium、Firefox 與
  WebKit 上量到的）。

## 0.34.0 — 2026-11-25

> [!CAUTION]
> **破壞性變更**
>
> - 下列關聯宣告原本都能啟動主機，之後才失敗、被忽略，或寫壞資料；掃描器改成讓主機在啟動時失敗，丟出
>   `MetadataException`，訊息點名關聯與該怎麼宣告。每一項都是在 SQLite 上、HTTP 層之下量到的，沒有觀察
>   HTTP 的回應（[第 8 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/08-relations)）：
>   - `[CmsRelation]` 掛在沒有 `[Navigate]` 的屬性上，或掛在 static、非 public 的屬性上：這個關聯沒有
>     被提供，用它的名稱展開或篩選會回「Unknown relation」。補上 `[Navigate]`、改成 public 的 instance
>     屬性，或拿掉 `[CmsRelation]`。
>   - `[Navigate]` 裡的鍵對到帶 `[SugarColumn(IsIgnore = true)]` 的屬性：展開讀回 `null` 或空的，
>     篩選、寫入連結與 purge 以「no such column」失敗。改指到有自己欄位的屬性。
>   - 一對多的子端鍵和屬性只有大小寫不同。這種寫法原本能用；鍵名在每個位置都分大小寫。照屬性的拼法
>     寫鍵名，用 `nameof`。
>   - 多對多的父端鍵與目標端鍵是 junction 上的同一個屬性：連結存進去的 id 是錯的，展開是空的，purge
>     擁有者之後 junction 列還留著。junction 每一端各用一個鍵屬性。
>   - `SortField` 寫在不是多對多的關聯上（沒有作用），或對不到 junction 型別上的屬性、只有大小寫不同、
>     指到帶 `IsIgnore` 的屬性（連結的順序被忽略）。拿掉它，或改指到 junction 上有欄位的屬性。
>   - `SortField` 指到 junction 的鍵或主鍵：鍵是整數時，順序編號覆寫了鍵，連結指到別的列，也不會隨
>     擁有者一起移除；鍵是 `Guid` 時，每次寫入連結都丟出例外。給 junction 一個專門放順序的屬性。
>   - `SortField` 指到沒有 setter 的屬性，或型別不是 `short`、`ushort`、`int`、`uint`、`long`、
>     `ulong`、`float`、`double`、`decimal`、`string` 的屬性：`DateTime`、`Guid`、列舉、`char` 與沒有
>     setter 的屬性在第一次寫入連結時失敗；`bool` 會遺失順序；`byte` 與 `sbyte` 在超過 256 與 128 個
>     連結時溢位。給這個屬性一個 setter，型別改成上面列的其中一種。
>   - 一對多或多對多的關聯上寫 `OnDelete = Cascade` 或 `SetNull`：沒有作用。拿掉它。
>   - 關聯的屬性型別是一個只和某個集合同名的類別，而鍵的型別不是那個集合主鍵的型別，或者（一對多）
>     那個集合的類別沒有宣告子端鍵：展開、排序、寫入連結與 purge 丟出例外，或篩選沒有符合的列。鍵的
>     型別和集合主鍵相同時，不論同名的那個類別宣告了什麼，宣告都通過。

### 變更

- `/graphql` 的請求 body 讀取失敗，而伺服器給的不是用戶端錯誤的狀態、也不是取消時，回 `500`，形狀是
  GraphQL 的 `errors`，代碼是 `INTERNAL_SERVER_ERROR`，訊息是遮罩過的那一句。先前回的是 REST 信封的
  `500`（[第 14 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/14-graphql#錯誤形狀)）。

## 0.33.0 — 2026-11-24

> [!CAUTION]
> **破壞性變更**
>
> - 下列三種宣告原本都能啟動主機、之後才出問題；掃描器改成讓主機在啟動時失敗，丟出
>   `MetadataException`，訊息點名類別或關聯，以及該怎麼宣告。每一項都是在 SQLite 上、HTTP 層之下
>   量到的，沒有觀察 HTTP 的回應（[第 5 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/05-collections)、[第 8 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/08-relations)）：
>   - 集合沒有剛好一個標了 `[SugarColumn(IsPrimaryKey = true)]` 的屬性。沒有標記的屬性、也沒有 `Id`
>     時，建立、讀取、更新項目都丟出 `NullReferenceException`。`Id` 沒有標記（包含覆寫一個有標記的
>     `Id` 卻沒帶 attribute），或標了兩個屬性時，項目建得起來，之後以 id 讀取、更新、刪除全部丟出
>     例外。剛好標一個屬性。
>   - 多對多在 `[Navigate]` 裡的父端鍵或目標端鍵和 junction 型別上的屬性只有大小寫不同，或者
>     junction 不是集合而鍵名對不到它的任何屬性：透過這個關聯寫入連結時丟出例外。照屬性的拼法寫
>     鍵名，用 `nameof`。
>   - 多對一或一對一在 `[Navigate]` 裡的外鍵和屬性只有大小寫不同：讀取、寫入、篩選都正常，在
>     `SetNull` 下 purge 目標時丟出 `InvalidOperationException`。照屬性的拼法寫鍵名。

### 修正

- `GET /graphql` 的查詢參數 `variables` 或 `extensions` 不是 JSON，或是伺服器不收的 JSON 種類時，回
  `400` 與 `BAD_USER_INPUT`，不寫 error 等級的記錄。先前值不是 JSON 時回 `400` 與
  `INTERNAL_SERVER_ERROR`；值是字串、數字或布林時回 `500`（`Accept: application/json` 時是 `200`）、
  沒有代碼；兩種都寫了 error 等級的記錄。`variables` 是陣列而元素不是物件或 `null` 時同樣被拒絕；
  先前查詢有用到變數時回 `INTERNAL_SERVER_ERROR`，沒用到變數時照常執行
  （[第 14 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/14-graphql#錯誤形狀)）。
- `POST /graphql` 的 body 宣告了長度而伺服器讀不出來時，和沒有宣告長度的 body 一樣回
  `BAD_USER_INPUT` 與訊息 `The request body could not be read.`：用戶端送到一半停住、讀取逾時是
  `408`。先前回 `400` 與 `INTERNAL_SERVER_ERROR`，並寫 error 等級的記錄
  （[第 14 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/14-graphql#錯誤形狀)）。
- 送到 `/graphql` 的 `multipart/form-data` 請求回 `415` 與 `BAD_USER_INPUT`，訊息指向上傳端點。
  先前沒帶 `GraphQL-Preflight` 標頭時回 `400` 與 GraphQL 伺服器自己的代碼 `HC0077`；帶了標頭時，
  沒有 boundary 或 body 被截斷的請求回 `400` 與 `INTERNAL_SERVER_ERROR`，格式正確的請求回 `500`
  （[第 14 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/14-graphql#錯誤形狀)）。
- REST 的請求 body 伺服器讀不出來時，讀取逾時回 `408`，body 送來就是壞的（例如 chunk 大小寫錯）回
  `400`，代碼是 `BAD_USER_INPUT`，訊息是 `The request body could not be read.`，並寫一筆 warning
  等級的記錄。先前兩種都回 `500` 並寫 error 等級的記錄
  （[第 12 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/12-rest-conventions#json-body-大小)）。

## 0.32.0 — 2026-11-24

> [!CAUTION]
> **破壞性變更**
>
> - 當明寫的 `ColumnDataType` 把 `decimal` 放在二進位浮點型別上、放在沒寫精度的 `decimal`、
>   `numeric`、`dec` 或 `fixed` 上，或把 `bool` 放在字串型別上，掃描器就讓主機在啟動時失敗，丟出
>   `MetadataException`，訊息點名「類別.屬性」、屬性型別與寫的型別；這些組合原本都能啟動主機，之後
>   才回傳被捨入的值或讀取失敗
>   （表格在 [第 6 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/06-field-types#與屬性型別衝突的欄位型別)）：
>   - `decimal` 或 `decimal?` 配 `real`、`float`、`float4`、`float8`、`double` 或 `double precision`，
>     不論有沒有 `float(53)` 這種長度或精度。欄位會把值捨入。在 PostgreSQL 17、SQL Server 2022、
>     MySQL 8.4 與 MariaDB 11.8 上量到：單精度型別（PostgreSQL 與 SQL Server 的 `real`，MySQL 與
>     MariaDB 的 `float`）把 12345.6789 讀成 12345.68 或 12345.7，雙精度型別把
>     12345678901234.5678 讀成 12345678901234.6，欄位上的篩選筆數、facet 分組與加總也都是錯的。
>     `real`、`float`、`double` 後面接 `unsigned` 或 `zerofill` 同樣被擋：在 MySQL 與 MariaDB 上，
>     `float unsigned`、`float zerofill`、`double unsigned` 與 `real unsigned` 讀回同樣被捨入的值。
>     改用 `decimal(18,4)` 或其他寫明小數位數的 decimal 型別，或拿掉
>     `ColumnDataType`；欄位型別有變時，已存在的表需要 migration。
>   - `decimal` 或 `decimal?` 配沒寫精度與小數位數的 `decimal`、`numeric`、`dec` 或 `fixed`，後面接
>     `unsigned` 或 `zerofill` 也一樣。欄位的小數位數是 0：MySQL 與 MariaDB 建出 `decimal(10,0)`，
>     SQL Server 的 `numeric` 與 `dec` 建出小數位數為 0 的型別，所以 12345.6789 讀回 12346。寫了
>     精度的名稱，例如 `decimal(18,4)`，照常通過。寫明精度與小數位數，或拿掉 `ColumnDataType`；
>     欄位型別有變時，已存在的表需要 migration。
>   - `bool` 或 `bool?` 配 `varchar`、`nvarchar`、`char`、`nchar`、`character`、`character varying`、
>     `bpchar`、`text`、`ntext`、`tinytext`、`mediumtext` 或 `longtext`。值存成 `0` 或 `1`（PostgreSQL
>     存成 `false` 或 `true`）；資料庫肯收這個寫入時，讀取該列與對欄位做 facet 隨後失敗，在
>     SQLite、PostgreSQL、SQL Server、MySQL 與 MariaDB 都一樣，在 PostgreSQL 上篩選也失敗。改用
>     `boolean`（PostgreSQL、MySQL、MariaDB）或 `bit`（SQL Server），或拿掉 `ColumnDataType`；欄位
>     型別有變時，已存在的表需要 migration。
>   - 其他組合照常通過，包含 `decimal` 配 `decimal(18,4)` 與 `numeric(18,4)`；`bool` 配 `bit`、
>     `boolean`、`tinyint` 與整數型別；`float4[]`、`text[]` 這類陣列型別；以及 `double` 或 `float`
>     屬性配浮點欄位。
> - 當屬性帶 `[SugarColumn(IsIgnore = true)]`，又在 `[CmsField]` 上設 `Searchable = true` 或
>   `Sortable = true`，掃描器就讓主機在啟動時失敗，丟出 `MetadataException`，訊息點名「類別.屬性」。
>   這種屬性沒有欄位；主機原本能啟動，依它篩選或排序的請求回 `500`。把屬性上的 `Searchable` 或
>   `Sortable` 拿掉，或拿掉 `IsIgnore` 讓它存進欄位；加欄位時，已存在的表需要 migration
>   （見 [第 5 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/05-collections)）。
> - 當 `[CmsRelation]` 的鍵，型別和它指向的主鍵不同（兩邊各自去掉 `?` 再比，所以 `int` 對 `long`
>   也被擋），掃描器就讓主機在啟動時失敗，丟出 `MetadataException`，訊息以「類別.屬性」點名關聯，
>   點名鍵與主鍵（各含所在類別與型別），以及該宣告的型別（[第 8 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/08-relations)）。要比的鍵是
>   多對一的外鍵、一對多的子端鍵，以及多對多 junction 的父端鍵與目標端鍵。把鍵宣告成主鍵的型別
>   （主鍵是 `long` 就用 `long` 或 `long?`）；欄位型別有變時，已存在的表需要 migration。下列配對
>   原本都能啟動主機，之後才出問題；每一項都是在 SQLite 上、HTTP 層之下量到的，沒有觀察 HTTP 的
>   回應：
>   - 多對一，`int?` 鍵對 `long` 主鍵：關聯的 `deep` 展開回傳 `null`。寫入鍵、用鍵或目標欄位篩選，
>     以及在 Restrict、SetNull、Cascade 下 purge 目標，都照宣告的方式處理。
>   - 多對一，`string` 鍵對 `Guid` 主鍵：`deep` 展開與每一次目標的 purge 都丟出
>     `InvalidOperationException`；寫入鍵與篩選正常。
>   - 多對一，`Guid` 鍵對 `long` 主鍵：`deep` 展開與每一次目標的 purge 都丟出
>     `InvalidOperationException`，用目標欄位篩選則沒有符合的列。
>   - 一對多，`int?` 子端鍵對 `long` 主鍵：有子列的父列，`deep` 展開回傳空清單。
>   - 多對多，junction 的鍵是 `int`、主鍵是 `long`，不論在父端或目標端：連結有存進去，`deep` 展開
>     回傳空清單。
>   - 多對多，junction 的父端鍵是 `string`、主鍵是 `Guid`：寫入連結時丟出
>     `InvalidOperationException`。

### 新增

- `GraphQl:MaxFieldCycleDepth` 設定同一個欄位（型別加欄位名稱）在一次操作的同一條路徑上最多出現幾
  次；預設 `3`，與先前 GraphQL 伺服器套用的值相同；小於 `1` 或大於 `65535` 的值讓主機啟動失敗，
  訊息帶上這個鍵（見 [第 4 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/04-configuration)、[第 14 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/14-graphql)）。
- `migrate` 與 `Database:MigrateOnStartup` 的啟動會說明套用核心植入的那一次有沒有建立 bootstrap
  管理員。`migrate` 在 `Applied` 各行之後多印一行：管理員的 email，或
  `Auth:BootstrapAdmin:Email` 沒設、設定檔是從哪個目錄讀的。啟動則把同樣的文字寫進記錄，建了用
  `Information`，沒建用 `Warning`。結束代碼不變，`--contentRoot <目錄>` 改讀另一個目錄的設定檔
  （見 [第 20 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/20-deployment)）。
- `[CmsField]` 所在屬性帶 `[SugarColumn(IsIgnore = true)]` 時，`FieldMetadata.Ignored` 為 `true`，
  `GET /api/schema` 在每個欄位上列出 `ignored`（見 [第 5 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/05-collections)）。
- 新增的公開成員：`GraphQlOptions.MaxFieldCycleDepth`、`FieldMetadata.Ignored`、
  `CoreSeedData.ContentRootPath`。

### 變更

- 後台停用的控制項（輸入框、多行文字框、下拉選單、核取方塊、開關、單選鈕、數字欄位與按鈕）一律顯示
  預設游標，部分控制項原本顯示 `not-allowed` 游標。變灰與其他停用樣式不變。

### 修正

- 0.31.0 中，以 POST 送出、GraphQL 伺服器無法讀成請求的 JSON 本文（例如 `query` 為空字串、完全沒有
  `query`、本文不是 JSON、`query`、`operationName` 或 `extensions` 的型別不對，或 `variables` 是數字
  或字串）會回 `400`
  與錯誤 `An internal error occurred.`、代碼 `INTERNAL_SERVER_ERROR`，API 還為它寫一筆 error 等級的
  記錄。狀態碼仍是 `400`；錯誤現在帶代碼 `BAD_USER_INPUT` 與 GraphQL 伺服器自己的訊息，例如
  `Request must contain either a query or a document id.`，沒有 `data` 鍵；也不再寫 error 等級的記錄
  （見 [第 14 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/14-graphql)）。
- 0.31.0 中，上傳請求的本文在伺服器讀取 multipart 表單時逾時，會回 `500` `INTERNAL_SERVER_ERROR`。
  現在回 `408`，代碼 `BAD_USER_INPUT`，訊息 `The request body could not be read.`，伺服器記一則警告
  （見 [第 15 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/15-files-and-media)）。
- 0.31.0 中，依屬性帶 `[SugarColumn(IsIgnore = true)]` 的 `[CmsField]` 篩選、排序、做 facet 或彙總，
  或讓關聯路徑以它結尾，會回 `500` `INTERNAL_SERVER_ERROR`；GraphQL 的同一個篩選回
  `INTERNAL_SERVER_ERROR`。REST 現在回 `400`，訊息與未知欄位的相同；GraphQL 的篩選輸入型別沒有
  這個欄位，請求在執行前就被拒絕，回應沒有 `data` 鍵；`fields=` 選得到它
  （見 [第 10 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/10-query-basics)）。

## 0.31.0 — 2026-11-23

> [!CAUTION]
> **破壞性變更**
>
> - GraphQL 的讀取與寫入改走 `IItemUseCases`，也就是 REST 用的介面，所以註冊在它上面的替代實作對兩者
>   都生效。GraphQL 資料來源類別由 `ItemServiceGraphQlDataSource` 改名為
>   `ItemUseCasesGraphQlDataSource`；以舊名稱註冊它的 fork 要把註冊改成 `ItemUseCasesGraphQlDataSource`。
> - `IItemUseCases.QueryAsync` 與 `GetAsync` 在以 `DeletedFilter.Only` 或 `With` 呼叫時要求 delete
>   權限，原本只檢查 read 權限，delete 檢查由 REST 控制器與 GraphQL resolver 負責。fork 自己實作這個
>   介面的類別，遇到這兩個值時必須呼叫 `DeletedAccessGuard.EnsureCanViewDeleted`。REST 與 GraphQL 的
>   回應不變。
> - `UserCredential` 與 `ExternalUserMatch` 多了必填的 `Email` 參數，帶的是資料庫那一列儲存的 email。
>   fork 自己實作 `IUserCredentialStore`、`IExternalUserStore`，或自己建立這兩個型別的，要補上這個
>   值；`FindByEmailAsync` 照舊回資料庫找到的那一列。`ExternalLoginFailure` 多了 `AccountMismatch`，
>   switch 它的 fork 要處理這個新成員。
> - `RateLimiting:Login`、`RateLimiting:LoginAccount`、`RateLimiting:LoginConcurrency` 與
>   `RateLimiting:Password` 的八個數值鍵在啟動時驗證，不論 `Enabled` 為何；超出範圍的值讓主機無法
>   啟動，訊息帶出完整的鍵與允許的範圍，範圍見[第 4 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/04-configuration)。這些值原本不擋啟動：
>   `Enabled` 為 true 時，`Login` 或 `LoginConcurrency` 的無效值讓每個登入請求都回 `500`，`Password`
>   的無效值讓每個改密碼請求都回 `500`；`Enabled=false` 時則不限流。`LoginAccount` 的 `PermitLimit`
>   小於等於 `0` 時，記憶體與分散式快取的節流放行一個視窗內的第一次嘗試、其餘都回 `429`，Redis
>   的節流則每次嘗試都回 `429`；`WindowSeconds` 小於等於 `0` 則永遠不鎖。設了這類值的 fork 要改成
>   範圍內的值；沒有「不限制」的值，要關掉限流器請設 `Enabled=false`。
> - 在 MySQL、MariaDB 與 SQL Server 上，帳號儲存的 email 與使用者輸入的（或 OIDC 提供者送來的）
>   email，若差在定序視為相同、但去除空白並轉小寫之後並不相同的地方（重音、全形、不可見字元），
>   就再也登入不了：密碼登入的回應與查無此帳號一樣，外部登入則被拒絕並帶
>   `external_login_AccountMismatch`。升級前請先找出這類資料列，把儲存的 email 改正。
> - OIDC 的遠端登出端點 `/signout-oidc-{id}` 移除，`OidcProviderOptions.RemoteSignOutPathFor` 一併移除；
>   fork 若引用這個方法，刪掉引用即可。API 對該路徑回 `404`，不碰工作階段。已向提供者登記前端通道
>   登出網址的，把它從提供者那邊拿掉。`signin-oidc-{id}` 與 `signout-callback-oidc-{id}` 不變。
>   管理映像的 nginx 範本與 Vite 開發代理不再轉發 `/signout-oidc` 開頭的路徑；自己的反向代理若有
>   對應規則，可以拿掉。
> - 掃描器在掛了 `[CmsRelation]` 的屬性上只接受兩種 `[Navigate]` 寫法：多對一與一對多的
>   `(NavigateType, 外鍵)`，以及多對多的 `(junction 型別, 父端鍵, 目標端鍵)`；其他寫法讓主機在啟動
>   時失敗，訊息點名實體類別與屬性。其他寫法指的是 `NavigateType` 後面接第二個鍵、帶 `whereSql` 或
>   `mappingSql`（`null` 也算）、多對多再加兩個類別鍵、單一實體屬性上不是 `OneToOne` 或 `ManyToOne`
>   的 `NavigateType`、清單屬性上不是 `OneToMany` 的 `NavigateType`、單一實體屬性上的多對多寫法、為
>   `null`、空字串或空白的鍵或 junction 型別，以及 `Navigate` 的子類別。這些寫法原本能啟動，掃描器
>   只讀第一個鍵，查詢層把它當成指向目標主鍵：`deep` 展開與刪除目標回 `500`，一對多的
>   `(Id, ParentId)` 展開成空陣列，依關聯篩選回 `500` 或什麼都比不到，`whereSql` 的條件被忽略。宣告
>   了這類寫法的 fork 要改成支援的寫法；不支援關聯到非主鍵欄位。沒有 `[CmsRelation]` 的 `[Navigate]`
>   不是關聯，不會因為它的形狀讓主機啟動失敗；其中多對多寫法的，仍只讀它的 junction 型別。
> - 沒有 `MaxLength` 的 `string` 欄位，上限就是欄位寬度：255，或 `[SugarColumn]` 的 `Length`（同一個
>   attribute 另外明寫 `ColumnDataType` 也一樣；長文字介面要搭配明寫的 `ColumnDataType`，存成 JSON
>   的介面不看 `Length`）。欄位沒有長度可言時不設上限：多值介面、`[ColumnShape]`、`IsJson = true`、
>   沒有 `ColumnDataType` 的長文字介面、明寫 `ColumnDataType` 又沒有 `Length`；寫在型別字串裡的
>   長度（例如 `varchar(500)`）不會被讀取，這種欄位要設 `Length`，或在欄位上設 `MaxLength`。
>   `Hidden`、`Time` 與宣告在 `string` 上的 `Uuid` 原本沒有上限，超過 255 字元的值在 SQLite 上寫得
>   進去，在 PostgreSQL、MySQL 與 SQL Server 上回 `500`；現在回 `400`，
>   `Field '{name}' exceeds maximum length 255.` migration 把這類欄位加寬到 255 以上的 fork，要在
>   屬性上宣告 `[SugarColumn(Length = n)]`，預設的 `MaxLength` 就跟著是 `n`；只設
>   `[CmsField(MaxLength = n)]` 會讓啟動失敗，見下一條。核心欄位不受影響，
>   `schema/core-collections.json` 不變。
> - 明寫的 `[CmsField(MaxLength = n)]` 大於該屬性所宣告的欄位寬度時，主機在啟動時失敗，丟出
>   `MetadataException`，訊息點名實體類別與屬性、宣告的 `MaxLength` 與欄位寬度。欄位寬度是 255、
>   `[SugarColumn]` 的 `Length`，或 `ColumnDataType` 旁的 `Length`（存成 JSON 的介面除外）；等於欄位
>   寬度照常啟動，欄位沒有長度可言時不檢查。集合實體、翻譯實體與 junction payload 的欄位都適用，
>   `Repeater` 子欄位存在 JSON 裡，沒有自己的欄位，不檢查，掛 `[SugarColumn(IsIgnore = true)]` 的
>   屬性也不檢查。這類欄位原本能啟動：超過欄位寬度的值通過寫入驗證，在 PostgreSQL、MySQL 與
>   SQL Server 上回 `500`，在 SQLite 上寫得進去。宣告了這類 `MaxLength` 的 fork 要調低
>   `MaxLength`，或用 `[SugarColumn(Length = n)]`、`[ColumnShape(ColumnShape.LongText)]` 加寬欄位；
>   只有宣告加寬、而表已經建好且欄位比較窄時，才要另外寫一支加寬欄位的 migration，調低
>   `MaxLength`，或表的欄位本來就夠寬、只是補上對應的 `[SugarColumn(Length = n)]`，都不必。比對的是
>   屬性上宣告的寬度，不是資料庫實際的欄位寬度。核心欄位與 Blog sample 不受影響。
> - 查詢語法與啟動時的掃描對請求與宣告的內容更嚴格，所以下列每一種情況不是回 `400`、讓主機啟動時
>   停下，就是比對方式不同，用戶端、fork 或存起來的查詢要改掉該項點名的做法（各欄位接受的運算子表見
>   [第 10 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/10-query-basics)）：
>   - 字串運算子 `_contains`、`_starts_with`、`_ends_with` 用在不是文字的欄位，回 `400`；REST、
>     `POST /query` 與 GraphQL 都一樣，日期時間欄位也在內。文字欄位是 `string` 屬性；存成 JSON 的欄位
>     （多值介面，或 `Hidden` 上的結構化型別）仍可使用，比對的是存起來的文字。以前回 `200` 並比對欄位
>     的文字形式，各後端結果不同，PostgreSQL 則回 `500`。後台清單只在文字介面提供「包含」，所以屬性是
>     `string` 時 API 接受的 `Select`、`Radio`、`Password` 欄位上它也不提供。改送 `_eq` 或範圍
>     （`_gte` 加 `_lt`；要比對某一天，就 `_gte` 當天、`_lt` 隔天）。
>   - `string` 屬性或存成 JSON 的欄位上，`_eq` 的值是文字 `null` 或 `[null]`，比對的是欄位內容等於該
>     文字。以前 `null` 會測 NULL，`[null]` 會用一個條件算出內容等於該文字的列數、換另一個條件取頁而
>     回 0 列。靠 `_eq=null` 找 NULL 列的用戶端，改送 `_null` 或 `_nnull`。
>   - `DateOnly`、`TimeOnly`、`TimeSpan` 欄位上，`_eq` 的值是文字 `null` 或 `[null]`，回 `400` 並指向
>     `_null` 或 `_nnull`，因為 ORM 把剛好這兩段文字當成測 NULL；其他值不變。這兩個字以前會測 NULL 或
>     不回任何列。靠它們找 NULL 列的用戶端，改送 `_null` 或 `_nnull`。
>   - `_contains`、`_starts_with`、`_ends_with` 的值，以及由資料庫執行的 `search=` 搜尋字串，在
>     SQLite、PostgreSQL、MySQL、MariaDB 與 SQL Server 上當純文字比對：值裡的 `%`、`_`、`[` 與反斜
>     線都只代表它們自己（見[第 10 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/10-query-basics)）。以前它們被當成樣式字元：`%` 與 `_`
>     在這五個後端都是萬用字元，`[` 在 SQL Server 上開啟字元集合，反斜線在 PostgreSQL、MySQL、
>     MariaDB 上跳脫下一個字元。大小寫的比較方式不變，也沒有任何運算子讀樣式。靠 `%` 或 `_`（或
>     SQL Server 上的 `[ab]`）比對出比自己更多內容的用戶端，改用 `_starts_with` 或 `_ends_with` 送
>     固定的那一段文字、用 `_in` 列出確切的值，或改篩別的欄位。
>   - `_null`、`_nnull` 以外的任何運算子，值是 JSON `null`，回 `400` 並指向這兩個運算子。以前會拿
>     欄位跟 `NULL`、跟 `0`、`false` 或最早的日期比，`Guid` 欄位則回 `500`；GraphQL 仍然略過值是
>     `null` 的運算子。送 `null` 的用戶端改送 `_null` 或 `_nnull`。
>   - JSON 物件當值（單獨或放在清單裡），以及 `_in`、`_nin`、`_null`、`_nnull` 以外的運算子收到清單，
>     回 `400`。以前物件以原始 JSON 文字比對，文字欄位則用逗號把清單串起來；查詢字串不變，它帶的是
>     字串，`_in`／`_nin` 讀成逗號清單。用戶端改送字串、數字或布林，清單只給 `_in` 或 `_nin`。
>   - `POST /query` 的 body，`filter` 或 `deep` 不是物件（`deep` 裡的每個關聯也一樣），或 `sort`、
>     `fields` 不是字串陣列，回 `400` 並點名該鍵，`deep` 的關聯裡也一樣；鍵的值是 `null` 表示沒有給。
>     這樣的鍵以前被忽略，呼叫端拿到全部的列。送過這種 body 的呼叫端把鍵改成對的種類，或乾脆不送
>     這個鍵。
>   - `POST /query` 的 body 裡，解析器不讀的鍵，不論在最上層或 `deep` 的關聯項目裡，都回 `400`，訊息點
>     名該鍵並列出接受的鍵（body 是 `fields`、`filter`、`sort`、`limit`、`offset`、`search`、`deep`、
>     `facets`、`aggregate`；關聯項目是同一份去掉 `search`、`facets`、`aggregate`）；不是有效文字的鍵
>     則得到文字無效的回應。這樣的鍵，例如拼錯的 `filter`，以前被忽略，呼叫端拿到全部的列。
>     送過的呼叫端把鍵改正或拿掉。
>   - `Searchable = true` 用在欄位不是文字的屬性（數字、布林、`Guid`、列舉或日期時間屬性），或用在
>     Repeater 子欄位，主機啟動時就停下並丟出 `MetadataException`，訊息點名屬性。以前能啟動：前者在
>     該集合上每個 `search=` 請求在 PostgreSQL 都回 `500`，後者的旗標沒有作用。核心與 Blog 範例沒有
>     受影響的欄位。fork 把那個欄位的 `Searchable` 拿掉，或把屬性改成 `string`。
>   - `Searchable = true` 加上 `Hidden = true`，不論屬性型別，主機啟動時就停下並丟出
>     `MetadataException`，訊息點名屬性。隱藏的欄位不會被搜尋，所以這個宣告以前什麼也不做。核心、
>     Blog 範例與測試用的集合都沒有同時宣告兩者的欄位。fork 把那個欄位的 `Searchable` 或
>     `Hidden = true` 拿掉其一。
> - 掃描器在啟動時拒絕互相衝突的欄位宣告，丟出 `MetadataException`，訊息點名「類別.屬性」與兩個衝突
>   的宣告，檢查對象是集合、翻譯實體與 junction payload 的 `[CmsField]` 屬性，每個環境都一樣
>   （`Repeater` 子欄位與掛 `[SugarColumn(IsIgnore = true)]` 的屬性不檢查，但 `Repeater` 子型別裡的
>   `object` 會被擋），所以宣告了下列組合的 fork，主機會無法啟動；規則與下面用到的多值介面、單一值
>   介面、結構化型別的定義見[第 6 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/06-field-types#啟動時被擋的宣告)：
>   - 多值介面（`MultiSelect`、`CheckboxGroup`、`Tags`、`KeyValue`、`Files`、`Repeater`）加
>     `[ColumnShape]`。欄位兩種寫法都是框架的 JSON 長文字型別，所以不變；拿掉 `[ColumnShape]`。
>   - 多值介面加明寫的 `ColumnDataType`。欄位兩種寫法都是框架的 JSON 長文字型別，所以不變；拿掉
>     `ColumnDataType`。
>   - `[ColumnShape]` 加 `ColumnDataType`。欄位照 `[ColumnShape]`；要保留，就拿掉 `ColumnDataType`，
>     要用自己的型別，就改拿掉 `[ColumnShape]`，欄位型別會跟著變。
>   - `IsJson = true` 或結構化型別屬性加 `ColumnDataType`。`ColumnDataType` 拿掉後，欄位成為框架的
>     JSON 長文字型別，表若已用別的型別建好，要寫一支 migration 改成長文字；拿掉 `ColumnDataType`。
>   - `IsJson = true` 加 `[ColumnShape]`。`[ColumnShape]` 拿掉後，欄位成為框架的 JSON 長文字型別，
>     表若已用別的型別建好，要寫一支 migration 改成長文字；拿掉 `[ColumnShape]`。
>   - 結構化型別屬性加 `[ColumnShape]`，沒有 `IsJson`。`[ColumnShape]` 拿掉後，欄位成為框架的 JSON
>     長文字型別；拿掉 `[ColumnShape]`，而表若已用不是長文字的 shape 型別建好，要寫一支 migration
>     改成長文字。
>   - 結構化型別屬性放在單一值介面（例如 `Text`、`Select`；`[CmsField]` 沒寫 `Interface` 就是
>     `Text`），沒有 `IsJson`。原本主機照常啟動，框架替這個屬性推出 `varchar(1)` 欄位（SQL Server
>     上是 `varchar(max)`）。在 SQLite、PostgreSQL、MySQL、MariaDB 與 SQL Server 上，有兩個元素的
>     `List<string>` 屬性寫入失敗，只有一個元素的讀回來是空的（SQLite 與 SQL Server 接受任何元素，
>     PostgreSQL、MySQL 與 MariaDB 只接受不超過一個字元的元素），`Dictionary<string, string>` 或自訂
>     類別屬性每次寫入都失敗。已有 `varchar(1)` 欄位的表要寫一支 migration 改成長文字：
>     `migrate:check` 在 PostgreSQL、MySQL 與 MariaDB 上報成錯誤，SQLite 不比對型別，SQL Server 的
>     `varchar(max)` 只報警告。放在 `Hidden` 時，欄位會從 GraphQL schema 消失、不是後台清單的欄位、在
>     後台表單裡只是唯讀顯示，REST 仍回傳也仍接受它；多值介面有自己的後台編輯器。原本寫進去的列存的
>     不是 JSON 文字：在 SQLite 與 PostgreSQL 上存的是元素文字，SQLite 上空清單則存 `-1`，現在的版本
>     讀不了。改用多值介面或 `Hidden`，欄位成為框架的 JSON 長文字型別；或改宣告成單一值屬性，欄位型別
>     隨屬性型別，已建好的表要另寫一支 migration；並且在現在的版本讀取之前，把這樣的列改寫成 JSON：
>     存著該元素的 JSON 陣列會保留它，`[]` 則丟掉它。
>   - 結構化型別屬性放在單一值介面，並寫了 `IsJson = true`。欄位是 JSON 長文字，之後也是，所以不必寫
>     migration。放在 `Hidden` 時，欄位會從 GraphQL schema 消失、不是後台清單的欄位、在後台表單裡
>     只是唯讀顯示，REST 仍回傳也仍接受它；多值介面有自己的後台編輯器。改用多值介面或 `Hidden`。
>   - `Json` 介面的屬性不是 `string`（例如清單或數字），有沒有寫 `IsJson` 都一樣。`Json` 介面把原始
>     JSON 文字存在長文字欄位，表已用別的型別建好時要另寫一支 migration；屬性改宣告成 `string`。
>   - 宣告成 `object`，或宣告成非泛型容器（`ArrayList`、`Hashtable`、`IList`，以及實作 `IEnumerable`
>     卻沒實作 `IEnumerable<T>` 的型別）的屬性，元素沒有型別。換成結構化型別並放在 `Hidden` 或多值介面
>     時，欄位是框架的 JSON 長文字型別，表的欄位若是別的型別，要寫一支 migration 改成長文字；換成單一
>     值型別時，欄位取該型別，表的欄位若是別的型別，要寫一支 migration。改宣告成值的具體型別，例如
>     `string`、`List<>`、自訂類別。
>   - 型別裡含有 `object` 或非泛型容器的屬性：它是型別參數（`Dictionary<string, object>`、
>     `List<object>`）、陣列元素型別，或自訂類別與結構的公開屬性，層數不限；`Repeater` 子型別的屬性
>     也算，不論有沒有 `[CmsField]`。屬性仍是結構化型別，欄位維持框架的 JSON 長文字型別，所以不必寫
>     migration，但原本用 `varchar(1)` 欄位建好的表例外，要寫一支 migration 改成長文字。把型別參數、
>     元素或屬性改宣告成具體型別。
>   - `Nullable<T>`（`Guid?`、`int?`）或 `string?` 的屬性加 `[SugarColumn(IsNullable = false)]`。
>     可為 null 的屬性一律得到可為 null 的欄位，所以拿掉 `IsNullable = false` 欄位不變；要 NOT NULL，
>     把屬性宣告成不可為 null（`Guid`、`string`），欄位會跟著變，已建好的表要另寫一支 migration。
> - 掃描器在啟動時檢查每個 `[CmsField]` 屬性的型別、欄位形狀、`IsJson` 與 `[CmsOptions]` 的宣告，不合
>   的丟出點名「類別.屬性」的 `MetadataException`；下列宣告原本都能啟動，欄位要嘛之後才失敗，要嘛存下
>   錯的值，所以有這些宣告的 fork，主機會無法啟動，每個介面收的型別見[第 6 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/06-field-types)。
>   - 屬性型別不是介面收的型別，型別要完全相同（檢查對象是集合、翻譯實體與 junction payload 的屬性，
>     以及 `Repeater` 子欄位；掛 `[SugarColumn(IsIgnore = true)]` 的屬性不檢查，`Repeater` 屬性
>     掛了它，子欄位也不檢查）。例如 `Tags` 上的 `List<string>`、`Text` 上的 `int`、`Select` 上的
>     列舉、`MultiSelect` 上的 `string[]` 或 `IList<string>`。屬性改宣告成介面收的型別（`Tags` 是
>     `List<TagItem>`），或換成收這個型別的介面。
>   - 沒有任何介面收的型別：`DateOnly`、`TimeOnly`、`TimeSpan`、`char`、`DateTimeOffset`、列舉、
>     `short`、`byte`、無號整數，以及它們的 `Nullable<T>`。`DateOnly` 與 `DateTimeOffset` 改成
>     `DateTime`（`Date`、`Time` 或 `DateTime`）；`TimeOnly` 與 `TimeSpan` 改成
>     `DateTime`（`Time`），或存文字的 `string`（`Text`）；`char` 改成 `string`；列舉改成
>     `string`，介面用 `Select` 或 `Radio`，值列在 `[CmsOptions]`；小整數改成 `int` 或 `long`。
>     已建好的表，欄位型別若隨屬性型別而變，要另寫一支 migration。
>   - 單一值型別的屬性加 `[SugarColumn(IsJson = true)]`，任何介面都一樣。值會存成 JSON 文字而讀回
>     時多一層引號；拿掉 `IsJson`，或改宣告成結構化型別。
>   - `[ColumnShape(LongText)]` 用在不是 `string` 的屬性，或 `Timestamp`、`TimestampWithTimeZone`
>     用在不是 `DateTime`、`DateTime?` 的屬性。拿掉 `[ColumnShape]`，或把屬性改成對應的型別。
>   - `MultiSelect` 或 `CheckboxGroup` 沒有 `[CmsOptions]`，或 `[CmsOptions]` 一個項目都沒有。沒有
>     選項時每個值都被拒絕；加上 `[CmsOptions]` 並列出可選的值。
> - 當明寫的 `ColumnDataType` 以下面任一種組合與屬性的 CLR 型別衝突，掃描器就讓主機在啟動時失敗，
>   丟出 `MetadataException`，訊息點名「類別.屬性」、屬性型別與寫的型別；這些組合原本都能啟動
>   主機，之後才出錯（表格在
>   [第 6 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/06-field-types#與屬性型別衝突的欄位型別)）：
>   - `DateTime` 或 `DateTime?` 配 `timestamptz`、`timestamp with time zone` 或 `datetimeoffset`，
>     又沒有 `[ColumnShape]`。只有形狀讓框架在 PostgreSQL 與 SQL Server 上以 UTC 時刻讀寫這個
>     欄位。沒有形狀時，資料庫拿的是值的時鐘數字：PostgreSQL 依伺服器時區解讀，SQL Server 當作
>     UTC。在 PostgreSQL 17 與 SQL Server 2022 上量到：
>     - PostgreSQL 的伺服器時區不是 UTC 時（`Asia/Taipei`），`Kind = Utc` 的值存在錯的時刻：UTC
>       05:06 存成前一天的 UTC 21:06。JSON 請求本文讀成 `Kind = Utc`，所以只用 API 就會發生。
>       `Kind = Unspecified` 的值存法相同。伺服器時區是 UTC 時，以及在 SQL Server 上，兩者都存得
>       正確。
>     - 由 hook、interceptor、seed 這類伺服器端程式碼寫入的 `Kind = Local` 值，在 SQL Server 上與
>       伺服器時區為 UTC 的 PostgreSQL 上，存進去會差主機的 UTC 位移。主機在 UTC+8 時，本地
>       13:06（UTC 05:06）存成 UTC 13:06。
>     - PostgreSQL 每次讀取都把欄位回傳成 `Kind = Local` 的值，不論資料列是誰寫的；有形狀的
>       欄位回傳 `Kind = Utc`。
>     - 在 SQL Server 上，同一個程序裡對這個欄位與對不帶時區的 `DateTime` 欄位做 facet，兩個
>       順序都會讓對方以綁定錯誤失敗。
>   - `DateTime` 的改法是宣告 `[ColumnShape(ColumnShape.TimestampWithTimeZone)]` 並拿掉
>     `ColumnDataType`。在 PostgreSQL 用 `timestamptz`、在 SQL Server 用 `datetimeoffset` 建好的
>     表，欄位型別就是形狀給的型別，欄位不必 migration。已經寫進去的資料列留在當時存的時刻，
>     其中有偏差的，fork 要自己修正。
>   - `int` 或 `int?` 配 `bigint` 或 `smallint`，以及 `long` 或 `long?` 配 `int`、`integer` 或
>     `smallint`。這些是 SQL Server 有的整數型別名稱，ORM 的讀取快取把它們當成同一個項目。在
>     SQL Server 上，同一個程序裡若已對屬性自己寬度的欄位做過 facet，這種欄位的 facet 會以綁定
>     錯誤失敗；反過來的順序、讀取與篩選都正常，其他後端也都沒失敗。檢查在每個後端都一樣。屬性
>     改成欄位的寬度（`bigint` 用 `long`，`int` 與 `integer` 用 `int`），或拿掉
>     `ColumnDataType`。欄位型別有變時，已存在的表需要 migration。
>   - `int`、`int?`、`long` 或 `long?` 配 `tinyint(1)`。MySQL 驅動程式把 `tinyint(1)` 欄位讀成布林
>     值，MySQL 與 MariaDB 都一樣，所以存了 7，讀取與 facet 得到 1，不過篩選 7 仍然比得到那一列。
>     寫不帶長度的 `tinyint`。
>   - 其他組合照常通過，包含 `tinyint`、`mediumint`、`int2`、`int8`、`int unsigned`、
>     `bigint unsigned`、`int[]` 這類陣列型別與 `timestamp with local time zone`。比對型別名稱時
>     看的是各個單字，不分大小寫；括號裡的長度或精度不看，`tinyint(1)` 除外；整個單字被中括號、
>     雙引號或反引號包起來時算一個單字；型別後面的 `not null` 這類字是欄位修飾。檢查對象是集合、
>     翻譯實體與 junction payload 的 `[CmsField]` 屬性；掛 `[SugarColumn(IsIgnore = true)]` 的
>     屬性不檢查，`[ColumnShape]` 與 `ColumnDataType` 並存由它自己的規則擋。
> - `[CmsRelation]` 屬性的 `[Navigate]` 外鍵名稱必須是一個屬性，不然主機在啟動時失敗，訊息點名關聯、
>   外鍵名稱與該找的型別：多對一與一對一要是宣告它的實體上的屬性，一對多要是清單元素型別上的屬性，
>   不分大小寫；多對多的鍵不在這項檢查裡。原本啟動時不檢查，之後的查詢與寫入才失敗。改成實際存在的
>   屬性名稱，或在該型別上補上外鍵屬性。
> - 被掃描的組件裡有載入不起來的型別，不論是內容組件、框架本身或宿主，都讓主機在啟動時失敗，丟出
>   `MetadataException`。原因是依賴的組件缺少或版本不符；訊息帶出組件名稱、載入失敗的型別數、載入器
>   回報的型別名稱與去重後的載入錯誤，後兩者各最多列五個，其餘只給數量。型別載得起來但讀不了成員或
>   attribute 的 `[CmsCollection]` 型別，則帶出該型別與組件。這類型別原本被悄悄略過、沒有任何 log：
>   internal 的 `[CmsCollection]` 型別讓主機照常啟動、集合消失，`/api/items/{name}` 回 `404`；public
>   的則在稍後的 migration 步驟失敗，錯誤訊息看不出是哪個集合；指向它的關聯則以
>   `Relation '{a.b}' targets unknown collection` 失敗。有這類組件的 fork 要把缺少的依賴部署上去，
>   或移除那個型別。public 的 `MetadataScanner.SafeGetTypes` 改名為 `LoadTypes`，因為它不再容忍失
>   敗；呼叫它的 fork 要改名。
> - 資料庫把某個請求選為死結犧牲者時，現在回 `409 CONFLICT`，原本是 `500`。各資料庫的錯誤碼：
>   - PostgreSQL：`40P01`
>   - MySQL 與 MariaDB：`1213`
>   - SQL Server：`1205`
>   - MariaDB 另有：`1020`（紀錄自上次讀取後已變動）
>
>   訊息固定：`The request lost a database deadlock.` 這對每一個寫入都成立，不只樹狀搬移。
>   死結發生在寫入交易裡：什麼都沒寫入。
>   死結發生在提交之後的工作（寫入攔截器的 `AfterCommitAsync`）：寫入已經生效，重送前先確認。
>   把 `500` 當成死結訊號的用戶端或監控，要改成處理 `409`。
>   鎖等待逾時與 SQLite 的 `database is locked` 不變。
> - 自我參照的循環檢查改在寫入交易裡執行，並使用列鎖。檢查拆成兩步：寫入前呼叫
>   `SelfReferenceCycleGuard.LockMovedRowAsync`，寫入後呼叫 `EnsureNoCycleAsync`（簽章已改）。
>   兩者都必須在交易裡呼叫。後者只接收前者在同一個交易裡回傳的結果。
>   檢查移到列寫入之後，錯誤的先後跟著變：
>   - 過期的 `version` 加上循環：回 `409 VERSION_CONFLICT`，原本是 `400`。
>   - 列在載入後被別的請求刪掉，加上循環：回 `404`，原本是 `400`。
>   - 列寫入撞到唯一鍵衝突，加上循環：回 `409 CONFLICT`，原本是 `400`。
>   - 循環檢查本身輸掉死結：回 `409`。
>
>   更新沒有改變自我參照的鍵時，只鎖被更新的那一列。
>   鍵有改變時，才鎖新父層與它往上的整條祖先鏈。
> - `IItemRepository` 新增四個成員，預設實作都丟 `NotSupportedException`：
>   - `GetByIdLockedAsync`：在交易裡讀一列並鎖住它，回傳最新已提交的值。沒有交易會丟
>     `InvalidOperationException`。
>   - `CountTrashedWhereInAsync`：只數垃圾桶裡符合條件的列。用 COUNT，不載入實體。
>   - `SetForeignKeyNullForTrashedAsync`：只把垃圾桶裡的列的外鍵設成 `null`。
>   - `IsForeignKeyNullable`：欄位是否允許 NULL，依 ORM 的欄位資訊回答。
>
>   自己實作或包裝 `IItemRepository` 的 fork，要實作或轉送這四個。否則兩件事會失敗：
>   - 更新自我參照集合的列。
>   - 清除被 `OnDelete.Restrict` 關聯指向的列，只要沒有未在垃圾桶的參照列先擋下它。
> - 清除一個項目時，垃圾桶裡以 `OnDelete.Restrict` 關聯指向它的列，現在會被處理。
>   原本它們的外鍵會留著，指向已經不存在的列。
>   - 外鍵可為 `null`：在清除的交易裡設成 `null`。
>   - 外鍵不可為 `null`：清除回 `409 CONFLICT`，什麼都不改，直到那些列被清除。
>   - 能不能為 `null`，以欄位本身為準，也就是 ORM 建欄位時用的資訊
>     （nullable 註記與 `[SugarColumn(IsNullable = ...)]`）。
>
>   有可軟刪除集合、且帶不可為 `null` 外鍵的 fork，要檢查自己的清除流程。核心與範例都沒有。
> - 重複的語言代碼在每個後端都回 `409` `CONFLICT`。
>   - SQLite 與 PostgreSQL：代碼只差大小寫的重複原本回 `400`，現在回 `409`，訊息不變
>     （`Language code '{code}' already exists.`）。其他後端與完全相同的重複原本就回 `409`。
>   - 代碼格式、至少一列啟用、恰好一列預設這幾條規則仍回 `400`。`struo_languages` 的唯一索引不變。
>   - `ILanguageCollectionRules` 的實作遇到重複代碼要丟 `ConflictException`，其餘違規丟
>     `QueryException`。
> - 登入與「撤銷全部工作階段」的競態修正，改了下列公開型別。
>   - `IUserSessionStore`：移除 `RemoveAllForUserAsync`，新增
>     `RemoveByTicketKeysAsync(IReadOnlyCollection<string> ticketKeys, CancellationToken)`，只刪指定
>     鑰匙的索引列。實作這個介面的 fork 要改；內建的 `SqlSugarUserSessionStore` 已改。
>   - `IAuthService`：新增 `ConfirmUnchangedAsync(AuthResult, CancellationToken)`。它回傳登入驗證過的
>     密碼雜湊是否仍是儲存的那一份，而且使用者還在、仍啟用。自己實作這個介面的 fork 要補上這個方法。
>   - `AuthResult`：多了第三個位置成員 `Proof`（選用的 `PasswordProof`）。建構函式與
>     `AuthResult.Ok` 的簽章變了，針對舊簽章編譯的組件要重新編譯。把結果解構成兩個值的程式碼
>     （`var (id, failure) = result`）要改成三個（`var (id, failure, _) = result`）。
>   - `PasswordProof`（新型別）：自己實作 `IAuthService` 的 fork，驗證成功時回傳
>     `AuthResult.Ok(userId, PasswordProof.From(storedHash))`，`storedHash` 是驗證密碼所用、資料庫存
>     的那一份雜湊。`ConfirmUnchangedAsync` 重新讀取使用者後，用 `proof.Matches(目前儲存的雜湊)`（序
>     數比對）判斷，並檢查使用者還在且啟用。它沒有任何公開的方式讀出雜湊，`ToString()` 只印型別名稱。
>   - `AuthController`：建構函式多了 `SessionCookieName` 與 `ILogger<AuthController>` 參數，自己建立
>     這個控制器的 fork 要補上。`Login` 在工作階段寫入後呼叫 `ConfirmUnchangedAsync`；內建的
>     `AuthService` 對沒帶 `PasswordProof` 的結果一律回 `false`。
> - 圖片變體快取改成每個檔案一個目錄，改了下列公開型別。
>   - `IImageVariantCache`：新增 `RemoveAllForFileAsync(Guid fileId, CancellationToken)`，刪除某個檔
>     案的所有變體。`SetAsync` 的契約多一條：寫入某個檔案的變體時，要一併刪掉同一個檔案其他
>     `version` 的變體。`DeriveKey` 回傳的鍵改成 `<檔案 id>/<version 雜湊>/<變體雜湊>` 三段，一定帶
>     著檔案 id。自己實作這個介面的 fork 要補上方法、遵守新的契約、接受新的鍵形狀。
>   - `FileService`：建構函式在最後多了選用參數 `IImageVariantCache? variantCache`，並新增公開方法
>     `ExistsAsync(Guid id, CancellationToken)`（垃圾桶裡的檔案也算存在）。
>   - `DiskImageVariantCache`：新增公開方法 `RunMaintenance()`，API 每次啟動時在背景呼叫。目錄結構改成
>     `<CachePath>/<檔案 id>/<version 雜湊>/<變體雜湊>`。
>
>   升級後第一次啟動，API 在背景刪除 `CachePath` 底下形如 `<2 位十六進位>/<64 位十六進位>` 的快取檔、
>   同目錄的 `.<64 位十六進位>.<32 位十六進位>.tmp` 暫存檔，以及因此變空的目錄，其他檔案不動。這些變體
>   不搬移，第一次請求時重新轉換。
>
>   名稱是標準小寫 GUID 的目錄屬於快取，連同裡面的內容會在該檔案永久刪除時刪除。
> - 在 MySQL 與 MariaDB 上，`AsString` 與 `AsFixedLengthString` 的欄位是 utf8mb4，不再是國際字元型別
>   （`NVARCHAR`、`NCHAR`；兩種伺服器都把它們存成 utf8mb3），`migrate` 也會在資料庫與核心資料表的
>   預設字元集是 utf8mb4 時，轉換核心資料表的字串欄位。新資料庫不用處理；既有的資料庫，跑 `migrate`
>   之前先從下面找出你屬於哪一種情況。
>   - 資料庫與核心資料表的預設字元集已經是 utf8mb4：核心 migration `ConvertStringColumnsToUtf8Mb4`
>     （`202611170000`）修改 22 個欄位，也就是核心資料表的 21 個字串欄位，加上版本表的 `description`
>     欄位。在 MySQL 8.4 上，它會重建有索引字串欄位的七張表（`struo_users`、`struo_roles`、
>     `struo_languages`、`struo_file_translations`、`struo_permissions`、`struo_revisions`、
>     `struo_user_sessions`），所需時間隨表的大小增加；在 MariaDB 11.8 上轉換時不重建。先備份資料庫、
>     停掉 API，在這些表可以暫時不能用的時段跑 `migrate`。
>   - 定序：被 `migrate` 或 `ALTER TABLE ... CONVERT TO CHARACTER SET utf8mb4` 轉換的欄位，定序會
>     改變，哪些比對跟著變，看轉換前的定序。從 `utf8mb3_general_ci` 轉換時（MySQL 8.4 的預設，以及
>     MariaDB 上定序為 `utf8mb3_general_ci` 的欄位），德文 sharp s、全形字母、零寬空白的比對，以及
>     標點符號的排序，在兩種伺服器上都會變；結尾空白的比對只在 MySQL 8.4 上會變，MariaDB 不變。從
>     `latin1_swedish_ci` 轉換時，sharp s 與 `ss` 的比對與標點符號的排序在兩種伺服器上都會變，結尾
>     空白的比對只在 MySQL 8.4 上會變；latin1 存不下全形字母與零寬空白。從 `utf8mb3_uca1400_ai_ci`
>     （MariaDB 11.8 的預設）轉換時，這些比對都不變。每一對值在轉換前後是否相等，列在
>     [第 24 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/24-upgrading-from-0-8#轉換後的比對結果)的表裡。轉換之前，在唯一欄位裡找出轉換後會
>     變成相等的成對的值，並檢查依賴這些比對的程式碼。
>   - 重複的值：如果 `migrate` 或某句 `CONVERT TO` 停在
>     `Duplicate entry '<值>' for key '<資料表>.<索引>'`，表示那個唯一欄位有兩個值在新的定序下相等；
>     訊息指出值與索引。轉換讓某一對值變成相等時才會停在這裡，也就是第 24 章的表裡有「否 → 是」
>     的列：A、B、D 與 E 有，C 沒有。下面找出成對的值，這裡以 `struo_roles.name` 為例（複合索引要把
>     其他索引欄位也加進去）。查詢裡的定序用欄位轉換後會有的那個：語句帶 `COLLATE` 就用它；
>     沒有 `COLLATE` 的 `CONVERT TO` 用字元集的預設定序（MySQL 是 `utf8mb4_0900_ai_ci`，MariaDB 是
>     `utf8mb4_uca1400_ai_ci`）；`migrate` 重新宣告的欄位用該表的預設定序：
>
>     ```sql
>     SELECT a.name AS value_a, b.name AS value_b
>     FROM struo_roles a JOIN struo_roles b
>       ON CONVERT(a.name USING utf8mb4) COLLATE utf8mb4_0900_ai_ci
>        = CONVERT(b.name USING utf8mb4) COLLATE utf8mb4_0900_ai_ci
>       AND a.id < b.id;
>     ```
>
>     把每一對裡的一個值改掉或刪掉，再跑一次 `migrate` 或那句語句。
>   - 資料庫或某張核心資料表的預設字元集不是 utf8mb4：`migrate` 與 `Database:MigrateOnStartup` 在
>     套用任何東西之前先讀這些預設值。只要有一個不是 utf8mb4，就不套用、不改動任何東西，`migrate`
>     以代碼 `1` 結束、啟動則讓主機停止，並印出找到什麼以及該執行的語句。預設值是 utf8mb3 或 latin1
>     的資料庫會被拒絕，例如伺服器預設值是 latin1、建立時沒有指定 `CHARACTER SET utf8mb4` 的資料庫。
>     下面是對一個空的 latin1 資料庫跑 `migrate`：
>
>     ```
>     $ dotnet run --project src/Struo.Api -- migrate
>     migrate failed: migrations on MySQL and MariaDB need utf8mb4 as the default character set of the database and the framework tables, and the items below do not have it, so nothing was applied or changed.
>     Database `struo` has the default character set latin1.
>     Run these statements, then run 'migrate' again:
>     ALTER DATABASE `struo` CHARACTER SET utf8mb4;
>     Convert tables of your own that do not default to utf8mb4 with ALTER TABLE ... CONVERT TO CHARACTER SET utf8mb4;
>     'migrate:check' lists their columns.
>     ```
>
>     每張預設字元集不是 utf8mb4 的核心資料表，會多一行
>     `Table ... has the default collation ...` 與一句
>     `ALTER TABLE ... CONVERT TO CHARACTER SET utf8mb4`。
>     資料庫本身已經是 utf8mb4、只有表不是時，訊息沒有 `ALTER DATABASE`，每句 `ALTER TABLE` 結尾
>     帶資料庫的定序。訊息最後兩行給出轉換你自己、預設不是 utf8mb4 的表所用的 `ALTER TABLE` 語句，
>     `COLLATE` 與表的語句相同，並說明 `migrate:check` 會列出它們的欄位。執行訊息印出的語句，做法見
>     [第 24 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/24-upgrading-from-0-8#mysql-mariadb-字元集換成-utf8mb4)，先讀過上面的定序與重複值
>     兩項，再跑 `migrate`。
>   - 你的 fork 自己的表不會被 `migrate` 轉換，拒絕訊息也只看資料庫與核心資料表。它的 migration
>     呼叫 `AsString` 時，從這一版起建出 utf8mb4 欄位，但已經存在的欄位維持原樣。`migrate:check`
>     對每個這樣的欄位發一筆警告（`FindingKind.NonUtf8Mb4String`；是警告，不是錯誤）。欄位轉換之前，
>     emoji 這類補充平面字元無法存進去，也無法拿來比對。用 `migrate:check` 列出這些欄位，讀過上面的
>     定序說明，再用[第 24 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/24-upgrading-from-0-8#mysql-mariadb-字元集換成-utf8mb4)的語句逐表
>     轉換。
> - 建在 `Struo.Tests.Support` 上的測試主機不會讀開發者本機的 user secrets。`TestHostEnvironment.Pin`
>   把測試程序與它啟動的子程序的 `APPDATA` 指到一個沒有任何檔案的目錄，`StruoApiFactory` 在主機建好
>   時，另外把 user-secrets 來源從它的主機設定中移除。
>   - fork 的測試若原本靠 user secrets 裡的某個設定，改由測試設定或環境變數提供。
>   - Windows 上，PostgreSQL 測試連線若原本靠 `%APPDATA%\postgresql\` 底下的 `pgpass.conf` 或憑證，
>     連線字串要自帶密碼，或用連線字串鍵 `Passfile`、`SSL Certificate`、`SSL Key`、`Root Certificate`
>     指明檔案。
>   - 自己另寫、直接繼承 `WebApplicationFactory<Program>` 的測試主機，要在
>     `ConfigureAppConfiguration` 裡呼叫 `HostIsolation.RemoveUserSecrets`。
> - 展開出來的物件帶上 `translations`，改了 `DeepExpansionCoordinator` 的一個公開成員。
>   - `ExpandPreparedAsync` 在 `locale` 之後多了 `attachTranslations` 參數，型別與
>     `EntityAccessors.AttachTranslations` 相同。自己呼叫它的 fork 要補上：傳入替展開列加上
>     `translations` 的委派，傳 `null` 則不加。
> - `Struo:Files:MaxUploadBytes` 在啟動時驗證：超出可接受範圍的值會讓主機啟動失敗。
>   - 範圍是 `1` 到 `9223372036854710271`；訊息指出這個鍵與範圍。這類值原本可以啟動：`0` 或負數會把每
>     一次上傳都當成過大而拒絕。
>   - 設了這類值的 fork 改成範圍內的值。
> - 每個映像的建置都會複製自己的聲明檔，所以刪掉 `THIRD-PARTY-NOTICES.md`（API 映像）或
>   `frontend/THIRD-PARTY-NOTICES.md`（後台映像）的 fork，`docker build` 會失敗。
>   - fork 把檔案補回來，或從自己的 `Dockerfile` 拿掉對應的 `COPY` 那一行（後台映像是
>     `frontend/Dockerfile`）。
> - 後台映像轉送 `/graphql`，所以 GraphQL 端點可以從後台來源連到。
>   - 原本依賴「GraphQL 經後台來源連不到」的部署，要從 `frontend/nginx/default.conf.template` 拿掉
>     `/graphql` 的 `location` 區塊。
>   - 存取規則是 API 自己的：誰能讀、誰能寫由 API 決定，`GraphQl:ExposeSchema` 管 introspection 與
>     schema 路由。沒有關掉這個端點的設定。
> - 授權儲存成功會讓角色的 `version` 加 1，所以在 `PUT /api/items/role/{id}` 回帶 `version` 的 API
>   用戶端，要改用新的值：
>   - 呼叫 `PUT /api/roles/{id}/permissions` 之後，從回應的 `meta.version` 取值，或重新讀取角色。
>   - 帶著授權儲存前讀到的 version 去更新，會回 `409` `VERSION_CONFLICT`。
> - `IPermissionGrantStore.ReplaceAsync` 多了預期版本，並回傳角色的新版本。
>   - 回傳 `Task<long?>`，原本是 `Task`；`long? expectedVersion = null` 放在 `grants` 與
>     `CancellationToken` 之間。
>   - fork 的實作要拿 `expectedVersion` 與角色的 `Version` 比對，並用單一條件式更新把它加 1，這是
>     這次儲存的第一個語句。兩者不同就丟 `ConcurrencyConflictException`，角色不存在回 `null`，
>     其餘回傳新版本。
>   - 原本以位置引數把 token 放在第三個位置的呼叫端，改用名稱 `ct:` 傳入，或放到第四個位置。
> - API 映像改為針對特定 runtime 發布，所以直接使用隨附 `Dockerfile` 的 fork 不需要做任何事，改過它的
>   fork 要檢查下面三點，原生檔與 runtime 映像不符時，建置會停下並顯示訊息。
>   - musl（alpine）的 runtime 階段，建置階段要用 musl 的 runtime identifier，`linux-musl-x64` 或
>     `linux-musl-arm64`；隨附的對應只產生 `linux-x64` 與 `linux-arm64`。
>   - 把建置階段釘在建置主機平台（`FROM --platform=$BUILDPLATFORM`）的，必須針對目標平台發布；
>     `Dockerfile` 讀 `TARGETARCH` 來取得目標。
>   - `/app/runtimes/` 底下的路徑不存在；原生檔放在 `/app`。

### 新增

- 多租用戶的 `Authority` 只設 `AllowedEmailDomains`、沒設 `AllowedTenantId` 時，啟動記一則警告，點名
  提供者的 id，不含網域；主機照常啟動。
- `PUT api/roles/{id}/permissions` 可帶選填的查詢參數 `version`：角色已被改過就回 `409`
  `VERSION_CONFLICT`，回應用 `meta.version` 帶上角色的新 `version`（見
  [第 13 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/13-rest-endpoints)）。後台的角色表單與權限矩陣共用同一個 version，彼此不會衝突；
  其間若有其他管理員儲存過這個角色，儲存時會看到表單的衝突提示。
- 新增的公開成員：
  - `DeadlockVictim`（`Struo.Infrastructure.Persistence`）、`DomainErrorMap.IsDeadlockVictim` 與
    `DomainErrorMap.DeadlockMessage`。
  - `SelfReferenceCycleGuard.LockMovedRowAsync` 與型別 `SelfReferenceMove`。
    只有 `LockMovedRowAsync` 會建立它。
  - `PasswordProof`（`From`、`Matches`）、`IAuthService.ConfirmUnchangedAsync`、
    `IUserSessionStore.RemoveByTicketKeysAsync`、`IImageVariantCache.RemoveAllForFileAsync`、
    `FileService.ExistsAsync` 與 `DiskImageVariantCache.RunMaintenance`，各自的用法見破壞性變更。
  - `StruoCmsCommands.TryReportStartupFailure`：回報指令執行時的 `MetadataException` 啟動失敗，用法
    見修正。
  - `ForkHost.StartAsync` 與 `ForkHost.StartupErrorAsync`（`Struo.Tests.Support`）多了選用參數
    `environment`，這是二進位層級的變更；參照 `Struo.Tests.Support` 的測試專案要重新編譯。
  - `HostIsolation.RemoveUserSecrets`、`HostIsolation.IsUserSecretsSource`、
    `HostIsolation.UserSecretsSources` 與 `TestHostEnvironment.EmptyAppDataRoot`
    （`Struo.Tests.Support`），第一個的用法見破壞性變更。
  - `EntityAccessors.AttachTranslations`（`Struo.Application.Query`，選用的 `init` 屬性，預設
    `null`）：自己實作 `IRelationExpander` 的 fork，對每個目標集合、每一組它展開的列呼叫它一次，
    展開出來的列才會帶 `translations`；同一組父列上展開的關聯可以合成一次呼叫，帶巢狀 `deep` 的
    關聯往下展開的那一組另算。既有的建構與三個值的解構照常編譯。
  - `VersionedSuccessEnvelope`、`VersionMeta` 與 `Envelope.Versioned`（`Struo.Api.Http`）：
    `meta` 只帶 `version` 的成功信封；動作把它放在 `ObjectResult` 裡回傳時，會原樣送出，外面不會
    再多包一層。
  - `IItemRepository` 的四個成員：`GetByIdLockedAsync`、`CountTrashedWhereInAsync`、
    `SetForeignKeyNullForTrashedAsync`、`IsForeignKeyNullable`。

  自己實作或包裝 `IItemRepository` 的類別必須實作或轉送這四個成員，見破壞性變更。
- 後台映像新增環境變數 `CLIENT_MAX_BODY_SIZE`，設定 nginx 的 `client_max_body_size`，只套用在上傳路
  徑 `POST /api/files`；其他路徑維持原本固定的 `32m`。`frontend/Dockerfile` 裡的預設值是 `32m`。
  `docker-compose.yml` 從新增的 `STRUO_CLIENT_MAX_BODY_SIZE`（也列在 `.env.example`，預設 `32m`）傳
  進來。調高 `Struo:Files:MaxUploadBytes` 時要一起調（見[第 20 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/20-deployment)）。
- 兩個映像都帶著各自第三方元件的授權（宣告的授權不是 MIT、ISC、BSD 或 0BSD 的元件，附授權條款，不寫
  版本號）：API 映像放在 `/app/THIRD-PARTY-NOTICES.md`（儲存庫根目錄的 `THIRD-PARTY-NOTICES.md`），
  後台映像放在網頁根目錄之外的 `/usr/share/licenses/struo-admin/THIRD-PARTY-NOTICES.md`（新增
  `frontend/THIRD-PARTY-NOTICES.md`）。fork 增減元件時要更新檔案。這些檔案不列授權為 MIT、ISC、BSD
  或 0BSD 的元件。

### 變更

- API 映像只帶自己所在平台（`linux-x64` 或 `linux-arm64`）的原生檔，SQLite 與 libvips 放在 `/app`
  的組件旁邊，不再帶 `/app/runtimes/` 底下所有平台的檔案。Windows 的
  `Microsoft.Data.SqlClient.SNI` 不在映像裡。`/app` 目錄由約 279 MB
  縮小到約 78 MB（amd64）。
- 後台映像的 runtime 階段改用官方 `nginx` 映像 `nginx:1.30.7-alpine`，不再用
  `nginxinc/nginx-unprivileged`。容器的執行方式不變：以 `nginx` 使用者（uid 101）執行、監聽
  `8080`、pid 檔與暫存目錄在 `/tmp`。主設定檔改為 repo 內的 `frontend/nginx/nginx.conf`。唯一的差異
  在映像中繼資料：多列了從基底映像繼承的 `80` 埠，沒有任何東西監聽，從映像中繼資料取得埠號的代理或
  編排工具必須明確指定 `8080`。

### 修正

- GraphQL 讀出的 `Time` 欄位，值帶著主機時區的偏移量（寫入 `05:06:07Z` 讀到 `05:06:07.000+08:00`），
  所以主機不在 UTC 時，GraphQL 用戶端看到的時刻與 REST 用戶端不同；現在是以 `Z` 結尾的 UTC 時刻，
  `Repeater` 子欄位、`translations` 與 facets 裡也一樣。
- 0.30.1 的 GraphQL 裡，`Date`、`DateTime` 欄位的值在 `translations` 項目與 facet 值裡，印法和
  欄位本身不同；對不是 `TimestampWithTimeZone` 的欄位取彙總的 `min`、`max` 也是。欄位本身印
  `2026-03-04` 或 `2026-03-04T05:06:07.25Z`，這些位置印成 `2026-03-04T00:00:00` 與
  `2026-03-04T05:06:07.25`；PostgreSQL 上 `TimestampWithTimeZone` 欄位的 facet 印的是主機當地
  時間加偏移量，主機在 UTC+8 時以 `+08:00` 結尾。現在都跟欄位本身一樣，對關聯集合的欄位做
  facet（例如 `categories` 上的 `articles.publishedAt`）也是。
- GraphQL 的輸入型別會是空的時候，主機在啟動時停下，訊息點名集合、不計入的欄位與改法；
  `Repeater` 則點名集合與屬性。下列情況都算：
  - 集合沒有任何 GraphQL 寫得進去的欄位，也沒有多對一或多對多的關聯：欄位全是稽核欄位、
    `Hidden = true`、`ReadOnly = true`，或介面是 `Hidden`、`Divider`、`Password`，或只能翻譯。
    加一個寫得進去的欄位或這類關聯。
  - 集合有翻譯 sidecar，可翻譯欄位卻全寫不進去。至少讓一個可翻譯欄位不設 `Hidden = true`、
    `ReadOnly = true`，介面不是 `Hidden`、`Divider`、`Password`。
  - `Repeater` 的子欄位全是 `Hidden = true` 或 `ReadOnly = true`，不論 `Repeater` 本身有沒有設
    `Hidden = true`。讓一個子欄位寫得進去，或拿掉那個 `Repeater`。

  0.30.1 在這些情況停在讀不懂的函式庫例外，它的訊息含下面這一行：

  ```
  Type 'System.Collections.Generic.IReadOnlyDictionary`2[System.String,System.Object]' does not have a default constructor
  ```
- emoji 這類補充平面字元寫進字串欄位時，在 MySQL 與 MariaDB 上回 `500`：寫入失敗並出現
  `Incorrect string value`，篩選或搜尋拿它比對欄位則出現 `Illegal mix of collations`。欄位當時是
  utf8mb3。新資料庫與升級後的核心資料庫現在存得進去也比對得了；既有資料庫與 fork 自己的表怎麼轉換見
  破壞性變更。
- `_ends_with` 的值以一個反斜線結尾，在 PostgreSQL 上回 `500`，因為資料庫拒絕這個樣式。現在回
  `200`，比對文字以反斜線結尾的列。
- 可翻譯欄位上的 `filter[title][_eq]=null&locale=en`、`deep` 篩選裡的 `_eq: "null"`，以及 `locale`
  參數等於一個名為 `null` 的啟用語言代碼，在每個後端都回 `500`，原因是組出的子查詢少一個 `AND`。現在
  它們跟任何其他值一樣比對文字。沒有對應啟用語言的 `locale`（`null` 也一樣）回 `400`。
- `POST /query` 的 body，`search`、`limit`、`offset` 的 JSON 種類不對，`sort` 或 `fields` 含非字串
  元素（這四個在 `deep` 裡也一樣），body 不是 JSON 物件，`_and`、`_or` 的元素不是物件，或篩選的欄位
  名稱、運算子名稱、`deep` 的關聯名稱、聚合運算名稱，以及解析器讀的字串值含落單的代理字元，以前回
  `500`。現在各自回 `400`，訊息點名欄位或運算子，或說明文字無效。
- 文字欄位的 `_eq=[null]` 請求，算列數用一個條件、取頁用另一個條件，`meta.total` 與回傳的列對不上。
  現在兩邊跑同一個條件。
- `Hidden` 介面上，型別是結構化型別的 `[CmsField]` 屬性，沒寫 `IsJson` 時由框架對映成 JSON 欄位
  （`IsJson` 加長文字），結果與寫 `[SugarColumn(IsJson = true)]` 相同，`make:migration` 輸出
  `.AsJson(Db)`。原本框架替這樣的屬性推出 `varchar(1)` 欄位（SQL Server 上是 `varchar(max)`）。
  在 SQLite、PostgreSQL、MySQL、MariaDB 與 SQL Server 上，有兩個元素的 `List<string>` 屬性寫入
  失敗，只有一個元素的讀回來是空的（SQLite 與 SQL Server 接受任何元素，PostgreSQL、MySQL 與
  MariaDB 只接受不超過一個字元的元素），`Dictionary<string, string>` 或自訂類別屬性每次寫入都
  失敗。表若已有這樣的欄位，要寫一支 migration 改成長文字：`migrate:check` 在 PostgreSQL、MySQL 與
  MariaDB 上把 `varchar(1)` 欄位報成錯誤，SQLite 不比對型別，SQL Server 的 `varchar(max)` 只報警告。
  原本寫進去的列存的不是 JSON 文字：在 SQLite 與 PostgreSQL 上存的是元素文字，SQLite 上空清單則
  存 `-1`，現在的版本讀不了。讀取之前要把這樣的列改寫成 JSON：存著該元素的 JSON 陣列會保留它，`[]`
  則丟掉它。已標 `IsJson` 的屬性不變，`[Navigate]` 與 `[CmsTranslations]` 的清單沒有 `[CmsField]`，
  不受影響。
- 主機因 `MetadataException` 建不起來，而命令列帶了指令時，印出一行 `<指令> failed: <訊息>` 並以 1
  結束，不帶 stack trace，也不寫 log。指令是 `migrate`、`migrate:status`、`migrate:preview`、
  `migrate:baseline`、`migrate:check`、`make:migration`、`files:sweep`、`auth:unlock` 任何一個；
  `MetadataException` 包括本版新增的欄位宣告檢查、載入不了的內容組件與重複的集合名稱。其他啟動例外
  照舊走通用的 `catch`。fork 自己的 `Program.cs` 要照範本改兩處，否則訊息只會連同 stack trace 記在
  log 裡：

  ```csharp
  MigrationCliInvocation? cli = null;
  try
  {
      cli = MigrationCli.Parse(args);   // 原本是 var cli = MigrationCli.Parse(args);
      // ... 其餘不變
  }
  catch (Exception ex) when (StruoCmsCommands.TryReportStartupFailure(cli, ex, Console.Error))
  {
      Environment.ExitCode = MigrationCli.Failure;
  }
  catch (Exception ex)
  {
      // 原有的 Log.Fatal 與 Environment.ExitCode = 1 不變
  }
  ```

  `make:migration --entity` 遇到掃描器沒檢查過的 entity、而欄位對映拒絕它時，也印出訊息並以 1 結束。
  掃描器看不到的 entity 上，多值介面加 `[ColumnShape]` 的拒絕，例外型別由
  `InvalidOperationException` 改成 `MetadataException`。
- 密碼登入與外部登入只接受儲存的 email 與送來的 email 去除前後空白並轉小寫之後逐字相同的帳號。
  MySQL、MariaDB 與 SQL Server 的預設定序會把某些拼法視為相同（重音、全形、不可見字元，各後端
  不同），變體因此能登入同一個帳號，登入鎖定的計數卻落在另一個鍵上，鎖定擋不住它。現在變體的
  登入和查無此帳號的回應、驗證成本與節流計數都相同；外部登入以 `external_login_AccountMismatch`
  導回登入頁，不連結也不建立帳號。建立與修改使用者的重複檢查照舊用定序比對，仍回 `409`。
  PostgreSQL 與 SQLite 在預設定序下本來就不受影響。
- 寫入時的翻譯欄位名，以及巢狀排序（REST 的 `deep` 裡的 `sort`、GraphQL 的巢狀 `sort` 參數）的欄位名，
  驗證時不分大小寫，之後卻以請求的拼法進入程序層級、只增不減的屬性快取，每多一種大小寫就多一個項目。
  現在改用中繼資料的拼法，快取項目數不再隨請求增加；回應內容不變，只有翻譯欄位的值、格式與長度
  錯誤，在訊息與 `details[].field` 裡以中繼資料的拼法點名欄位。
- 工作階段續期時快取失敗，原本讓觸發續期的那個請求失敗，現在只記一則警告（內容是票證的 key，
  不含票證內容），請求照常回應，工作階段維持原本的到期時間。登入、讀取與登出時的快取失敗照舊
  讓請求失敗。
- 欄位沒有長度可言（`[ColumnShape(ColumnShape.LongText)]`、`IsJson = true`、明寫 `ColumnDataType`
  又沒有 `Length`）的 `Text` 類 `string` 欄位，原本寫入時被限制在 255 字元，欄位其實放得下更多。
  現在跟其他沒有長度的欄位一樣不設上限，要有上限就在欄位上設 `MaxLength`；`ColumnDataType` 旁有
  `Length` 時，上限就是那個 `Length`。
- 清除一個資料夾時，垃圾桶裡原本放在其中的檔案不會被動到：復原那個檔案，`folderId` 指向不存在的
  資料夾，檔案既不在媒體庫根目錄，也不在垃圾桶。現在清除會清掉那個外鍵，復原的檔案出現在根目錄。
  所有外鍵可為 `null` 的 `Restrict` 關聯都一樣，透過 `DELETE /api/files/{id}?purge=true` 清除檔案
  也一樣。
- 樹狀集合（例如媒體資料夾）裡兩個方向相反的同時搬動，可能都通過循環檢查，讓兩個資料夾互為父層。
  現在檢查會鎖住整條父鏈，其中至多一個成功，另一個回 `400` 或 `409`。
- 撤銷使用者全部工作階段（改密碼、刪除使用者）時，原本在列出鑰匙之後才寫入的工作階段，索引列會
  跟著被整批刪掉；那個工作階段留在快取裡、之後的撤銷又找不到它，撤銷不掉。現在撤銷只刪列出並
  撤銷的那些鑰匙的索引列。密碼登入也補上另一半：工作階段寫入後重讀儲存的密碼雜湊，跟驗證密碼時
  用的不同（或使用者不在、已停用），就撤銷剛建立的工作階段，回應不帶 session cookie，登入以
  `401` `Invalid credentials.` 失敗，跟密碼錯誤相同；這次登入的嘗試照一般失敗登入保留在節流計數裡，
  成功登入才清除計數。比對的是密碼雜湊，不是 `version`，其他欄位的編輯不影響登入。外部（OIDC）登入
  沒有密碼可比對，只受惠於撤銷端的修正。
- 對自有的可翻譯欄位做 facet 或 `count` 彙總，原本回 `500`；現在 facet 與每一個彙總 op 都回
  `400`，訊息點名欄位與集合，見[第 11 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/11-query-advanced)。經由關聯取得的可翻譯葉欄位
  （`articles.title`）的 facet 不受影響。
- 在 SQL Server 上，同一個行程裡對一個 `datetime` 欄位做 facet，再對另一個集合上、帶時區的
  `datetimeoffset` 欄位做 facet（或反過來），後做的那個原本回 `500`，現在兩個順序都回該欄位的值。
- 永久刪除檔案時，圖片轉換的快取變體原本留在磁碟上，直到被容量淘汰；現在資料列刪掉後會一併刪除該
  檔案的所有變體（失敗只記警告，不影響刪除）。寫入某個 `version` 的變體時，同一個檔案其他 `version`
  的變體也會刪掉。寫入用的暫存檔原本不計入容量、也從不刪除，現在超過一小時的暫存檔在啟動時與每次
  容量清理時刪除，且不計入容量。轉換進行當中檔案被永久刪除時，剛寫入的變體也會被移除。快取只清掉處
  理請求的那個副本的本機磁碟，其他副本的變體留到被淘汰。
- 0.30.1 的 REST 寫入裡，不可為 null 的字串欄位若在建立時收到 `null`、建立時沒帶又沒有初始值，或更新
  時收到 `null`，會回 `500` `INTERNAL_SERVER_ERROR`，資料庫的 NOT NULL 錯誤只出現在伺服器日誌。
  現在回 `400` `BAD_USER_INPUT`，訊息是 `Field '{name}' is required.`，規則見
  [第 5 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/05-collections)。
  GraphQL 的建立與更新、還原、結構化型別欄位、翻譯欄位與多對多 payload 欄位也一樣；翻譯欄位的訊息
  是 `Required translation field '{name}' is missing for locale '{locale}'.`，payload 欄位的是
  `Relation '{relation}', target '{id}': Field '{name}' is required.`
- `deep` 展開出來的物件沒有 `translations`：0.30.1 的 REST 單筆（含 `?locale=`）與清單，一對多展開出
  來的列都沒有這個鍵，GraphQL 一對多的 `translations` 回空陣列，而同一筆當根查詢時兩者都有。目標
  集合有翻譯 sidecar 時，REST 單筆、清單、`POST .../query` 與 GraphQL 展開出來的每一列（每一層，
  一對多、多對一、多對多）現在都帶 `translations`，形狀、`?locale=` 的嚴格篩選與隱藏欄位的省略都
  跟根層相同。根層那一列自己的 `translations` 與它的那一條翻譯查詢不變，根層的回應則多了巢狀的
  `translations`，因此變大。每個有 sidecar 的目標集合，對每一組被展開的列多跑一條翻譯查詢（同一組
  父列上指向同一個目標集合的關聯共用，帶巢狀 `deep` 的關聯往下展開的那一組另算），次數跟列數無關。
- 0.30.1 的管理介面把網址列裡的項目 id 解碼後原樣接進請求路徑：開啟 `<id>%3Fpurge=true` 這樣的
  連結，按「刪除」會變成永久刪除而不是移到垃圾桶；id 帶 `%2F..%2F` 會讓請求打到別的集合。
  現在 id 一律編碼成單一路徑片段，id 裡的 `?` 與 `/` 只是 id 的一部分。
- 0.30.1 的 JSON 欄位（含多對多關聯每一列的 JSON payload 欄位）在內容無法解析時仍可儲存，送出的
  是上一次能解析的值；第一次編輯就不合法時，離開頁面或關閉分頁也不會提醒。現在儲存不送出請求並
  把焦點移到該欄位，欄位的錯誤訊息跟著輸入框裡的文字，文字合法後就消失，離開時會詢問；切換語系
  分頁後文字與錯誤仍在。重新載入最新版本、還原後重新載入與重新載入項目會捨棄這段文字，移除關聯
  那一列也會。
- 0.30.1 的管理介面有些操作在進行中可以再觸發一次，各會再送出一次請求。現在進行中的第二次觸發會被
  忽略：
  - 儲存項目：只有一個單行文字欄位的集合，在新增頁連按兩次 Enter 會建立兩筆；請求成功後、下一頁
    開啟前，儲存按鈕也已恢復可按。現在儲存期間表單的輸入欄停用；建立成功後若列表頁開不起來，會
    改開新項目的編輯頁，不會再送出一次。
  - 刪除項目：確認刪除後、請求進行中可以再刪一次。
  - 建立媒體資料夾：再開一次對話框，或按住 Enter。現在建立進行中「新增資料夾」按鈕停用。
  - 登入：請求成功後、下一頁開啟前可以再送出一次。
  - 儲存權限矩陣：矩陣儲存進行中可以再按表單的儲存；這時勾選的格子會被回應蓋掉。現在儲存進行中
    不能勾選。
- 0.30.1 的角色表單裡，另一位管理員取消角色的超級管理員身分後，按「重新載入最新版本」或還原後
  重新載入，權限矩陣顯示的表格沒有任何授權，而不是伺服器上的授權；在這個畫面勾選一格並儲存，會
  把所有已存的授權換成只有那一格。現在矩陣跟著角色與它的超級管理員狀態重新載入，載入期間不顯示
  表格、不能儲存。
- 在 0.30.1，後台映像的 nginx 只轉發 `/api/*` 與 OIDC 回呼路徑，所以經映像打 `POST /graphql` 回
  `405`，`GET /graphql` 回 SPA 頁面：照[第 20 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/20-deployment)的建議不公開 API 埠的部署，連不到
  API 的 GraphQL 端點。映像現在轉送 API 在 `/graphql` 底下提供的路徑：`/graphql`（連同查詢字串），以
  及 `GraphQl:ExposeSchema` 開啟時的 `/graphql/schema` 與 `/graphql/schema.graphql`，不分大小寫，做
  法與 `/api/*` 相同。其他以 `/graphql` 開頭的路徑仍然拿到 SPA 頁面。
- 在 0.30.1，`Struo:Files:MaxUploadBytes` 調不過伺服器預設的請求本文上限 30,000,000 bytes：請求本文
  超過它的上傳，不管這個鍵設多少，都回 `400` `VALIDATION`，訊息含
  `Request body too large. The max request body size is 30000000 bytes.`；後台映像的 nginx 也以寫死
  的 `32m` 擋掉更大的本文。上傳端點的請求本文上限現在是 `MaxUploadBytes` 再加 64 KiB 的 multipart 外
  框（其他端點維持各自的上限），超過的本文回 `413` `PAYLOAD_TOO_LARGE`，`error.details[0].maxBytes`
  帶著上限，和超過鍵的檔案一樣。沒有檔案寫入權限的呼叫端在讀本文之前就收到 `403`。讀不出來的請求表單
  （沒有 boundary、本文被截斷、表單值太多）回 `400` `BAD_USER_INPUT`，訊息是
  `The request form could not be read.`，原本回的是 `400` `VALIDATION`，訊息是表單讀取器的文字；原因
  會以 Warning 記錄一次。nginx 的上傳上限取自 `CLIENT_MAX_BODY_SIZE`。
- 在 0.30.1，`THIRD-PARTY-NOTICES.md` 把 libvips 的授權寫成 LGPL-2.1-or-later，而 `NetVips.Native`
  套件宣告的是 LGPL-3.0-or-later；它還寫了已經過期的釘住版本、漏了 `Isopoh.Cryptography.Argon2` 的
  CC BY 4.0 署名與 API 映像裡其他非 MIT 元件的授權，而且不在映像裡。現在它列出這些元件、原文收錄
  `NetVips.Native` 附的內含程式庫表與它所依據的授權全文，不寫版本號。
- 0.30.1 裡，兩位管理員同時儲存同一個角色的權限矩陣不會衝突：後存的蓋掉先存的授權，沒有任何
  警告。現在儲存會比對角色的 `version`：版本過時就回 `409` `VERSION_CONFLICT`、什麼都不寫，後台
  顯示表單的衝突提示與「重新載入最新版本」。

### 安全性

- 對 `/signout-oidc-{id}` 不帶任何參數的 GET，就會清掉目前的工作階段 cookie 並結束伺服器端的工作階段，
  任何頁面都能用一個跨站的請求把已登入的使用者登出。這個端點已移除，見破壞性變更。
- nginx 1.30.7（後台映像現在採用的版本）修掉六個 CVE：CVE-2026-113425（mail proxy）、
  CVE-2026-121810（HTTP/3）、CVE-2026-123007 與 CVE-2026-123633（HTTP/2）、CVE-2026-118899
  （TLS）與 CVE-2026-123634（resolver）。映像的樣板在這些裡面只用到 `resolver` 指令，沒有設定
  mail proxy、TLS、HTTP/2 或 HTTP/3，所以只有 CVE-2026-123634 碰得到。

## 0.30.1 — 2026-11-11

### 新增

- `Query:MaxInValues`（預設 `500`，最多 `900`）限制一次 REST 請求或一個 GraphQL 集合查詢欄位裡所有
  `_in` 與 `_nin` 的值：根層 `filter`、關聯量詞與 `deep` 篩選一起算，查詢字串的清單一個逗號分隔的
  元素算一個。超過回 `400`。
- `Query:MaxRelationLinks`（預設 `1000`）限制一次寫入時單一多對多關聯收下的 id 數。陣列更長回
  `400`，什麼都不會寫入；還原修訂不受此限。

### 變更

- `Struo.Infrastructure` 的 `Microsoft.Extensions.Caching.Memory` 改用 `Directory.Packages.props` 裡
  的版本，和其他套件一樣。
- 篩選值不是欄位的型別時回 `400` 並點名欄位，適用於 `_eq`、`_neq`、`_gt`、`_gte`、`_lt`、`_lte`、
  `_in` 與 `_nin`：整數收到 `abc`、超出型別範圍的數字、浮點收到 `NaN`、不是日期時間的文字。這些
  情況多半是資料庫丟出的 `500`，不是日期時間的文字則被當成文字比較。型別不在 `Guid`、`int`、
  `long`、`short`、`byte`、`bool`、`decimal`、`double`、`float`、`DateTime`、`DateTimeOffset`、列舉與
  `string` 之內的欄位，`_in` 與 `_nin` 回 `400`。數字一律以小數點為小數分隔，布林是 `true`、
  `false`、`1` 或 `0`。
- 文字欄位的 `_in` 與 `_nin` 把每個值綁成參數。`""` 元素比對空字串，JSON 陣列元素裡的逗號留在元素
  內，`null` 與 `[null]` 是純文字（`[null]` 原本是 `500`），含反斜線的值在 MySQL 與 MariaDB 上能用
  （原本是 `500`）。清單裡重複的值只綁一次。
- 空的 `_in` 不符合任何列，空的 `_nin` 不加條件；文字欄位上空的 `_nin` 原本會排除值為空字串或
  `NULL` 的列。兩種清單裡有 `null` 元素都回 `400`。查詢字串的空值 `filter[code][_in]=` 是空清單。
- `_or` 群組裡文字欄位的 `_nin` 回 `400`，訊息說明要改放根層或 `_and`；`_or` 裡文字的 `_in` 照常
  運作。
- 文字欄位的 `_in` 與 `_nin` 收文字。數字或布林元素，或拿數字或布林代替清單，回 `400` 並點名
  欄位。拿字串代替清單時是一份逗號清單；JSON 物件不論是元素或代替清單，都以原始 JSON 文字比對。
  其他型別欄位上查詢字串清單的空元素（`1,,2`、`,`）也回 `400`。
- 多對多寫入的 id 會先轉成目標主鍵的型別：`Guid` 主鍵收到數字、或不是 `Guid` 的文字，回 `400`；
  `1` 與 `"1"`、或同一個 `Guid` 的兩種寫法，指的是同一個 id。

### 修正

- 篩選同時點名一個欄位，和另一個名稱是它加上尾端數字的欄位（`address` 與 `address2`），可能把同一
  個值綁給兩者：PostgreSQL 靜靜回傳錯的列，其他後端以 `500` 失敗。現在回 `400` 並點名這兩個
  欄位，而且只有參數名真的重複才會：`address` 與 `address2` 出現在名稱互不相撞的查詢裡，照常
  運作。

### 安全性

- `_in` 與 `_nin` 篩選運算子把值直接寫進 SQL 文字，精心構造的值能改變整句語句。數字欄位上這兩個
  運算子都受影響，布林欄位只有 `_in`，MySQL 與 MariaDB 上的文字欄位也受影響。任何能讀取該集合的
  呼叫端都能送出，集合公開時連匿名呼叫端也行；REST、`POST .../query` 與 GraphQL 都可達，`deep`、
  `_some`／`_none`、facet 與 aggregate 的篩選裡也可達。它能取回被篩選或軟刪除藏起來的列、讀取其他
  資料表，並執行額外的語句。已在 SQLite、PostgreSQL、MySQL 與 MariaDB 上重現；SQL Server 沒有測試。
- 多對多寫入的 id 陣列混用數字與文字時，會到達同一個查詢。呼叫端需要的是宣告該關聯的集合的寫入
  權限，不需要目標集合的權限。
- 從 0.7.0（最舊的 tag）起的每個版本都受影響，查詢出自篩選轉譯器本身。升級即修正，沒有設定可以
  關閉它。
- `Microsoft.AspNetCore.*` 與 `Microsoft.Extensions.*` 套件由 10.0.14 升到 10.0.15。
  `Microsoft.AspNetCore.WebUtilities` 10.0.14 以前的版本受 GHSA-x33c-w48q-qrgc（高）影響，這是
  ASP.NET Core 的阻斷服務公告。NuGet 稽核會因此讓 0.30.0 以前版本的還原失敗。

## 0.30.0 — 2026-11-10

> [!CAUTION]
> **破壞性變更**
>
> - 內建的 `Serilog:WriteTo` 項目不再出貨：主機改在程式裡加上 Console 與 File 這兩個 sink，依新的
>   `Struo:Logging:ConsoleEnabled`（預設 `true`）、`Struo:Logging:ConsoleFormat`（`Text`，預設，或
>   `Json`）與 `Struo:Logging:FileEnabled`（預設 `true`）。預設輸出不變。這些鍵只管格式與開關。改過
>   Console 或 File 這些鍵沒涵蓋的設定（樣板、路徑、滾動）的 fork，要把對應的 `Enabled` 鍵設成 `false`，
>   再把自己的 sink 加在 `Serilog:WriteTo` 底下，它會疊加在內建的之上。舊項目的 `Serilog:WriteTo:0` 或
>   `:1` 覆寫，不論在設定檔或是環境變數 `Serilog__WriteTo__0__...`，都必須拿掉：只設 `Args` 的會讓啟動
>   失敗，訊息是 `The configuration value in Serilog:WriteTo:<n>:Name has no 'Name' element`，設了
>   `Name` 的則會在內建的旁邊多加一個 sink。
> - GraphQL 對 `long` 欄位的篩選改用 `LongFilter`，不再是 `IntFilter`；核心裡是 `file` 的 `size` 欄位。
>   它的運算元是 `Long`，所以大於 2^31 - 1 的值能篩選，不會失敗。把這種篩選變數宣告成 `IntFilter` 的用
>   戶端要改宣告 `LongFilter`。`LongFilter` 是保留的 GraphQL 型別名稱，名為 `longFilter` 的集合會在啟
>   動時被拒絕。
> - `POST /api/items/{collection}/{id}/revisions/{n}/revert` 在 `?version=` 不是整數時，回 `400`
>   `INVALID_VERSION`，不再是 `400` `VALIDATION`。空的 `?version=`，以及 `version` 帶了兩次
>   （`?version=1&version=2`），同樣被拒絕；空的原本當成沒帶版本，所以靠它表示「沒帶版本」的用戶端要改
>   成不送這個參數。
> - `GET /api/users/{id}/effective-permissions?roles=...`，也就是預覽還沒儲存的角色選擇，要 `user` 的
>   寫入，不再是讀取。只有讀取的呼叫端得到 `403` `FORBIDDEN`；不帶 `?roles=` 的呼叫仍然只需要讀取。

### 變更

- GraphQL 的 `Int`、`Long` 或 `Float` 輸入無法轉換時，回帶穩定代碼的用戶端錯誤，不再是
  `INTERNAL_SERVER_ERROR` 或沒有代碼的型別錯誤：超出 32 位元範圍的 `limit`、`offset`、
  `revisionNumber`，以及引數、篩選運算元或 `in` 這類清單運算元的元素裡任何種類不對的值（`"abc"`、
  `true`、`1.5`），回 `BAD_USER_INPUT`；`version` 字面值例外，回 `INVALID_VERSION`。這些都不會記成未
  處理的 resolver 例外。
- JSON 請求 body 超過 `Api:MaxJsonBodyBytes` 時，REST 與 `/graphql` 的每條路徑（宣告長度或串流送出）都
  回 `413` `PAYLOAD_TOO_LARGE`，訊息是固定的 `Request body is too large.`。訊息不再帶上限；只有超過
  `Struo:Files:MaxUploadBytes` 的檔案上傳會用 `maxBytes` 回報上限。
- `/graphql` 請求以串流送 body、沒有宣告長度，而 body 因為大小以外的原因讀不出來時，回該失敗的狀態
  `400` 或 `408`，內容是一則 `BAD_USER_INPUT` 的錯誤，訊息是 `The request body could not be read.`，
  不再是 GraphQL 自己那則沒有代碼的 `400` 錯誤。
- 使用者頁的密碼區塊說明改為「工作階段與 API 存取權杖會被撤銷」，與其他處對權杖的用詞一致。
- 內建的側欄 `SidebarRail` 與 `SidebarTrigger` 的 `label` 屬性改為必填，不再有英文預設。fork 若掛
  上其中之一又沒傳 `label`，型別檢查會失敗，補上即可。
- 側欄品牌鈕與帳戶鈕不再有 `aria-label`，無障礙名稱是畫面上的文字加上只給螢幕閱讀器的用途（「，回
  到儀表板」「，帳戶選單」）；窄螢幕上帳戶名稱與角色改為視覺隱藏而不是移除。語系鍵
  `shell.brandHome`、`user.account` 由 `shell.brandHomeHint`、`user.accountMenuHint` 取代。
  設定的品牌標誌改為裝飾性（`alt=""`），因為品牌名稱一律以文字顯示在旁邊。
- 後端沒有設定連線的實機測試，以及沒有設定環境變數的 Redis、S3 測試，改為顯示略過而不是通過，略過
  原因會寫明缺的環境變數或設定鍵。`Struo.Tests.Support` 新增 `LiveBackendFact`、`LiveBackendTheory`
  與 `EnvironmentFact`，供 fork 自己的實機測試使用，並新增 `LiveSkip` 提供它們用的略過原因。

### 修正

- 後台表單中，非預設語系若只剩集合型別的空白元素（空白的 Repeater 列、鍵為空白的鍵值對、空的檔案
  ID），視為沒有內容，更新時與其他空語系一樣送出 `null`。
- 集合與媒體列表的標題筆數與分頁範圍，在第一次回應帶回總數之前保持空白，不再顯示 0；重新整理時
  沿用上次的總數。
- 媒體詳情對話框在儲存衝突後按「重新載入最新版本」，會在取到新資料前保留草稿，取到後一次換上；
  重新載入失敗時，草稿、衝突提示與重新載入按鈕都會保留。

## 0.29.2 — 2026-11-09

### 變更

- 前後端測試移除不可能失敗、或與同層另一支測試重複的測試，並補強斷言抓不到其名稱所指退化的
  測試。所有衍生的測試 host 都會釋放；不適用於目前平台或後端的測試會顯示為略過。

## 0.29.1 — 2026-11-09

### 修正

- 在 PostgreSQL 上（`STRUO_TEST_BACKEND=PostgreSQL`），`SqlSugarScopeRetentionTests` 可以通過。
  它送 200 個請求，數量少到不開 pooling 的測試連線不會撞上連線逾時。

## 0.29.0 — 2026-11-09

> [!CAUTION]
> **破壞性變更**
>
> - 寫入會讓超級管理員角色裡沒有啟用中的帳號（停用、刪除，或把最後一個移出角色）時，REST 與 GraphQL
>   都改回 `409` `LAST_SUPER_ADMIN`，不再是 `409` `CONFLICT`。對這個拒絕比對 `CONFLICT` 的用戶端要改比對
>   `LAST_SUPER_ADMIN`；訊息不變。`SuperAdminGuard.EnsureActiveSuperAdminAsync` 改拋新的
>   `LastSuperAdminException`，不再拋 `ConflictException`。
> - 檔案上傳超過 `Struo:Files:MaxUploadBytes` 時，宣告的長度超過上限改回 `413` `PAYLOAD_TOO_LARGE`，不再是
>   `400` `BAD_USER_INPUT`；串流的位元組超過上限原本就是 `413`。錯誤帶一筆 `details`：
>   `{"field":"file","message":"…","maxBytes":n}`；`ValidationDetail` 多了選用的 `maxBytes`，
>   `PayloadTooLargeException` 多了選用的欄位名與上限。`FileService.UploadAsync` 對超過上限的長度改拋
>   `PayloadTooLargeException`，不再拋 `QueryException`。

### 變更

- 後台依錯誤代碼、用介面語言說明這兩種拒絕：寫入被最後一位超級管理員規則擋下時顯示固定的一句話；上傳
  超過上限時顯示上限，數字取自 `maxBytes`。反向代理回的 `413` 沒有錯誤 body，顯示同一句話但不帶大小。
- 淺色主題的品牌色加深，白字按鈕的對比度達到 WCAG AA 的 4.5:1；次要文字也另外加深，在側邊欄與其懸停底色、卡片與淡色底上同樣達到 4.5:1。深色主題不變。

### 修正

- 更新 body 的 `version` 鍵跟其他鍵一樣不分大小寫讀取。`{"Version":"abc"}` 回 `400` `INVALID_VERSION`，
  `{"Version":<過期值>}` 回 `409` `VERSION_CONFLICT`；先前兩者都不經檢查直接寫入。同一個 body 以兩種不同
  大小寫各帶一次這個鍵，回 `400` `INVALID_VERSION`；完全相同的名稱出現兩次，跟任何重複的鍵一樣仍是 `400`
  `BAD_USER_INPUT`。
- GraphQL 超出 64 位元範圍的 `Long` 是用戶端錯誤，不是 `INTERNAL_SERVER_ERROR`：`version` 輸入欄位或
  `revert<X>` 引數上的字面值回 `INVALID_VERSION`；變數或其他任何 `Long` 回 `BAD_USER_INPUT`，也不會記成
  未處理的 resolver 例外。
- 清空項目預設語系的所有可翻譯欄位現在會儲存：選填欄位會被清除，不會默默保留舊值。必填欄位仍會擋下儲存。
- 媒體詳細資料對話框的衝突提示說明再次儲存會覆寫他人的變更，並提供「重新載入最新版本」按鈕，捨棄草稿並載入目前的檔案。
- 後台的必填檢查會把只有空白的值、以及只有空段落或換行的富文字視為空值，空的富文字會以 null 儲存。
- 列表在載入第一頁時顯示佔位列，不再先閃現「沒有資料」的空白提示。
- 記錄列表的操作欄有在地化的標題，欄位選單裡也同步顯示；側邊欄切換鈕的螢幕閱讀器標籤也已翻譯。
- 後台的必填與長度檢查改用介面語言顯示，關聯列的訊息也一樣。儲存失敗後，焦點會移到第一個有誤的控制項，必要時先切到該語言分頁；伺服器沒有指出欄位時則移到錯誤橫幅。每種欄位的控制項都標示 `aria-invalid`，並連結到對應的錯誤文字。
- 登入畫面的中文訊息把「Email」改成「電子郵件」；帳號不存在與密碼錯誤仍回同一句話。
- 沒有 `role` 讀取的呼叫端開啟使用者表單時，有效權限面板不再顯示「沒有任何權限」，而是顯示該使用者已儲存的角色所換算的結果。讀不到的關聯會用介面語言說明，面板在呼叫端無權檢視時也會明說。
- 使用者列表中停用的「已鎖定」按鈕，現在會把無法解除的原因交給輔助技術朗讀，不再只靠提示氣泡。
- 變更密碼的成功訊息會說明 API 存取權杖已撤銷，使用者變更自己的密碼時改用第一人稱的句子；中文提示文字也統一稱作「API 存取權杖」。

## 0.28.1 — 2026-11-07

### 修正

- 後台的鍵值欄位中，不是字串、數字或布林的值顯示為空白，不會顯示成 `[object Object]`。

## 0.28.0 — 2026-11-07

> [!CAUTION]
> **破壞性變更**
>
> - 系統權限整套移除。`ISystemCapabilitySource`、`IRoleCapabilityStore`、`SystemCapabilities`、
>   `SystemCapabilityCatalog`、`RoleCapability` entity、`EffectivePermissions.HasCapability`，以及
>   `IRolePermissionStore` 與 `RolePermissionData` 上與系統權限有關的成員都不存在了；`GET api/capabilities`、
>   `GET`/`PUT api/roles/{id}/capabilities` 與 `GET api/auth/me` 的 `capabilities` 欄位也一併移除。核心
>   migration `DropRoleCapabilities`（`202611060000`）會刪掉 `role_capabilities` 表與表內所有資料；
>   `migrate` 或 `Database:MigrateOnStartup` 會套用它。註冊過來源或呼叫過 `HasCapability` 的 fork，必須改成
>   對某個集合的授權來表達這個權限。
> - `GET api/login-locks?email=…` 移除。要讀登入鎖定，用 `POST api/login-locks/query`，需要 `user` 集合的
>   讀取授權；`DELETE api/login-locks?email=…` 需要 `user` 的寫入授權。`login.unlock` 系統權限不再存在。
> - `user`、`role`、`permission`、`userRole` 是一般集合：不再宣告 `AdminOnly`。權限矩陣可以授予角色 `user`
>   與 `role` 的讀取、寫入或刪除，原本只有超級管理員能用的端點改為接受這些授權：`POST api/users`、重設別人的
>   密碼、核發與撤銷存取權杖（`user` 的寫入），讀取權杖狀態與 `effective-permissions`（`user` 的讀取），以及
>   角色權限端點（`role` 的讀取與寫入）。`userRole` 沿用 `user` 的授權，`permission` 沿用 `role` 的；兩者都沒有
>   矩陣的列，存在這兩個名稱底下的授權會被忽略。不是超級管理員的呼叫端，對超級管理員帳號或角色、以及指派
>   超級管理員角色，一律得到 `403`。見[第 17 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/17-roles-and-permissions)與
>   [第 13 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/13-rest-endpoints)。
> - `Role.IsSuperAdmin` 唯讀。沒有任何請求能設定或取消它：帶著它的 body 會被接受，欄位則被忽略。內建的
>   `admin` 角色就是超級管理員角色，透過 API 建立的角色不可能是。
> - 超級管理員角色不能被刪除（`409` `CONFLICT`），超級管理員角色裡最後一個啟用中的帳號，不能被移出角色、
>   停用或刪除（`409` `CONFLICT`），寫入會被回復。`AdminOnly` 屬性仍保留給 fork 用在自己的集合上。
> - 內建的 `public` 角色任何人都不能刪除，超級管理員也一樣（`409` `CONFLICT`）。它比照超級管理員角色保護：
>   不是超級管理員的呼叫端，更新、復原或還原它、變更它的權限授權，或把角色命名為 `public`，即使持有 `role`
>   的授權也得到 `403`。原本讓非超級管理員編輯公開授權的部署，必須把這項工作交給超級管理員。
> - JSON body 的頂層屬性出現同一個名稱兩次時，項目的建立與更新路徑回 `400` `BAD_USER_INPUT`；送過這種 body
>   的用戶端，必須讓每個屬性只出現一次。

### 新增

- `[CmsRelation(HelpText = "...")]` 可為關聯設定一行說明。`/api/schema` 以關聯的 `helpText` 帶出（未設定時為
  `null`），後台在關聯輸入框下方顯示，每種介面都適用。
- 使用者清單多了「登入鎖定」欄：每頁一次查詢，每個帳號一顆按鈕：停用的「未鎖定」、能解除的呼叫端看到
  「解除鎖定 (m:ss)」（按下會先確認），否則是停用的「已鎖定 (m:ss)」；時間每秒倒數，鎖定到期時會再查詢該頁。

### 變更

- 後台中，junction 帶有 payload 欄位或 `SortField` 的 `TagSelect` 關聯，其連結編輯器是同一個欄位：一個有框線的
  方塊，裡面有標題列、每個連結一列，最後一列是外框按鈕「新增 {目標}」；上方原本的通用說明行已移除；窄螢幕上各列直向
  堆疊，第一列的上移與最後一列的下移會變灰。
- 後台側邊欄頁尾顯示版本與「Struo CMS」，後者連到 GitHub 儲存庫。

### 升級說明

持有 `login.unlock` 的角色會隨資料表一起失去它。要讓同一批人繼續能解除登入鎖定，在權限矩陣給他們的角色
`user` 的讀取與寫入；這也會讓他們能管理一般帳號，見[第 17 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/17-roles-and-permissions)。超級管理員帳號的
鎖定仍然只有超級管理員能解除。

## 0.27.0 — 2026-11-06

> [!CAUTION]
> **破壞性變更**
>
> - JSON 請求 body 超過 `Api:MaxJsonBodyBytes`（預設 4 MB）時，回 `413`，錯誤代碼 `PAYLOAD_TOO_LARGE`。
>   範圍是每個收 JSON 的 REST 端點與 `POST /graphql`；檔案上傳仍由 `Struo:Files:MaxUploadBytes` 限制。
>   會送出大於 4 MB 的 JSON body 的用戶端，必須調高這個鍵（`Api__MaxJsonBodyBytes`）。見
>   [第 4 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/04-configuration)與[第 12 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/12-rest-conventions)。

### 新增

- 每個 REST 錯誤信封帶 `error.traceId`，每則 GraphQL 錯誤帶 `extensions.traceId`：該請求的 trace id，
  請求日誌與該請求記下的錯誤日誌記的是同一個 id。主控台與檔案兩個日誌 sink 都在每則訊息前印出它。
  後台在伺服器錯誤（`5xx`）時顯示它，位置是錯誤訊息，以及錯誤 toast 的細節行。見
  [第 12 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/12-rest-conventions)與[第 14 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/14-graphql)。
- `Api:MaxJsonBodyBytes`，即上述的 JSON body 上限。值必須大於 0，否則啟動失敗。

### 修正

- 後台項目編輯器中，伺服器上為 `null` 且保持空白的文字類欄位，在你儲存其他欄位時仍保持 `null`。
  你自己清空的欄位則儲存為空字串。
- API 映像在建置時升級作業系統套件，所以基底映像尚未納入的修正，
  例如 `apt` 的那個，每次建置都會包含。

## 0.26.0 — 2026-11-05

> [!CAUTION]
> **破壞性變更**
>
> - `IPermissionGrantStore` 與 `IRoleCapabilityStore` 各新增成員
>   `Task DeleteForRoleAsync(Guid, CancellationToken)`；fork 自己的實作要補上才能編譯。

### 新增

- [第 24 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/24-upgrading-from-0-8)說明 fork 有多個在 migration 出現之前建好的資料庫時怎麼做：
  先把它們全部 baseline，再加入第 4 步以外的 fork migration，因為之後才加入的 migration，
  在之後才 baseline 的資料庫上會被記成已套用、但不執行。
- [第 20 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/20-deployment)說明怎麼繼續信任直接對外的 admin 容器：把它的 nginx 改成轉送 `$scheme`。
  沒做這個修改就不要把它列為受信任的代理，因為它的 nginx 會把用戶端送來的 `X-Forwarded-Proto`
  原樣帶過去；此時 API 對每個用戶端看到的都是 nginx 的位址，每 IP 登入限流由所有用戶端共用。

### 變更

- 可翻譯欄位超過 `MaxLength` 時回 `400`，`error.details` 帶 `field` 與 `locale`，與其他翻譯錯誤一
  致；訊息文字不變。後台項目編輯器中，非預設語言的分頁一旦有內容，其必填欄位就會顯示星號，伺服器
  對送出的語言本來就要求這些欄位。見[第 7 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/07-i18n)與[第 12 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/12-rest-conventions)。

### 修正

- 刪除角色時，會在同一個交易裡一併刪除它的權限與系統權限列。它的使用者角色列則經由
  `User.Roles` 關聯一起刪除。

## 0.25.0 — 2026-11-05

> [!CAUTION]
> **破壞性變更**
>
> - 寫入時送出不符規則的 `Email` 或 `Url` 值，或不在選項內的頂層 `Select` 或 `Radio` 值，回
>   `400 BAD_USER_INPUT` 且不寫入任何東西。翻譯值與 `Repeater` 的列也適用。已存的值在寫入送出
>   該欄位之前不會檢查。fork 若在 `Url` 欄位存相對路徑，要把該欄位改成 `Text`。
> - 後台項目編輯器存檔時會送出所有欄位，所以含有這些規則不接受的值的項目，要先修正該值才能存檔，
>   還原到含有這種值的版本也會失敗。email 不符規則的使用者也是如此。
> - `POST /api/users` 對正規化（去除前後空白並轉小寫）後的 email 套用 `Email` 規則，不符的回
>   `400 BAD_USER_INPUT`。SSO 自動建帳與登入比對不變。
> - 可翻譯的 `Json` 欄位，`translations` 與 root 的 `Json` 欄位一樣回傳結構化 JSON，REST、GraphQL 與版本快照
>   皆然；存下的文字若不是合法 JSON，仍以原始字串回傳。寫入時每個非 `null` 的值都以原始 JSON 文字存下，
>   所以字串值存成 JSON 字串。已存的值不需要遷移。還原到此版本之前擷取的版本時，這種字串值照當時的存法
>   原樣存回。

### 變更

- `Email` 與 `Url` 的值，以及頂層 `Select` 與 `Radio` 的值，每次寫入都會檢查格式，包含翻譯值與
  `Repeater` 子欄位。Email 需要一個 `@`、本地部分、含點的網域且不含空白；Url 必須是帶主機的絕對
  `http` 或 `https` 網址且不含空白；`Select` 或 `Radio` 的值必須等於其中一個選項。`null` 與空字串
  略過檢查，`Required` 欄位裡只有空白的文字也略過，由 `Required` 回報。
  見[第 6 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/06-field-types)與[第 7 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/07-i18n)。

## 0.24.0 — 2026-11-05

> [!CAUTION]
> **破壞性變更**
>
> - `ILoginAttemptThrottle` 新增成員 `Task<LoginThrottleState> GetStateAsync(string, CancellationToken)`，
>   讀取鎖定狀態而不計一次嘗試；fork 自己實作這個介面的話，要補上它才能編譯。
> - `RolePermissionData` 新增第三個成員 `Capabilities`；fork 自己實作的 `IRolePermissionStore` 要填它，
>   否則除了超級管理員，沒有任何呼叫端持有系統權限。不論 store 回傳什麼，`PermissionResolver` 都會丟掉
>   `public` 角色的列。

### 新增

- [第 15 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/15-files-and-media)與[第 20 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/20-deployment)說明 `Struo:Files:DefaultStatus` 的
  取捨：`published` 時，任何持有檔案 id 的人都能讀；存放敏感檔案的部署建議設成 `draft`。第 15 章也
  寫明 `nosniff` 標頭只屬於 API 自己的回應，不涵蓋 presigned 轉址之後儲存服務的回應。
- 系統權限：角色持有、但不是逐集合授權的動作權限。核心定義了 `login.unlock`；fork 註冊
  `ISystemCapabilitySource` 就能加自己的。核心 migration `CreateRoleCapabilities`（`202611040000`）
  建立 `struo_role_capabilities`，所以 API 啟動前要先跑 `migrate` 或 `Database:MigrateOnStartup`，
  而且 `migrate:baseline` 跟 `AddLanguageCodeUniqueIndex` 一樣不會記錄它，它會維持待套用。超級管理員用
  `GET`／`PUT api/roles/{id}/capabilities` 設定角色的系統權限，用 `GET api/capabilities` 列出可用的；
  `GET api/auth/me` 帶有呼叫端的 `capabilities`。超級管理員持有所有系統權限，`public` 角色則不能持有
  任何系統權限。見
  [第 13 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/13-rest-endpoints)與[第 17 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/17-roles-and-permissions)。
- `GET`／`DELETE api/login-locks?email=…` 讀取與解除某個帳號的登入鎖定，超級管理員或角色持有
  `login.unlock` 的呼叫端可用；`email` 最長 255 字元，即 users 資料表 `email` 欄位的長度。不論這個
  email 有沒有帳號，回答都一樣，唯一例外是超級管理員帳號的鎖定只有超級管理員能解除（其他呼叫端得到
  `403`）；每次解除會寫一行記錄，以 id 註明呼叫端與目標，不寫 email。email 在網址裡，所以 API 前面的
  存取記錄會留下它。見[第 13 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/13-rest-endpoints)與[第 16 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/16-authentication)。
- 管理介面在角色表單的「系統權限」區塊設定角色的系統權限（新角色會提示先儲存，`public` 角色不能持有，
  超級管理員角色不提供此區塊），並新增「登入鎖定」頁，超級管理員或持有 `login.unlock` 的人會在側欄的
  System 群組看到它，可查詢某個 email 的鎖定並解除。使用者編輯頁對超級管理員也有同樣的鎖定面板。見
  [第 16 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/16-authentication)與[第 17 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/17-roles-and-permissions)。
- `auth:unlock --email <email>` 在沒有任何管理員能登入時，從伺服器解除某個帳號的登入鎖定。有設
  `Redis:ConnectionString` 時重設計數並以 `0` 結束；沒有 Redis 時計數存在 API 行程裡，命令會說明
  重新啟動即可清除並以 `1` 結束。`--email` 缺少或過長（超過 255 字元）以 `2` 結束。
  [第 16 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/16-authentication)列出帳號被鎖住時的三種恢復方式，
  [第 21 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/21-schema-and-upgrades)列出這個命令。
- 在 Production，只要有啟用中的使用者用預設 bootstrap email `admin@admin.com`，啟動就會記一則警告；seed 用這個 email
  建立 bootstrap 管理員時也會記一則。兩則都點名這個地址，不會印出密碼。見
  [第 16 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/16-authentication)與[第 20 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/20-deployment)。
- 在 Production，PostgreSQL、SQL Server 或 MySQL／MariaDB 的連線字串沒有驗證伺服器憑證（PostgreSQL 與
  MySQL／MariaDB 是 `SSL Mode` 低於 `VerifyCA`；SQL Server 是 `Encrypt` 低於 `Mandatory`，或
  `TrustServerCertificate=True` 而 `Encrypt` 不是 `Strict`，`Strict` 會忽略它），而且伺服器不是本機時，
  啟動會記一則警告。警告點出設定名稱，不會印出連線字串或
  任何帳密。根目錄的 `docker-compose.yml` 會出現這則警告。見[第 20 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/20-deployment)。

## 0.23.0 — 2026-11-04

> [!CAUTION]
> **破壞性變更**
>
> - REST 更新的 `version` 有帶、不是 `null`，而且不是整數或整數字串時，回 `400` `INVALID_VERSION` 且什麼都不寫入；
>   只適用於帶 `version` 的集合。GraphQL 在型別層就拒絕這種值。送這種值的用戶端要拿掉它，或改送讀到的
>   整數。像 `"3"` 這樣的整數字串、`null` 與沒帶 `version` 都會被接受。見
>   [第 12 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/12-rest-conventions)、[第 13 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/13-rest-endpoints)與[第 14 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/14-graphql)。
> - 翻譯欄位的值形狀與 sidecar 屬性不符（對字串欄位送數字、物件或陣列，對 `Guid?` 欄位送非 GUID 字串），
>   回 `400` `BAD_USER_INPUT` 並點名欄位與 locale，規則與 root 欄位相同。`null` 會清空該欄位。見[第 7 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/07-i18n)。
> - 同一個 `translations` 裡同一個 locale 出現兩次，回 `400` 且什麼都不寫入，兩個鍵完全相同、只差大小寫，
>   或其中一個是 `null` 都一樣；GraphQL 對完全相同的重複同樣拒絕。重複送同一個
>   locale 的用戶端改成只送一次。見[第 7 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/07-i18n)與[第 14 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/14-graphql)。
> - 清單請求的 `offset` 大於 `Query:MaxOffset`（預設 `100000`）時回 `400` 並點名這個上限，REST、
>   `POST .../query` 與 GraphQL 都一樣；`deep` 裡巢狀清單的 `offset` 受同一個上限限制，`400` 會點名
>   該關聯。要翻更深的用戶端改用 `filter` 縮小範圍，或由維運調高
>   `Query:MaxOffset`。見[第 4 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/04-configuration)與[第 10 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/10-query-basics)。
> - `migrate:baseline` 只記錄核心 migration 到 `SeedCoreData`（`202610080001`）為止，那是最後一支對得上
>   v0.8.x 所建結構的 migration；範例與 fork 的 migration 仍然全部記錄。比 `SeedCoreData` 新的核心
>   migration，例如 `AddLanguageCodeUniqueIndex`，baseline 之後仍是待套用，下一次 `migrate` 會套用。更早
>   的版本做過 baseline 的資料庫不受影響。見[第 24 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/24-upgrading-from-0-8)。

### 新增

- `Struo:Files:S3:UseChunkEncoding`（預設 `true`）：S3 上傳是否簽成 `aws-chunked` 串流。S3 相容服務拒絕
  分塊上傳時設 `false`，上傳改用整個內容的 SHA-256 簽章。`ChecksumMode` 只管檢查碼。見
  [第 4 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/04-configuration)與[第 15 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/15-files-and-media)。
- 核心 migration `AddLanguageCodeUniqueIndex` 為 `struo_languages` 的 `code` 加上唯一索引。大小寫不同的
  兩個代碼，資料庫算不算相同跟著欄位的定序走：PostgreSQL 與 SQLite 視為不同，SQL Server、MySQL 與
  MariaDB 的預設定序視為相同。不分大小寫的重複，在每個後端都由應用層擋下。`migrate` 或
  `Database:MigrateOnStartup` 會套用這支 migration。資料表裡若有兩列的 `code` 被資料庫視為相同，
  執行會停在 `202611030000`，前面的 migration 維持已套用。升級前先在管理介面或 REST API 列出
  `language` 集合，找有沒有這樣的成對資料；在 SQL Server、MySQL 與 MariaDB 上，只差大小寫的代碼也算。
  請刪除多出來的那一列，不要改名，因為翻譯列是依代碼指到語言的，改名後還是指著舊代碼。留下已啟用或
  預設的那一列，再重新執行 `migrate`。見[第 7 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/07-i18n)與[第 21 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/21-schema-and-upgrades)。

### 修正

- `/health/ready` 讀 `struo_languages` 資料表的一筆資料，指令逾時等於
  `Database:ReadinessTimeoutSeconds`，而非只看連線狀態。資料庫停了或缺 `struo_languages` 資料表時，
  第一次呼叫就回 503，而不是等連線池裡的連線都失效。見[第 20 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/20-deployment)。
- 檔案的 presigned 網址使用設定的 `Struo:Files:S3:Endpoint` 的 scheme：`http://` 端點產生
  `http://` 網址，其他端點產生 `https://`。見[第 15 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/15-files-and-media)。

## 0.22.0 — 2026-11-03

> [!CAUTION]
> **破壞性變更**
>
> - 改密碼（不論本人或超級管理員代改）會撤銷該使用者的 API 存取權杖。靠權杖驗證的整合需要重新核發
>   一支。實作 `IUserAccountStore` 的 fork，要讓 `SetPasswordAsync` 在同一次寫入裡一併清掉權杖。見
>   [第 16 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/16-authentication)。
> - Production 等一律帶 `Secure` 的環境，預設 session cookie 名稱是 `__Host-struo.session`（原為
>   `struo.session`）。升級後使用者要重新登入一次；設了 `Auth:Cookie:Name` 的部署不受影響。見
>   [第 25 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/25-after-forking)。

### 新增

- `DataProtection:Certificate:Path` 與 `Password` 用 PFX 憑證加密 DataProtection 金鑰圈，Redis 與金鑰圈目錄
  都一樣。`Certificate:Previous` 列出只用來解密的較早憑證，`DataProtection:RequireKeyProtection` 讓沒有設憑證的
  啟動在任何環境都失敗。見[第 4 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/04-configuration)與[第 20 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/20-deployment)。
- Production 下設了 `Redis:ConnectionString` 時，`DataProtection:Certificate:Path` 是空的會記一則啟動警告，
  連線字串沒帶密碼也會記一則。見[第 20 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/20-deployment)。

### 變更

- `Struo.Api` 的 `AssemblyVersion` 固定為 `1.0.0.0`，因為憑證加密的金鑰會記錄它；產品版本與檔案版本照常
  跟著 `Version`。fork 要保持組件名稱、`Struo.Api.Auth.CertificateKeyDecryptor` 與那一行不變。見
  [第 20 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/20-deployment)。

## 0.21.0 — 2026-11-03

> [!CAUTION]
> **破壞性變更**
>
> - 還原會刪掉項目有、但快照裡沒有的已啟用非預設 locale，翻譯因此跟快照一致。依賴還原會保留這類
>   locale 的呼叫端，會失去它的翻譯列。見[第 9 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/09-revisions-and-trash)。
> - 被清空的富文字欄位會以 `null` 儲存。富文字欄位是 `NOT NULL` 的 fork，這次儲存會失敗。見
>   [第 6 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/06-field-types)。
> - `IItemRepository.SyncTranslationsAsync` 改成接收一個 `TranslationSyncRequest`（同時帶著要刪除的
>   locale），取代原本分開的參數。實作 `IItemRepository` 的 fork 要更新它的實作。

### 新增

- CI 新增 `e2e` job，起 Compose stack 並對它跑 Playwright `core` 專案；`sample` 專案不在 CI 裡跑。
  規格可用 `E2E_BASE_URL` 指向已部署的 stack。見[第 22 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/22-testing)。
- 項目更新時，`translations` 裡某個 locale 的值是 `null`，就會刪掉該 locale 的整份翻譯。預設語言
  不能刪，會得到 `400`；沒有已存列的 locale 會略過。見[第 7 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/07-i18n)。
- GraphQL 翻譯輸入那筆的 `fields: null` 會在更新時刪掉該 locale，規則相同；該輸入的 `fields` 可為
  null。見[第 14 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/14-graphql)。

### 修正

- 只有空清單、空物件或空富文字的 locale，不算作已填。locale 完成度與儲存時要送哪些 locale，由同
  一條內容規則決定。見[第 7 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/07-i18n)。
- 被清空的富文字欄位會以 `null` 儲存；見上方破壞性變更。
- 在後台清空一個原本有內容的非預設 locale，儲存時會刪掉它；預設語言永遠不會送 `null`。見[第 7
  章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/07-i18n)。
- 還原遇到 `409` 時，顯示專用提示並且只提供重新載入，表單內容與版本維持原樣。見[第 9
  章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/09-revisions-and-trash)。

## 0.20.1 — 2026-11-02

### 新增

- [第 20 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/20-deployment)與[第 15 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/15-files-and-media)說明多副本部署：一個以上的副本
  必須用 `s3` 檔案後端；圖片轉檔快取在每個副本的本機磁碟上各一份，磁碟總占用上限是
  `CacheMaxBytes` 乘上副本數。

## 0.20.0 — 2026-11-02

### 新增

- 管理介面編輯使用者時，新增「存取權杖」區塊，超級管理員可以核發、重新產生或撤銷權杖，並看到核發與
  最後使用時間。權杖原文只在核發後顯示一次，附複製按鈕；重新產生與撤銷會先確認。新增
  `GET /api/users/{id}/access-token`，只有超級管理員讀得到，回應不含權杖本身或它的雜湊。最後使用時間
  最多每分鐘寫一次。見[第 16 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/16-authentication)與[第 13 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/13-rest-endpoints)。
- [第 16 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/16-authentication)建議自動化流程的權杖使用專用帳號與最小權限角色。

## 0.19.1 — 2026-10-30

### 新增

- [第 20 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/20-deployment)說明沒設 `SSL Mode` 時預設是 `Prefer`：伺服器提供 TLS 就加密但不驗證憑證，
  不提供就退回明文。
- [第 22 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/22-testing)建議 PostgreSQL 測試連線加上 `GSS Encryption Mode=Disable`，避免連線一多時，
  等待時間有上限的測試逾時。

## 0.19.0 — 2026-10-30

> [!CAUTION]
> **破壞性變更**
>
> - 設定了 `Struo:Cors:AllowedOrigins` 時，session cookie 改為 `SameSite=Lax`（以前是 `SameSite=None`）；
>   `Secure` 照舊強制為 `Always`。後台與 API 屬於同一個 site 的部署（例如同一個主網域底下的兄弟子網域
>   `admin.example.com` 與 `api.example.com`）照常運作。靠 `SameSite=None` 的跨主網域部署
>   將無法登入，這種架構不在支援範圍內。見[第 4 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/04-configuration)與
>   [第 20 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/20-deployment)。
> - `Oidc:ReturnUrlDefault` 必須是以 `/` 開頭的站內相對路徑，或來源列在 `Struo:Cors:AllowedOrigins`
>   的絕對網址。其他任何值都會讓啟動失敗，錯誤訊息指名這個鍵，不論有沒有設 CORS。

### 新增

- OIDC 的 `returnUrl` 與 `Oidc:ReturnUrlDefault` 接受絕對網址，只要它的來源列在
  `Struo:Cors:AllowedOrigins`。項目的比對方式與 CORS 政策相同，所以要寫成精確的來源，例如
  `https://admin.example.com`。
- 外部登入失敗或被拒絕時，回到後台來源上的 `/login?error=<code>`：已核准的 `returnUrl` 的來源，
  沒有的話是絕對 `Oidc:ReturnUrlDefault` 的來源，再沒有就是相對的 `/login`。沒設 CORS 來源時，
  轉址維持相對。
- API 的 base URL 指向與頁面不同的來源時，SPA 會把自己的完整網址當作 SSO 的 `returnUrl` 送出。
- [第 20 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/20-deployment)新增「後台放在靜態託管服務」一節，附一份與 nginx 映像標頭一致的 `_headers` 範例。

## 0.18.0 — 2026-10-30

> [!CAUTION]
> **破壞性變更**
>
> - PostgreSQL 驅動程式升級：Npgsql 現在直接引用 10.0.3，以前是經由 SqlSugarCore 帶進來的 5.0.18。
>   `SSL Mode=Require` 只加密，不再驗證伺服器憑證。`Trust Server Certificate` 也沒有作用。
>   在 `Require` 底下加 `Root Certificate`，也不會恢復驗證。靠 `Require` 來驗證憑證的部署，要改成
>   `SSL Mode=VerifyFull`；伺服器的憑證來自私有 CA 或託管服務自己的 CA 時，再加上
>   `Root Certificate=/path/to/ca.crt`。見[第 20 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/20-deployment)。

### 變更

- 沒有使用 Kerberos 的話，PostgreSQL 連線字串建議加上 `GSS Encryption Mode=Disable`。不加的話，驅動程式
  每開一條新的實體連線，都會先試 GSS 加密，多花一段延遲。見[第 20 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/20-deployment)。

## 0.17.0 — 2026-10-29

> [!CAUTION]
> **破壞性變更**
>
> - 更新項目時，`translations` 改成逐欄位合併，不再整列替換某個 locale。請求沒送的欄位保留已存的值，
>   以前則會落到屬性預設值。靠「不送就清掉」來清欄位的用戶端，要改成明確送 `null`。適用於
>   `PUT /api/items/{collection}/{id}` 與 GraphQL 的 `update<X>` mutation。必填的可翻譯欄位改以已存的值
>   加本次送來的值一起判斷，所以已經有這個欄位的 locale，更新時不必再重送。見
>   [第 7 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/07-i18n)。
> - `IItemUseCases.RevertAsync` 在 `CancellationToken ct` 之前多了 `long? expectedVersion = null`，
>   `IGraphQlDataSource.RevertAsync` 在 `ct` 之前多了必填的 `long? expectedVersion`。實作了這兩個介面的
>   fork 必須補上這個參數（自訂的 `IItemUseCases` 可以忽略它，或轉交給 `ItemService`）。把 `ct`
>   當成第四個位置引數傳給 `IItemUseCases.RevertAsync` 的呼叫端，要改成 `ct: ct`，或在它前面補上版本
>   （不指定就傳 `null`）。HTTP 與 GraphQL 的線上契約對現有的用戶端沒有變。
> - 核心 seed 不再產生 bootstrap 管理員密碼，任何環境都一樣，也不再把任何密碼寫進 log。建立管理員現在一定要有
>   `Auth:BootstrapAdmin:Password`（`Auth__BootstrapAdmin__Password`）；它是空的，`migrate`、`migrate:preview`
>   與 `Database:MigrateOnStartup` 啟動都會失敗，錯誤訊息點名這個鍵；已經植入過的資料庫不受影響。
>   `docker-compose.yml` 現在要求 `STRUO_ADMIN_PASSWORD`，沒設就不會啟動。下一次 `migrate` 或
>   `docker compose up` 之前先設好密碼。fork 自己會跑核心 migration 的測試主機，也要提供密碼。預設 email
>   `admin@admin.com` 保持不變，請改掉。見[第 4 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/04-configuration)與[第 20 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/20-deployment)。

### 新增

- 還原可以帶呼叫端最後看到的項目版本：REST 是
  `POST /api/items/{collection}/{id}/revisions/{n}/revert?version=<n>`，GraphQL 的 `revert<X>` mutation
  多一個可選的 `version: Long` 引數。版本過期時回傳 `409 VERSION_CONFLICT` 且什麼都不寫入；不帶版本時行為跟以前一樣。見
  [第 9 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/09-revisions-and-trash)。
- 缺必填翻譯的錯誤帶有 `error.details`，每個 locale 的每個缺漏欄位各一筆 `{ field, message, locale }`
  （GraphQL 是 `extensions.details`）。`message` 文字與 `BAD_USER_INPUT` 代碼不變。見
  [第 12 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/12-rest-conventions)。
- `DataProtection:ApplicationName`（預設 `StruoCMS`，不可空白）。設了 `Redis:ConnectionString` 時，
  DataProtection 金鑰圈（認證 cookie、antiforgery token、OpenID Connect correlation cookie）存在 Redis 的
  `DataProtection-Keys` 鍵底下，請求打到別的副本不會再把使用者登出。沒有 Redis 時金鑰圈留在預設的檔案位置。
  見[第 4 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/04-configuration)。
- `Database:ReadinessTimeoutSeconds`（預設 `3`，範圍 1-60）：資料庫探測在這段時間內沒有回應，`/health/ready`
  就回報資料庫不健康（503），不再等到驅動程式的連線逾時。見[第 4 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/04-configuration)。
- `Struo:Files:S3:ChecksumMode`（預設 `WhenRequired`，或 `WhenSupported`）：S3 用戶端是對每個請求加上
  檢查碼、並檢查每個回應的檢查碼，還是只在操作要求時才這麼做。有些 S3 相容服務會拒絕用戶端原本會送出的
  檢查碼。`Backend=s3` 時，其他值會讓啟動失敗。見[第 4 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/04-configuration)與
  [第 15 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/15-files-and-media)。
- `ForwardedHeaders:ForwardLimit`（預設 `1`，至少 1）：用戶端與 API 之間的代理層數。前面有負載平衡器
  再加 nginx 時設成 `2`，API 才會看到用戶端，而不是負載平衡器。見[第 4 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/04-configuration)。

### 變更

- S3 上傳與下載不再加上或驗證檢查碼，除非該操作要求（`Struo:Files:S3:ChecksumMode` 現在預設為
  `WhenRequired`）。以前每個 S3 部署都會在每次上傳送出檢查碼、每次下載驗證檢查碼。把 `ChecksumMode`
  設成 `WhenSupported` 即可恢復原本的行為。
- DataProtection 的應用程式名稱現在明確指定（`DataProtection:ApplicationName`，預設 `StruoCMS`），和以前
  ASP.NET Core 自行推導的名稱不同。第一次部署這個版本會讓所有使用者登出一次，有沒有 Redis 都一樣；
  重新登入即可，不需要其他動作。

### 修正

- 後台編輯畫面只載入預設語言，其他分頁一打開都是空的，儲存其中一個會蓋掉已存的翻譯。現在會載入
  所有語言。
- 非預設語言的驗證錯誤看不到。現在表單會逐一驗證有內容的語言，把錯誤顯示在該語言的分頁並標記分頁，
  跳到第一個有錯誤的分頁；預設語言一律會驗證。
- 從後台還原版本紀錄可能蓋掉並行的編輯。現在還原會帶上載入時的項目版本，版本過期就顯示一般的衝突橫幅。
- `GET /api/auth/me` 失敗、而且不是 401 時（網路錯誤、5xx、逾時），後台不再丟掉登入狀態。啟動時遇到這種
  失敗，會顯示附「重試」按鈕的「無法連線」畫面，而不是登入頁；不會自動重試。

## 0.16.0 — 2026-10-29

### 變更

- 後端測試拆成多個獨立專案。`tests/Struo.Tests.Support` 是類別庫，裝著共用的輔助程式
  （`StruoApiFactory`、`TestBackend`、`TestHostEnvironment`、`StruoTestFramework`），命名空間是
  `Struo.Tests.Support`。`tests/Struo.Tests.Template` 放模板自己的儲存庫守衛，包括文件慣例、
  模板不變式，以及 CI、Docker 與健康檢查的慣例，fork 可以整個刪掉。`tests/Struo.Tests` 留著核心測試。
  每個會起 API 主機的測試專案各自用 `[ModuleInitializer]` 呼叫 `TestHostEnvironment.Pin` 釘住內容組件；見
  [第 22 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/22-testing)與[第 25 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/25-after-forking)。曾改過
  `tests/Struo.Tests/Support`、`Documentation` 或 `Template` 底下檔案的 fork，合併時搬走的那些檔案會
  衝突一次：把修改套用到檔案的新位置。Support 類別庫的公開 API 是 fork 測試所依賴的，之後它的變動都會列在這裡。
- 核心測試改跑在測試專用的 fixture 集合上，不再用範例。`tests/Struo.Tests.Fixtures` 以 `fx` 前綴宣告
  這些集合（`fxArticle`，資料表 `fx_*`）並帶自己的 migration，任何會出貨的主機都不會註冊它。範例自己
  的測試搬到範例旁邊的 `samples/Struo.Sample.Blog.Tests`。移除範例不再需要動 `tests/`：照
  [第 23 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/23-sample-walkthrough)做就好。Playwright 設定只在
  `frontend/e2e/sample/` 存在時才加入 `sample` 專案。已經刪掉或改過 `tests/Struo.Tests` 底下範例測試
  的 fork，合併時會衝突一次。由這次變更造成的衝突（`tests/Struo.Tests` 底下、你的 fork 因範例而刪掉或
  修改的檔案），採用上游的版本：那些檔案現在跑在 fixture 上，`Support/ContentAssemblyEnvBootstrap.cs` 的釘住設定與
  `Struo.Tests.csproj` 裡指向 `Struo.Tests.Fixtures` 的 `ProjectReference` 必須留著，否則測試套件會失敗，而且測試會連到你的開發
  Redis 與 OIDC 提供者。只有搬到 `samples/Struo.Sample.Blog.Tests` 的範例自己的測試可以維持刪除。見
  [第 22 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/22-testing)與[第 23 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/23-sample-walkthrough)。

## 0.15.0 — 2026-10-28

> [!CAUTION]
> **破壞性變更**
>
> - `ItemService` 的建構子變了。`IUserSessionRevocationService`、`ILanguageCollectionRules`、
>   `IUserCredentialStore` 與 `IFileLifecycle` 這幾個參數不見了，建構子最後多了
>   `IEnumerable<IItemWriteInterceptor>? interceptors = null` 與
>   `IEnumerable<ICollectionDeleteHandler>? deleteHandlers = null`。核心對 `file`、`user`、`language`
>   集合的規則，搬進了註冊的攔截器與刪除處理器。`ItemService` 是 DI 替你建的，所以只有自己動手建構
>   `ItemService` 的 fork（例如測試裡）才會碰到：改成傳入需要的攔截器與處理器（或都不傳），不再傳那幾個被
>   移除的服務。見[第 18 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/18-extension-points)。
> - 在不可建立的集合裡建立項目，現在回 `400` `BAD_USER_INPUT`，訊息是
>   `Items cannot be created in collection '<name>' through the generic items API.`。原本點名
>   `POST /api/files` 與 `POST /api/users` 的訊息不見了，拿它們做比對的客戶端要改成比對代碼或新的文
>   字。`/api/schema` 在每個集合上多了一個 `creatable` 旗標。
> - 後台的 `NON_CREATABLE_COLLECTIONS` 常數移除了，`createRouteGuard` 多了第二個參數 `creatable`。曾把集
>   合加進該常數的 fork，要改在集合上設 `Creatable = false`。`ItemDeserializer.Deserialize` 也移除了：由
>   `DeserializeForCreate` 取代，它不再檢查純量必填欄位，這項檢查改由 `ItemService` 在 `BeforeWriteAsync`
>   之後執行。直接呼叫過 `Deserialize` 的 fork，要自己檢查純量必填欄位，因為 `EnforceRequiredFields` 是 internal。
> - `CmsFieldAttribute.Display`、`CmsRelationAttribute.DisplayColumns` 與 `CmsRelationAttribute.MaxDepth`
>   已移除。它們自 0.14.0 起標為 `[Obsolete]`，沒有任何地方讀取。仍設定其中之一的集合會建置失敗：請刪掉該引數。

### 新增

- `IItemWriteInterceptor` 讓 fork 不必改 `ItemService` 就能替項目寫入加上商業規則：
  `BeforeWriteAsync`（交易之外、body 合併之後）、`InTransactionAsync`（交易之內，丟例外會回滾）與
  `AfterCommitAsync`（commit 之後、通知監聽者之前）。它透過 `ItemWriteContext` 看得到建立、更新、還
  原、丟進垃圾桶、復原與清除。攔截器按註冊順序執行，核心的排在前面。專屬端點與級聯清除所帶走的子列不
  會執行它們。見[第 18 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/18-extension-points)。
- `ICollectionDeleteHandler` 取代集合通用的丟進垃圾桶與清除，用於帶著自己副作用的刪除。核心的 `file`
  集合用的就是它。
- `[CmsCollection(Creatable = false)]` 讓通用的項目 API 拒絕建立該集合的列。核心把它設在 `file` 與
  `user`。後台從 `/api/schema` 讀 `creatable` 來隱藏「新增」按鈕。見[第 5 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/05-collections)。

### 變更

- 建立時，body 若同時違反驗證器或 `MaxLength` 規則與純量必填欄位，現在先回報驗證器的錯誤，跟更新一
  樣。必填檢查在 `BeforeWriteAsync` 之後，所以攔截器可以填起 slug 這類純量必填欄位。
- 更新與還原 `user` 時，email 的正規化與唯一性檢查，現在在必填檢查之前執行，不再在它之後。
- 刪除 `user` 之後的工作階段撤銷，現在在通知變更監聽者之前執行，不再在之後。

## 0.14.0 — 2026-10-27

> [!CAUTION]
> **破壞性變更**
>
> - `Program.cs` 不再放主機的組裝。服務註冊、速率限制器、請求管線與啟動檢查，全部搬進 `Struo.Api`，
>   收成兩個呼叫：`builder.AddStruoCms()` 與 `app.UseStruoCmsAsync()`。`Program.cs` 變成一個很短、
>   歸 fork 所有的檔案：上游不會再在裡面改動組裝的內容，檔案本身由你自己改。
>
>   如果你的 fork 改過舊的 `Program.cs`，請改用這個版本的 `Program.cs`，並把你自己的註冊搬到
>   `AddStruoCms()` 之後，那裡的註冊贏過核心的預設。設定來源要在呼叫之前加。核心用 `TryAdd` 註冊
>   `ISearchProvider`、`IItemChangeNotifier`、`IHtmlSanitizer`、`IPasswordHasher`、`IFileAccessPolicy` 與
>   `IFileStorage`，所以這幾個服務寫在 `AddStruoCms()` 之前的註冊也會被保留。
>   之前：
>
>   ```csharp
>   builder.Services.AddStruoInfrastructure();
>   builder.Services.AddStruoMetadata(builder.Configuration, typeof(Program).Assembly);
>   builder.Services.AddStruoData();
>   // ……其餘的註冊與速率限制器，接著：
>   builder.Services.AddScoped<ISearchProvider, MySearchProvider>();
>   var app = builder.Build();
>   app.UseStruoForwardedHeaders();
>   // ……其餘的管線、遷移閘門與遷移 CLI 的分支
>   await app.RunAsync();
>   ```
>
>   之後：
>
>   ```csharp
>   var cli = MigrationCli.Parse(args);
>   var builder = WebApplication.CreateBuilder(cli.HostArgs);
>
>   builder.AddStruoCms();
>   builder.Services.AddScoped<ISearchProvider, MySearchProvider>();
>
>   var app = builder.Build();
>   if (await app.TryRunStruoCommandAsync(cli)) return;
>   await app.UseStruoCmsAsync();
>   await app.RunAsync();
>   ```
> - `IHtmlSanitizer`、`IPasswordHasher`、`IFileAccessPolicy` 與 `IFileStorage` 改用 `TryAdd` 註冊。fork 若在
>   `AddStruoCms()` 之前就註冊了自己的實作，現在會被保留；以前核心的預設會贏過這麼早的註冊。
> - `AuthSchemes.SessionCookieName` 常數移除了。改過它的 fork（第 25 章以前這樣教，改成
>   `__Host-struo.session`）必須改設 `Auth:Cookie:Name`，例如 `Auth__Cookie__Name=__Host-struo.session`；
>   合併時如果直接採用上游的檔案而沒有這個設定，cookie 會悄悄變回 `struo.session`。讀過那個常數的程式碼改為
>   解析 `SessionCookieName`，讀它的 `Value`，或使用 `SessionCookieName.Default`。`__Host-` 或 `__Secure-` 名稱現在
>   需要一律 `Secure` 的 cookie：在政策還不是 `Always` 的地方（包含 Development）把 `Auth:Cookie:RequireSecure`
>   設成 `true`，否則啟動失敗。
> - 設定 `CmsFieldAttribute.Display`、`CmsRelationAttribute.DisplayColumns` 或 `CmsRelationAttribute.MaxDepth`
>   會讓建置失敗：它們現在是 `[Obsolete]`，而範本的 `TreatWarningsAsErrors` 把警告變成錯誤。請從你的集合刪掉
>   這個屬性；它從來沒有作用。

### 新增

- `GraphQl:MaxExecutionDepth`（12）、`GraphQl:MaxFieldCost`（150）與 `GraphQl:MaxTypeCost`（150）
  設定 GraphQL 的深度與成本上限，各自必須大於 0，否則啟動失敗，訊息會點出是哪一個鍵。預設值不變。
- `AddStruoCms()` 回呼上的 `ConfigureGraphQl`，讓 fork 取得 HotChocolate 的 builder，加上自己的型別與
  根欄位。名稱和產生出來的 schema 衝突時，啟動會失敗，訊息是 `GraphQL name collision`。
  見[第 18 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/18-extension-points)。
- `Struo:Files:Backend=custom` 讓 fork 提供自己的 `IFileStorage`，在 `AddStruoCms()` 之後註冊。這個模式下
  核心不建任何儲存，也不驗證 Local 與 S3 的鍵；沒有註冊 `IFileStorage` 時，啟動會失敗，訊息會點出那個鍵。
  `local` 或 `s3` 的儲存也可以被 fork 取代，因為核心現在用 `TryAdd` 註冊預設。
- `IFileStorage.Describe()` 有預設值（型別名稱），local 與 S3 後端各自實作。`files:sweep` 會把它印在
  `storage:` 後面：local 是根目錄，S3 是 bucket 與 endpoint 主機，絕不含憑證。見[第 18 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/18-extension-points)。
- `StruoDomainException`（在 `Struo.Domain`）是 fork 自己、給客戶端看的錯誤的基底類別：代碼、400 到 499 的
  狀態與訊息。REST 與 GraphQL 都原樣回傳。狀態超出 400 到 499，在建構例外時就會丟錯。
  見[第 12 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/12-rest-conventions#自己的錯誤代碼)。
- 比已套用的最高版本還舊的待套用 migration（較晚才合併的分支）會被標出來：`migrate` 與會套用 migration 的
  啟動會記一則警告，`migrate:status` 在那一列標上 `(out of order)`，`MigrateOnStartup` 關閉時啟動在因待套用
  的 migration 而拒絕之前也會記下警告。migration 仍會套用，結束碼不變。見[第 21 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/21-schema-and-upgrades)。
- `Auth:Cookie:Name` 設定 session cookie 的名稱（預設 `struo.session`），CSRF 防護與 session 輪替都跟著它走。
  名稱不是有效的 cookie 名稱、`__Secure-` 或 `__Host-` 名稱碰上不是一律 `Secure` 的 cookie、或 `__Host-` 名稱
  碰上帶 `Domain` 或 `Path` 不是 `/` 的 cookie，啟動都會失敗，訊息會點出這個鍵。見
  [第 4 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/04-configuration)與[第 25 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/25-after-forking)。

### 安全性

- session 輪替在登入時用大小寫完全一致的比對來隱藏 session cookie，但 cookie handler 讀 cookie 不分大小寫，
  所以被塞進來的 `STRUO.SESSION=` cookie 會被當成 session 續期，而不是被丟棄（session fixation）。
  現在比對不分大小寫。

### 棄用

- `CmsFieldAttribute.Display`、`CmsRelationAttribute.DisplayColumns` 與 `CmsRelationAttribute.MaxDepth` 標成
  `[Obsolete]`。沒有任何東西讀它們；設定它們會產生編譯器警告，範本的 `TreatWarningsAsErrors` 會把它變成建置錯誤，
  下一個次要版本會移除。請從你的集合中刪掉。

## 0.13.1 — 2026-10-27

### 變更

- SQL Server 資料庫需要開啟 `READ_COMMITTED_SNAPSHOT`。在沒有其他連線連著資料庫時，執行一次
  `ALTER DATABASE [your_database] SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE`；Azure SQL
  Database 預設就是開啟的。沒開的時候，啟動會記一筆警告，內容點出資料庫名稱與要執行的語句，啟動
  仍會成功。見[第 20 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/20-deployment#sql-server-開啟-read-committed-snapshot)。

### 修正

- 並行建立有翻譯的項目時，MySQL、MariaDB 與 SQL Server 會發生死結，API 回 500。建立項目時不再先
  刪除翻譯列再寫入，這是 MySQL 與 MariaDB 的成因；SQL Server 的成因是預設的鎖定隔離等級，由上面
  的設定解決。
- 並行更新有翻譯之集合的不同項目時，SQL Server 會發生死結，MariaDB 偶爾也會。更新時改成就地取代
  每個已存在的翻譯列，沒有的語系才新增，不再先刪除再重新寫入，MariaDB 的情況就此消除；SQL Server
  則在開啟 `READ_COMMITTED_SNAPSHOT` 之後更新都能成功。

### 安全性

- 後台映像在 runtime 階段執行 `apk upgrade`，每次建置都會套用 `nginx-unprivileged` 基底映像建置之後
  才發布的 Alpine 套件修補（本版發布時為 brotli-libs CVE-2026-111497 與 curl/libcurl
  CVE-2026-92392）。容器仍以 uid 101 執行。

## 0.13.0 — 2026-10-22

> [!CAUTION]
> **破壞性變更**
>
> - `appsettings.json` 的 `Oidc` 區段換了新的結構：共用的 `Oidc:ReturnUrlDefault`，加上每個身分提供者
>   各一筆 `Oidc:Providers:{id}`（id 為小寫字母、數字、連字號）。每個提供者的鍵是 `Enabled`、
>   `DisplayName`、`Icon`、`Order`、`Authority`、`ClientId`、`ClientSecret`、`CallbackPath`、`Scopes`、
>   `Prompt`、`RequireEmailVerified`、`AllowedTenantId`、`AllowedEmailDomains`。請把原本的設定移到某個
>   提供者 id 底下，密鑰的環境變數也照樣改名（`Oidc__ClientSecret` 變成
>   `Oidc__Providers__microsoft__ClientSecret`；user-secrets 或 `appsettings.Development.json` 裡的
>   `Oidc:ClientSecret` 變成 `Oidc:Providers:microsoft:ClientSecret`）。
>   直接放在 `Oidc` 底下的舊平面鍵會被忽略，啟動時會用一則警告列出找到的鍵。
>   改之前：
>
>   ```json
>   "Oidc": {
>     "Enabled": true,
>     "Authority": "https://login.microsoftonline.com/<tenant-id>/v2.0",
>     "ClientId": "<client-id>",
>     "AllowedTenantId": "<tenant-id>"
>   }
>   ```
>
>   改之後：
>
>   ```json
>   "Oidc": {
>     "Providers": {
>       "microsoft": {
>         "Enabled": true,
>         "DisplayName": "Microsoft 365",
>         "Icon": "microsoft",
>         "Authority": "https://login.microsoftonline.com/<tenant-id>/v2.0",
>         "ClientId": "<client-id>",
>         "CallbackPath": "/signin-oidc",
>         "AllowedTenantId": "<tenant-id>"
>       }
>     }
>   }
>   ```
> - 針對編譯依賴它們的 fork，程式碼層級的更名：`appConfigStore.oidcEnabled` 改為 `oidcProviders`；
>   `AuthSchemes.Oidc` 改為 `AuthSchemes.OidcFor(id)`，scheme 名稱成為 `oidc-{id}`；`OidcOptions` 的平面屬性
>   移到 `OidcOptions.Providers` 底下的 `OidcProviderOptions`；`OidcWiring.ResolveLocalPrincipalAsync`
>   多了 `providerId` 參數。
> - `GET /api/auth/login/oidc` 改為 `GET /api/auth/login/oidc/{provider}`，提供者不存在或已停用時回 `404`。
> - `GET /api/config` 不再回傳 `oidcEnabled`，改回傳 `oidcProviders`，是依按鈕順序排列的
>   `{ id, displayName, icon }` 陣列。
> - 預設回呼路徑改成每個提供者各一條：`/signin-oidc-{id}`，不再是 `/signin-oidc`。隨附的 `microsoft` 項目把
>   `CallbackPath` 設成 `/signin-oidc`，所以已登記的 Entra 重新導向網址照常可用；隨附的 `google` 項目用
>   `/signin-oidc-google`。沒設 `CallbackPath` 的提供者項目用 `/signin-oidc-{id}`，請到身分提供者那邊登記這個
>   重新導向網址，或把 `CallbackPath` 設成已登記的路徑。每個提供者要有自己的路徑。每個提供者另有自己的登出路徑，
>   `/signout-callback-oidc-{id}` 與 `/signout-oidc-{id}`；有用登出回呼的話要重新登記。API 前面的反向代理
>   必須轉發這些路徑；後台映像的 nginx 與 Vite 開發伺服器已經會轉發。
> - 啟用中、`Authority` 為 Google（`https://accounts.google.com`）的提供者，必須設定非空的
>   `Oidc:Providers:{id}:AllowedEmailDomains`，否則啟動失敗，錯誤訊息會點名這個鍵。Google 沒有 tenant 可釘，
>   沒有網域的話，任何 Google 帳號都能登入並得到一個新帳號。

### 新增

- 可以同時有多個登入提供者。登入頁為每個啟用的提供者顯示一顆按鈕，依 `Order`、再依 id 排序，每顆按鈕
  啟動該提供者自己的登入。
- Google 預設項目：`appsettings.json` 隨附一筆停用的 `google`，`Authority` 為
  `https://accounts.google.com`，並已打開 `RequireEmailVerified`。
- 位於 `frontend/src/lib/ssoIcons.ts` 的 SSO 圖示登錄表。提供者的 `Icon` 代號決定顯示哪個圖示
  （內建 `microsoft` 與 `google`，其他一律顯示鑰匙圖示），fork 改這個檔案就能加上自己的圖示。
- 登入後，管理介面會回到原本要開的頁面。未登入時開啟深層連結，或工作到一半工作階段結束，重新登入
  （密碼或外部提供者）後都會回到那一頁；只接受同源路徑，其他一律退回儀表板。

### 修正

- 介面語言設為中文時，管理介面仍有部分文字顯示英文。列表欄位的「是／否」與項目數量、關聯項目的
  訊息、上傳失敗訊息、富文本的顏色選單（按鈕、色票、自訂顏色與清除）、對話框與抽屜給螢幕閱讀器的
  「關閉」標籤、行動版側邊欄給螢幕閱讀器的標題與說明，以及伺服器沒有回傳可讀錯誤時顯示的通用
  「請求失敗」訊息，現在都會跟著所選語言。網站名稱載入前，瀏覽器分頁標題顯示為「StruoCMS」。
- 登出請求失敗時，使用者會卡在管理介面裡。現在登出一律會回到登入頁，清掉瀏覽器內屬於該使用者的
  資料，並在伺服器未能確認登出時於登入頁顯示提示；`401`（已經沒有工作階段可結束）視為成功。
- 工作階段過期時，開著的編輯表單會被「尚未儲存」的提示卡住。現在伺服器因工作階段已結束而拒絕請求
  時，管理介面會直接前往登入頁並顯示「登入已逾時」的提示，不再詢問、直接捨棄未儲存的編輯，重新登入後
  回到同一頁。輸入錯誤密碼或未登入時的行為不變。
- 媒體詳細資料對話框可能把一個檔案的標題、替代文字與狀態存到另一個檔案上：快速切換檔案時，較慢的
  前一次載入會蓋掉表單，之後按儲存就會寫到對話框當下指向的檔案。現在載入下一個檔案期間表單會先
  清空，檔案載入完成前儲存按鈕維持停用，更新一律送往已載入的那個檔案；切換檔案之後才完成的版本衝突
  重新整理，也不會再動到新檔案。
- 有效權限面板、檔案挑選器、多檔案欄位與關聯項目清單，不再讓較早、較慢的回應蓋過較新的回應，過期的
  失敗也不會再清掉載入狀態或顯示錯誤。
- 富文本編輯器會把外部圖片改寫成本機路徑。只要 `<img>` 的網址含有 `/files/…/content`，就會被當成受管理
  檔案，並以 `/api/files/…/content` 存入，圖片因此失效。現在只有本站自己的檔案網址、且檔案編號有效
  （可帶查詢字串，查詢字串會保留）才視為受管理檔案；其他圖片載入與儲存時一律照原樣處理。
- 管理介面映像現在對 `/assets/` 以外的所有檔案送 `Cache-Control: no-cache`，`theme-init.js`、
  `favicon.svg` 等檔案在升級後會重新驗證，不再停在瀏覽器裡的舊版本。`/assets/` 底下帶雜湊的檔案
  維持永久快取。
- 直接開啟 `/collections/user/new` 或 `/collections/file/new` 時，現在會回到該集合的列表。使用者
  由「建立使用者」對話框建立、檔案由上傳而來，通用的新增表單本來就不適用。

### 安全性

- `GET /api/auth/login/oidc/{provider}` 不再接受含控制字元的 `returnUrl`。瀏覽器會從網址中移除 tab、歸位與換行字元，
  `/<tab>/evil.example` 因此能通過站內路徑檢查、再被導向站外；這類值現在改為退回
  `Oidc:ReturnUrlDefault`。管理介面自己的 `?redirect=` 檢查也拒絕同樣的字元。
- 前端測試工具升到 `vitest` 4.1.12，修正 `@vitest/mocker` 的 GHSA-qxg6-89mg-rqv8 與
  GHSA-xp26-3454-mjgp。`docs/` 裡 `vitepress` 1.6.4 鎖定的 `vite` 5 另有五則開發伺服器的安全公告，
  列為接受的風險並記在 `docs/pnpm-workspace.yaml`：`vite` 5 沒有修正版，建置出的網站不受影響。

## 0.12.0 — 2026-10-21

> [!CAUTION]
> **破壞性變更**
>
> - `appsettings.json` 的 `AdminUi` 區段移除，`AdminUiOptions` 與它的啟動驗證一併移除，
>   `GET /api/config` 不再回傳 `uiLocales` 與 `uiDefaultLocale`。後台介面提供 `frontend/src/locales`
>   裡登錄的每一份訊息目錄，預設語言由 `zh-TW` 改成 `en`。想保留中文為預設，在 `frontend/.env`
>   （dev server）或提交的 `frontend/.env.production`（映像建置）設 `VITE_DEFAULT_UI_LOCALE=zh-TW`
>   後重新建置 SPA；使用者在切換器自己選的語言仍然優先。請從設定移除 `AdminUi__*` 環境變數與
>   `AdminUi` 鍵，主機會直接忽略它們。
> - `uiLocaleStore.configure(enabled, default)` 改為 `uiLocaleStore.init()`，`appConfigStore` 不再有
>   `uiLocales` 與 `uiDefaultLocale`。i18n 的 fallback 語言是建置時的預設目錄。
> - 後台映像改建在 `nginxinc/nginx-unprivileged` 上，nginx 以非 root 使用者執行，容器埠從 `80` 改成
>   `8080`。Compose 的對應是 `${STRUO_ADMIN_PORT:-8080}:8080`，主機端的埠不變；fork 自己的 manifest、
>   `docker run --publish` 指令或反向代理 upstream 必須改指向容器埠 `8080`。
> - `IFileStorage` 新增成員 `IAsyncEnumerable<StoredBlob> ListAsync(CancellationToken)`，fork 自己的
>   儲存實作必須補上才能編譯。它以 `StoredBlob(Key, LastModifiedUtc)` 回傳每一個已儲存的 blob：鍵就是
>   傳給 `SaveAsync` 的那個，修改時間用 UTC；後端無法回報時給 `DateTime.MaxValue`，依時間清理的流程就會
>   保留它。請一頁一頁串流回傳，不要先整批載入；`files:sweep` 每次執行會讀它一到兩次。
> - `Struo:Files:ImageTransform:MaxConcurrentTransforms` 至少要是 `2`；設成 `1` 會讓啟動失敗，並指出
>   是哪個鍵。匿名請求最多只占用 `MaxConcurrentTransforms - 1` 個轉換名額，所以已驗證的請求（session
>   cookie 或 bearer token）永遠有一個名額可用；超過上限的匿名請求會等 `QueueTimeoutSeconds` 秒，之後回
>   `503` `IMAGE_TRANSFORM_BUSY`。預設值 `2` 下匿名的冷轉換一次只跑一個；對外提供公開圖片、想讓它們有
>   更多並行的 fork，請調高這個設定。
> - `POST /api/items/user` 與 GraphQL 的 `createUser` 回 `400` `BAD_USER_INPUT`：建立使用者需要密碼雜湊
>   與密碼原則，只有 `POST /api/users` 會套用。請改用該端點，或由超級管理員在後台使用者清單按「新增」
>   開啟的對話框建立。
> - `ISqlSugarClient` 改為單例：整個行程共用一個 `SqlSugarScope`，不再每個請求建一個，記憶體因此不再
>   隨請求數增長（每個請求約 150 位元組，每次 `/health/ready` 約 2.5 KB）。每個非同步流程仍有自己的
>   連線與交易，但資料庫工作必須在 async 方法裡執行（不要在 `Task.Run` 的同步 lambda、計時器回呼或
>   同步工作中存取資料庫），而且 `CopyNew()` 不會做稽核欄位寫入與 SQL Server 取消轉譯。fork 若把這個
>   註冊覆寫成 scoped，或依賴請求結束時釋放 client，行為會不同。fork 自己註冊的 `ICurrentUserAccessor`
>   不可以是 scoped（否則啟動失敗），而且要在每次呼叫時才讀取目前使用者。

### 新增

- `files:sweep` 清除本機或 S3 儲存裡的孤兒 blob。不加 `--apply` 只是試跑並列出孤兒；它絕不碰比
  `--min-age-hours`（預設 24）還新的 blob，垃圾桶裡的 `files` 列所參照的 blob 視為使用中。命令會先
  印出儲存與資料庫目標（不含憑證）；孤兒超過符合資格 blob 的 50% 時，`--apply` 會以結束代碼 `3`
  拒絕，除非加 `--force`。見[清除孤兒 blob](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/20-deployment#清除孤兒-blob)。
- [第 25 章：Fork 之後要做的事](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/25-after-forking)列出 fork 要先改的東西：授權著作權行、
  `UserSecretsId`、Sonar 變數、範例專案、後台語言、`__Host-` cookie 前綴，以及 CSP 與轉送標頭設定。
  根目錄新增 `SECURITY.md`，說明這個模板怎麼私下回報漏洞；fork 要換成自己的版本。
- CI 的 `docker` job 用 Trivy 掃描 API 與後台映像，只要有上游已提供修補版本的 HIGH 或 CRITICAL 漏洞
  就會失敗；結果顯示在公開儲存庫的 Code scanning。

### 變更

- 一頁只展開一個父列、經由一對多關聯，而且巢狀清單帶有 `limit` 時，巢狀 `sort`、`offset` 與 `limit`
  改由 SQL 與巢狀 `filter` 一起套用，`Query:MaxExpandRows` 不適用：子列數超過上限的父列，也只回傳
  所要求的那個視窗。這條路徑的排序與列表查詢一樣由資料庫決定（null 位置與文字比對規則依資料庫；
  沒有巢狀 `sort` 時最新的子列在前）。多個父列、或沒有 `limit` 的巢狀 `sort` 仍在記憶體中排序，null
  在最前面，所以一個父列與多個父列的順序可能不同。多對多關聯不變。新增的
  `IItemRepository.QueryWhereInWindowAsync` 預設回傳 `null`，沒有實作它的類別會留在有上限的記憶體路徑。
- API 映像的 `HEALTHCHECK` 與 Compose 的 `api` 健康檢查改從 `ASPNETCORE_HTTP_PORTS` 讀埠號（沒設是
  8080；以 `;` 分隔的清單取第一個），fork 改了監聽埠後探測仍然有效。

### 修正

- 集合產生的 GraphQL 名稱若跟其他集合或內建名稱撞在一起（`article` 與 `articleList`、`category` 與
  `categories`、名為 `revision` 的集合），啟動會中止，原因鏈裡的 `MetadataException` 點名相關集合與
  撞名的名稱，而不是在 GraphQL schema 建置途中以重複型別錯誤失敗。
- JPEG 存下的 `width`／`height` 會跟著 Exif 方向：方向 5 到 8（轉 90 度）會把兩者對調，所以手機橫著
  存下的直幅照片回報的是實際顯示的尺寸。只套用在此後上傳的 JPEG；既有資料列維持原本的尺寸，WebP 與
  AVIF 仍回報編碼尺寸。
- 外部（OIDC）登入可以在 `pnpm dev` 下使用。Vite 開發伺服器把 `/signin-oidc` 與
  `/signout-callback-oidc` 轉發給 API，且所有代理路徑都保留瀏覽器的 `Host`，所以提供者拿到的
  `redirect_uri` 是 `http://localhost:5173/signin-oidc`，不再是 `:5221`。開發時請向提供者登記這個
  網址（以及登出回呼）。

### 安全性

- `Directory.Packages.props` 不再抑制 GHSA-2m69-gcr7-jv3q；`SQLitePCLRaw` 已是 2.1.12，
  `dotnet list package --vulnerable` 查不到任何漏洞。

## 0.11.0 — 2026-10-20

> [!CAUTION]
> **破壞性變更**
>
> - `SchemaCheckReport` 的 `Errors` 與 `Warnings` 是方法：`GetErrors()` 與 `GetWarnings()`。呼叫它們的程式
>   要把屬性存取改成方法呼叫。
> - `IRelationExpander.ExpandAsync` 與 `RelationExpander.ExpandAsync` 以一個 `EntityAccessors` 取代原本的三個
>   委派，參數位置在 `deep` 之後。它的欄位是 `ProjectTarget`、`ParentId`、`ReadProp`。實作 `IRelationExpander`
>   的 fork，要把自己的 `ExpandAsync` 簽章改成接收 `EntityAccessors`；直接呼叫 `ExpandAsync` 的 fork，要改成傳
>   `new EntityAccessors(...)`。
> - `GraphQlQueryBuilder.BuildQuery` 接受一個 `GraphQlQueryArgs`（篩選、排序、分頁、搜尋、`deep`、facets、
>   aggregate），後面接 `collection` 與 `relationTarget`。直接呼叫它的程式要改成先建 `GraphQlQueryArgs`。
> - `FileService` 的建構函式以一個 `FileServiceCollaborators`（`Repository`、`Languages`、`CurrentUser`）
>   取代 `storage` 之後的三個參數，後面接選用的 `notifier`、`logger` 與 `references`（`ItemPurgePipeline`）。
>   依賴注入會自動解析；自己手動建構 `FileService` 的 fork，要改成傳 `new FileServiceCollaborators(...)`。
> - `SchemaTypeMapper.TagItemInputName` 是常數，不是方法。把 `TagItemInputName()` 改成 `TagItemInputName`。
> - 範本不再附帶 bootstrap 管理員密碼。`appsettings.json` 裡的 `Auth:BootstrapAdmin:Password` 是 `""`，
>   `docker-compose.yml` 的 `STRUO_ADMIN_PASSWORD` 預設為空。密碼留空時，建立管理員的那次執行會隨機產生
>   至少 24 個字元的密碼，並以 Warning 印出一次。設定的密碼若不符合 `Auth:Password`，或不分大小寫等於 `admin`，
>   現在會在任何環境被拒絕：`migrate`、`migrate:preview` 與 `Database:MigrateOnStartup` 啟動都會失敗，錯誤訊息點名
>   `Auth__BootstrapAdmin__Password`，資料庫已經植入過也一樣，直到把值改好或移除。只在 Production 出現的
>   預設密碼警告已移除。Playwright 測試從 `E2E_PASSWORD` 讀密碼，這個變數是必填。原本依賴
>   `admin@admin.com` / `admin` 的 fork，必須自己設定密碼，或從 `migrate` 的輸出讀產生的密碼。
> - 已啟用的 `Oidc` 區段，若 `Authority` 的路徑含有 `common`、`organizations` 或 `consumers` 其中一段，
>   或是 consumers 租用戶的 GUID，除非設定了 `Oidc:AllowedTenantId` 或 `Oidc:AllowedEmailDomains`，否則啟動時會被拒絕，錯誤訊息點名這兩個鍵。
>   使用多租用戶 authority 又沒有設定限制的 fork，必須設定其中一個，或改用單一 tenant 的 authority。
> - OIDC 登入現在預設送出 `prompt=select_account`，所以既有的 OIDC 部署在每次登入時都會看到提供者的帳號挑選
>   畫面。把 `Oidc:Prompt` 設為空字串，即可維持原本的行為（見「新增」）。
> - `GET /api/items/{collection}/{id}/revisions` 對未知的項目 id 回 404，原本回空陣列。垃圾桶中項目的版本紀錄
>   （列表與單筆，REST 與 GraphQL）需要該集合的刪除授權；沒有的呼叫端在 REST 收到 404，在 GraphQL 收到空清單
>   或 `null`。`IItemUseCases.ListRevisionsAsync` 與 `IGraphQlDataSource.ListRevisionsAsync` 改回傳可為 null 的
>   清單，`null` 代表項目未知或被隱藏。讀取結果的程式必須處理 `null`；fork 自己的實作遇到被隱藏的項目也必須回傳
>   `null`，否則不會隱藏垃圾桶中的項目。
> - `/openapi/v1.json` 與 `/scalar` 只在 Development 註冊，session cookie 在 Development 之外的所有環境一律帶
>   `Secure`；兩者原本只看 Production，所以類 Staging 環境（Staging、UAT 等）會公開 API 規格，並讓 cookie 走純
>   HTTP。新增的 `OpenApi:Enabled` 與 `Auth:Cookie:RequireSecure` 可分別覆寫預設值。在 Development 之外對外提供
>   OpenAPI 的 fork，必須設定 `OpenApi__Enabled=true`；在 Development 之外跑在 HTTP 上的 fork，必須設定
>   `Auth__Cookie__RequireSecure=false`。
> - 每個 GraphQL mutation 都需要已登入的呼叫端。就算 `public` 角色在該集合上有寫入授權，匿名 mutation 也會被以
>   `UNAUTHORIZED` 拒絕；查詢不受影響。這與 REST 的寫入端點一致，那邊本來就要求登入。原本不帶 session cookie
>   或 bearer token 就透過 GraphQL 寫入的用戶端，必須先登入。
> - 使用者 email 在每條寫入路徑上都以去除前後空白並轉成小寫的形式儲存：`POST /api/users`、透過 items API 與
>   GraphQL 對 `user` 集合的建立與更新、OIDC 登入建立的帳號，以及 bootstrap 管理員。與另一位使用者的 email
>   只差大小寫的值，會被以 `409` `CONFLICT` 拒絕。登入仍然不分大小寫比對，所以以大小寫混合儲存的資料列照常
>   可用，也不會改寫任何既有資料列。期待讀回自己送出的大小寫的用戶端，現在收到的是小寫。升級前，維運人員可用
>   `SELECT lower(email), count(*) FROM struo_users GROUP BY lower(email) HAVING count(*) > 1;`
>   列出既有的大小寫重複（資料表名稱依 `Database:TablePrefix` 調整），再合併或刪除多餘的資料列。
> - `ILoginAttemptThrottle` 以 `TryReserveAsync` 取代 `CheckAsync` 與 `RecordFailureAsync`；`ResetAsync` 不變。
>   `TryReserveAsync` 會把這次嘗試算進去並回報是否可以繼續，呼叫端要在驗證密碼之前呼叫它。實作這個介面的
>   fork 必須提供它，呼叫舊方法的 fork 必須改呼叫它。
> - 每次登入嘗試都計入 `RateLimiting:LoginAccount:PermitLimit`，不只失敗的（登入成功仍會重設計數）；設了
>   `Redis:ConnectionString` 時，Redis 連不上期間登入會回 5xx。
> - `ILanguageProvider` 改為非同步：`Enabled()`、`DefaultCode()`、`IsEnabled(code)` 由 `GetEnabledAsync()`、
>   `DefaultCodeAsync()`、`IsEnabledAsync(code)` 取代，另新增 `CanonicalizeAsync(code)`，回傳已啟用語言設定的
>   寫法，未啟用則回 `null`。實作這個介面的 fork 必須改這些簽章並加上 `CanonicalizeAsync`，呼叫舊方法的 fork
>   必須改呼叫非同步版本。
> - 翻譯 payload 裡的 locale 鍵與 `?locale=` 的值，以語言列設定的寫法儲存與查詢（`ZH-tw` 會變成 `zh-TW`），
>   不會改寫任何既有資料列。在 locale 比對區分大小寫的 PostgreSQL 與 SQLite 上（Oracle 預設也區分大小寫，但
>   文件中仍列為未驗證），若資料庫裡已有同一個項目以同一個 locale 的兩種寫法各存一列，兩列都會保留；
>   維運人員可用
>   `SELECT <外鍵欄位>, lower(locale), count(*) FROM <翻譯資料表> GROUP BY <外鍵欄位>, lower(locale) HAVING count(*) > 1;`
>   （把 `<外鍵欄位>` 換成翻譯資料表的外鍵欄位）找出，再刪除多餘的資料列。另有一種情況：某列只有一種寫法，
>   但不完全等於設定的語言代碼（語言是 `zh-TW` 而資料列存 `zh-tw`），在這些後端上會讀不到，該項目下次更新時
>   還會在它旁邊再插入一列。照上面的方式清掉重複列之後，用
>   `SELECT DISTINCT locale FROM <翻譯資料表> WHERE locale NOT IN (SELECT code FROM <語言資料表>);`
>   找出這類資料列，再逐一用
>   `UPDATE <翻譯資料表> SET locale = '<設定的代碼>' WHERE locale = '<儲存的寫法>';` 修正。框架自己的資料表
>   帶有 `Database:TablePrefix`（預設 `struo_`）；你自己的資料表維持你取的名稱。
> - 新增三個 `Query` 鍵來限制單一請求的成本。`MaxSortFields`（預設 5）限制頂層排序與每個巢狀清單 `sort`
>   的欄位數，`MaxDeepRelations`（預設 20）限制 `deep` 樹的關聯節點數，`MaxExpandRows`（預設 1000）限制
>   單次關聯讀取最多讀的列數。`offset` 沒有上限。`MaxFilterConditions` 現在是根層篩選與每個巢狀 `deep` 篩選共用的一份額度，
>   過去每個巢狀篩選各自計算。超過任一上限的請求回 400；關聯讀取超過 `MaxExpandRows` 時直接拒絕，不會
>   截斷。`IItemRepository.QueryWhereInFilteredAsync` 與 `QueryEntityWhereInAsync` 在取消權杖之前多了選用的
>   `int? maxRows`，實作這個介面的 fork 必須加上，以位置傳入權杖的呼叫必須改成具名（`ct: ct`）。
>   `QueryValidator.Validate` 多了選用的 `FilterBudget`。`DeepExpansionCoordinator.ExpandAsync` 由 `Prepare`
>   （驗證 `deep` 樹，接受 `FilterBudget?`）與 `ExpandPreparedAsync`（展開已準備好的樹）取代，用過
>   `ExpandAsync` 的呼叫端要改成兩個都呼叫。`ItemService` 在搜尋查詢或根層查詢之前就驗證 `deep` 樹，所以
>   依 id 的 `GET` 帶超限的 `deep` 時，即使該 id 不存在也回 400（以前回 404）。
> - 媒體庫對檔案的垃圾桶與清除（`DELETE /api/files/{id}`，清除加 `?purge=true`）改為套用其他集合刪除時
>   一樣的關聯規則。仍被 `OnDelete.Restrict` 關聯參照的檔案，兩者都會回 `409 CONFLICT`，過去會被移到
>   垃圾桶或清除。清除時會把 `OnDelete.SetNull` 的參照設為 null、移除多對多的連接資料列，過去這些參照
>   會留著、指向不存在的檔案。通用項目 API 與 GraphQL 刪除檔案走同一條流程（見「修正」）。
> - 圖片轉換的參數會被正規化，轉換本身也有了上限。請求的 `width` 或 `height` 會往上對齊到
>   `Struo:Files:ImageTransform:SizeSteps` 的下一個值（預設 64、128、256、320、480、640、768、1024、1280、
>   1600、1920、2560、3840、4096），所以 `width=100` 會得到 128 寬的圖。`fit=cover` 只對齊寬度，高度依請求的
>   比例推算並四捨五入到 8 像素的倍數。`fit` 只能是 `inside` 或 `cover`，其他值回 `400`。呼叫端給的
>   `quality` 四捨五入到 10 的倍數，範圍 10 到 100。只有 `TransformableContentTypes`（JPEG、PNG、WebP、
>   AVIF、GIF）裡的來源會被轉換。對 SVG 帶 `?width=` 會回原始位元組，超過 `MaxSourcePixels`
>   （50 000 000）或標頭讀不出來的來源也一樣。AVIF 網格或疊圖影像一律不轉換。libvips 讀到的尺寸也會在
>   解碼前對同一上限檢查。同時最多
>   進行 `MaxConcurrentTransforms`（2）個轉換，請求等超過 `QueueTimeoutSeconds`（10）秒就回 `503`
>   `IMAGE_TRANSFORM_BUSY`。變體快取由 `CacheMaxBytes`（2 GB）設上限，並以最久未使用者優先淘汰。需要精確像素
>   尺寸的用戶端，必須請求階梯上的尺寸或自行設定 `SizeSteps`；傳過其他 `fit` 值的用戶端必須改掉。
> - `IImageTransformer.Transform` 在請求之後多一個 `long maxSourcePixels` 參數，並回傳可為 null 的
>   `ImageTransformResult?`，`null` 代表解碼器會產生的影像超過該上限。實作這個介面的 fork 必須加上參數並遵守
>   上限，呼叫它的 fork 必須傳入上限並處理 `null`（改回傳原始位元組）。
> - API 主機啟動時就會載入原生 libvips（`NetVips.BlockUntrusted` 在服務註冊時設定），即使停用圖片轉換也一樣。
>   沒有可用 libvips 的主機會啟動失敗。
> - `Query:DefaultLimit` 大於 `Query:MaxLimit` 時啟動失敗，錯誤訊息點名這兩個鍵；過去主機照常啟動，預設分頁的
>   筆數會超過 `MaxLimit`。
> - 管理端映像的 Content-Security-Policy 會擋下指向自身以外來源的圖片與 API 呼叫，除非 `CSP_IMG_EXTRA` /
>   `CSP_CONNECT_EXTRA` 列出這些來源。從 CDN 或 presigned bucket URL（`Struo:Files:PresignedRedirect`）提供檔案、
>   設了絕對的外部 `Branding:LogoUrl`，或把 `VITE_API_BASE_URL` 指向其他來源的 fork，升級後這些圖片或請求會失效，
>   需先設定這兩個變數。

### 新增

- `ForwardedHeaders:Enabled`（預設 `false`）、`ForwardedHeaders:KnownProxies` 與
  `ForwardedHeaders:KnownNetworks` 讓 API 認列出的代理送來的 `X-Forwarded-For`、`X-Forwarded-Proto`、
  `X-Forwarded-Host`，套用在驗證、工作階段輪替與速率限制之前。位址或 CIDR 範圍格式錯誤，或啟用卻兩個清單
  都空，啟動會失敗並點名鍵。部署在反向代理後面、需要真正的用戶端位址（每個 IP 的登入限流）或 `https`
  OIDC 重新導向網址的，才需要設定；關閉時一切照舊。第 4、20 章有說明。

- `[CmsCollection(Name = "...")]` 可以固定集合名稱。這個名稱是權限授予、版本紀錄與其他資料列裡存的鍵，
  所以 fork 在資料出現之前先設好，之後重新命名 C# 類別就不會讓這些資料失去對應（翻譯類別的外鍵屬性
  仍須叫 `{類別名稱}Id`）。名稱必須符合 `^[a-z][A-Za-z0-9]*$` 且不可重複；重複時啟動會丟出
  `MetadataException` 並指出兩個型別。沒設 `Name` 時，集合仍沿用 camelCase 的類別名稱。

- 編輯者可以在媒體庫的檔案對話框把檔案切換為 `published` 或 `draft`；項目 API 對 `published`、`draft`
  以外的檔案 `status` 回 `400`。`Struo:Files:DefaultStatus`（`published` 或 `draft`，預設
  `published`）決定新上傳檔案的狀態，其他值會讓啟動失敗。已發布的檔案仍然任何持有其 id 的人都能讀取。
  模型說明見第 15 章。
  若某個檔案資料列儲存的 `status` 兩者皆非，任何帶有 `status` 的更新都會回 `400`，管理介面儲存標題或替代文字也
  包含在內；用 `PUT /api/items/file/{id}` 送出有效的 `status`，或直接修正該欄位，即可修復這類資料列。

- `Oidc:Prompt`（預設 `select_account`）設定 OIDC 授權請求的 `prompt` 參數，讓提供者一律顯示帳號挑選畫面。
  值可以是 `select_account`、`login`、`consent`、`none` 的一個或多個，以空格分隔；留空則不送 `prompt`
  （也就是原本的靜默登入）。無效的值會讓啟動失敗並點名 `Oidc:Prompt`。
  第 4、16 章有說明。

### 安全性

- 在 MySQL 與 MariaDB 上，語言代碼可以透過翻譯欄位的排序注入 SQL。用 `"Code"` 這種 JSON 鍵（而不是
  `code`）寫入的語言會略過代碼格式檢查，而排序把 locale 以重複引號的字串常值嵌進 ORDER BY 文字，這兩個後端
  並不把這種寫法視為安全。排序現在由型別化的 SqlSugar 運算式建出，把 locale 當成 SQL 參數綁定，任何排序都
  不再組 SQL 文字。代碼格式規則（`[A-Za-z0-9_-]`，1 到 35 個字元）現在在寫入交易內對儲存的語言資料列執行，
  與 JSON 鍵的大小寫無關。

- 帶著有效 session cookie 的密碼登入或 OIDC 登入，會把新使用者登入到該 cookie 既有的 session，因此被塞進
  受害者瀏覽器的 cookie 會變成受害者的 session。現在每次登入一律發出全新的 session，請求帶來的那個 session
  在登入成功後即撤銷；登入失敗則不動它。

- 登入嘗試現在會在驗證密碼之前就先記到帳號上，同時發出的猜測不再能讀到同一個計數、一起溜過
  `RateLimiting:LoginAccount:PermitLimit`。設了 `Redis:ConnectionString` 時，計數是所有實例共用的
  Redis 原子計數器。新增的 `RateLimiting:LoginConcurrency` 區段
  （`Enabled` 為 true、`PermitLimit` 4、`QueueLimit` 32）限制單一行程內同時驗證密碼的登入數，其餘回
  429 並帶 `Retry-After`。知道某個帳號 email 的人可以讓它在視窗結束前無法用密碼登入；SSO 登入不受影響。

- 管理端映像會送 `Content-Security-Policy`（指令稿只從映像本身載入、不可被嵌入框架、不允許外掛）與
  `Permissions-Policy`（關閉相機、麥克風、定位、支付與 USB）。代理出去的 `/api/*` 回應與兩條
  OIDC 回呼路徑帶 `default-src 'none'; frame-ancestors 'none'; sandbox`。容器變數 `CSP_IMG_EXTRA` 與
  `CSP_CONNECT_EXTRA`（預設空字串）可為 `img-src` 與 `connect-src` 加入來源；圖片或 API 呼叫走向其他來源
  （例如 CDN 或 bucket 的 presigned URL）的 fork 必須設定它們（見破壞性變更）。主題初始化是檔案
  `theme-init.js`，不再是 `index.html` 裡的內嵌指令稿。

### 修正

- OIDC 登入可以在隨附的管理映像 nginx 後面運作。映像把 `/signin-oidc` 與 `/signout-callback-oidc` 和
  `/api/` 一樣代理給 API，並把用戶端的 `Host` 標頭連同埠號當作 `Host` 與 `X-Forwarded-Host` 轉送（原本送的是
  不含埠號的主機名稱），讓 API 組出的重新導向網址與向提供者登記的一致。`/api/` 之外的自訂
  `Oidc:CallbackPath` 要在 `frontend/nginx/default.conf.template` 另加一個 `location` 區塊。

- 外部登入失敗或被拒絕（提供者錯誤、使用者拒絕同意、tenant、網域、email 或停用帳號的拒絕）時，瀏覽器會被
  導向 `/login?error=<code>`，登入頁顯示在地化的訊息後移除該參數；原本瀏覽器會停在一段原始的 `401` JSON
  回應上。代碼是 `external_login_failed`、`external_login_denied`，以及
  `external_login_<NoEmail|EmailNotVerified|DomainNotAllowed|TenantNotAllowed|Inactive>`；例外訊息絕不會進到
  網址。第 16 章列出這些代碼。

- `Struo:ContentAssemblies` 裡載入不了的項目仍會讓啟動失敗並丟出 `MetadataException`，現在它的
  `InnerException` 帶著原始的載入失敗。

- 已啟用語言清單以非同步查詢載入，載入失敗時不會留到請求結束：下一次存取會重新查詢。

- `/health/live` 與 `/health/ready` 不再解析呼叫端的權限，所以角色資料庫失敗時，存活探測不會回 500
  而讓健康的執行個體被重啟。

- Production 環境啟動時若 `Redis:ConnectionString` 是空的，會記錄一則警告：工作階段與登入節流此時存放在
  行程記憶體，只能跑單一副本，重新啟動會讓所有使用者登出。取代角色的權限授權時，會加入呼叫端已經開啟的交易，
  不再自行提交。第 16 章說明 API 存取權杖在改密碼後仍然有效。

- 寫入撞到資料庫的唯一鍵（例如重複的角色名稱）時，REST 與 GraphQL 都回 `409 CONFLICT`，訊息是
  `A record with the same unique value already exists.`，每一種支援的資料庫都一樣；先前會回 500。訊息不會
  出現索引或欄位名稱。

- 清除（purge）項目時，會把所有參照它的資料列的外鍵設為 null，這個陳述式現在會為欄位名稱加上引號。關聯欄位的
  欄位名稱若是保留字（`order`、`user`、`group`），清除會因 SQL 語法錯誤而失敗；混合大小寫的自訂欄位名稱在
  PostgreSQL 上則比對不到。

- 透過通用項目 API（`DELETE /api/items/file/{id}`）或 GraphQL 的 `deleteFile` 刪除檔案，行為與媒體庫一致。
  移到垃圾桶時，若該檔案是品牌 Logo 會一併清除這個設定；清除（purge）時還會刪除翻譯、Logo 參照與儲存的檔案
  內容。清除不再留下檔案內容，刪除檔案內容時儲存端失敗，會以警告記錄並附上儲存鍵，不再被忽略。

- 在影格標頭之前帶有超過 64 KB EXIF 或 ICC 中繼資料的 JPEG（手機照片常見），上傳時會取得寬度與高度，圖片轉換端點
  也會縮放它，不再直接回傳原圖。讀取器依 JPEG 區段長度一路走到影格標頭；被截斷的檔案，或區段長度超出檔案結尾的檔案，
  仍回報沒有尺寸。

- 上傳時若資料庫寫入失敗（資料庫中斷、請求被取消），會移除已經儲存的檔案內容，並回傳原本的錯誤。移除檔案內容
  時若失敗，會以警告記錄並附上儲存鍵，不會取代上傳本身的錯誤。

### 升級說明

Redis 登入節流改用新的 `login-attempts:` 鍵前綴計數，所以升級時每個帳號的登入嘗試計數會歸零；舊的
`login-throttle:` 項目會自行過期。滾動式部署期間，仍在 0.10 的實例與
0.11 的實例各用不同的鍵計數，帳號在所有實例都升到 0.11 之前，可能收到上限兩倍的嘗試次數。

語言代碼的格式規則在每次寫入語言集合（包括刪除）時，檢查該集合的每一個資料列。已經存在的格式不合的代碼，會讓
語言集合的所有寫入被擋下，直到你修正它為止；若有兩個以上格式不合的資料列，API 既修不了也刪不掉它們。請先檢查
已儲存的語言資料列裡是否有不符合 `[A-Za-z0-9_-]{1,35}` 的代碼，並在升級前直接在資料庫裡修正或刪除這些資料列。

快取裡既有的圖片變體是依未正規化的參數產生鍵，現在的請求會算出不同的鍵，所以這些變體再也不會被讀到。它們仍
計入 `CacheMaxBytes`，第一次碰到上限的寫入可能會把它們清掉。刪除 `CachePath` 目錄可以立刻回收空間；
`CacheMaxBytes` 設為 `0`（不設上限）時，它們會一直留著，直到你自己刪除。

升級前請在每台主機安裝 libvips，因為主機現在需要它才能啟動（見破壞性變更）。

若已啟用 OIDC，且 `Oidc:Authority` 的路徑含有 `common`、`organizations` 或 `consumers` 其中一段（或 consumers
租用戶的 GUID），升級前請先設定 `Oidc:AllowedTenantId` 或 `Oidc:AllowedEmailDomains`，否則主機會拒絕啟動。

若你的 `.env` 是從較早的 `.env.example` 複製來的，裡面會有 `STRUO_ADMIN_PASSWORD=admin`。升級前請清空它，或改成
符合 `Auth:Password` 的值：compose 的 `api` 服務會執行 `Database:MigrateOnStartup`，遇到這個值就拒絕啟動，資料庫
已經植入過也一樣。

若 fork 換掉了 `frontend/nginx/default.conf.template`，請帶過去 CSP 與 `Permissions-Policy` 標頭、`/signin-oidc` 與
`/signout-callback-oidc` 兩個 location，以及 `Host` 與 `X-Forwarded-Host` 用的 `$http_host`。

## 0.10.0 — 2026-10-14

> [!CAUTION]
> **破壞性變更**
>
> - REST 回應裡每個 `DateTime` 都是以 `Z` 結尾的 UTC 時刻，例如 `2026-10-14T02:00:00Z`。多數欄位以前是沒有
>   時區的字串。把那些字串當成本地時間讀的客戶端，現在會讀成不同的時間，請檢查解析這些值的程式。
>   從這版起擷取的修訂快照也帶 `Z`，REST 與 GraphQL 都一樣。
> - 透過 API 寫入只有日期的值（例如 `2026-10-14`）是 UTC 午夜，回傳 `2026-10-14T00:00:00Z`，所以 UTC 以西
>   的瀏覽器會顯示前一天。

### 修正

- 管理後台的日期時間欄位顯示瀏覽器本地時間。以前在 UTC+8 輸入 10:00，重新載入後會顯示 02:00。
- 透過 REST 或 GraphQL 寫入帶時差的日期時間（例如 `2026-10-14T10:00:00+08:00`），在一般的 `DateTime`
  欄位，以及 MySQL、MariaDB 與 SQLite 上帶時區的欄位，現在存成它指的那個時刻。以前是存成 API 主機的本地時間。

### 升級說明

0.9.4 及更早版本，在 UTC 以外的主機上，透過 API 寫入帶非 `Z` 時差的值，在一般的 `DateTime` 欄位，
以及 MySQL、MariaDB 與 SQLite 上帶時區的欄位，存進去的是主機本地時間。那些資料列和正確的看不出差別，
需要的話得手動修正。PostgreSQL 與 SQL Server 上帶時區的欄位，從 0.9.2 起就存得正確。

管理後台寫入的值一直都是對的。0.9.4 及更早版本產生的修訂快照，仍是沒有時區的字串。

## 0.9.4 — 2026-10-14

### 安全性

- `System.Security.Cryptography.Pkcs` 升到 10.0.13。`Microsoft.Data.SqlClient`（經由 `SqlSugarCore` 與
  `FluentMigrator.Runner.SqlServer`）和 `Oracle.ManagedDataAccess.Core` 帶進的 9.0.0 受 GHSA-846f-f764-76mx
  （高）與 GHSA-2fmv-rv2c-59x7（中）影響，兩者都是 .NET 的阻斷服務弱點。NuGet 稽核會因此讓 0.9.3 及更早
  版本的還原失敗。

## 0.9.3 — 2026-10-13

### 修正

- 一般 `DateTime` 欄位（沒有掛 `TimestampWithTimeZone`，例如 `CreatedAt`、`UpdatedAt`、`DeletedAt`
  與 fork 自己的日期欄位）用 `_eq`、`_neq`、`_gt`、`_gte`、`_lt`、`_lte`、`_in`、`_nin` 篩選時，帶 `Z` 或時差的值
  照它指的時刻比，沒有時區的值當成 UTC。0.9.2 及更早版本把這種值換成 API 主機的當地時間來比，所以 API
  主機不在 UTC 時，結果會差一個時差；改版後這類查詢的結果會跟著變，這是行為修正。
- SQL Server 上，對掛 `TimestampWithTimeZone` 的欄位算 `min`／`max` 不再擲出
  `InvalidCastException`。
- PostgreSQL 上，這些欄位的 `min`／`max` 回傳 UTC 時刻（JSON 結尾帶 `Z`），不再帶 API 主機的時差。

### 安全性

這幾項都是建置工具的間接依賴，不會進到打包後的程式：

- 前端與文件站的 `source-map-js` 升到 1.2.2（GHSA-68fv-2mgg-jv7q）。
- 文件站的 `vue` 升到 3.5.43，帶進修好的 `@vue/server-renderer`（GHSA-g2v6-rqmx-r4w6）。
- 前端的 `postcss-selector-parser` 升到 7.1.6（GHSA-rj75-hqrm-r3gf）。`@tailwindcss/typography` 把它
  鎖在 6.0.10，6.x 沒有修補版，所以 `frontend/pnpm-workspace.yaml` 用 override 跨主版號升級。

### 升級說明

不需要處理資料：CMS 自己寫入的時間戳（稽核欄位、修訂、工作階段等）一直都是對的，改的只有篩選與彙總怎麼讀值。

## 0.9.2 — 2026-10-13

### 修正

- 掛 `[ColumnShape(ColumnShape.TimestampWithTimeZone)]` 的 `DateTime` 欄位，在 PostgreSQL 與
  SQL Server 上存的是 UTC 時刻，讀回 `DateTimeKind.Utc`，不受 PostgreSQL 伺服器 `TimeZone` 與 API
  主機時區影響。核心裡是 `UserSession.CreatedAt`／`ExpiresAt`、`SiteSettings.UpdatedAt`、
  `MediaFolder.CreatedAt`／`UpdatedAt`。
- 更新媒體資料夾時 `MediaFolder.CreatedAt` 保持不變，不管 API 主機與 PostgreSQL 的時區是否相同。
- SQL Server 上這些欄位保留到 100 奈秒，不會被捨入到 1/300 秒。
- REST 與 GraphQL 用 `_eq`、`_neq`、`_gt`、`_gte`、`_lt`、`_lte`、`_in`、`_nin` 篩選這些欄位時，值
  當成時刻比較：帶 `Z` 或時差的值照它指的時刻，沒有時區的值當成 UTC，結果不受資料庫伺服器與 API
  主機的時區影響，每個後端都一樣。0.9.1 的 MySQL、MariaDB 與 SQLite 把帶 `Z` 或時差的值換成 API
  主機的當地時間來比，PostgreSQL 依連線時區解讀沒有時區的值。`_contains`、`_starts_with`、`_ends_with`
  照舊。
- PostgreSQL 與 SQL Server 上，這些欄位在 API JSON 裡是結尾帶 `Z` 的 UTC 字串，例如 `MediaFolder`
  的 `createdAt`、`updatedAt`，以及 fork 自己掛 `TimestampWithTimeZone` 的欄位。PostgreSQL 原先輸出
  API 主機的時差（如 `+08:00`），SQL Server 沒有時區後綴；用戶端照字串解析時要確認這點。

### 升級說明

只有 PostgreSQL 需要處理，而且只在 0.9.1 或更早版本寫入資料時，連線的時區（伺服器的 `TimeZone`，
連線字串有 `Timezone` 時以它為準）不是 UTC。那段期間寫入的值都提早了該時區的時差，0.9.2 會照實際
時刻讀出，看起來就差了那個時差。

查舊時區時，用 API 的資料庫帳號連到 API 的資料庫，在沒有設定 `PGTZ` 的 psql 裡跑
`SHOW timezone;`：`ALTER DATABASE` 或 `ALTER ROLE` 設的 `timezone` 會讓它和伺服器預設不同。
API 的連線字串設了 `Timezone`，或 API 主機設了 `PGTZ` 環境變數時，舊時區就是那個值。

先備份資料庫，再停下舊版 API，在啟動 0.9.2 之前跑一次下面的修正，把
`'Asia/Taipei'` 換成舊時區；表名前綴不是 `struo_` 時換成 `Database:TablePrefix` 的值。0.9.2
啟動後寫入的資料已經正確，修正只能跑一次，跑兩次或在新資料寫入後才跑都會再位移一次。fork 自己掛
`TimestampWithTimeZone` 的欄位照同樣寫法修正。

```sql
BEGIN;
UPDATE struo_user_sessions
   SET createdat = (createdat AT TIME ZONE 'Asia/Taipei') AT TIME ZONE 'UTC',
       expiresat = (expiresat AT TIME ZONE 'Asia/Taipei') AT TIME ZONE 'UTC';
UPDATE struo_site_settings
   SET updatedat = (updatedat AT TIME ZONE 'Asia/Taipei') AT TIME ZONE 'UTC';
UPDATE struo_media_folders
   SET createdat = (createdat AT TIME ZONE 'Asia/Taipei') AT TIME ZONE 'UTC',
       updatedat = (updatedat AT TIME ZONE 'Asia/Taipei') AT TIME ZONE 'UTC';
COMMIT;
```

psql 依序印出 `BEGIN`、三行 `UPDATE <列數>` 與 `COMMIT`。

API 主機時區與 PostgreSQL 時區不同的環境，`MediaFolder.CreatedAt` 已經累積的位移，這段修正救不
回來：資料庫裡沒有原本的值。SQL Server、MySQL、MariaDB 與 SQLite 不用處理。

## 0.9.1 — 2026-10-13

> [!CAUTION]
> **破壞性變更**
>
> - Compose 預設把每個埠只綁在 `127.0.0.1`，只有跑這套服務的機器連得到 PostgreSQL、Redis、API、
>   後台與 MinIO。從其他機器連進來的人要設定 `STRUO_BIND_ADDRESS=0.0.0.0`（寫進 `.env` 或設在
>   shell），埠就會開在所有網路介面上；固定的開發密碼與沒有密碼的 Redis 也會對網路公開。

### 修正

- `migrate:preview` 印出核心種子的 `INSERT` 時，bootstrap 管理員的密碼雜湊以 `<redacted>`
  取代，管理員 email 照常顯示。`migrate` 與 `MigrateOnStartup` 寫入的仍是真正的雜湊。

## 0.9.0 — 2026-10-12

> [!CAUTION]
> **破壞性變更**
>
> - 資料表只由 FluentMigrator migration 建立；啟動時 CodeFirst 不再建表。還有 migration 沒套用時，API 拒絕啟動。
>   把 `migrate`（`dotnet run --project src/Struo.Api -- migrate`，映像內是 `dotnet Struo.Api.dll migrate`）
>   放進部署步驟，或設 `Database:MigrateOnStartup=true`。
> - 集合、翻譯 sidecar 與 junction 的表要有 migration：每個都用
>   `make:migration <名稱> --entity <型別> --output <目錄>` 產生，再用 `migrate` 套用。
> - v0.8.x 建出來的既有資料庫，啟動、`migrate` 與 `MigrateOnStartup` 都會拒絕並要求 `migrate:baseline`。
>   先替 fork 自己已存在的表產生 migration，再跑一次 `migrate:baseline`，之後才用 `migrate`。
>   完整步驟見[第 24 章](https://jimmy-yu-uu.github.io/struo-cms-official-site/zh-TW/guide/24-upgrading-from-0-8)。
> - `Database:MigrationsPath`、`Database:AutoSyncSchema` 與 `db/migrations/` 移除，`.sql` 腳本不再執行；
>   設定鍵還在時啟動會記警告。之後的結構變更寫成繼承 `StruoMigration` 的 FluentMigrator migration。
>   `{prefix}schema_migrations` 表不再使用，版本記在 `{prefix}schema_versions`。
> - 種子資料改由核心的種子 migration 寫入，在 `migrate` 或 `MigrateOnStartup` 期間執行，讀
>   `Auth:BootstrapAdmin:*`、`Localization` 與 `Rbac:PublicReadCollections`；跑 `migrate` 的環境要有這些設定。
> - 移除的公開型別：`DatabaseInitializer`、`MigrationRunner`、`SchemaMigration`、`SchemaGuard`
>   （連同 `TranslationSidecarDescriptor`）、
>   `DataSeeder`、`LanguageSeeder`、`AdminUserSeeder`、`RbacSeeder`（後三者只留在測試專案當輔助類別）。
>   呼叫它們的 fork 程式碼要移除。
> - Development 環境啟動時以 `SchemaChecker` 比對資料庫與 entity，任何錯誤都中止啟動（取代 `SchemaGuard`，
>   檢查範圍更廣）。用 `migrate:check` 看明細。
> - Compose 服務不再有固定的 `container_name`（`struo-postgres` 變成 `<專案名>-postgres-1`）；
>   用 `docker exec struo-postgres` 的腳本要改。具名 volume 名稱不變，資料照舊。
> - 從 v0.8.x 升上來的資料庫還要做各後端的後續處理（SQL Server 的 access token 索引與
>   `varchar` → `nvarchar`；MySQL／MariaDB 的 `datetime(6)` 與 utf8mb4），見第 24 章。

### 新增

- `Struo.Api` 的 migration 指令（第一個引數）：`migrate`、`migrate:status`、`migrate:preview`、
  `migrate:baseline`、`migrate:check`、`make:migration`。結束碼：0 成功、1 失敗、2 用法錯誤。
- 設定鍵 `Database:MigrateOnStartup`（預設 `false`）與 `Database:MigrationLockTimeoutSeconds`
  （預設 60，範圍 1–3600）。
- `migrate` 會取得 advisory lock，並行執行時每支 migration 只套用一次：PostgreSQL、MySQL／MariaDB
  與 SQL Server 有鎖；SQLite 與 Oracle 沒有，Oracle 會記警告。
- `StruoMigration` 基底類別：`Db`、`FrameworkTable(...)`、`CreateTranslationUniqueIndex(...)`，以及
  欄位輔助方法 `AsJson(Db)`、`AsLongText(Db)`、`AsTimestamp(Db)`、`AsShape(shape, Db)`。
- `SchemaChecker.Check(db, dbType, entityTypes)`：fork 的測試可斷言 `HasErrors` 為 false。
- `ColumnShape.Timestamp`。
- 核心 migration `202610080000_CreateCoreSchema` 與 `202610080001_SeedCoreData`；範例 Blog 附
  `202610080100_CreateBlogSchema`。
- `docker compose up -d --build` 起整套環境：postgres、redis、`api`（埠 8081）與 `admin`（埠 8080）；
  變數 `STRUO_ADMIN_PORT`、`STRUO_API_PORT`、`STRUO_ADMIN_EMAIL`、`STRUO_ADMIN_PASSWORD`。
- 新依賴 `FluentMigrator.Runner.*` 8.0.1（Core、Postgres、SqlServer、MySql、SQLite、Oracle）。
- 測試連線設定鍵 `Testing:SqlServerConnection`、`Testing:MySqlConnection`、
  `Testing:MariaDbConnection`，只認 `STRUO_TEST_SQLSERVER_CONNECTION`、
  `STRUO_TEST_MYSQL_CONNECTION`、`STRUO_TEST_MARIADB_CONNECTION` 覆寫；`STRUO_TEST_BACKEND`
  把整套測試搬到實際後端。見第 22 章。
- `migrate` 與 `MigrateOnStartup` 不把執行的 SQL 寫進記錄，因為種子的 `INSERT` 含預設管理員的
  密碼雜湊。`migrate:preview` 會印出這段 SQL，輸出要當機密處理。

### 變更

- SQL Server 2025、MySQL 8.4 與 MariaDB 11.8 列為已驗證的後端，與 PostgreSQL 並列；Oracle 仍未驗證。
  版本表見 `AGENTS.md` 的「Verification」。
- SQL Server 的字串欄位用 `nvarchar`；`migrate:check` 對 `varchar`／`char`／`text` 欄位發出
  `NonUnicodeString` 警告。
- MySQL／MariaDB 上沒有指定形狀的 `DateTime` 是 `datetime(6)`（微秒）；其他後端不變。
- API 映像不再含 `db/migrations`。CI 的 docker job 在 smoke test 前先跑 `migrate`，並加測 Compose 環境。
- `docker compose up -d` 會一併建置並啟動 API 與後台。開發時只要依賴服務，改用
  `docker compose up -d postgres redis`；要加 MinIO，用
  `docker compose --profile s3 up -d postgres redis minio createbuckets`。
- 後端套件升級：`AWSSDK.S3` 4.0.104.1、`NetVips.Native` 8.18.7、`Scalar.AspNetCore` 2.17.13、
  `coverlet.collector` 10.1.0。
- 前端套件升級：11 個 `@tiptap/*` 套件 3.31.4、`@lucide/vue` 1.49.0、`@tanstack/vue-table` 9.2.6、
  `vue-i18n` 11.4.13、`vite` 8.3.2、`@types/node` 26.6.4、`jsdom` 30.1.2、`vue-tsc` 3.3.12。

### 修正

- SQL Server：沒有 access token 的使用者可以並存；`accesstoken` 索引改為非唯一（舊的唯一索引只容許
  一筆 NULL）。只影響新建的資料庫，升級的資料庫見第 24 章。
- SQL Server：整數欄位的 `aggregate[avg]` 不再用整數除法。
- SQL Server：`int` 欄位的 `aggregate[sum]` 超過 2^31 不再溢位。
- SQL Server：取消的請求以取消例外呈現，不再是 `SqlSugarException`。
- MySQL／MariaDB：一秒內的兩次寫入維持順序（微秒時間戳）。只影響新建的資料庫。
- 檔名超過 255 個 UTF-16 編碼單位的上傳不再失敗：檔名截到欄位寬度並保留副檔名；檔名與標題的截斷都不會切開代理對。
- 同一個行程使用多個資料庫後端時，欄位型別與資料列繫結不再互相混用（`ProviderScopedReflectionCache`）。

## 0.8.2 — 2026-10-01

### 變更

- 後端套件升級：`AWSSDK.S3` 4.0.103.4、`HotChocolate.AspNetCore` 16.6.7、`Scalar.AspNetCore` 2.17.10。
- 前端套件升級：`@lucide/vue` 1.48.0、`vite` 8.3.1、`@types/node` 26.6.3。

## 0.8.1 — 2026-10-01

### 修正

- 後台側欄的版號改為讀取 `frontend/package.json` 的 `version`（建置時由 Vite 注入），不再是寫死的字串。

## 0.8.0 — 2026-10-01

> [!CAUTION]
> **破壞性變更**
>
> - 框架自帶的 12 張資料表現在帶有前綴，由 `Database:TablePrefix` 決定，預設 `struo_`（`users` →
>   `struo_users`，`schema_migrations` → `struo_schema_migrations`）。範例專案與你自己的集合不加前綴。
>   對既有資料庫：啟動時會在新名稱下建出一組空的框架資料表並植入初始資料（含預設管理員），舊表不會
>   被讀取。二選一：把 `Database:TablePrefix` 設成空字串沿用舊表；或把舊表改成帶前綴的名稱再啟動。
> - 核心資料表的索引與唯一約束名稱跟著表名走：`ix_<表名>_<欄位>`、`ux_<表名>_<意義>`，例如
>   `ux_struo_revisions_item_no`。自己寫的 migration 若引用舊索引名稱，要一併更新。
> - 有設定 `Database:MigrationsPath` 的 fork 要注意：追蹤表也帶前綴（`struo_schema_migrations`），新表是空
>   的，所以什麼都不做就啟動會把目錄裡每一支腳本重跑一次，第一支對既有表的 `ALTER` 就會失敗並中止啟動。
>   處理方式同上：把前綴設成空字串，或連同其他表一起把 `schema_migrations` 改名。
> - 自己寫的 migration 若以名稱指到核心資料表（例如 `ALTER TABLE users`），要改成帶前綴的名稱
>   （`struo_users`）。把舊表改名而不是重建時，舊的索引名稱會留下來，不會自動變成 `ux_struo_…`。
> - `LanguageSeeder.SeedAsync` 與 `DataSeeder.SeedAsync` 多了一個 `LocalizationOptions` 參數；只影響直接呼叫它們的 fork 程式碼。
> - 沒有任何啟用語言時，`ILanguageProvider.DefaultCode()` 擲出例外，不再回傳 `"en"`。正常情況下走不到這裡（見下方 `language` 集合的規則）。
> - 後台 SPA 的介面語言 API 改了：`UiLocale` 型別搬到 `@/locales`；`DEFAULT_UI_LOCALE` 移除；
>   `resolveInitialUiLocale(saved, enabled, fallback)` 改為純函式；`uiLocaleStore.set()` 回傳布林值並拒絕
>   未啟用的語系；掛載前必須先呼叫 `uiLocaleStore.configure()`。fork 若改過這幾個檔案要跟著調整。
> - i18n 的 fallback 語系改為 `AdminUi:DefaultLocale`（出貨為 `zh-TW`），不再固定是 `en`。
> - 既有的 `struo_languages` 表若已違反規則（例如零個或兩個預設、`en` 與 `EN` 並存），任何讓它維持違規
>   的寫入都會被拒絕；做一次修正寫入即可。

### 新增

- `Database:TablePrefix` 設定鍵（環境變數 `Database__TablePrefix`），啟動時驗證格式。
- `Localization` 設定段：`struo_languages` 表第一次建立時的種子來源（`Languages`、`DefaultLanguage`），啟動時驗證。
- `AdminUi` 設定段：後台提供的介面語言與預設（`Locales`、`DefaultLocale`），經 `GET /api/config` 的 `uiLocales`、`uiDefaultLocale` 送給前端；只啟用一個語言時切換器不出現。
- `language` 集合的寫入規則：`code` 不分大小寫唯一、至少一列啟用、啟用列中恰好一列為預設；違反回 400。

## 0.7.0 — 2026-09-23

專案轉為開源時的現狀。版本紀錄從這一版開始。
