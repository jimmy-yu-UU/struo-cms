# 14. GraphQL API

GraphQL 與 REST 共享啟動時掃描並快取的同一份集合 metadata，提供第二套完整型別化的 API。本章說明 schema 產生規則、查詢與寫入語法、與 REST 的行為差異、錯誤格式以及深度與成本防護。

## 從 Metadata 自動產生 Schema

Schema 完全由集合 metadata 動態產生，沒有手寫的 SDL。針對每一個集合，系統在啟動時會自動產生：物件型別、清單包裝、篩選輸入、建立輸入、更新輸入、兩個 root query 欄位與四個 root mutation 欄位。Junction collection 在 schema 中視為一般集合（集合層級的 `Hidden` 僅影響管理後台側邊欄，不影響 schema 產生）。

命名遵循固定的機械規則——型別採 PascalCase、欄位採 camelCase，清單欄位套用簡易英文複數規則（子音＋`y` → `ies`；`s`／`x`／`z`／`ch`／`sh` 結尾加 `es`；其餘加 `s`，因此 `category` 變為 `categories`）：

| 產生物件 | 名稱樣式 | 範例（`article`） |
|---|---|---|
| 物件型別 | `<X>` | `Article` |
| 清單包裝 | `<X>List` | `ArticleList` |
| 篩選輸入 | `<X>FilterInput` | `ArticleFilterInput` |
| 建立／更新輸入 | `<X>CreateInput` / `<X>UpdateInput` | `ArticleCreateInput` |
| Junction 讀取型別 | `<X><Rel>Link` / `<X><Rel>Junction` | `ArticleTagsLink` |
| Junction 寫入輸入 | `<X><Rel>LinkInput` | `ArticleTagsLinkInput` |
| 關聯篩選輸入 | `<X><Rel>RelationFilterInput` | `ArticleTagsRelationFilterInput` |
| Junction 讀寫欄位 | `<rel>Links` | `tagsLinks` |

### 物件欄位與 SDL 型別對照

- **固定與關聯欄位**：每個物件型別必含 `id: ID!` 與 `version: Long`（所有型別皆宣告 `version`，但僅繼承稽核基底的集合會回傳數值，其餘一律為 `null`）、所有非隱藏、未被排除的自有欄位、所有關聯欄位，以及（具翻譯 sidecar 時）`translations: [Translation!]`。巢狀展開的物件同樣附帶 `translations` 並套用 `locale` 篩選。
- **檔案與清單包裝**：`File`／`Image` 欄位除 `ID` 純量外，另附同伴解析欄位（`heroImageId` → `heroImage`；非 `Id` 結尾則加 `File` 尾綴）；`Files` 欄位另附 `<name>Files: [File!]`。清單包裝固定含四個欄位：`items`、`total`、`facets`、`aggregate`。
- **介面與 SDL 對應**：
  - 文字類與 `Time`（UTC 時刻，以 `Z` 結尾）→ `String`；`Boolean`／`Checkbox` → `Boolean`；`Date`／`DateTime` → 同名型別。
  - `Number`／`Slider`／`Rating` 依實際 CLR 型別對應：整數對應 `Int` 或 `Long`，其餘對應 `Float`。
  - `File`／`Image`／`Uuid` → `ID`；`Json`／`KeyValue` → `Any`。
  - `MultiSelect`、`CheckboxGroup`、`Files`、`Tags`（`[TagItem!]`）與 `Repeater`（產生 `<X><Field>Item`，無子欄位時省略）→ 陣列。
  - `Password`、`Hidden`、`Divider` 完全不出現在 schema 中。
- **翻譯讀取結構**：`Translation { locale: String!, fields: Any! }` 以陣列形式呈現（每語系一筆），而非 REST 的語系鍵值物件。

::: warning 注意：啟動時的名稱衝突檢查
所有產生的 GraphQL 名稱必須唯一（精確區分大小寫比對，且集合名稱本身不分大小寫亦不可重複）。若發生下列衝突，應用程式會在啟動時中止，例外鏈中包含 `MetadataException` 並指出衝突的集合與名稱（詳見[第 5 章：定義集合](05-collections.md)）：
- 兩個集合的產生名稱重疊（如 `article` 與 `articleList` 皆產生 `ArticleList`；`category` 與 `categories` 皆產生查詢欄位 `categories`）。
- 與內建名稱重疊（如 `revision` 撞 `Revision`，或 `query`、`mutation`、`string`、`tagItem`）。
- 單一集合內同一型別出現重複欄位宣告（例如可翻譯集合宣告 `Translations` 屬性、在 `Id` 上掛 `[CmsField]`、欄位／關聯命名為 `Version`，或關聯名稱與某個 `Image` 欄位去掉 `Id` 後相同）。
:::

