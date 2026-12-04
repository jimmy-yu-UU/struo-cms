# 10. 查詢：過濾、排序、分頁

本章說明清單端點的查詢語法、篩選與排序的組合方式，以及分頁的計算規則。REST 與 GraphQL 共用同一套查詢語意。

## 查詢方式

清單端點支援兩種等價的請求形式，兩者都會解析為同一份查詢模型，並在組出 SQL 前通過同一份欄位白名單驗證。

### 查詢字串（`GET`）

`GET /api/items/{collection}` 使用中括號語法傳遞條件：`filter[<欄位或關聯路徑>][<運算子>]=<值>`（其餘參數見下一節「查詢參數總覽」）。以下範例結合篩選、遞減排序與分頁：

<!-- capture: ch10-filter-published-sort-limit -->
```text
$ GET /api/items/article?filter[status][_eq]=published&sort=-publishedAt&limit=1&offset=0
{"success":true,"data":[{"id":"01a2079c-7f36-7c6b-8ef8-eae481708312","version":0,"status":"published","publishedAt":"2026-06-01T00:00:00Z","heroImageId":null,"regions":[],"audiences":[],"keywords":[],"attributes":null,"meta":{},"gallery":[],"faqs":[],"createdAt":"2026-11-23T08:53:46.423328Z","createdBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","updatedAt":"2026-11-23T08:53:46.423377Z","updatedBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","translations":{"en":{"title":"Release notes","body":null,"seoTitle":null,"seoMetaDescription":null,"seoOgImageId":null,"seoOgImage":null}}}],"meta":{"total":2,"limit":1,"offset":0}}
HTTP_STATUS:200
```

結果僅回傳排序第一筆的已發佈文章；`meta.total` 為 2，表示符合篩選條件的總筆數，而 `limit` 與 `offset` 則是套用上限調整後實際生效的分頁值。後續範例沿用同一批測試資料，實際環境中的 `id` 會有所不同。

### JSON 請求（`POST .../query`）

`POST /api/items/{collection}/query` 以 JSON body 接收相同的查詢模型，各個鍵名與查詢字串參數一一對應。若需撰寫 `_and`／`_or` 邏輯群組，或為 `deep` 展開的關聯各自指定 `fields`、`filter`、`sort`、`limit`、`offset` 及巢狀 `deep`，必須使用此端點。上述查詢改寫為 JSON body 如下：

```json
{
  "filter": { "status": { "_eq": "published" } },
  "sort": ["-publishedAt"],
  "limit": 1,
  "offset": 0
}
```

JSON body 必須為物件，且各鍵的型別與允許範圍有嚴格限制：

| 鍵名 | 根層 body | `deep` 關聯項目 | 預期 JSON 型別 |
|---|---|---|---|
| `filter`、`deep` | 允許 | 允許 | 物件 |
| `fields`、`sort` | 允許 | 允許 | 字串陣列 |
| `limit`、`offset` | 允許 | 允許 | 32 位元整數 |
| `search` | 允許 | 不允許 | 字串 |
| `facets`、`aggregate` | 允許 | 不允許 | 見第 11 章 |

- **型別驗證**：鍵值型別不符會回傳 `400` 並指出該鍵名稱（例如非物件的 `filter` 絕不會被忽略而回傳全部資料）。
- **空值處理**：根層任何鍵的值為 `null` 視為未提供該鍵；`deep` 內的關聯項目值為 `null` 時，則以預設值展開該關聯，效果等同 `{}`。帶小數或超出 32 位元範圍的數值視為未提供，行為與查詢字串一致。
- **未知鍵名**：鍵名比對區分大小寫。未列於上表的鍵（即使值為 `null`）一律回傳 `400`，錯誤訊息會指出該鍵（位於 `deep` 內時附帶路徑）並列出該層接受的鍵名。

::: info 說明：唯讀權限與重複查詢鍵
- **兩種形式皆為讀取操作**：`GET` 與 `POST .../query` 皆不需要登入（若集合開放公開讀取），僅需集合的讀取權限；`POST .../query` 雖使用 `POST` 方法，但不需要寫入權限。
- **重複的查詢字串鍵**：相同鍵名在解析前會以逗號合併，例如 `filter[status][_eq]=a&filter[status][_eq]=b` 會被解讀為單一值 `a,b`，而非兩個條件，也不會報錯。
- **GraphQL 語法**：本章範例皆以查詢字串呈現；GraphQL 採用相同語意，僅運算子與量詞拼法不同（例如 `_eq` 改為 `eq`、`_some` 改為 `some`），詳見[第 14 章：GraphQL](14-graphql.md)。
:::

