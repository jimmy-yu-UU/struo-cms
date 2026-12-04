# 17. 角色與權限

通過驗證之後，呼叫方能對哪些集合執行哪些操作、系統如何計算有效權限，以及如何在後台與 API 管理角色，是本章的主題。認證與憑證機制請參閱[第 16 章：認證與 SSO](16-authentication.md)。

## RBAC 資料表

RBAC 模型建構在三個主要集合上：使用者、角色與逐集合授權。

| 集合 | 資料表 | 內容 |
|---|---|---|
| `user` | `struo_users` | email、密碼雜湊、啟用狀態、token 雜湊、角色 |
| `role` | `struo_roles` | 角色名稱、`isSuperAdmin` 旗標、描述 |
| `permission` | `struo_permissions` | 每個角色對每個集合的授權設定 |

- `user` 上的 `password` 與 `accessToken` 皆同時宣告為 `Hidden` 與 `ReadOnly`，因此雜湊值不會出現在查詢回應中，也無法由用戶端直接寫入。
- 使用者的角色是對 `role` 的 `TagSelect` 多對多關聯（在後台表單中勾選角色名稱），底層由第四張隱藏 junction 資料表 `userRole`（`struo_user_roles`）維護，對呼叫方不可見。
- 每筆 `permission` 列指定一個角色與一個集合，並只包含三個授權旗標：`canRead`、`canWrite`、`canDelete`（沒有第四個旗標，也不另設「可讀未發布內容」旗標）。
- 角色本身的 `isSuperAdmin` 並非逐集合授權，而是整條權限檢查鏈的全域短路開關。

## 有效權限的計算方式

同一名使用者可能同時擁有多個角色，因此系統會在**每次請求**重新計算當下的有效權限：

1. **中介層介入**：`PermissionResolutionMiddleware` 於認證之後執行（`/health` 路徑除外，確保權限資料暫時無法讀取時健康檢查仍能正常回應）。請求管線順序為：認證 → 授權 → CSRF → 流量限制 → 權限解析 → 控制器——因此被 `429` 限流擋下的請求不會再去讀取角色權限。
2. **無條件聯集 `public` 角色**：系統會先將呼叫方持有的角色與 `public` 角色的授權取聯集——無論呼叫方是匿名、未指派角色或已有多個角色，`public` 授權永遠納入計算。這能避免登入後反而比匿名訪客讀得更少。此查詢直接讀取資料庫，繞過一般投影與權限檢查。
3. **跨角色取聯集（OR）**：`PermissionResolver.Resolve` 針對每個集合合併計算三個旗標（集合名稱不分大小寫）：只要任一角色授予該旗標，結果即為 `true`。
4. **短路與安全預設**：只要任一持有角色的 `isSuperAdmin` 為 `true`，系統直接短路將所有集合的三個旗標視為 `true`，不再查閱授權列；未列出任何授權的集合則預設三個旗標皆為 `false`。
5. **請求內快取**：計算結果僅快取於該次請求範圍內，控制器與後續授權檢查共用同一份結果，不重複查詢。

## 讀、寫、刪授權

三個旗標各自控管的操作與[第 13 章：REST API 端點參考](13-rest-endpoints.md)的權限欄一一對應：

- **`canRead`**：清單查詢、單筆 `GET`、版本紀錄列表與單筆讀取、GraphQL 查詢，以及隨清單回傳的 facet 與彙總；檢視垃圾桶內項目的版本歷史另外需要 `canDelete`（見[第 9 章](09-revisions-and-trash.md)）。
- **`canWrite`**：通用路徑的新增、更新與版本還原，以及檔案上傳。
- **`canDelete`**：通用路徑的刪除（丟進垃圾桶或永久清除）與復原，以及檔案的刪除與復原。

其他關聯與特例規則：