## 端點與 Schema 探索

GraphQL 掛載於同一個 Web 應用程式的 `POST /graphql`。Schema 揭露（包含內建 introspection `__schema`／`__type` 與 `GET /graphql?sdl` 純文字 SDL 下載，後者為安全 `GET` 不受 CSRF 攔截）由 `GraphQl:ExposeSchema` 單一開關控制；Nitro 瀏覽器 IDE 則固定僅在開發環境（Development）啟用：

| 功能／路由 | 開發環境（Development） | 正式環境（Production） |
|---|---|---|
| Introspection、`GET /graphql?sdl` | 預設開啟 | 依 `GraphQl:ExposeSchema` |
| Nitro 瀏覽器 IDE | 開啟 | 一律關閉 |

若須在正式環境（Production）開放 schema 揭露，設定環境變數 `GraphQl__ExposeSchema=true` 即可，無須重新建置。

::: warning 注意：Schema 揭露、認證與 CSRF 規則
- **揭露開關不影響執行**：關閉 `GraphQl:ExposeSchema` 僅停用 introspection 與 `?sdl`（codegen 與 IDE 外掛應改指開發或 staging 環境），不影響匿名或已認證的 `POST /graphql` 查詢執行。
- **Cookie 認證一律須帶 `X-Struo-CSRF`**：因 GraphQL over HTTP 使用 `POST`，以 session cookie 認證的請求**無論查詢或 mutation** 皆須附帶 `X-Struo-CSRF` 標頭（見[第 12 章](12-rest-conventions.md)）。
- **Bearer token**：即使 `/graphql` 未標記 `[Authorize]`，帶 `Authorization: Bearer <token>` 的請求仍會解析為對應身分且免附 CSRF 標頭。
:::

## 查詢：單筆、清單與引數

- **單筆查詢**：`{collection}(id: ID!, locale: String)`。找不到或已軟刪除的 ID 回傳 `null` 而非錯誤（對應 REST 的 `404`）。
- **清單查詢**：以複數集合名為欄位名，接受九個引數：`filter`、`sort: [String!]`、`limit: Int`、`offset: Int`、`search: String`、`locale: String`、`deleted: DeletedFilter`（`EXCLUDE`／`ONLY`／`WITH`，後兩者須刪除權限）、`facets: [String!]`、`aggregate: AggregateInput`。不設 `fields` 或 `deep` 引數——欄位投影與關聯展開直接由 GraphQL selection set 決定。
- **Facet 與彙總**：僅提供於 root 清單欄位（巢狀 to-many 清單不提供）。回應中 `facets` 為 `[FacetResult!]!`（未要求時回傳空陣列 `[]`），`aggregate` 為 `Any`（未要求時為 `null`）。共用型別包含 `FacetResult { field: String!, values: [FacetValue!]! }`、`FacetValue { value: Any, count: Int! }` 與對應 REST 各 op 的 `AggregateInput`。
  - `Any` 保留原始 JSON 型別（數值 facet 回傳數字而非字串）。`FacetValue.count` 與 `total` 均為 32 位元 `Int!`，其中 `count` 另做溢位檢查避免靜默溢位。
  - 翻譯欄位、facet（含關聯欄位如 `categories` 上的 `articles.publishedAt`）與彙總 `min`/`max` 中的日期時間格式與欄位本身一致：`Date` 為 `2026-03-04`，`DateTime` 與 `Time` 為 `Z` 結尾 UTC 時刻（如 `2026-03-04T05:06:07.25Z`，有小數秒才顯示；`Time` 不支援 `min`/`max`），空值為 `null`。版本 `snapshot` 格式見[第 9 章](09-revisions-and-trash.md)。

單筆查詢結合多對一（無引數）與巢狀多對多清單（帶 `sort`/`limit`）範例：

```graphql
query { article(id: "01a2079c-7ee6-749b-95b0-b8a92cfca896") { id status version category { name } tags(sort: ["name"], limit: 1) { name } } }
```

