# 11. 查詢：投影、深度展開、Facet 與彙總

在[第 10 章](10-query-basics.md)的清單查詢基礎上，本章說明如何精簡回傳欄位（`fields=`）、多層展開關聯（`deep=`），以及在同一份篩選結果上計算分類計數（`facets=`）與彙總統計（`aggregate`）。

## 欄位投影 `fields=`

`fields=` 用於指定只回傳集合自身的哪些純量欄位。以下欄位不受 `fields=` 限制，永遠會隨回應附帶：

- **`id`**：無論是否列出，一律回傳。
- **`version`**：繼承 `AuditableEntity` 的集合一律回傳供樂觀並行控制使用；僅實作 `IAuditable` 或未繼承稽核基底的集合則不會出現此鍵。
- **`translations` 與 `deep` 展開的關聯**：於投影之後另外附加，不會被 `fields=` 排除。

<!-- capture: ch11-fields-id-status -->
```text
$ GET /api/items/article?fields=id,status
{"success":true,"data":[{"id":"01a2079c-7f48-70b5-918e-8342d5dfebc0","version":0,"status":"draft","translations":{"en":{"title":"Draft piece","body":null,"seoTitle":null,"seoMetaDescription":null,"seoOgImageId":null,"seoOgImage":null}}},{"id":"01a2079c-7f36-7c6b-8ef8-eae481708312","version":0,"status":"published","translations":{"en":{"title":"Release notes","body":null,"seoTitle":null,"seoMetaDescription":null,"seoOgImageId":null,"seoOgImage":null}}},{"id":"01a2079c-7ee6-749b-95b0-b8a92cfca896","version":0,"status":"published","translations":{"en":{"title":"Getting started","body":null,"seoTitle":null,"seoMetaDescription":null,"seoOgImageId":null,"seoOgImage":null},"zh-TW":{"title":"開始使用","body":null,"seoTitle":null,"seoMetaDescription":null,"seoOgImageId":null,"seoOgImage":null}}}],"meta":{"total":3,"limit":25,"offset":0}}
HTTP_STATUS:200
```

上述請求僅要求 `id` 與 `status`，但三篇文章依然包含 `version` 與完整的 `translations`。後續範例沿用同一批測試資料，實際環境中的 `id` 會有所不同。

在 `POST .../query` 的 JSON 請求中，對應鍵名為 `fields`（字串陣列，非 `field` 或 `select`）：`{"fields":["id","status"]}`。

`fields=` 僅接受集合自身的純量欄位；傳入關聯路徑會整條被拒絕（不會靜默略過或退回投影 `category`）：

<!-- capture: ch11-fields-relation-path-400 -->
```text
$ GET /api/items/article?fields=category.name
{"success":false,"error":{"code":"BAD_USER_INPUT","message":"Relation paths are not supported in field selection: 'category.name'."}}
HTTP_STATUS:400
```