## 查詢參數總覽

一次清單查詢由下列參數組成：

- **`filter`**：依欄位或關聯路徑篩選資料列（本章重點）。
- **`search`**：對集合中所有可搜尋、非隱藏欄位以 `_contains` 組成 OR 條件，再與 `filter` 做 AND 結合；比對規則與 `_contains` 相同。若集合沒有可搜尋欄位則自動略過、不報錯；可翻譯欄位會透過翻譯 sidecar，以當次查詢使用的 locale 進行比對。
- **`sort`**：依一或多個欄位排序（見下方「排序」）。
- **`limit`／`offset`**：分頁控制（見下方「分頁與 `meta`」）。
- **`fields`**：只回傳指定的集合自身欄位（見[第 11 章：進階查詢](11-query-advanced.md)）。
- **`deep`**：批次展開關聯資料（機制見[第 8 章：關聯](08-relations.md)，完整語法見[第 11 章：進階查詢](11-query-advanced.md)）。
- **`facets`／`aggregate`**：在相同的篩選結果上計算分類計數與彙總統計（見[第 11 章：進階查詢](11-query-advanced.md)）。

## 運算子與型別規則

所有運算子在查詢字串與 JSON 中名稱相同（GraphQL 拼法見第 14 章），且**嚴格區分大小寫**；例如 `_EQ` 或 `_startsWith` 會回傳 `Unknown operator '<token>'.`。相對地，**欄位名稱不分大小寫**。

| REST 運算子 | 說明 |
|---|---|
| `_eq` / `_neq` | 等於／不等於 |
| `_in` / `_nin` | 包含於清單／不包含於清單 |
| `_lt` / `_lte` | 小於／小於等於 |
| `_gt` / `_gte` | 大於／大於等於 |
| `_null` / `_nnull` | 為 NULL／不為 NULL |
| `_contains` | 包含子字串 |
| `_starts_with` | 以子字串開頭 |
| `_ends_with` | 以子字串結尾 |

### 欄位型別與支援的運算子

各欄位接受的運算子取決於底層儲存型別：

| 運算子 | 文字 | 結構化 | 其他 |
|---|---|---|---|
| `_eq`、`_neq` | 支援 | 支援 | 支援 |
| `_lt`、`_lte`、`_gt`、`_gte` | 支援 | 支援 | 支援 |
| `_in`、`_nin` | 支援 | 400 | 支援 |
| `_null`、`_nnull` | 支援 | 支援 | 支援 |
| `_contains`、`_starts_with`、`_ends_with` | 支援 | 支援 | 400 |