回應結果（範例 ID 依測試資料而異）：

```json
{"data":{"article":{"id":"01a2079c-7ee6-749b-95b0-b8a92cfca896","status":"published","version":3,"category":{"name":"Guides"},"tags":[{"name":"release"}]}}}
```

清單查詢同時結合篩選、排序、分頁、Facet 與彙總（計算規則與[第 11 章](11-query-advanced.md)完全相同）：

```graphql
query { articles(filter: { status: { eq: "published" } }, sort: ["-publishedAt"], limit: 1, facets: ["status"], aggregate: { count: ["publishedAt"] }) { total facets { field values { value count } } aggregate } }
```

## 篩選語法與與 REST 的差異

GraphQL 共用[第 10 章](10-query-basics.md)的同一套驗證器、過濾樹與深度／條件數上限，僅拼法不同：

- **運算子**：去掉底線並改為 camelCase——`eq`、`neq`、`in`、`nin`、`lt`、`lte`、`gt`、`gte`、`contains`、`startsWith`、`endsWith`。
- **空值、量詞與邏輯**：`_null`／`_nnull` 合併為 `isNull: Boolean`；`_some`／`_none` → `some`／`none`；`_junction.<欄位>` → `junction: { <欄位>: … }`；`_and`／`_or` → `and`／`or`。
- **排序**：沿用與 REST `sort=` 相同的 `-field` 字串陣列（`sort: [String!]`）。

### 與 REST 的實質行為差異

1. **`isNull` 會讀取布林值**：不同於 REST 的 `_null`／`_nnull` 忽略值，GraphQL 的 `isNull: true` 與 `isNull: false` 分別對應 `IS NULL` 與 `IS NOT NULL`。
2. **可篩選介面受限於 Schema**：GraphQL 僅替 `Text`、`Textarea`、`Slug`、`Email`、`Url`、`Color`、`Phone`、`Select`、`Radio`、`Number`、`Slider`、`Rating`、`Boolean`、`Checkbox`、`Date`、`DateTime`、`Time`、`Uuid` 產生篩選欄位；`RichText`、`Markdown`、`Code`、`Json`、`KeyValue`、`MultiSelect`、`CheckboxGroup`、`Tags`、`Files`、`File`、`Image`、`Repeater` 沒有篩選欄位（`Hidden`、`Divider`、`Password` 不在 schema 內）。
3. **字串運算子與型別化輸入**：字串篩選（包含 `createdBy` 等 ID 欄位）均宣告 `contains`/`startsWith`/`endsWith`，但僅文字欄位接受，誤用於非文字欄位會回傳 `BAD_USER_INPUT`（訊息以 REST 拼法稱呼運算子如 `_contains`）。值為 `null` 的運算子會直接略過；對單值運算子傳清單則由 GraphQL schema 直接拒絕。數值依型別使用 `IntFilter`、`LongFilter`（可超過 2^31 − 1，如檔案大小）或 `FloatFilter`。
4. **關聯與量詞規則**：多對一關聯在篩選輸入中貢獻外鍵 `IdFilter`（若外鍵掛 `[CmsField]` 則採該欄位篩選型別；`Hidden = true` 則省略，見[第 8 章](08-relations.md)）加上目標集合的巢狀篩選輸入；一對多／多對多僅貢獻巢狀篩選輸入。`some`／`none` 僅在關聯內層有效，不可用於 root 或巢狀清單的 `filter` 根部（回 `'some' is only valid inside a relation filter.`），也不可直接巢狀於另一量詞下或傳空／非物件值。
5. **Junction 篩選**：具可揭露 payload 的多對多關聯會改用 `<Parent><Rel>RelationFilterInput`，附加 `junction: <Parent><Rel>JunctionFilterInput`（無可篩欄位時一併省略），並攤平為 REST 的 `_junction.<欄位>`。

以下查詢示範 `some` 搭配 `junction` 篩選與 `tagsLinks` 讀取格式：

<!-- capture: ch14-some-junction -->
```text
$ POST /graphql
body:
{"query": "query { articles(filter: { tags: { some: { name: { eq: \"howto\" }, junction: { note: { eq: \"hero\" } } } } }) { total items { id status tagsLinks { node { name } junction { note } } } } }"}
{"data":{"articles":{"total":1,"items":[{"id":"01a2079c-7ee6-749b-95b0-b8a92cfca896","status":"published","tagsLinks":[{"node":{"name":"howto"},"junction":{"note":"hero"}}]}]}}}
HTTP_STATUS:200
```