本手冊的錯誤範例皆省略了每個錯誤回應實際包含的 `traceId`，詳見[第 12 章](12-rest-conventions.md#回應信封)。

::: info 說明：`fields=` 的適用範圍
`fields=` 僅在清單端點與 `POST .../query` 生效。單筆讀取 `GET /api/items/{collection}/{id}` 只會從查詢字串讀取 `deep`，並永遠投影集合所有可見的自有欄位——傳入的 `fields=` 會被靜默忽略。
:::

## 深度展開 `deep=`

從執行順序來看，`deep` 是在根查詢完成篩選、排序與分頁**之後**才執行的批次展開，對象僅限該頁已取回的父資料列，而非整張資料表。[第 8 章：關聯](08-relations.md)已說明整棵 `deep` 樹會在搜尋與根查詢前驗證完畢，與列數無關。

::: warning 注意：巢狀 `filter` 不會影響父層分頁結果
`deep` 內的巢狀 `filter` 只會過濾展開後的關聯列，**不會**縮減父層的結果頁。例如 `{"deep":{"tags":{"filter":{...}}}}` 看起來像「只回傳含有符合標籤的文章」，但實際上父頁文章早已固定，該條件只會篩選每篇文章底下展開出來的 `tags` 清單。若要依關聯條件篩選父列，請使用頂層 `filter` 的關聯路徑或 `_some`／`_none`（見[第 10 章](10-query-basics.md)）。
:::

### 巢狀篩選、排序與翻譯

- **獨立驗證與共用預算**：巢狀關聯的 `filter` 與 `sort` 均經由 `QueryValidator` 對照目標集合的 metadata 驗證。巢狀 `sort` 同樣受 `Query:MaxSortFields` 限制；巢狀 `filter` 的條件數與 `_in`／`_nin` 值數量，分別與根層共用 `Query:MaxFilterConditions` 與 `Query:MaxInValues` 額度。
- **巢狀排序不可跨關聯**：巢狀清單的 `sort` 不接受點號路徑，觸發訊息為 `Sort across relations is not supported for nested lists: '<field>'.`（與頂層 `sort=` 碰到一對多／多對多時的 `Sort across to-many relations is not supported: '<path>'.` 不同）。
- **翻譯附帶規則**：展開的列若屬於可翻譯集合，一律附帶 `translations`（巢狀 `fields` 不會排除它）。多對多連結的 `_junction` payload 結構見[第 8 章](08-relations.md)與本章末的完整範例。
- **翻譯批次查詢**：同一批父列上指向同一目標集合的展開會共用一次翻譯查詢，而進一步巢狀 `deep` 展開的集合則另行批次查詢，總查詢次數與資料列數無關；若對可翻譯欄位做巢狀排序（記憶體排序路徑），每個關聯會另外多出一次翻譯資料的批次讀取。

### 深度、廣度與展開列數上限

所有上限設定鍵均詳列於[第 4 章：設定參考](04-configuration.md)：

| 設定鍵 | 預設值 | 說明 |
|---|---|---|
| `Query:MaxRelationDepth` | `6` | 關聯展開最大層數（含頭尾，與篩選／排序共用） |
| `Query:MaxDeepRelations` | `20` | 整棵 `deep` 樹的關聯節點總數（同層與巢狀合計） |
| `Query:MaxExpandRows` | `1000` | 單次關聯讀取的最大列數（超限回 `400`，不截斷） |
| `Query:MaxOffset` | `100000` | 巢狀清單的 `offset` 上限（超限回 `400`） |

`Query:MaxRelationDepth` 含頭尾計算：`category` 加五層 `parent` 共 6 層可正常執行，第 7 層即回傳 `Relation nesting too deep (depth {n}); the maximum is {max}.`：

<!-- capture: ch11-deep-too-deep-400 -->
```text
$ POST /api/items/article/query
body:
{"deep":{"category":{"deep":{"parent":{"deep":{"parent":{"deep":{"parent":{"deep":{"parent":{"deep":{"parent":{"deep":{"parent":{"deep":{}}}}}}}}}}}}}}}}
{"success":false,"error":{"code":"BAD_USER_INPUT","message":"Relation nesting too deep (depth 7); the maximum is 6."}}
HTTP_STATUS:400
```

超過 `Query:MaxDeepRelations` 會回傳 `Too many relations in deep (max 20).`；超過 `Query:MaxExpandRows` 則回傳 `400` 並點名該關聯（例如 `Relation 'children' has more than 1000 rows to expand; narrow the nested filter or expand fewer parent rows.`），絕不靜默截斷結果。

::: details 進階細節：`Query:MaxExpandRows` 的例外推下與多對多計算方式
- **單一父列＋一對多＋巢狀 `limit`（跳過上限）**：當該頁僅展開**單一筆**父列、經由**一對多**關聯且巢狀清單指定了 `limit` 時，巢狀的 `filter`、`sort`、`offset` 與 `limit` 會直接下推由資料庫執行，只讀取該分頁視窗，因此子列超過 `Query:MaxExpandRows` 仍可正常回應。
  - 排序行為與一般清單一致：以 `id` 作為最終同分排序鍵避免翻頁重複或漏列；未指定巢狀 `sort` 時由新到舊排列。
  - **排序細微差異**：下推時 `NULL` 位置與文字順序交由資料庫決定；多筆父列採記憶體排序時則固定將 `NULL` 排在最前，因此同一組巢狀 `sort` 在「單一父列」與「多筆父列」下的順序可能略有差異。
  - REST 與 GraphQL 在未帶 `locale=` 時一律會帶入站台預設語系，因此單一父列對可翻譯欄位的巢狀 `sort` 同樣會下推並正確排序；多筆父列時則在記憶體內依該語系的翻譯值排序。唯有程式碼直接呼叫儲存庫且未傳入語系時才會拋出查詢錯誤。
  - 只要是多筆父列、巢狀清單未帶 `limit`，或為多對多關聯，巢狀 `limit` 都是在撈出資料後才套用，無法降低上限檢查的列數。
- **多對多關聯計算 junction 列數**：多對多展開計算的是這頁父列與目標之間的所有 junction 連結列數，且在套用巢狀 `filter` **之前**就先讀取計算。因此巢狀 `filter` 無法降低此數字，只能縮小父頁的 `limit`（或減少單一父列的連結數）。超限時回傳：`Relation 'tags' has more than 1000 rows to expand; the count is junction rows linking this page's parents to their targets; a nested filter does not lower it, so request fewer parent rows.`。
:::

## Facet 計數 `facets=`

`facets=` 會在同一批經過篩選的結果上計算分類分佈摘要，不影響 `data` 與分頁。未要求時不會執行任何計算，`meta` 中也不會出現 `facets` 鍵（而非回傳 `null`）。

查詢字串以逗號分隔，JSON 請求則傳遞字串陣列。重複路徑會依區分大小寫的精確比對去重並保留首次出現項，不報錯也不重複計算；因此 `status` 與 `Status` 會視為兩條不同路徑各自計算。

### 四種路徑形態與支援介面

一條 facet 路徑最多只能跨**一層**關聯，且不可包含量詞（`_some`／`_none`）或 `_junction`：

| 形態 | 範例 | 分組依據 |
|---|---|---|
| 自有純量欄位 | `facets=status` | 欄位本身 |
| 多對一外鍵 | `facets=categoryId` | 根列自己的外鍵欄位 |
| 純關聯名稱 | `facets=tags` | 目標 id（註） |
| 單層關聯＋葉欄位 | `facets=category.name` | 先依目標 id 分組，再依葉欄位值合併 |

> 註：「純關聯名稱」的目標 id 在多對一取外鍵、一對多取子項 id、多對多取 junction 的目標外鍵。

自有欄位與關聯葉欄位共用同一份支援介面清單：

- **文字類**：`Text`、`Textarea`、`Slug`、`Email`、`Url`、`Color`、`Phone`
- **選擇類**：`Select`、`Radio`、`Boolean`、`Checkbox`
- **數值類**：`Number`、`Slider`、`Rating`
- **時間與識別**：`Date`、`DateTime`、`Time`、`Uuid`、`File`、`Image`

不支援長文字（`RichText`／`Markdown`／`Code`）、多值介面（`MultiSelect`／`CheckboxGroup`／`Tags`／`KeyValue`／`Files`／`Repeater`）、`Json`、`Hidden`／`Divider`／`Password`，以及**可翻譯的自有欄位**（值存於翻譯列上、每個 locale 各自一份）。對隱藏欄位下 facet 會回傳與「未知欄位」完全相同的錯誤訊息，避免洩漏隱藏欄位存在與否。

若「單層關聯＋葉欄位」的葉欄位可翻譯，系統會自動套用當次查詢的有效 locale（未指定 `locale=` 時使用站台預設語系）。

### 剪枝（Pruning）：為何會計入被目前篩選排除的列

Facet 回答的問題是：「如果將這個條件改選為各個候選值，搭配請求中**其餘條件**各自會符合多少筆？」——而非「目前 `data` 中各值有多少筆」。因此計算每條 facet 前，系統會先將**同家族**的篩選條件從該 facet 專用的 `filter` 副本中移除：

- **自有欄位 facet**：移除該欄位自身的條件。
- **多對一外鍵 facet**：移除外鍵欄位本身、任何 `<relation>.` 開頭的路徑，以及該關聯上的 `_some`／`_none`（`categoryId` 與 `category.name` 屬同一家族）。此規則僅以多對一外鍵為家族根節點，一對多子表上的同名外鍵不會受到牽連。
- 若條件全數被移除，空的 `_and`／`_or` 群組會隨之塌縮，等同無 `filter`。`search=` 獨立於 `filter`，永遠不會被剪枝。

<!-- capture: ch11-facets-status -->
```text
$ GET /api/items/article?filter[categoryId][_eq]=01a2079c-7ebb-7ddb-a3b3-f9677322a32a&filter[status][_eq]=published&facets=status
{"success":true,"data":[...],"meta":{"total":2,"limit":25,"offset":0,"facets":{"status":[{"value":"published","count":2},{"value":"draft","count":1}]}}}
HTTP_STATUS:200
```

上例省略了 `data` 內容以聚焦於 `meta`。雖然 `filter[status][_eq]=published` 使 `data` 與 `total` 只包含 2 篇已發佈文章，但計算 `facets.status` 前已剪除 `status` 條件，因此同一分類（`Guides`）下的 1 篇草稿仍計入 `draft: 1`。對自有欄位 facet 而言，每筆 `{"value": v, "count": n}` 必然等於將該欄位條件換成 `filter[<欄位>][_eq]=v` 後的 `meta.total`。

### 計數語意、`NULL` bucket 與排序上限

- **以相異根列計數**：`count` 計算的是相異根列數而非關聯表原始列數。一對多／多對多的「純關聯名稱」採目標 id 分組搭配 `COUNT(DISTINCT ...)`，同一根列連到多個目標不會重複計算；自有欄位與外鍵每列本就只屬一組，無需 `DISTINCT`。
- **排序與上限**：每個 facet 固定依 `count` 遞減、`value` 遞增排序，並截斷至 `Query:MaxFacetValues`（預設 50，不提供 `otherCount`）。自有欄位、外鍵與純關聯名稱在資料庫端完成排序與截斷（同分時 `NULL` 位置依資料庫決定）；單層關聯＋葉欄位則於記憶體重新排序與截斷，`null` 一律排在最後。
- **路徑數量上限**：單一請求最多查詢 `Query:MaxFacets`（預設 10）條 facet 路徑。
- **軟刪除過濾**：`deleted=` 僅控制根列；凡跨越關聯的 facet 一律維持目標集合自身的軟刪除過濾，唯獨「多對一外鍵」因讀取根列自身欄位，仍會計入指向已軟刪除目標的 id。
- **自訂搜尋提供者**：若 fork 替換了 `search=` 的候選 id 提供者（見[第 18 章：擴充點](18-extension-points.md)），facet（以及下方的彙總）看到的仍是已套用 `deleted=` 條件的候選集，不會洩漏垃圾桶內的資料。

::: warning 注意：單層關聯＋葉欄位的合併行為與四種 `null` 語意
- **雙重計數**：「單層關聯＋葉欄位」先查詢「目標 id 與計數」，再查詢葉欄位值，最後於記憶體合併同值分組；若同一根列同時連到兩個具有相同葉值的目標，計數會被加總兩次。
- **兩階段截斷**：`Query:MaxFacetValues`（預設 50）會在第一階段目標 id 分組先截斷一次，合併後再截斷一次；即使相異葉值總數低於上限，合併前超出上限的目標仍可能在第一階段被截除。
- **各形態的 `null` bucket 意義不同**：
  1. **自有欄位／多對一外鍵**：欄位本身為 `NULL` 的根列計數。
  2. **純關聯名稱**：**沒有**「無關聯」的 bucket（實作不執行反連接；請改用 `_none` 查詢）。
  3. **單層關聯＋可翻譯葉欄位**：目標存在，但在當前 locale 下缺少翻譯列（並非沒有目標）。
  4. **單層關聯＋非翻譯葉欄位**：若目標列已硬刪除或 id 找不到對應列，該分組會直接丟棄，不會併入 `null` bucket。
:::

## 彙總 `aggregate[<op>]`

彙總同樣僅在請求時計算，不影響 `data` 或分頁，且**永遠不會被剪枝**——即使同一請求中要求了 `facets`，彙總仍一律套用完整未剪枝的 `filter`。單一請求最多查詢 `Query:MaxAggregates`（預設 10）個 `(op, field)` 組合。

查詢字串每個 op 為一個鍵，值為逗號分隔欄位清單（如 `aggregate[sum]=price&aggregate[max]=price,rating`）；JSON 請求則以物件表示，鍵為 op、值為欄位陣列。

| op | 允許的介面 | 無符合列時的結果 |
|---|---|---|
| `count` | 任意自有欄位（含多對一外鍵） | `0` |
| `sum`／`avg` | `Number`、`Slider`、`Rating` | `null` |
| `min`／`max` | 上述三種另加 `Date`、`DateTime` | `null` |

- **回傳型別**：`sum` 維持欄位的數值型別家族（整數放寬至較大整數型別、`decimal` 維持 `decimal`、`double`／`float` 轉為 `double`）；`avg` 一律回傳 `double`。
- **多對一外鍵與可翻譯欄位**：未標註 `[CmsField]` 的多對一外鍵僅支援 `count`（驗證器視其為 `Uuid` 介面，避免對外鍵做無意義的加總或平均），且呼叫者必須具備目標集合的讀取權限（規則見[第 10 章](10-query-basics.md)）。可翻譯的自有欄位不支援任何彙總操作，包含 `count`。

::: warning 注意：跨資料庫的 `avg` 與 `sum` 精度差異
- **MySQL／MariaDB 的 `avg` 小數位數**：回傳精度僅比原欄位多出 `div_precision_increment` 位小數（預設 4 位），例如 `1, 2, 2` 的平均值會回傳 `1.6667`；PostgreSQL、SQL Server 與 SQLite 沒有此四位小數截斷。
- **SQL Server 的整數型別轉換**：整數欄位的 `avg` 會先轉為 `FLOAT`（避免整數相除），`sum` 會先轉為 `BIGINT`（避免超過 2^31 溢位）。但請注意 `FLOAT` 僅能精確表示 2^53 以內的整數，超過該範圍的 `long` 平均值會有精度損失。
:::

<!-- capture: ch11-aggregate-count-max -->
```text
$ GET /api/items/article?aggregate[count]=publishedAt&aggregate[max]=publishedAt
{"success":true,"data":[...],"meta":{"total":3,"limit":25,"offset":0,"aggregate":{"count":{"publishedAt":2},"max":{"publishedAt":"2026-06-01T00:00:00Z"}}}}
HTTP_STATUS:200
```

三篇文章中僅兩篇有 `publishedAt`，因此 `count` 為 `2`，`max` 回傳較晚的發佈時間；草稿文章的 `publishedAt` 為 `null`，不影響兩項結果。

::: details 進階細節：Facet 與彙總的額外 SQL 查詢成本
一般清單查詢執行 2 條 SQL（一次 `COUNT`、一次分頁 `SELECT`）。Facet 與彙總不改動這兩條，而是各自追加查詢：

- **自有欄位、外鍵或純關聯名稱**：各加 1 條（純關聯名稱若目標集合啟用軟刪除，除一對多外須再加 1 條排除垃圾桶內的目標）。
- **單層關聯＋葉欄位**：加 2 條；若目標集合可軟刪除且葉欄位可翻譯，須再加 1 條確認存活 id，合計 3 條。
- **彙總（`aggregate`）**：固定每 10 組 `(op, field)` 合併為 1 批查詢（批次大小 10 為固定常數，與 `Query:MaxAggregates` 無關；僅在調高上限超過 10 時才會拆成多批）。
:::

## 驗證錯誤一覽

Facet 與彙總的驗證錯誤皆回傳 `400`／`BAD_USER_INPUT`，唯獨跨越關聯讀取無權存取的目標集合時回傳 `FORBIDDEN`（匿名用戶端為 `UNAUTHORIZED`），回應格式詳見下一章。

::: details 進階細節：Facet 與彙總錯誤訊息對照
- 不存在的自有欄位或單段路徑：`Unknown field 'bogusField' on collection 'article'.`
- 單層關聯中不存在的關聯段：`Unknown relation 'bogusRelation' on collection 'article'.`
- 超過一層關聯：`Facet paths support exactly one relation hop: 'category.parent.name'.`
- 路徑含空區段：`Facet path must not be empty.`
- 路徑含量詞或 `_junction`：`Facet paths cannot contain quantifiers or '_junction': '<path>'.`
- 不支援的 facet 介面：`Field 'regions' on collection 'article' (MultiSelect) cannot be used as a facet.`
- 可翻譯自有欄位作為 facet：`Field '<field>' on collection '<collection>' is translatable and cannot be used as a facet.`
- 可翻譯欄位做彙總（含 `count`）：`Field '<field>' on collection '<collection>' is translatable and cannot be aggregated.`
- 彙總 op 與介面不相容：`Aggregate 'sum' is not supported on field 'status' (Select).`
- 未知的彙總 op：`Unknown aggregate op 'bogus'.`
- 超過數量上限：`Too many facets (max 10).`、`Too many aggregate fields (max 10).`
- 目標集合無讀取權限（`FORBIDDEN`／`UNAUTHORIZED`，優先於路徑解析執行）：`Read not permitted on '<collection>'.`
- JSON 與查詢字串格式錯誤：`'facets' must be an array of strings.`、`'aggregate' must be an object.`、`'aggregate.<op>' must be an array of strings.`、`Malformed aggregate key '<key>'.`
:::

## 完整綜合範例

`filter`、`sort`、`limit`／`offset`、`fields`、`deep`、`facets` 與 `aggregate` 皆可在同一筆請求中自由組合，彼此依循各自規則而不互相干擾：

<!-- capture: ch11-full-example -->
```text
$ GET /api/items/article?filter[status][_eq]=published&sort=-publishedAt&limit=1&offset=0&fields=id,status&deep=category,tags&facets=status&aggregate[count]=publishedAt
{"success":true,"data":[{"id":"01a2079c-7f36-7c6b-8ef8-eae481708312","version":0,"status":"published","category":{"id":"01a2079c-7ebb-7ddb-a3b3-f9677322a32a","version":0,"name":"Guides","createdAt":"2026-11-23T08:53:46.300774Z","createdBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","updatedAt":"2026-11-23T08:53:46.301026Z","updatedBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b"},"tags":[{"id":"01a2079c-7ed1-7d66-b800-7ed99f652340","version":0,"name":"howto","createdAt":"2026-11-23T08:53:46.321861Z","createdBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","updatedAt":"2026-11-23T08:53:46.321939Z","updatedBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","_junction":{"note":null}},{"id":"01a2079c-7eda-7db8-be61-b1683556f728","version":0,"name":"release","createdAt":"2026-11-23T08:53:46.331106Z","createdBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","updatedAt":"2026-11-23T08:53:46.331157Z","updatedBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","_junction":{"note":"hero"}}],"translations":{"en":{"title":"Release notes","body":null,"seoTitle":null,"seoMetaDescription":null,"seoOgImageId":null,"seoOgImage":null}}}],"meta":{"total":2,"limit":1,"offset":0,"facets":{"status":[{"value":"published","count":2},{"value":"draft","count":1}]},"aggregate":{"count":{"publishedAt":2}}}}
HTTP_STATUS:200
```

這個回應完整展現了各項機制的協作結果：

- **`meta`**：`total` 為 2（篩選後總筆數而非本頁筆數），`limit`／`offset` 為生效分頁值；`facets.status` 因剪枝而包含 `draft: 1`，`aggregate.count.publishedAt` 則依完整未剪枝的 `filter` 計算。
- **`data`**：`fields=id,status` 保留指定欄位，同時自動附帶 `version`、`translations`，以及 `deep` 展開的 `category` 與 `tags`（每筆 tag 皆包含連結備註 `_junction`）。

## 接下來

完成查詢語法後，下一章將轉向 REST 協定本身，說明統一回應格式、HTTP 狀態碼與錯誤代碼對應，以及寫入時的並發與安全機制，詳見[第 12 章：REST API 慣例](12-rest-conventions.md)。
