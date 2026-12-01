# 9. 版本紀錄與軟刪除

本章說明 StruoCMS 如何在每次寫入時自動保存可追溯的歷史快照，以及如何透過軟刪除與垃圾桶機制讓刪除操作得以復原。

## 逐集合啟用版本紀錄

版本紀錄透過 `[CmsCollection]` 上的 `Revisions = true` 開啟，與軟刪除各自獨立——集合可以兩者都不開、只開其一或同時開啟（選項見[第 5 章：定義集合](05-collections.md)）。

所有集合的版本紀錄集中存放在同一張共用框架資料表中，以集合名稱、項目 ID 與版本編號作為鍵。框架內建集合預設皆未啟用版本紀錄；範例專案的 `Article` 則同時開啟了 `Revisions = true` 與 `ISoftDeletable`。

啟用後無需呼叫額外端點：建立、更新、還原、丟進垃圾桶與從垃圾桶復原，都會在原本寫入的同一筆資料庫交易內自動留下一筆版本紀錄。

## 快照包含什麼、何時擷取

快照是在資料列寫入資料庫之後，直接從已落地的實體產生的。為確保日後還原能完整回復項目狀態（無論後續由誰檢視紀錄），快照刻意保留完整資料，不套用欄位級 RBAC 過濾，也不略過隱藏欄位。

快照的格式是一個攤平的 JSON 物件，結構刻意與一般更新請求 body 一致，使還原操作能直接沿用標準更新路徑：

- `id`
- `version`（僅當實體繼承 `AuditableEntity` 時存在）
- 所有自身宣告的 `[CmsField]`（系統欄位與可翻譯欄位除外；`Json` 介面的欄位會解析為結構化 JSON 值而非字串）
- 所有多對一關聯的外鍵 ID（鍵名為關聯的 camelCase 名稱）
- 所有多對多關聯（鍵名為關聯名稱）：
  - junction 不帶 payload：有序的 ID 陣列（還原此類快照僅更新成員清單，不會動到既有 junction payload）
  - junction 帶有 payload：有序的 `{ id, ...payload }` 物件陣列（包含隱藏的 payload 欄位）；若關聯宣告了 `SortField`，順序依該欄位排列
- `translations`：該項目所有已有資料列的語言翻譯（完整狀態，不限目前查詢的 locale；可翻譯 `Json` 欄位同樣解析為結構化 JSON 值）

### 擷取時機與保證

- **交易原子性**：建立、更新、還原、丟進垃圾桶與復原皆在同一個資料庫交易內寫入版本紀錄；若寫入回滾或快照擷取失敗，整筆操作皆會回滾，不會留下孤兒紀錄或半完成狀態。
- **`sourceRevisionNumber`**：僅 `revert` 紀錄會填入被重新套用的來源版本編號，其餘四種操作該欄一律為空。
- **軟刪除去重閘門**：丟進垃圾桶與復原僅在該次軟刪除更新**確實影響到資料列**時才會寫入版本紀錄，因此併發重複刪除或重複丟入已在垃圾桶內的項目都不會產生重複紀錄。
- **空變更更新也會記錄**：即使一次更新沒有實質改變任何欄位值，系統仍會執行更新、遞增版本號並寫入一筆新的 `update` 紀錄（不會比較新舊值）。版本編號針對同一 `(collection, itemId)` 從 1 開始遞增，同時記錄當下時間與操作者。

::: details 進階細節：內部格式標記、日期格式與資料表容量
- **內部格式標記**：伺服器產生的每份快照皆帶有一個內部格式標記（不會出現在任何 API 回應中）。還原帶有標記的快照時，若可翻譯 `Json` 欄位原存文字非合法 JSON，會存為 JSON 字串以確保讀回值一致；還原不帶標記的快照時，可翻譯 `Json` 字串值則照快照原文存回。
- **日期時間格式**：伺服器寫入快照的日期時間為以 `Z` 結尾的 UTC 時刻；快照內原本即無時區的日期時間則原樣回傳。
- **框架表與唯一索引**：版本紀錄表屬於框架內部資料表而非 `[CmsCollection]`，無法透過通用項目 API 瀏覽；它只追加寫入、不支援更新，也沒有 `UpdatedAt`／`UpdatedBy`。核心 migration `CreateCoreSchema` 會在表上建立涵蓋 `(collection, itemId, revisionNumber)` 的複合唯一索引 `ux_<前綴>revisions_item_no` 以防止併發搶號，開發環境（Development）啟動結構檢查與 `migrate:check` 亦會確認其存在。
- **永久保留與容量規劃**：版本紀錄沒有保存期限或自動清理排程，列表端點也不分頁、一次回傳該項目全部歷史；唯有永久清除項目（`?purge=true`）才會清空其版本紀錄。對高頻寫入且開啟版本紀錄的集合，請留意此共用表的長期成長。
:::