## 巢狀 to-many 清單引數

巢狀 to-many 關聯欄位各自帶有 `filter`、`sort: [String!]`、`limit: Int`、`offset: Int` 四個引數，由走訪 selection set 解析為與 REST `deep=` 相同的展開規格（巢狀 `offset` 超過 `Query:MaxOffset` 回傳 `BAD_USER_INPUT`）。多對一關聯一律為無引數的物件欄位。

同一層若多次選取相同關聯（例如同時選 `tags` 與 `tagsLinks`，或使用別名重複選取），系統會合併為單一展開，且**僅首次出現**的 `filter`／`sort`／`limit`／`offset` 引數會生效。

## Mutation：建立、更新與刪除

每個集合固定產生四個 mutation，啟用版本紀錄的集合另加 `revert<X>`。**所有 mutation 一律要求已登入**（session cookie 或 bearer token）——不論 `public` 角色擁有何種權限，匿名呼叫都會在權限檢查前直接回傳 `UNAUTHORIZED`。

| Mutation | 簽名 |
|---|---|
| `create<X>` | `(input: <X>CreateInput!, locale: String): <X>` |
| `update<X>` | `(id: ID!, input: <X>UpdateInput!, locale: String): <X>` |
| `delete<X>` | `(id: ID!, purge: Boolean): Boolean` |
| `restore<X>` | `(id: ID!): <X>` |
| `revert<X>` | `(id: ID!, revisionNumber: Int!, version: Long): <X>` |

- **輸入結構與局部更新**：`locale` 僅出現於單筆、清單、`create` 與 `update`。`CreateInput` 包含可寫自有欄位、非唯讀／非稽核／非軟刪除的多對一外鍵、多對多 `[ID!]` 陣列與型別化翻譯清單；`UpdateInput` 另含 `version: Long`（省略或 `null` 略過比對）。Resolver 會過濾 HotChocolate 自動補上的 `null`，僅轉交用戶端實際傳送的鍵（含巢狀輸入），因此局部更新規則與[第 12 章](12-rest-conventions.md)完全一致。
- **數字與 `version` 型別驗證**：GraphQL 在 resolver 執行前即拒絕非 64 位元整數。在 `version` 輸入欄位或 `revert<X>` 引數直接以字面值傳入非法值（`1.5`、`"abc"`、`true` 或超範圍整數）回傳 `INVALID_VERSION`；以變數傳入，或在 `limit`、`offset`、`revisionNumber`、篩選運算元等其他數字位置傳入非法值，則回傳 `BAD_USER_INPUT`（變數的錯誤無法指出它對應哪個欄位；不記為伺服器錯誤，請依 `extensions.code` 而非 HTTP 狀態判讀）。
- **刪除與復原的等冪性**：對不存在的 ID 執行 `delete`／`restore` 分別回傳 `false`／`null` 而非報錯；重複刪除已在垃圾桶內的項目仍回傳 `true`（不遞增 `version`、不新增版本紀錄）。`purge` 預設為 `false`。`AdminOnly` 寫入仍限超級管理員，受關聯阻擋的刪除仍回 `CONFLICT`。檔案上傳僅支援 REST（見[第 15 章](15-files-and-media.md)）。

::: info 說明：無讀取權限時的 Mutation 回傳值
`create`、`update` 寫入後會重新查詢資料以維持與查詢一致的節點形狀。若呼叫端僅有寫入權限（`restore<X>` 為刪除權限）而**無該集合的讀取權限**，回傳節點只會填入 `id` 與 `version`，其餘所有欄位（含清單欄位）一律回傳 `null` 且不帶 `errors`（因寫入已成功）。此處的 `null` 表示無權讀取，不代表欄位為空（REST 對同一情況回傳 `{ id, version }`，見[第 13 章](13-rest-endpoints.md)）。
:::

### 帶 Payload 的多對多關聯：`<rel>Links`

只要多對多關聯的 junction 宣告了至少一個可揭露 payload 欄位（若全部隱藏或無法對應則省略整組），schema 就會在純 ID 的 `<rel>`／`[ID!]` 之外額外產生 `<rel>Links` 讀寫配對：