- **文字欄位**：型別為 `string` 的屬性，包含 `Json` 欄位以及標記 `[SugarColumn(IsJson = true)]` 的 `string`，皆支援 `_in`／`_nin`。
- **結構化欄位**：指[第 6 章](06-field-types.md#屬性怎麼決定欄位)定義的結構化型別屬性，用於多值介面（`MultiSelect`、`CheckboxGroup`、`Tags`、`KeyValue`、`Files`、`Repeater`）或 `Hidden` 並以 JSON 儲存。其字串運算子比對的是儲存後的 JSON 文字，不支援 `_in`／`_nin`（回傳 `400`）。
- **其他欄位**：數字、布林、`Guid`、日期時間，以及多對一關聯的外鍵屬性（同樣套用下方「型別轉換與日期時間」的轉換規則）。不支援字串運算子，誤用時回傳 `400`，訊息會指出欄位與運算子並列出該欄位接受的運算子。若型別不屬於可轉換清單，使用 `_in`／`_nin` 亦回傳 `400`。

::: tip 提示：篩選日期與時間欄位
對一般 `DateTime` 欄位篩選某一天時，請使用範圍查詢而非 `_starts_with`：
`filter[createdAt][_gte]=2026-03-04&filter[createdAt][_lt]=2026-03-05`。

若欄位採用 `Date` 介面（由後台存為 UTC 午夜），可直接用等值篩選該日期，例如 `filter[eventDate][_eq]=2026-05-10`；`Time` 介面欄位則以完整時間戳比對，例如 `filter[openAt][_eq]=1970-01-01T09:30:00Z`。
:::

### 字串比對行為

`_contains`、`_starts_with`、`_ends_with` 一律比對**純文字**而非萬用字元樣式。在 SQLite、PostgreSQL、MySQL、MariaDB 與 SQL Server 上，`%`、`_`、`[`、`\` 都會被視為字面字元：`_contains=100%` 只會比對實際包含 `100%` 的資料，`_contains=a_c` 不會比對到 `abc`。空字串則符合所有非 NULL 的資料列。大小寫敏感度因資料庫而異：

| 資料庫 | `a` 與 `A` 的比對行為 |
|---|---|
| SQLite | 視為相等（僅限 ASCII 字母） |
| PostgreSQL | 區分大小寫（不同） |
| MySQL、MariaDB、SQL Server | 預設定序下視為相等 |

### 輸入值的格式與 `_null`／`_nnull`

| 輸入值 | 運算子 | 處理結果 |
|---|---|---|
| JSON `null` | `_null`、`_nnull` 以外全部 | 回傳 `400`，訊息提示改用 `_null`／`_nnull` |
| 文字 `null` 或 `[null]` | 文字或結構化欄位全部運算子 | 視為純文字比對 |
| 陣列清單 | `_in`、`_nin` | 逐項比對元素 |
| 陣列清單 | `_null`、`_nnull` | 忽略其值 |
| 陣列清單 | 其他運算子 | 回傳 `400` |
| JSON 物件（單獨或位於清單內） | 全部 | 回傳 `400` |
| 字串 | `_in`、`_nin` | 解析為逗號分隔清單 |

`_in`／`_nin` 在查詢字串中以逗號分隔元素，在 JSON 中則接受陣列；陣列內的逗號屬於元素內容本身，因此 `["a,b"]` 會視為單一值。

::: warning 注意：`_null`／`_nnull` 與查詢字串中的 `null`
- **`_null`／`_nnull` 不看傳入值**：這兩個運算子永遠轉譯為單純的 `IS NULL`／`IS NOT NULL`。因此 `filter[publishedAt][_null]=false` 與 `=true` 效果完全相同，**不會**反轉為「非 NULL」。它們只會拒絕 JSON 物件（回傳 `400`），而 `null` 與清單皆會被忽略。
- **查詢字串無法傳遞 JSON `null`**：`filter[code][_eq]=null` 比對的是字面字串 `"null"`，絕不會測試 `IS NULL`。若要篩選空值，必須使用 `_null` 或 `_nnull`。
:::

<!-- capture: ch10-filter-publishedat-null -->
```text
$ GET /api/items/article?filter[publishedAt][_null]=true
{"success":true,"data":[{"id":"01a2079c-7f48-70b5-918e-8342d5dfebc0","version":0,"status":"draft","publishedAt":null,"heroImageId":null,"regions":[],"audiences":[],"keywords":[],"attributes":null,"meta":{},"gallery":[],"faqs":[],"createdAt":"2026-11-23T08:53:46.440681Z","createdBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","updatedAt":"2026-11-23T08:53:46.440782Z","updatedBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","translations":{"en":{"title":"Draft piece","body":null,"seoTitle":null,"seoMetaDescription":null,"seoOgImageId":null,"seoOgImage":null}}}],"meta":{"total":1,"limit":25,"offset":0}}
HTTP_STATUS:200
```

將 `_null]=true` 改為 `_null]=false` 時，回傳的是同一筆資料，`meta.total` 同樣為 1。

### 型別轉換與日期時間

除 `_null`／`_nnull` 外，每個條件值都會先轉換為欄位對應的 CLR 型別再送進查詢（例如 `Guid` 外鍵是以 `uuid = uuid` 比對，而非字串比對）。型別轉換表涵蓋 `Guid`、`int`、`long`、`short`、`byte`、`bool`、`DateTime`、`decimal`、`double` 與 `float`；`string` 則直接以文字比對。

- **格式錯誤直接攔截**：無法轉換的值（例如整數欄位收到 `abc`、超出型別範圍、浮點數收到 `NaN`、無效日期文字）會立即回傳 `400` 並指出欄位名稱，不會送至資料庫。
- **固定格式（`InvariantCulture`）**：數字一律以 `.` 為小數點，不受伺服器地區設定影響（應用程式啟動時也會將預設語系固定為 `InvariantCulture`）；布林值接受 `true`、`false`、`1`、`0`。
- **介面與運算子獨立**：運算子只取決於底層型別而非欄位介面，因此對 `Text` 欄位使用 `_gt` 仍合法（依文字順序比較）。
- **日期時間（UTC 時刻）**：
  - **篩選比對**：`DateTime` 欄位上的 `_eq`、`_neq`、`_gt`、`_gte`、`_lt`、`_lte`、`_in`、`_nin` 一律將值視為精確時刻——帶有 `Z` 或時區偏移的值依實際時刻比對，未帶時區的值視為 UTC，結果不受資料庫伺服器或 API 主機時區影響。
  - **讀寫格式**：REST 回應中的所有 `DateTime` 皆以 `Z` 結尾的 UTC 格式回傳；寫入時例如 `2026-10-14T10:00:00+08:00`，儲存與讀回皆為 `2026-10-14T02:00:00Z`。

::: details 進階細節：空清單、文字 `_nin` 限制與參數撞名規則
- **空清單與重複值**：
  - 空清單代表沒有值：`_in` 回傳 0 筆，`_nin` 不附加任何條件。
  - 清單內含 `null` 元素或巢狀陣列一律回傳 `400`；文字清單內的重複值只會綁定一次。
  - 在文字欄位上，清單內含數字或布林元素（或直接以數字／布林代替清單）會回傳 `400` 並指出欄位名稱；若以字串代替清單則依逗號切分（`"a,b"` 視為兩個值）。
  - 在非文字欄位上，查詢字串清單出現空元素（如 `1,,2` 或單獨的 `,`）也會回傳 `400`。
- **文字清單與 `_nin` 限制**：
  - 文字欄位的 `_in`／`_nin` 會將每個值獨立綁定為 SQL 參數，因此引號、反斜線、逗號、空字串以及 `null`、`[null]` 皆視為字面值精確比對。
  - 文字欄位的 `_nin` **不可**置於 `_or` 群組中（因其會展開為 `col <> v1 AND col <> v2 …`，無法直接放入單層 OR 群組），違規時回傳 `400` 並提示移至根層或 `_and`；文字 `_in` 則可正常用於 `_or`。
  - 文字 `_nin` 屬於不等式比較，欄位為 `NULL` 的資料列永遠不會符合。
- **尾端數字相近的欄位名稱**：SqlSugar 以「欄位名＋序號」命名 SQL 參數，若同一查詢中同時出現名稱僅差尾端數字的欄位（如 `address` 與 `address2`）且剛好產生相同參數名，系統會回傳 `400` 並列出兩個欄位名稱；未發生參數名衝突時則正常運作。
:::

## `_and` 與 `_or` 邏輯群組

查詢字串中，多個 `filter[...]` 鍵預設以 AND 結合（即使針對同一欄位搭配不同運算子）。若要表達 OR 條件，或對同一欄位套用多次相同運算子，請使用 `POST .../query` 的 `_and`／`_or`：

```json
{"filter":{"_or":[{"status":{"_eq":"draft"}},{"categoryId":{"_eq":"01a2079c-7ebb-7ddb-a3b3-f9677322a32a"}}]}}
```

將上述 JSON POST 至 `/api/items/article/query`，三篇文章皆會符合（草稿文章符合第一個分支，三篇皆屬於 `Guides` 分類而符合第二個分支），`meta.total` 為 3。

### 巢狀深度與數量上限

| 限制項目 | 預設上限 | 計數範圍 |
|---|---|---|
| 邏輯群組巢狀層數 | 1 層 | 每個作用範圍各自計算（量詞內層重新起算） |
| 條件總數（`Query:MaxFilterConditions`） | 50 | REST：根層 + 所有 `deep` 共用；GraphQL：各查詢欄位獨立 |
| 清單值總數（`Query:MaxInValues`） | 500 | REST：根層 + 所有 `deep` 共用；GraphQL：各查詢欄位獨立 |

- **單層巢狀**：`_and`／`_or` 內部不可再巢狀另一層邏輯群組，否則回傳 `Nested logical groups are not supported; use a single level of _and/_or over field conditions.`。`_some`／`_none` 量詞的內層篩選視為新的起點，內部可再使用一層 `_and`／`_or`。
- **條件總數**：計算所有葉節點比較條件（含 `_and`／`_or` 分支與量詞內層），超限回傳 `Too many filter conditions (max 50).`。跨關聯條件本身沒有獨立筆數上限，因其僅增加一層巢狀子查詢而非拉取 ID 清單。
- **清單值總數**：計算所有 `_in`／`_nin` 的元素總數（查詢字串依逗號計數、JSON 陣列逐元素計數），超限回傳 `Too many values in _in/_nin filters (max 500, Query:MaxInValues).`。

::: details 進階細節：常見篩選結構錯誤訊息
- 空的 `filter` 物件會回傳 `Empty filter object.`（省略 `filter` 鍵則合法且不加篩選）。
- 欄位值必須是運算子物件：`{"status":"draft"}` 回傳 `Filter for field 'status' must be an object of operators.`；`{"status":{}}` 回傳 `Filter for field 'status' has no operator.`。
- `_and`／`_or` 的值必須為陣列，否則回傳 `'_or' must be an array.`。
- 查詢字串鍵缺少欄位或運算子區段會回傳 `Malformed filter key 'filter[status]'.`。
:::

## 關聯路徑篩選與 `_some`／`_none`

[第 8 章：關聯](08-relations.md)已介紹點號路徑會下推為巢狀子查詢。實務上最關鍵的差異在於「逐段各自成立」與「由同一筆關聯列同時滿足」。

### 逐段成立（點號路徑）

使用一般點號路徑時，不同條件可以分別由**不同的**關聯列滿足。例如：
`filter[tags.name][_eq]=howto&filter[tags._junction.note][_eq]=hero`
會同時回傳「Release notes」與「Getting started」兩篇文章——只要文章有任一個標籤叫 `howto`，且有任一個標籤連結的備註為 `hero` 即符合，不要求是同一個標籤。

### 綁定同一筆關聯列（`_some`／`_none`）

量詞會將內層篩選整組轉為單一子查詢，因此底下的所有條件必須由**同一筆關聯列**同時滿足；`_none` 則是該子查詢取反（完全沒有任何關聯列的資料也會符合 `_none`）。將上例改寫為 `_some`：

<!-- capture: ch10-some-quantifier-junction -->
```text
$ GET /api/items/article?filter[tags._some.name][_eq]=howto&filter[tags._some._junction.note][_eq]=hero
{"success":true,"data":[{"id":"01a2079c-7ee6-749b-95b0-b8a92cfca896","version":0,"status":"published","publishedAt":"2026-03-01T00:00:00Z","heroImageId":null,"regions":[],"audiences":[],"keywords":[],"attributes":null,"meta":{},"gallery":[],"faqs":[],"createdAt":"2026-11-23T08:53:46.343476Z","createdBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","updatedAt":"2026-11-23T08:53:46.343529Z","updatedBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","translations":{"en":{"title":"Getting started","body":null,"seoTitle":null,"seoMetaDescription":null,"seoOgImageId":null,"seoOgImage":null},"zh-TW":{"title":"開始使用","body":null,"seoTitle":null,"seoMetaDescription":null,"seoOgImageId":null,"seoOgImage":null}}}],"meta":{"total":1,"limit":25,"offset":0}}
HTTP_STATUS:200
```

此時只剩下「Getting started」：它的 `howto` 標籤連結備註正是 `hero`；而「Release notes」備註為 `hero` 的是 `release` 標籤而非 `howto` 標籤。

`_some`／`_none` 同樣適用於多對一關聯：`_some` 等同一般點號路徑，`_none` 則同時包含「目標不符合條件」與「外鍵本身為 NULL」兩種情況。

### JSON 與查詢字串寫法

- **JSON 寫法**：量詞作為關聯鍵底下的子鍵（`{"tags":{"_some":{...}}}`），其值為以目標集合為根的完整篩選物件，可遞迴套用點號路徑、巢狀 `_some`／`_none`、`_junction.<欄位>` 與一層 `_and`／`_or`。同一關聯物件可同時包含 `_some` 與 `_none`（彼此以 AND 結合）。
- **查詢字串寫法**：量詞作為路徑片段（`filter[tags._some.name][_eq]=howto`），相同 `(前綴, 量詞)` 組合（前綴不分大小寫）的條件會自動合併為同一個量詞。同一請求中每組 `(前綴, 量詞)` 只能出現一次；若要對同一關聯指定多組獨立的同列條件，請改用 JSON 請求搭配 `_and`：

  ```json
  {"filter":{"_and":[{"tags":{"_some":{"name":{"_eq":"howto"},"_junction.note":{"_eq":"hero"}}}},{"tags":{"_some":{"name":{"_eq":"release"}}}}]}}
  ```

- **保留字提醒**：`_and`、`_or`、`_some`、`_none`、`_junction` 以及去掉底線的 GraphQL 拼法皆為保留字（不分大小寫），不可用作欄位或關聯名稱，違規會在應用程式啟動時直接失敗（見[第 5 章](05-collections.md)）。

::: details 進階細節：量詞格式錯誤訊息
- 量詞值必須為非空物件：`'tags._some' must be a non-empty filter object.`
- 不可於同一欄位物件混用量詞與純量運算子：`'tags' mixes a relation quantifier with scalar operators; a relation path has no scalar operators.`
- 量詞前後位置不正確：
  - `'tags._some': '_some' must be followed by a condition on the related collection.`
  - `'_some.name': '_some' must follow a relation name.`
:::

### `_junction`：篩選中介表的 Payload 欄位

`_junction.<欄位>` 用於篩選多對多連結本身的 payload 欄位（而非任一端集合的資料），可用於點號路徑或 `_some`／`_none` 內。

- 必須緊接在具備 junction collection 的多對多關聯之後，且後方只能接單一非隱藏 payload 欄位（不可再往下延伸）。用於多對一關聯時會回傳：`'category._junction.note': '_junction' is only valid after a many-to-many relation with a junction collection.`。
- **權限檢查優先**：用戶端必須擁有該 junction collection 的讀取權限；此檢查在解析欄位名稱之前執行，避免透過錯誤訊息探測無權讀取的 junction 欄位。
- **深度與 OR 限制**：`_junction` 僅為附加片段，不計入關聯深度上限；此外，同一量詞內不可將 `_junction` 條件與目標集合條件以 `_or` 結合。

::: info 說明：軟刪除的套用邊界
關聯子查詢一律套用目標集合自身的軟刪除過濾條件，不受外層查詢的 `deleted=` 參數影響（詳見[第 9 章：版本紀錄與軟刪除](09-revisions-and-trash.md)）。
:::

## 篩選可翻譯欄位

上述所有運算子皆可直接用於可翻譯欄位。系統會自動改寫為對翻譯 sidecar 的子查詢，並以當次查詢使用的 locale 進行比對，無須強制指定 `locale=`（省略時採用站台預設語系）：

- `GET /api/items/article?filter[title][_contains]=start`：未帶 `locale=` 時以站台預設語系（`en`）比對，回傳符合的文章，`meta.total` 為 1。
- `GET /api/items/article?filter[title][_contains]=%E9%96%8B%E5%A7%8B&locale=zh-TW`：明確指定 `zh-TW` 時比對中文標題，回傳同一篇文章，且 `translations` 僅保留 `zh-TW` 一筆，`meta.total` 仍為 1。

`locale=` 會先經過字元白名單驗證，不符格式時回傳 `Locale '<code>' contains invalid characters. Codes must match [A-Za-z0-9_-]{1,35}.`；接著檢查是否屬於已啟用語言，否則回傳 `Unknown or disabled locale '<code>'.`。未提供 `locale=` 時，即使根集合本身沒有可翻譯欄位，系統仍會解析為站台預設語系，以供關聯路徑上可能經過的可翻譯集合使用。

## 排序

`sort=` 接受逗號分隔的欄位清單，加上 `-` 前綴表示遞減，並依列出順序套用。每次查詢最多指定 `Query:MaxSortFields`（預設 5）個排序欄位，超過會回傳 `Too many sort fields (max 5).`。

排序鍵支援點號關聯路徑，但每一段都必須是**多對一**關聯（例如 `sort=category.name` 正常回傳 `200`）；只要經過任一段一對多或多對多關聯即會被拒絕：

<!-- capture: ch10-sort-to-many-400 -->
```text
$ GET /api/items/article?sort=tags.name
{"success":false,"error":{"code":"BAD_USER_INPUT","message":"Sort across to-many relations is not supported: 'tags.name'."}}
HTTP_STATUS:400
```

本手冊的錯誤範例皆省略了每個錯誤回應實際包含的 `traceId`，完整格式見[第 12 章](12-rest-conventions.md#回應信封)。

### 預設排序與穩定分頁

- **預設順序**：未指定 `sort=` 時，預設依 `createdAt DESC, id ASC` 排序（若集合沒有 `CreatedAt` 則為 `id ASC`）。這能避免如 PostgreSQL 的資料表預設儲存順序（heap order）在資料更新後發生變動，導致資料列無故跳動。
- **同分排序規則（Tiebreaker）**：只要用戶端未在 `sort=` 中明確包含 `id`，系統一律會在最後自動補上 `id ASC`，確保即使排序欄位值重複，翻頁也不會出現重複或遺漏的資料列。
- **可翻譯欄位排序**：對可翻譯欄位排序會透過對應 locale 的關聯子查詢讀取翻譯 sidecar；該語系缺少翻譯列的資料，其排序值視為 `NULL`。排序鍵沿用與篩選相同的欄位白名單。

::: warning 注意：跨資料庫的 `NULL` 與 `id` 排序差異
- **`NULL` 排序位置**：系統不主動附加 `NULLS FIRST`／`NULLS LAST`，而是交由資料庫決定。遞增排序時，SQLite、SQL Server 與 MySQL／MariaDB 將 `NULL` 排在最前，PostgreSQL 則排在最後。
- **SQL Server 的 `uniqueidentifier` 順序**：`id ASC` 依循各資料庫對 id 欄位的原生排序。在 PostgreSQL、MySQL／MariaDB 與 SQLite 上，它與字串順序一致；但 SQL Server 的 `uniqueidentifier` 會優先比較最後 6 個位元組，因此 UUIDv7 並不會依照建立時間排列。分頁依然保持穩定，但請勿將 SQL Server 的 `id` 順序解讀為建立先後。
:::

## 分頁與 `meta`

分頁僅提供 `limit` 與 `offset` 兩個參數（沒有 `page`、游標／keyset 分頁或 `Link` 標頭）：

- **`limit`**：未提供、非正數、非數字（如 `limit=abc`）或超出 32 位元整數範圍（如 `limit=99999999999`）時不會報錯，而是回退至 `Query:DefaultLimit`（預設 25）；超過上限時則自動調整為 `Query:MaxLimit`（預設 100）。例如 `GET /api/items/article?limit=abc` 會正常回應，且 `meta` 為 `{"total":3,"limit":25,"offset":0}`。
- **`offset`**：下限為 0，上限為 `Query:MaxOffset`（預設 100000）。超過上限時，REST 與 `POST .../query` 會回傳 `400`，GraphQL 則回傳 HTTP `200` 並附帶 `BAD_USER_INPUT` 錯誤（見[第 14 章](14-graphql.md)），訊息皆為：`Offset 100001 exceeds the maximum of 100000; narrow the result set with filters instead of paging deeper.`。`deep` 內巢狀清單的 `offset` 同樣受此上限約束。
- **`meta` 物件**：每個清單回應都包含 `meta`，紀錄實際生效的 `limit`、`offset`，以及套用相同 `deleted=` 模式並完成篩選後（分頁前）的總筆數 `total`，而非整張資料表的總列數。

## `deleted=` 參數

`deleted=` 一律透過網址查詢字串傳遞，適用於清單、`POST .../query` 與單筆讀取。可接受的值、預設行為與權限規則詳見[第 9 章：版本紀錄與軟刪除](09-revisions-and-trash.md)。

此檢查落實於每一層入口：REST 端點與 GraphQL 清單欄位會在查詢開始前先行攔截，內建的 `IItemUseCases` 實作亦會在 `QueryAsync` 與 `GetAsync` 再次驗證。即使 fork 程式碼直接呼叫這兩個方法，同樣會受到保護；若 fork 自行替換了 `IItemUseCases` 實作，則須自行負責此權限檢查。

## 欄位白名單與路徑驗證

欄位能否用於篩選、排序或投影，皆取決於同一份白名單：

- **允許項目**：集合自身的非隱藏 `[CmsField]`、宣告的多對一外鍵（同名欄位標註 `Hidden = true` 者除外，但用於篩選、排序或彙總時需具備目標集合的讀取權限，見下方說明），以及永遠合法的 `id`（即使不在欄位清單中）。
- **忽略欄位**：掛有 `[SugarColumn(IsIgnore = true)]` 的 `[CmsField]` 沒有對應資料庫欄位，因此不在 `filter`、`sort`、`facets`、`aggregate`、關聯路徑葉節點與 `_junction` 白名單內（使用時一律視為未知欄位，`search` 也會略過它，GraphQL 篩選輸入型別亦不包含它），僅可透過 `fields=` 選取。
- **`Sortable` 屬性無關白名單**：`[CmsField]` 上的 `Sortable` 僅控制管理後台清單表頭是否可點擊排序，不影響 API 的 `sort=` 白名單。

存取不存在的自身欄位會一律回傳 `400`：

<!-- capture: ch10-unknown-field-400 -->
```text
$ GET /api/items/article?filter[bogus][_eq]=x
{"success":false,"error":{"code":"BAD_USER_INPUT","message":"Unknown field 'bogus' on collection 'article'."}}
HTTP_STATUS:400
```

點號關聯路徑會沿關聯圖逐段驗證，三類錯誤各自對應明確訊息：

- 不存在的關聯：`Unknown relation '<rel>' on '<collection>' in path '<path>'.`
- 不存在的葉欄位：`Unknown field '<leaf>' on collection '<collection>' in path '<path>'.`
- 超過關聯深度上限：`Relation path '<path>' exceeds the maximum depth of <max>.`

<!-- capture: ch10-unknown-relation-400 -->
```text
$ GET /api/items/article?filter[bogus.name][_eq]=x
{"success":false,"error":{"code":"BAD_USER_INPUT","message":"Unknown relation 'bogus' on 'article' in path 'bogus.name'."}}
HTTP_STATUS:400
```

路徑終點的葉欄位套用與根欄位相同的可見性規則（非隱藏欄位加 `id`）。深度預算由整條路徑共用：`_some`／`_none` 量詞已消耗的段數會從內層路徑的剩餘預算中扣除，但超限時的錯誤訊息仍會回報設定的總上限值。

::: warning 注意：隱藏欄位防護與關聯讀取權限
- **隱藏欄位禁止篩選**：隱藏欄位刻意排除在白名單之外。若允許篩選敏感的隱藏欄位（例如密碼雜湊），攻擊者就能透過 `meta.total` 逐字元試探欄位內容。
- **讀取權限不會沿路徑繼承**：關聯路徑經過的**每一個集合**都必須具備讀取權限，否則整筆請求直接拒絕（已登入用戶端回傳 `FORBIDDEN`，匿名用戶端回傳 `UNAUTHORIZED`），系統絕不會悄悄略過無權存取的條件（否則會回傳不符篩選的資料，或透過 `meta.total` 洩漏目標集合資訊）。此授權檢查在解析葉欄位前執行，避免反推無權讀取集合的欄位結構。
- **多對一外鍵的讀取授權**：將多對一外鍵用於篩選、排序或彙總時，呼叫者必須具備目標集合的讀取權限，否則回傳 `403 FORBIDDEN`（匿名呼叫者為 `401 UNAUTHORIZED`），訊息為 `Read not permitted on '<target>'.`——與 facet 行為一致。唯一例外是該外鍵本身同時宣告為可見（非 `Hidden`）的 `[CmsField]`；指向同一集合的自我參照關聯與具備讀取權限的呼叫者則不受影響。
- **公開集合與跨集合查詢**：若 `Rbac:PublicReadCollections` 中的集合需要透過公開查詢或 `deep=` 存取其他關聯集合，該目標集合也必須一併加入清單，否則會觸發授權拒絕。
:::

錯誤回應的完整結構請見[第 12 章：REST API 慣例](12-rest-conventions.md)。

## 接下來

掌握篩選、排序與分頁後，下一章將深入探討欄位投影、關聯展開、Facet 計數與彙總統計，詳見[第 11 章：進階查詢](11-query-advanced.md)。