### 隱藏欄位與無權限關聯的遮蔽

由於資料庫存的是完整快照，對外讀取單筆版本紀錄時，伺服器會先回傳一份**遮蔽後的副本**，移除以下內容：

- 任何標註 `Hidden = true` 的頂層欄位鍵。
- `translations` 內任何標註 `Hidden = true` 的可翻譯欄位鍵。
- 帶 payload 的多對多關聯 `{ id, ...payload }` 元素中任何標註 `Hidden = true` 的 payload 鍵（純 ID 元素本就無 payload）。
- 呼叫方在一般項目讀取中原本就看不到的連結：若無目標集合讀取權限，會省略多對多關聯與非宣告欄位的多對一外鍵；若無 junction 集合讀取權限，帶 payload 的關聯會縮減為純 ID 陣列。

遮蔽僅套用於對外單筆讀取（涵蓋所有歷史版本，例如範例的 `Article.InternalNote` 與 `ArticleTranslation.InternalSlug`）；執行還原時一律讀取原始未遮蔽的快照，確保隱藏欄位能正確復原，同時不外洩於任何回應內容中。

## 列出、檢視與還原

版本紀錄對外提供三個 REST 端點：

- `GET /api/items/{collection}/{id}/revisions`：依版本編號由新到舊列出所有 metadata（`revisionNumber`、`operation`、`createdAt`、`createdBy`、`sourceRevisionNumber`），**不含快照內容**。
- `GET /api/items/{collection}/{id}/revisions/{n}`：回傳單筆版本紀錄，連同遮蔽後的結構化 JSON `snapshot`。
- `POST /api/items/{collection}/{id}/revisions/{n}/revert`：套用該筆快照（無需請求 body），可選查詢參數 `?version=` 用於樂觀並行檢查。

權限與狀態碼規則：

- **授權要求**：列出與檢視僅需該集合的讀取授權，還原需寫入授權（版本紀錄沒有獨立授權層級）。若項目**目前位於垃圾桶內**，檢視其版本歷史還需額外具備該集合的**刪除授權**；缺少刪除授權時，REST 會回傳 `404`（而非 `403`，避免暴露項目存在），GraphQL 則回傳空清單或 `null`。
- **查無資料處理**：對未開啟版本紀錄的集合，列表端點回傳空陣列 `[]`、單筆端點回傳 `404`；不存在的版本編號回傳 `404`；在已啟用版本紀錄的集合中，不存在的項目 ID 在兩個端點皆回傳 `404`。列表固定依 `revisionNumber` 降冪排序（非依建立時間）。
- **GraphQL 對應介面**：啟用 `Revisions = true` 會自動產生版本列表欄位（其中 `snapshot` 為 `null`）、單筆版本欄位與還原 mutation，共用 `Revision` 型別且欄位與 REST 一致。
- **管理後台面板**：版本紀錄面板直接呼叫上述三個 REST 端點（不走 GraphQL），僅在項目已儲存且集合開啟版本紀錄時顯示，還原按鈕另需寫入授權。面板的操作標籤涵蓋建立、更新與還原（丟進垃圾桶與復原則落回通用標籤）。面板執行還原時會帶上表單載入時的 `version`；若項目期間已被他人修改而收到 `409 VERSION_CONFLICT`，面板會關閉並於表單顯示專用衝突提示（僅提供重新載入按鈕，保留表單狀態且不顯示一般儲存衝突橫幅）。

以下為建立並更新過一次的項目呼叫版本列表端點的回應（由新到舊，不含快照）：