- **讀取端**：`<rel>Links: [<Parent><Rel>Link!]`，型別為 `{ node: <Target>!, junction: <Parent><Rel>Junction }`（用戶端無 junction 讀取權限時 `junction` 為 `null`）。選取 `<rel>Links` 會觸發與 `<rel>` 相同的關聯展開，即使未選 `node` 亦然。
- **寫入端**：`<rel>Links: [<Parent><Rel>LinkInput!]`，型別為 `{ id: ID!, …可寫 payload 欄位 }`，轉譯為 REST 的混合陣列格式。若同一次 mutation 同時送出 `<rel>` 與 `<rel>Links`，**永遠優先採用 `<rel>Links`**——即使明確傳入 `<rel>Links: null` 也會覆蓋同時送出的 `<rel>` 陣列。

Blog 樣板 `Article.tags` 實際產生的 SDL 節錄如下：

```graphql
type ArticleTagsJunction {
  note: String
}

type ArticleTagsLink {
  node: Tag!
  junction: ArticleTagsJunction
}

input ArticleTagsLinkInput {
  id: ID!
  note: String
}
```

`Article` 型別上並存的兩個欄位：

```graphql
tags(filter: TagFilterInput, sort: [String!], limit: Int, offset: Int): [Tag!]
tagsLinks: [ArticleTagsLink!]
```

以 `tagsLinks` 整體替換文章標籤與連結備註的實際請求與回應：

<!-- capture: ch14-update-tagslinks -->
```text
$ POST /graphql
body:
{"query": "mutation { updateArticle(id: \"01a2079c-7ee6-749b-95b0-b8a92cfca896\", input: { tagsLinks: [{ id: \"01a2079c-7eda-7db8-be61-b1683556f728\", note: \"editor pick\" }] }) { id tagsLinks { node { name } junction { note } } } }"}
{"data":{"updateArticle":{"id":"01a2079c-7ee6-749b-95b0-b8a92cfca896","tagsLinks":[{"node":{"name":"release"},"junction":{"note":"editor pick"}}]}}}
HTTP_STATUS:200
```

`tagsLinks` 會整組替換標籤連結：未列在陣列中的 `howto` 連結會被移除。若同時送出 `tags: ["<howto 的 id>"]` 與 `tagsLinks: null`，以 `tagsLinks: null` 為準——連結維持不變，`tags` 內容不會套用。

## 翻譯寫入

具翻譯 sidecar 的集合於建立與更新輸入中提供 `translations: [<X>TranslationInput!]`（每筆為 `{ locale: String!, fields: <X>TranslationFieldsInput }`），鏡射讀取端的陣列結構。可翻譯自有欄位不會直接出現在輸入根層，只能透過此清單異動：

- **建立**：須包含預設語系的翻譯；同一 locale 重複出現回傳 `BAD_USER_INPUT`。
- **更新與刪除語系**：先修剪未送出的鍵再逐欄位合併已存翻譯列——有送則更新、省略保留原值、明確送 `null` 清空欄位；整筆給 `fields: null` 則刪除該語系翻譯（預設語言不可刪除，無已存列則略過；漏掉 `fields` 鍵會被拒，見[第 7 章](07-i18n.md)）。
- **必填錯誤與還原**：缺必填翻譯時回傳 `extensions.code: "BAD_USER_INPUT"` 與 `extensions.details`（`{ field, message, locale }` 清單）。`revert{X}` 會移除快照中不存在的語系，與 REST 一致。

## 版本紀錄

啟用 `Revisions = true` 的集合額外產生三個欄位：

- `{collection}Revisions(id: ID!): [Revision!]!`：由新到舊列出版本 metadata（`snapshot` 固定為 `null`）。
- `{collection}Revision(id: ID!, revisionNumber: Int!): Revision`：回傳單筆版本與結構化 `snapshot`。
- `revert{X}(id: ID!, revisionNumber: Int!, version: Long): X`：套用快照並回傳還原後的項目。

共用 `Revision` 型別含 `{ revisionNumber, operation, createdAt, createdBy, sourceRevisionNumber, snapshot }`，其中 `sourceRevisionNumber` 僅在還原產生的紀錄上有值。

## 錯誤格式 {#錯誤形狀}

在 GraphQL 中，判讀錯誤種類的關鍵是**回應是否帶有 `data` 鍵以及 `extensions.code`**，而非 HTTP 狀態碼。每一則錯誤皆附帶 `extensions.traceId`（與 REST 錯誤格式共用同一個 32 字元請求 ID，見[第 12 章](12-rest-conventions.md)；下方範例省略）。