- **查詢垃圾桶**：指定非預設的 `deleted=` 模式需要 `canDelete`（非 `canRead`），詳見[第 9 章：版本紀錄與軟刪除](09-revisions-and-trash.md)。
- **未發布檔案**：系統沒有獨立的「讀取未發布」權限；草稿檔案是唯一例外，必須同時「已登入」且具備 `file` 寫入授權才能讀取，否則一律回傳 `404`（見[第 15 章：檔案、媒體與圖片轉換](15-files-and-media.md)）。
- **多對一外鍵查詢的讀取授權**：篩選、排序或彙總用到多對一外鍵欄位時，需要目標集合的讀取權限，否則回傳 `403`（`Read not permitted on '<target>'.`）；若該外鍵同時宣告為可見欄位，或指向同一集合本身，則不受此限（細節見[第 10 章](10-query-basics.md)）。
- **關聯連結的讀取授權**：建立或更新項目時若指定關聯連結，另須具備連結目標集合的讀取授權（見[第 8 章](08-relations.md#連結的寫入要求)）。
- **無讀取授權的寫入回應**：寫入授權不等於讀取授權。若呼叫方只有寫入而沒有讀取授權，寫入回應僅回傳 `id` 與 `version`（REST 見[第 13 章](13-rest-endpoints.md)，GraphQL 見[第 14 章](14-graphql.md)）。

## `AdminOnly` 集合

集合可宣告 `[CmsCollection("Vault", AdminOnly = true)]`（語法見[第 5 章：定義集合](05-collections.md)）。框架內建的 `user`、`role`、`permission`、`userRole` 皆未宣告此屬性，而是依下節的一般集合規則授權。

`AdminOnly` **僅限制寫入**：通用 CRUD 路徑上的建立、更新、刪除、復原與版本還原一律要求呼叫方為超級管理員，即使某角色持有 `canWrite` 或 `canDelete` 亦會被擋下；讀取不受影響，仍依一般 `canRead` 判定。

每個寫入端點皆先執行一般集合授權檢查，緊接著才執行超級管理員檢查：

- 缺少寫入授權：回傳 `Write not permitted.`（建立、更新、版本還原）。
- 缺少刪除授權：回傳 `Delete not permitted.`（刪除、復原）。
- 具備對應授權但非超級管理員：回傳 `Writes to '{collection}' require a super-admin.`。

## 使用者與角色是一般集合

`user` 與 `role` 在權限矩陣中各自擁有一列，可對一般角色授予讀、寫或刪除。`permission` 與 `userRole` 屬於隱藏 junction，本身沒有獨立授權與矩陣列，而是繼承所屬集合的授權（讀取跟隨讀取，寫入與刪除皆跟隨寫入）；直接存於這兩個名稱底下的授權會被忽略。

整個身分管理領域的授權對應如下：

| 操作 | 所需授權 |
|---|---|
| 指派使用者角色（表單欄位或 `userRole`） | `user` 寫入 ＋ `role` 讀取 |
| 變更角色授權（權限端點或 `permission`） | `role` 寫入 |
| 建立帳號、重設他人密碼、核發／撤銷 token | `user` 寫入 |
| 查看 token 狀態與有效權限 | `user` 讀取 |
| 刪除使用者或角色 | 對應集合的 `canDelete` |
| 修改本人密碼 | 不需任何授權 |

其中建立帳號對應 `POST /api/users`，變更角色授權對應 `PUT /api/roles/{id}/permissions`。透過通用項目 API 寫入 `permission` 資料列時，集合名稱必須是已知集合（否則回傳 `400`），儲存時會正規化為集合宣告的大小寫；若呼叫方無權異動目標角色，則優先回傳 `403`。

### 超級管理員角色

- **`isSuperAdmin` 一律唯讀**：超級管理員屬於系統角色，`role.isSuperAdmin` 對所有呼叫方（含超級管理員本人）皆為唯讀；請求中夾帶此欄位會被靜默忽略，與其他唯讀欄位一致。
- **來源與保護範圍**：種子資料建立的 `admin` 即為超級管理員角色；透過 API 新建的角色絕不會成為超級管理員，要取得該身分只能加入既有的超級管理員角色。任何由 migration 或種子資料設為 `isSuperAdmin = true` 的角色都會保留此旗標並受同等保護。
- **外部 SSO 預設停用**：既有的超級管理員帳號預設無法透過 OIDC 外部登入，除非該提供者明確設定 `AllowSuperAdminSignIn = true`（詳見[第 16 章](16-authentication.md)）。

### 僅限超級管理員的操作

非超級管理員（即使持有 `user` 或 `role` 授權）只要操作對象涉及超級管理員帳號（任何超級管理員角色的成員）、超級管理員角色或 `public` 角色，一律收到 `403` `FORBIDDEN`（訊息以 `Only a super-admin can` 開頭）：

- 更新、停用、刪除、復原或還原超級管理員帳號。
- 重設超級管理員帳號的密碼、核發或撤銷其存取 token、解除其登入鎖定。
- 更新、復原或還原超級管理員角色或 `public` 角色，以及修改兩者的權限授權。
- 透過任何路徑（角色欄位、`userRole` 列、GraphQL）加入或移出超級管理員角色成員。
- 建立名為 `public` 的角色，或將任何角色改名為 `public`（不分大小寫與前後空白），防止篡改全域權限下限。

讀取不受上述限制：具備 `user` 讀取授權者仍可查看超級管理員帳號的 token 狀態與有效權限。

### 對所有呼叫方都成立的保護規則

以下兩條不變量實作於所有寫入路徑共用的應用層（涵蓋項目端點、`users`／`roles` 控制器與 GraphQL），連超級管理員本身亦須遵守：

1. **禁止刪除系統核心角色**：超級管理員角色與內建 `public` 角色（依名稱辨識）皆禁止軟刪除或永久刪除，違反回傳 `409` `CONFLICT`（`A super-admin role cannot be deleted.` 或 `The public role cannot be deleted.`；非超級管理員會先收到上述 `403`）。
2. **至少保留一位啟用中的超級管理員**：將最後一位啟用中的超級管理員移出角色、停用或刪除時，回傳 `409` `LAST_SUPER_ADMIN`（`At least one active account must remain in a super-admin role.`）且不寫入任何變更。GraphQL 於 `extensions.code` 回傳相同代碼，HTTP 狀態為 `200`（見[第 14 章](14-graphql.md#錯誤形狀)）。

::: details 進階細節：交易鎖定、併發與防繞過保護
- **交易內事後覆核**：非超級管理員寫入使用者時，應用層會於寫入交易內再次比對結果；不論請求 body 結構為何，只要導致該使用者的超級管理員成員身分異動，整筆交易立即回滾並回傳 `403`。
- **行鎖防併發競態**：成員檢查與最後一位超級管理員計數皆在交易內鎖定超級管理員角色資料列後讀取最新資料，因此兩位超級管理員同時停用對方時，不可能雙方皆成功。
- **拒絕重複屬性以防繞過**：建立或更新項目的 JSON body 若重複出現同名頂層屬性，一律回傳 `400` `BAD_USER_INPUT`（見[第 13 章](13-rest-endpoints.md)），避免不同解析階段讀到不同值而繞過權限檢查。
:::

::: danger 重要安全提醒：授予 `user` 或 `role` 寫入的委派範圍
持有 `user` 寫入與 `role` 讀取的使用者，可將任何一般角色指派給任何一般帳號；持有 `role` 寫入的使用者，更可賦予任何一般角色任意授權（包含 `user` 與 `role` 的寫入權）。請僅將這兩項授權委派給高度信任的管理者。超級管理員角色與其成員則始終不在其權限範圍內。
:::

## 公開讀取

核心種子 migration `SeedCoreData` 於首次執行 `migrate`（或 `MigrateOnStartup`）時建立 `admin` 與 `public` 角色，並將已設定的初始管理者加入 `admin`。

`public` 角色的初始讀取集合由設定鍵 `Rbac:PublicReadCollections` 決定：清單中的每個集合名稱都會建立一筆 `canRead = true` 授權。此設定鍵**僅於種子 migration 執行時套用一次**，日後修改設定重啟或重跑 `migrate` 對既有資料庫皆無追溯效果（詳見[第 4 章：設定參考](04-configuration.md)）。

::: info 說明：`public` 角色的寫入限制
即使管理員另行替 `public` 角色授予寫入權，該寫入權**僅對已登入的使用者生效**——所有 GraphQL mutation 與 REST 寫入端點一律拒絕匿名請求。
:::

## `Hidden` 欄位與權限

欄位層級的 `Hidden`（詳見[第 6 章：欄位型別與編輯介面](06-field-types.md)）與集合層級的 `AdminOnly` 各自獨立。`Hidden` 欄位會**完全移出查詢白名單**：不只不投影回傳，拿它進行 `filter` 或 `sort` 也會被當成未知欄位拒絕；核心提供給內建搜尋（也會作為提示傳給外部搜尋提供者）的可搜尋欄位清單同樣會排除它。這能防止攻擊者藉由篩選搭配分頁 `meta.total` 逐字反推隱藏欄位的值。

::: danger 重要安全提醒：`Hidden` 不是寫入防護
REST 寫入路徑的欄位覆蓋邏輯**完全不檢查 `Hidden`**；真正阻擋用戶端寫入的是系統欄位與 `ReadOnly` 檢查（內建的 `password` 與 `accessToken` 皆同時宣告 `Hidden` 與 `ReadOnly`）。

在自訂集合上保護敏感欄位時，請務必**同時宣告 `Hidden` 與 `ReadOnly`**：只設 `Hidden` 時，知道欄位名稱的呼叫方仍能透過 REST 成功寫入該欄位（只是讀不回來）；加上 `ReadOnly` 後，送入的值會被唯讀檢查靜默忽略。
:::

## 權限不足時的回應

權限檢查失敗僅回傳兩種狀態碼：未通過認證回傳 `401`，已通過認證但缺少對應授權回傳 `403`，回應格式同[第 12 章：REST API 慣例](12-rest-conventions.md)。

以下示範僅持有 `article` 讀取授權的 `editor@example.com` 嘗試修改文章時的回應：

<!-- capture: ch17-put-article-editor-403 -->
```text
$ PUT /api/items/article/01a2079c-7ee6-749b-95b0-b8a92cfca896
body:
{"status":"draft"}
{"success":false,"error":{"code":"FORBIDDEN","message":"Write not permitted."}}
HTTP_STATUS:403
pretty:
{
  "success": false,
  "error": {
    "code": "FORBIDDEN",
    "message": "Write not permitted."
  }
}
```

本手冊的錯誤範例省略了每個錯誤回應皆附帶的 `traceId`，詳見[第 12 章](12-rest-conventions.md#回應信封)。

同一使用者讀取無授權集合（例如 `tag`）同樣回傳 `403`，訊息為 `Read not permitted.`；若完全匿名送出相同請求則回傳 `401`——狀態碼區分的是「該次請求是否已通過認證」，而非該呼叫方能不能通過認證。

## 預覽有效權限

後台使用者表單在儲存角色異動前，透過 `GET /api/users/{id}/effective-permissions` 即時試算新角色組合的有效權限。此端點與真實請求共用同一套「聯集 `public` → 跨角色 OR 合併計算」邏輯，結果完全一致。

- **權限要求**：
  - 不帶 `?roles=`（預覽已儲存角色）：需要 `user` 讀取授權，否則回傳 `403` `FORBIDDEN`、`Read permission on the user collection is required.`。
  - 帶有 `?roles=`（預覽假設角色組合）：需要 `user` 寫入授權，否則回傳 `403` `FORBIDDEN`、`Write permission on the user collection is required.`。
- **`roles=` 參數規則**：
  - 省略參數：使用該使用者目前儲存的角色。
  - 參數存在但為空字串（`?roles=`）：預覽空角色組合（仍會聯集 `public` 授權）。系統直接解析原始查詢字串以區分「省略」與「空字串」。
  - 一個或多個角色 id：以該假設角色組合計算（同樣聯集 `public`）。
- **錯誤回應**：
  - 使用者 id 不存在：於解析角色前即回傳 `404`、`User not found.`。
  - 查無角色 id：回傳 `400`、`Unknown role ids: …`；格式非合法 GUID 則回傳 `400`、`Malformed role id: {value}`。
- **回應結構**：超級管理員固定回傳 `isSuperAdmin: true` 與空物件 `permissions: {}`（與 `GET /api/auth/me` 一致）；非超級管理員僅列出至少有一個旗標為 `true` 的集合。

以下以僅持有 `article` 讀取授權的 `editor@example.com` 為例，先查實際權限，再預覽改配超級管理員角色的假設結果：

<!-- capture: ch17-effective-permissions -->
```text
$ GET /api/users/01a2079c-80bd-75ec-8985-2edb2034f245/effective-permissions
{"success":true,"data":{"isSuperAdmin":false,"permissions":{"article":{"read":true,"write":false,"delete":false}}}}
HTTP_STATUS:200
pretty:
{
  "success": true,
  "data": {
    "isSuperAdmin": false,
    "permissions": {
      "article": {
        "read": true,
        "write": false,
        "delete": false
      }
    }
  }
}

$ GET /api/users/01a2079c-80bd-75ec-8985-2edb2034f245/effective-permissions?roles=01a2079c-5569-7f33-a314-67717a393680
{"success":true,"data":{"isSuperAdmin":true,"permissions":{}}}
HTTP_STATUS:200
pretty:
{
  "success": true,
  "data": {
    "isSuperAdmin": true,
    "permissions": {}
  }
}
```

第二次呼叫帶入超級管理員角色 id，回應立即切換為超級管理員格式，不影響該使用者實際儲存的角色。

## 在後台管理角色

後台介面隱藏 `permission` 與 `userRole` 兩個 junction，角色授權改由**角色權限矩陣**統一管理：

- **檢視與編輯**：具備 `role` 讀取可檢視矩陣，具備 `role` 寫入可勾選各集合的 `canRead`／`canWrite`／`canDelete` 並整組儲存。使用者表單上的有效權限預覽面板會隨角色勾選即時更新（若呼叫方無 `role` 讀取，角色選擇欄不顯示，面板改顯示該使用者已儲存角色的有效權限）。
- **版本並行控制**：角色表單與權限矩陣共用該角色的 `version`，任一邊儲存皆遞增。若期間他人已更新該角色，儲存會顯示「此項目已被他人變更」提示；點選「重新載入最新版本」將重讀角色與授權並捨棄尚未儲存的變更，留在頁面再次儲存則覆蓋。
- **介面保護**：
  - **對非超級管理員**：超級管理員帳號／角色與 `public` 角色的表單、刪除、重設密碼與 token 操作皆停用並顯示原因，角色下拉也排除超級管理員角色。
  - **對所有使用者**：「Super Admin」核取方塊一律唯讀，超級管理員角色與 `public` 角色的刪除鈕一律停用，超級管理員角色的矩陣則顯示唯讀的全部允許狀態。

角色授權儲存透過 `PUT /api/roles/{id}/permissions` 於單一交易中整組覆蓋（端點規格見[第 13 章](13-rest-endpoints.md)）。三個旗標皆為 `false` 的列不會入庫（等同刪除授權）；變更立即生效，不需重啟服務。常見拒絕原因如下：

- body 非 JSON 陣列：`400`
- 角色 id 不存在：`404`
- 重複出現同一集合：`400`，`Duplicate collection entries: …`
- 集合名稱空白或不存在：`400`，`Unknown collections: …`
- `version` 與資料庫不符：`409`，`VERSION_CONFLICT`
- `version` 非整數或重複傳入：`400`，`INVALID_VERSION`

## 接下來

了解角色與權限後，請前往[第 18 章：擴充點](18-extension-points.md) 了解框架留給 fork 自行接手與擴充的各項擴充介面。