<!-- capture: ch9-list-revisions -->
```text
$ GET /api/items/article/01a2079c-92ba-755f-8900-59ac7908e3cc/revisions
{"success":true,"data":[{"revisionNumber":2,"operation":"update","createdAt":"2026-11-23T08:53:51.527738Z","createdBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","sourceRevisionNumber":null},{"revisionNumber":1,"operation":"create","createdAt":"2026-11-23T08:53:51.469786Z","createdBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","sourceRevisionNumber":null}]}
HTTP_STATUS:200
```

### 還原（Revert）的運作細節

執行還原時，系統會取出目標版本的原始快照、移除快照內的 `version` 鍵（避免與目前資料列的版本號產生無謂衝突），再透過標準更新路徑套用並額外新增一筆標記為 `revert` 的版本紀錄。版本時間軸只向前累加；若要撤銷一次還原，請再還原至更早的版本編號。

- **樂觀並行控制**：可透過 `?version=`（REST）或 `version` 引數（GraphQL）傳入最後看到的項目版本。若期間項目已被修改，還原會回傳 `409 VERSION_CONFLICT` 且不寫入任何資料；未提供版本時直接套用於目前狀態；`?version=` 非整數則回傳 `400 INVALID_VERSION`（見[第 12 章](12-rest-conventions.md)）。
- **權限與無權限連結**：還原適用一般寫入授權與 `AdminOnly` 規則；若快照包含 junction payload，亦須具備該 junction collection 的寫入授權（見[第 8 章：關聯](08-relations.md)）。若快照內某個關聯或檔案欄位的目標集合為呼叫方不可讀取者，還原會略過該欄位並維持項目現有連結（唯還原移除整個 locale 時除外），其餘快照內容照常套用（見[第 8 章〈連結的寫入要求〉](08-relations.md#連結的寫入要求)）；後台還原確認對話框亦會列出這些被略過的欄位。
- **目標已刪除的容錯**：還原是唯一允許「多對多目標在快照擷取後被丟進垃圾桶」的寫入路徑，會將參照復原回去；但若多對多目標已被**永久清除**，還原仍會回傳 `400`。多對一外鍵、junction 鍵與檔案 ID 則照快照原樣存回（即使目標列已被永久清除）。
- **復原範圍與語言清理**：還原只更動快照涵蓋的自身欄位、關聯狀態與各語系翻譯；系統稽核欄位與軟刪除狀態不受影響，`ReadOnly` 欄位維持目前值，亦不會更動其他項目。若項目目前擁有某個「已啟用的非預設 locale」，但目標快照中不存在該語言，還原會將該語言翻譯列刪除（透過 `null` locale 機制，見[第 7 章](07-i18n.md)，並連帶移除其中檔案連結而無須 `file` 讀取授權）；預設語言與已停用語言的翻譯則維持原樣。

::: warning 注意：垃圾桶中的項目無法直接還原
還原操作會以標準更新路徑讀取資料列，因此對目前位於垃圾桶內的項目直接呼叫還原會收到 `404`。請先執行復原（`restore`），再執行版本還原（`revert`）。
:::

## 軟刪除：`ISoftDeletable`

`ISoftDeletable` 是零相依的標記介面，定義了 `DateTime? DeletedAt` 與 `Guid? DeletedBy` 兩個成員（延續稽核介面無需額外 attribute 的設計）：`DeletedAt` 為 `null` 表示資料列為啟用狀態，丟進垃圾桶時由框架自動填入這兩個欄位。

框架內建集合中僅 `File` 實作 `ISoftDeletable`；範例的 `Article` 與 `Category` 亦實作此介面，且兩個屬性皆無須標註 `[SugarColumn]`，由框架依可為 `null` 型別自動推斷。這兩個成員不可標註 `[CmsField]`（標註會在啟動時遭到拒絕），也不會出現在欄位 metadata、項目投影或通用寫入 API 中。

### 全域查詢過濾器與原子更新

系統在每個資料庫連線範圍內註冊了一道全域查詢過濾器（`DeletedAt IS NULL`），自動涵蓋列表、單筆讀取、關聯展開、跨關聯 ID 解析、多對多存在性檢查與刪除限制檢查——預設一律排除垃圾桶資料。

只有在以下明確情境中，系統才會針對該單一查詢解除過濾器：

- 明確要求包含已刪除資料的單筆讀取。
- 列表與統計依 `?deleted=` 參數檢視垃圾桶。
- 永久清除流程遞迴尋找連動刪除的資料。
- 永久清除流程檢查垃圾桶內以 `Restrict` 指向目標的資料列。
- 檔案刪除流程的內部清除查詢。

此過濾器僅作用於查詢而非更新：丟進垃圾桶與復原皆採用以目前狀態為條件的單一原子更新（`DeletedAt IS NULL` 或 `IS NOT NULL`），避免重複操作或併發競速。對繼承 `AuditableEntity` 的集合，這句原子更新也會遞增 `Version`，使持有舊版本號的並發寫入正確收到版本衝突。

::: warning 注意：唯一索引與軟刪除
由於軟刪除過濾器只作用在查詢層而非資料庫索引條件，垃圾桶內的資料列仍會佔用一般唯一索引的值——在舊資料列被永久清除之前，新增相同唯一值的資料將會受阻。框架與範例目前皆未在可軟刪除實體上宣告唯一索引；`make:migration` 也沒有產生條件式／局部唯一索引（filtered/partial unique index）的功能，若專案需要此類索引，請自行在 migration 中手動撰寫。
:::

## `DELETE` 與 `?purge`、復原

- **`DELETE /api/items/{collection}/{id}`**：對可軟刪除集合為丟進垃圾桶；對其他集合為永久刪除。成功回傳 `204`，未知 ID 回傳 `404`。重複丟進已在垃圾桶內的項目仍視為成功（回傳 `204`）。
- **`?purge=true`**：強制執行永久清除（無軟刪除的集合無論是否帶此參數皆為永久刪除）。項目端點僅認完全等於 `true`（不分大小寫）的值，`?purge=1` 或裸 `?purge` 會靜默當作一般軟刪除且不報錯；檔案端點則將 `purge` 綁定為布林值，只接受 `true`／`false`，其他拼法如 `1` 會回傳 `400 VALIDATION`。
- **`POST /api/items/{collection}/{id}/restore`**：清除可軟刪除項目的 `DeletedAt` 與 `DeletedBy` 並遞增 `Version`（關聯、junction 列與翻譯在軟刪除時皆未被動過）。需要該集合的**刪除授權**（非寫入授權）；成功回傳投影後的項目（無讀取授權時僅回傳 `id` 與 `version`），查無項目回傳 `404`。

### 永久清除（Purge）的執行順序

清除操作會在同一筆交易中依序執行以下八個步驟：

1. 檢查 `Restrict` 外鍵約束（僅檢查不在垃圾桶內的啟用列）。
2. 處理垃圾桶內以 `Restrict` 指向目標的資料列：
   - **外鍵可為 `null`**：將該外鍵設為 `null`（不動版本號、稽核欄位，不留版本紀錄，不發變更通知；日後復原該列時外鍵為 `null`）。例如核心的 `File.FolderId` 可為 `null`，清除資料夾後，原本在該資料夾內且處於垃圾桶的檔案復原時會出現在媒體庫根目錄。
   - **外鍵不可為 `null`**：拒絕清除並回傳 `409 CONFLICT`（不做任何更動），訊息指出受影響的垃圾桶筆數：`Cannot delete '{collection}/{id}': {n} trashed '{sourceCollection}' item(s) reference it and the reference cannot be cleared. Delete them permanently first.`。（核心與範例目前皆無外鍵不可為 `null` 的 `Restrict` 關聯。）
3. 依 `SetNull` 將指向目標的外鍵設為 `null`。
4. 遞迴清除設定為 `Cascade` 的相依資料。
5. 清除自身與其他集合指向目標的 junction 列。
6. 清除翻譯 sidecar 資料列。
7. 清除版本紀錄。
8. 刪除該資料列本身。

若同時存在啟用中與垃圾桶內的參照列，第 1 步即會擋下清除，不會更動任何資料。第 1 步與第 2 步之間不鎖定資料列（併發交易在空檔新建或復原參照列的競速情形見[第 8 章](08-relations.md)）；復原操作本身不檢查參照。

### 垃圾桶操作範例

以下示範完整往返：丟進垃圾桶、透過 `?deleted=only` 查詢垃圾桶，再將其復原（此處搭配 `filter[id][_eq]` 收斂結果）：

<!-- capture: ch9-trash-round-trip -->
```text
$ DELETE /api/items/article/01a2079c-92fc-7d5b-b6b7-57e89f4b83db

HTTP_STATUS:204

$ GET /api/items/article?deleted=only&filter[id][_eq]=01a2079c-92fc-7d5b-b6b7-57e89f4b83db
{"success":true,"data":[{"id":"01a2079c-92fc-7d5b-b6b7-57e89f4b83db","version":1,"status":"draft","publishedAt":null,"heroImageId":null,"regions":[],"audiences":[],"keywords":[],"attributes":null,"meta":{},"gallery":[],"faqs":[],"createdAt":"2026-11-23T08:53:51.484809Z","createdBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","updatedAt":"2026-11-23T08:53:51.484816Z","updatedBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","translations":{"en":{"title":"Scratch article","body":null,"seoTitle":null,"seoMetaDescription":null,"seoOgImageId":null,"seoOgImage":null}}}],"meta":{"total":1,"limit":25,"offset":0}}
HTTP_STATUS:200

$ POST /api/items/article/01a2079c-92fc-7d5b-b6b7-57e89f4b83db/restore
{"success":true,"data":{"id":"01a2079c-92fc-7d5b-b6b7-57e89f4b83db","version":2,"status":"draft","publishedAt":null,"heroImageId":null,"regions":[],"audiences":[],"keywords":[],"attributes":null,"meta":{},"gallery":[],"faqs":[],"createdAt":"2026-11-23T08:53:51.484809Z","createdBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","updatedAt":"2026-11-23T08:53:51.484816Z","updatedBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b"}}
HTTP_STATUS:200
```

可見丟進垃圾桶使 `version` 成為 `1`，復原後成為 `2`。項目投影始終不包含 `deletedAt`，垃圾桶狀態只能透過 `?deleted=` 查詢。

## `deleted=` 過濾器與權限

`deleted=` 參數適用於列表、query 端點與單筆讀取，接受三個不分大小寫的值（省略或空字串視同 `exclude`）：

| 值 | 行為 | 所需權限 |
|---|---|---|
| `exclude`（預設） | 僅回傳未刪除的項目 | 讀取權限 |
| `only` | 僅回傳垃圾桶內的項目（`DeletedAt IS NOT NULL`） | 讀取 + **刪除權限** |
| `with` | 同時回傳未刪除與垃圾桶內的項目 | 讀取 + **刪除權限** |

傳入其他任何拼法（如 `all`、`true`、`trash`）皆會回傳 `400`：

```text
Query parameter 'deleted' must be exclude|only|with.
```

即使是 `POST .../query` 的 JSON 查詢端點，此參數一律從查詢字串讀取（`POST .../query?deleted=only`）。GraphQL 則採用同名的大寫 enum 引數，並套用相同的權限檢查。

請求 `only` 或 `with` 強制要求該集合的**刪除權限**（避免僅具讀取權限的用戶端得知資料曾被刪除），權限不足時回傳：

```text
Viewing deleted items requires delete permission.
```

對於未實作軟刪除的集合，`deleted=` 沒有效果。另請留意：**跨關聯篩選不受外層 `?deleted=` 影響**——無論外層是否正在檢視垃圾桶，關聯子查詢一律套用目標集合的軟刪除過濾器，因此已丟進垃圾桶的關聯列不會滿足點號路徑或量詞式篩選條件。

## 垃圾桶與版本紀錄的互動

- **軟刪除與復原快照**：僅在集合同時實作 `ISoftDeletable` 且設定 `Revisions = true` 時，丟進垃圾桶與復原才會在同一筆交易內各自留下一筆版本紀錄（同樣受「確實影響到資料列」閘門管制，記錄當下欄位值）。
- **永久清除清空歷史**：永久清除本身不會產生新的版本紀錄，且會將該項目的所有版本歷史一併刪除，避免留下無法存取的孤兒快照（若自訂儲存實作遺漏這段清除邏輯，框架會直接拋出例外）。
- **垃圾桶項目的歷史檢視權限**：檢視位於垃圾桶中項目的版本列表或單筆快照，除了讀取權限外，還必須具備該集合的**刪除權限**；未具刪除權限時，REST 回傳 `404`、GraphQL 回傳空清單或 `null`，以免暴露已刪除項目的存在。

## 接下來

掌握版本紀錄與軟刪除後，下一步是學習如何篩選、排序與搜尋集合內容——請繼續閱讀[第 10 章：查詢基礎](10-query-basics.md)。