### 1. Resolver 與共用驗證器錯誤（帶 `data`、HTTP `200`）

匿名用戶端查詢無權讀取的集合時，HTTP 狀態碼依然是 `200`，錯誤位於 `errors` 陣列中：

<!-- capture: ch14-anon-users -->
```text
$ POST /graphql (no cookie)
body:
{"query":"{ users { total } }"}
HTTP/1.1 200 OK
Content-Type: application/graphql-response+json; charset=utf-8
Date: Mon, 23 Nov 2026 08:53:47 GMT
Server: Kestrel
Vary: Accept
X-Content-Type-Options: nosniff

{"errors":[{"message":"Read not permitted.","path":["users"],"extensions":{"code":"UNAUTHORIZED"}}],"data":null}
HTTP_STATUS:200
```

- GraphQL 錯誤過濾器使用與 REST 相同的代碼對照表（見[第 12 章](12-rest-conventions.md#錯誤代碼)），未知例外與搜尋提供者錯誤皆遮罩為固定訊息並於伺服器端完整記錄。`SEARCH_UNAVAILABLE` 同樣以 `200` 附帶代碼回傳。
- **唯一例外是 `DATABASE_UNAVAILABLE`**：只要 `errors` 包含此代碼，回應會改以 HTTP `503` 並附帶 `Retry-After` 標頭送出（即使其他根欄位成功解析而 `data` 內有值）。
- 共用驗證器對 `sort`、關聯路徑與深度的錯誤一律標為 `BAD_USER_INPUT`（`200`）；若 `sort` 或 `filter` 路徑經過無權讀取的關聯則回 `FORBIDDEN`（`200`）；而在 selection set 中直接選取無權讀取的關聯欄位不會報錯，僅該欄位回傳 `null`。

### 2. 文件驗證與前置錯誤（無 `data` 鍵）

在任何 resolver 執行前即失敗的文件（例如查詢不存在的欄位、超過執行深度上限、語法剖析失敗 `HC0011`、超過成本上限 `HC0047`）回應**不含 `data` 鍵**；HTTP 狀態碼隨 `Accept` 標頭變化——未帶 `Accept`、`*/*` 或 `application/graphql-response+json` 時回 `400`，帶 `Accept: application/json` 時回 `200`：

<!-- capture: ch14-bogus-field-400 -->
```text
$ POST /graphql
body:
{"query": "query { bogusThing { id } }"}
HTTP/1.1 400 Bad Request
Content-Type: application/graphql-response+json; charset=utf-8
Date: Mon, 23 Nov 2026 08:53:47 GMT
Server: Kestrel
Vary: Accept
X-Content-Type-Options: nosniff

{"errors":[{"message":"The field `bogusThing` does not exist on the type `Query`.","locations":[{"line":1,"column":9}],"extensions":{"type":"Query","field":"bogusThing","responseName":"bogusThing","specifiedBy":"https://spec.graphql.org/September2025/#sec-Field-Selections"}}]}
HTTP_STATUS:400
```

在型別化 `filter` 中寫入 schema 不存在的欄位屬於此類（無 `extensions.code`）；在需要數字的位置傳入非數字（字面值或變數）亦不含 `data` 鍵、狀態隨 `Accept` 變化，但附帶 `extensions.code: "BAD_USER_INPUT"`。

### 錯誤情境總覽

| 請求情境 | HTTP 狀態 | `data` 鍵 | `extensions.code` |
|---|---|---|---|
| Resolver 或共用驗證器拒絕 | `200` | 有 | 第 12 章代碼 |
| 資料庫暫時無法處理 | `503` | Resolver 觸發時有 | `DATABASE_UNAVAILABLE` |
| 文件在 resolver 執行前失敗 | `400`（`application/json` 為 `200`） | 無 | 無，或伺服器代碼 |
| 數字欄位收到非數字值 | `400`（`application/json` 為 `200`） | 無 | `BAD_USER_INPUT` |
| Body／查詢字串非 GraphQL 請求 | `400` | 無 | `BAD_USER_INPUT` |
| JSON body 超過大小上限 | `413` | 無 | `PAYLOAD_TOO_LARGE` |
| 伺服器讀取 body 中斷／逾時 | `408` 或 `400` | 無 | `BAD_USER_INPUT` |
| `multipart/form-data` 請求 | `415` | 無 | `BAD_USER_INPUT` |
| 無 GraphQL 處理器承接的請求 | `404` | 無 | `NOT_FOUND` |
| 進入 GraphQL 前即遭中介層攔截 | 與 REST 相同 | 無 | 與 REST 相同 |

::: details 進階細節：HTTP 層與格式錯誤的完整訊息規則
- **無效 POST JSON 請求**：不論未帶 `Accept`、`*/*` 或 `application/json` 皆回 `400`、`BAD_USER_INPUT`、無 `data` 鍵（不寫 error 日誌）。例如非 JSON 回 `Invalid JSON document.`、缺 `query` 回 `Request must contain either a query or a document id.`、型別錯誤回 `Invalid 'query' value. Expected string or null, but got Number.`。
- **無效 GET `variables`／`extensions`**：所有 `Accept`（含 `application/graphql-response+json`）皆回 `400`、`BAD_USER_INPUT`、無 `data` 鍵（不寫 error 日誌）。`variables` 接受 JSON 物件、`null` 或元素為物件／`null` 的陣列；`extensions` 接受 JSON 物件。非 JSON 或巢狀超 64 層回 `Invalid 'variables' value. Expected object, array, or null, but got invalid JSON.`；型別錯誤指出實際型別如 `but got String.`；重複參數以逗號相接。
- **Body 超限與讀取失敗**：超過 `Api:MaxJsonBodyBytes`（無論宣告長度或串流）回 `413`、`PAYLOAD_TOO_LARGE`、`Request body is too large.`（不帶上限）。客戶端逾時（`408`）或 chunk 損毀（`400`）回 `BAD_USER_INPUT`、`The request body could not be read.`（記一筆 Warning）。其他讀取異常回 `500`、`INTERNAL_SERVER_ERROR`（遮罩訊息並記 error 日誌）。
- **不支援的內容與路由**：`multipart/form-data` 在讀取 body 前直接回 `415`、`BAD_USER_INPUT`、`GraphQL does not accept multipart requests; upload a file through POST /api/files.`（見[第 15 章](15-files-and-media.md)）。無處理器承接的請求（如 `text/plain` POST、無 `query` 的 GET、或 schema 關閉時的 schema 路由）不分 `Accept` 一律回 `404`、`NOT_FOUND`、`The GraphQL endpoint does not take this request.`（不記高於 Information 的日誌）。
- **前置中介層攔截**：回傳 `Content-Type: application/json`、無 `data` 鍵的 `errors` 陣列，狀態碼／代碼／訊息與 REST 相同——缺 `X-Struo-CSRF` 為 `403 FORBIDDEN`（`Missing required 'X-Struo-CSRF' header.`）；認證儲存故障等內部錯誤為 `500 INTERNAL_SERVER_ERROR`（遮罩並記 error 日誌）。
:::

## 深度與成本上限 {#深度上限}

七道獨立防線各自控管查詢資源消耗：

| 限制項目 | 預設值 | 防護目標 |
|---|---|---|
| 執行深度（`GraphQl:MaxExecutionDepth`） | `12` | 巢狀選擇集過深（introspection 免計） |
| 成本（`GraphQl:MaxFieldCost`／`MaxTypeCost`） | `150` | 別名放大攻擊（同一昂貴欄位掛多別名） |
| 欄位循環（`GraphQl:MaxFieldCycleDepth`） | `3` | 沿 `parent` 等自我／雙向參照無限展開 |
| 關聯深度（`Query:MaxRelationDepth`） | `6` | 跨關聯篩選與展開（與 REST 共用） |
| 排序欄位（`Query:MaxSortFields`） | `5` | 過長排序清單（與 REST 共用） |
| 關聯節點（`Query:MaxDeepRelations`） | `20` | 過寬關聯展開（與 REST 共用） |
| 單關聯列數（`Query:MaxExpandRows`） | `1000` | 單次關聯讀取過多列（與 REST 共用） |

前三項 GraphQL 專屬上限的驗證皆發生於 resolver 執行前（無 `data` 鍵；無 `Accept`、`*/*` 或 `application/graphql-response+json` 回 `400`，`Accept: application/json` 回 `200`）：

- **執行深度**：每選取一層欄位計為 1 層（如 `{ categories { items { name } } }` 為 3 層）。超限回傳 `The GraphQL document has an execution depth of N which exceeds the max allowed execution depth of 12.`，於 `extensions` 附 `detectedExecutionDepth` 與 `allowedExecutionDepth`（無 `extensions.code`）。
- **查詢成本**：超限回傳 `HC0047`、`The maximum allowed field cost was exceeded.`，於 `extensions` 附 `fieldCost` 與 `maxFieldCost`（例如 50 個 `articles { items { id } }` 別名成本為 550，超過預設 150）。
- **欄位循環深度**：限制同一型別上的同一欄位在單一路徑上最多出現次數（預設 3 次），適用自我參照（`parent` 最多 3 層）與雙向來回（如 `Category.articles` 在 `articles → category → articles → category → articles` 出現 3 次合法，第 4 次被拒）。超限回傳 `HC0087`、`Maximum allowed coordinate cycle depth was exceeded.`。若文件同時違反執行深度與循環上限，兩則錯誤會同時回傳；僅違反深度時只回傳深度錯誤。

::: warning 注意：上限設定方式與效能調整
- **僅透過設定檔生效**：`GraphQl:MaxExecutionDepth`、`MaxFieldCost`、`MaxTypeCost` 與 `MaxFieldCycleDepth` 必須寫在設定檔或環境變數（見[第 4 章](04-configuration.md)）；在程式碼中修改 `GraphQlOptions` 不會生效。
- **選擇集同樣計入 `MaxDeepRelations`**：選取的每一個關聯欄位都算作 `deep` 樹的一個節點，因此即使未傳 `deep` 參數，選取大量關聯仍可能觸及 `Query:MaxDeepRelations`。
- **調整成本上限的基準**：預設值 `150` 是依據核心 schema 量測（最重正常查詢成本 33、50 別名攻擊成本 550）所訂。Fork 若新增較複雜的合法查詢，應比照 `GraphQlCostAnalysisTests` 實測自家最重查詢的成本，再將上限調至略高於該值。
:::

## 擴充自訂型別與欄位

Fork 可透過 `Program.cs` 的 `AddStruoCms` 回呼呼叫 `ConfigureGraphQl`，直接操作 HotChocolate 的 `IRequestExecutorBuilder`（在核心 schema 註冊完成後執行）：

```csharp
using HotChocolate.Types;

public sealed record BuildInfo(string Version);

[ExtendObjectType("Query")]
public sealed class BuildInfoQuery
{
    public BuildInfo GetBuildInfo() => new("1.4.2");
}
```

於 `Program.cs` 註冊型別擴充：

```csharp
builder.AddStruoCms(cms => cms.ConfigureGraphQl(graphQl => graphQl
    .AddTypeExtension<BuildInfoQuery>()));
```

完成後即可透過 `/graphql` 查詢 `{ buildInfo { version } }`。自訂型別或根欄位不得與既有集合型別、`Revision` 等共用型別或產生出的根欄位（如 `articles`）撞名，否則啟動會失敗並顯示 `GraphQL name collision` 與衝突名稱。

::: danger 重要安全提醒：自行保護自訂 Mutation 與核心設定覆寫
- **自訂 `Mutation` 欄位預設不檢查登入**：CMS 的登入驗證與 RBAC 權限是掛在自動產生的欄位上，而非 `Mutation` 型別本身。Fork 自行擴充的 mutation 若未明確檢查認證與授權，匿名用戶端將可直接執行（CSRF 屬 HTTP 中介層，仍會生效）。
- **Builder 設定會覆蓋核心預設值**：因 `ConfigureGraphQl` 在核心設定之後執行，若在 builder 上更動 introspection、成本、深度規則或 DI 範圍，將會取代核心原本的設定。
:::

要求已登入用戶端的自訂 mutation 範例如下：

```csharp
[ExtendObjectType("Mutation")]
public sealed class BuildInfoMutation
{
    public string RefreshBuildInfo([Service] IHttpContextAccessor accessor) =>
        accessor.HttpContext?.User.Identity?.IsAuthenticated == true
            ? "refreshed"
            : throw new GraphQLException("Sign in to run this mutation.");
}
```

## 接下來

檔案上傳、下載與影像轉檔功能統一由 REST 端點提供，詳見[第 15 章：檔案與媒體](15-files-and-media.md)。
