# 5. 定義集合

在 StruoCMS 中新增一種內容型別，只需在你的內容專案裡撰寫一個符合規範的 C# 類別，再搭配建立資料表的 migration。不需要修改任何框架程式碼，這個類別就能同時對應到資料庫資料表、REST 與 GraphQL API 端點，以及管理後台的表單。

API 主機本身不會依類別自動建表，而是由 `make:migration` 從類別產生 migration，再由 `migrate` 套用至資料庫。

## 最小集合

集合（Collection）是標註 `[CmsCollection]`（位於 `Struo.Domain.Metadata.Attributes`）的 C# 類別，每個類別只能標註一次。一個最小可編譯的集合需要三個要素：

1. 類別上的 `[SugarTable]`。
2. 唯一一個標註 `[SugarColumn(IsPrimaryKey = true)]` 的主鍵屬性。
3. 至少一個標註 `[CmsField]` 的公開實例屬性。

建議繼承 `AuditableEntity`，但並非強制要求——框架內建的 `Language` 是直接實作 `IAuditable` 並搭配 `long` 自增主鍵，而部落格範例的 `ArticleTag` 則沒有任何基底類別。

以下範例 `Announcement` 放在一個名為 `Acme.Content` 的內容專案中（專案名稱可自訂，所需專案參照見〈內容專案的位置與載入方式〉），並示範了幾項常用設定：

```csharp
using SqlSugar;
using Struo.Domain.Auditing;
using Struo.Domain.Metadata.Attributes;
using Struo.Domain.Metadata.Enums;

namespace Acme.Content;

[SugarTable("announcements")]
[CmsCollection("Announcement", Icon = "megaphone", Group = "Content", DefaultDisplayField = nameof(Title))]
public sealed class Announcement : AuditableEntity
{
    [SugarColumn(IsPrimaryKey = true)]
    public override Guid Id { get; set; }

    [CmsField(Label = "Title", Interface = FieldInterface.Text, Required = true, Searchable = true, Sort = 1)]
    public string Title { get; set; } = string.Empty;

    [CmsField(Label = "Body", Interface = FieldInterface.Textarea, Sort = 2)]
    public string Body { get; set; } = string.Empty;

    [CmsField(Label = "Priority", Interface = FieldInterface.Select, Sort = 3)]
    [CmsOptions("low:Low", "medium:Medium", "high:High")]
    public string Priority { get; set; } = "medium";

    [CmsField(Label = "Published At", Interface = FieldInterface.DateTime, Sort = 4)]
    public DateTime? PublishedAt { get; set; }
}
```

替它產生並套用 migration（見〈建立資料表〉）並重新啟動 API 後，這個類別就會成為：

- 一張 `announcements` 資料表
- 管理後台側欄 `Content` 分組下的「Announcement」項目
- 一組完整的 REST 與 GraphQL 端點
- 一張包含四個輸入欄位的後台表單

新宣告的集合尚未設定任何 RBAC 授權，因此一開始只有 super-admin 能存取。

::: warning 注意
在 `Development` 環境下，若集合已經宣告但尚未建立對應的資料表，啟動時的資料庫結構檢查會回報缺表並中止啟動。
:::

### 主鍵、稽核欄位與命名慣例

- **主鍵宣告**：`AuditableEntity` 將 `Id` 宣告為 `abstract`，未覆寫會導致編譯錯誤。覆寫時務必加上 `[SugarColumn(IsPrimaryKey = true)]`，否則 SqlSugar 無法辨識主鍵。每個集合必須**恰好有一個**標記為主鍵的屬性；缺少或超過一個，啟動時會中止並拋出 `MetadataException`，錯誤訊息會指出該類別。建立新項目時，框架會自動指派 version 7 GUID 作為主鍵，無需手動產生。
- **系統稽核欄位**：`AuditableEntity` 內建 `CreatedAt`、`CreatedBy`、`UpdatedAt`、`UpdatedBy` 四個屬性，皆無需標註 `[CmsField]`，掃描器會自動將它們轉為唯讀系統欄位。
- **樂觀鎖定版本號**：`AuditableEntity` 另外提供 `Version` 屬性用於樂觀鎖定（無需標註 `[CmsField]`）。只有在集合繼承 `AuditableEntity` 時，項目回應才會帶有 `version` 欄位；像 `Language` 或 `ArticleTag` 這類集合則沒有此欄位。
- **忽略一般屬性**：未標註 `[CmsField]` 且名稱不屬於上述四個稽核欄位的屬性，掃描器會直接略過，你可以在同一個 entity 上自由宣告內部使用的一般屬性。
- **資料表與欄位命名**：基底資料表名稱統一採用小寫、複數、snake_case，透過 `[SugarTable]` 明確指定。`Database:TablePrefix`（見[第 4 章：設定參考](04-configuration.md)）僅套用於框架內建資料表，不會加在你自訂的集合上。欄位名稱則依 SqlSugar 規則，由 CLR 屬性名稱轉為小寫。
- **可為 null 推斷**：宣告為可為 null 的屬性（如 `DateTime?`、`Guid?`、`int?`、`string?`）會自動對應到可為 null 的資料表欄位，`make:migration` 與 `migrate:check` 都會據此處理，不需要額外加上 `[SugarColumn(IsNullable = true)]`。若要建立 `NOT NULL` 欄位，直接宣告為不可為 null 的型別即可（屬性與 `IsNullable` 衝突規則見[第 6 章〈啟動時被擋的宣告〉](06-field-types.md#啟動時被擋的宣告)）。

### 屬性宣告的啟動檢查

`[CmsField]` 只能標註在 `public` 的實例屬性上；標註在非公開或 `static` 屬性上時，啟動會中止並於錯誤訊息中指出該屬性。以下五種宣告同樣會在啟動時遭到拒絕：

| 錯誤宣告 | 修正方式 |
|---|---|
| 覆寫或以 `new` 隱藏帶 `[CmsField]` 的屬性卻未重標 | 在新屬性上重複標註 `[CmsField]` |
| 覆寫帶 `[SugarColumn]` 的屬性卻未重標 | 在覆寫屬性上重複標註 `[SugarColumn]` |
| 可寫欄位沒有 `public` setter | 加上 `public` 的 `set`／`init`，或設 `ReadOnly = true` |
| 覆寫或以 `new` 隱藏帶 `[CmsRelation]` 的屬性卻未重標 | 連同 `[Navigate]`、`[SugarColumn]` 一併重複標註 |
| 翻譯類別的欄位標註 `ReadOnly = true` | 移除 `ReadOnly`，或將屬性移至父層 entity |

`[CmsField]` 與 `[CmsRelation]` 都不具繼承性，ORM 也只讀取屬性自身宣告的 `[SugarColumn]`，因此在覆寫時必須各自重新標註。

`ReadOnly = true` 適用於由伺服器端計算或設定的值：

- 只有 getter 的計算屬性加上 `ReadOnly = true` 即可成為唯讀欄位。
- 只有 getter 且帶有初始值的屬性，無論資料庫欄位內存為何值，讀出時一律回傳該初始值。
- 在集合類別中，非公開 setter 若搭配 `[JsonInclude]` 仍可接收反序列化的值。
- 翻譯類別（sidecar）的所有欄位都必須具備 setter，且不可設為 `ReadOnly`，因為 `translations` 的 payload 會寫入該類別的每一個欄位。Repeater 子型別的欄位規則請參閱[第 6 章](06-field-types.md)。

::: details 進階細節：GraphQL 輸入型別的可寫欄位要求
GraphQL 會為集合產生三種輸入型別，每一種都必須至少包含一個「可寫項目」，否則主機啟動時會中止並拋出錯誤，指出受影響的對象、不計入的欄位與修正方式。

此處「可寫欄位」指未設 `Hidden = true`、未設 `ReadOnly = true`，且介面不是 `Hidden`、`Divider` 或 `Password` 的欄位：

| 輸入型別 | 列入計算的欄位 | 列入計算的關聯 | 啟動錯誤前綴 |
|---|---|---|---|
| 集合建立輸入 | 不可翻譯的可寫欄位 | 可寫多對一外鍵、多對多關聯 | `Collection '<name>' has nothing GraphQL can write ...` |
| 翻譯輸入（有翻譯 sidecar） | 可翻譯的可寫欄位 | 無 | `Collection '<name>' has a translation sidecar, ...` |
| `Repeater` 項目輸入 | 可寫子欄位（即使自身為 `Hidden`） | 無 | `Repeater '<collection>.<field>' has no sub-field ...` |
:::

## `[CmsCollection]` 選項

`[CmsCollection]` 提供以下可設定成員：

| 成員 | 型別 | 預設值 | 說明 |
|---|---|---|---|
| `Label` | `string` | 建構子參數 | 側欄與頁面顯示標題 |
| `Icon` | `string?` | `null` | 側欄圖示名稱（見下文） |
| `Group` | `string?` | `null` | 側欄導覽分組名稱 |
| `Name` | `string?` | 類別名稱 camelCase | 集合識別名稱（見下文） |
| `DefaultDisplayField` | `string?` | `null` | 項目預設顯示標題欄位 |
| `AdminOnly` | `bool` | `false` | 一般 CRUD 寫入一律需 super-admin |
| `Hidden` | `bool` | `false` | 僅從後台側欄移除；REST、GraphQL、權限與 schema 不受影響 |
| `Creatable` | `bool` | `true` | `false` 時通用項目 API 拒絕建立 |
| `Revisions` | `bool` | `false` | 啟用版本紀錄 |

### 重點選項說明

- **`Name`**：
  - 代表集合的唯一識別名稱，同時用作 REST 路由片段、GraphQL 型別名稱，以及寫入 RBAC 權限紀錄與版本紀錄的識別值。未明確設定時採用類別名稱的 camelCase 形式，日後重新命名 C# 類別會讓既有權限與歷史紀錄失去對應。
  - 必須符合 `^[a-z][A-Za-z0-9]*$` 且在所有集合（含框架內建集合）之間唯一，衍生出的 GraphQL 名稱也不可與其他集合或內建型別衝突（見[第 14 章：GraphQL](14-graphql.md)），否則啟動時拋出 `MetadataException`。
  - `Name` 不會改變翻譯 sidecar 的外鍵命名慣例：sidecar 的外鍵屬性仍須命名為 `{類別名稱}Id`，重新命名類別時須一併修改。
- **`DefaultDisplayField`**：必須對應集合中的某個實際欄位（以 camelCase 名稱比對）；若找不到對應欄位，啟動時會拋出 `MetadataException`。
- **`AdminOnly`**：設為 `true` 時，無論該集合的 RBAC 權限如何設定，所有透過通用 CRUD API 進行的寫入操作都強制要求 super-admin；讀取操作則維持一般 RBAC 規則。
- **`Creatable`**：設為 `false` 適用於資料列由專屬流程產生的集合（例如核心的 `file` 由上傳流程建立，`user` 亦設為 `false`）。此時 `POST /api/items/{collection}` 會在檢視 body 前直接回傳 `400 BAD_USER_INPUT`，GraphQL 的 `create` mutation 會回傳 `200` 並附帶 `BAD_USER_INPUT` 錯誤，`/api/schema` 則回報 `creatable: false` 讓管理後台隱藏「新增」按鈕。讀取、更新與刪除均不受影響。
- **軟刪除與版本紀錄**：兩者為各自獨立的機制——軟刪除透過讓集合實作 `ISoftDeletable` 啟用，版本紀錄則透過在 `[CmsCollection]` 設定 `Revisions = true` 啟用。

::: tip 提示
建議在集合正式寫入資料之前，就先為每一個自訂集合明確指定 `Name`，避免未來重構類別名稱時影響既有資料關聯與權限紀錄。
:::

### 側欄圖示怎麼填

`Icon` 的值會用來查詢前端對照表 `frontend/src/lib/icons.ts` 中的 `ICON_MAP`。目前內建可用的鍵包含 `article`、`tag`、`folder`、`megaphone`、`image`、`file`、`user`、`table` 等。

若未填寫或填寫了對照表中不存在的名稱，側欄會自動退回使用通用的檔案圖示，不會造成畫面錯誤。若需使用表外圖示，請先在 `ICON_MAP` 註冊新的鍵（屬於管理後台 SPA 客製化範疇）。

## `[CmsField]` 選項

`[CmsField]` 的所有設定皆以具名參數撰寫：

| 成員 | 型別 | 預設值 | 說明 |
|---|---|---|---|
| `Label` | `string?` | `null` | 欄位標籤，未設時用 PascalCase 屬性名 |
| `Interface` | `FieldInterface` | `Text` | 決定欄位型別、GraphQL 型別與編輯器 |
| `Required` | `bool` | `false` | 必填驗證（見下文） |
| `Searchable` | `bool` | `false` | 加入全文搜尋白名單 |
| `Sortable` | `bool` | `false` | 後台清單表頭可點擊排序 |
| `Sort` | `int` | `0` | 表單與清單中的欄位順序 |
| `ReadOnly` | `bool` | `false` | 唯讀保護，並停用後台輸入框 |
| `Hidden` | `bool` | `false` | 從 schema／API 隱藏，不限制寫入 |
| `HelpText` | `string?` | `null` | 後台表單輸入框下方的說明文字 |
| `Translatable` | `bool` | `false` | 併入翻譯 sidecar |
| `Group` | `string?` | `null` | 所屬的 `[CmsFieldGroup]` 名稱 |
| `MaxLength` | `int` | `0`（未設定） | 輸入長度上限（UTF-16 code unit 計） |

使用時請留意以下幾點行為：

- **`Interface` 不做型別推斷**：在 `int` 屬性上標註 `[CmsField]` 卻未指定 `Interface` 時，它仍是預設的 `Text` 欄位，不會自動推斷為 `Number`。
- **對外鍵名與預設標籤**：欄位在 API 中的鍵名是 CLR 屬性名稱的 camelCase 形式；未設定 `Label` 時，會原樣退回使用 PascalCase 屬性名稱，不會自動插入空格或調整大小寫。
- **`Sort` 排序規則**：欄位在後台表單與清單中依 `Sort` 由小到大排列，同值時依類別內的宣告順序。四個系統稽核欄位固定排在 `Sort = 1000`，只有設定大於 `1000` 的欄位才會排在它們之後。
- **`MaxLength` 上限檢查**：屬於 CMS 層的輸入長度上限，不可大於屬性宣告的資料庫欄位寬度，否則啟動失敗；預設寬度與詳細規則請參閱[第 6 章](06-field-types.md)。

### 必填檢查與 NOT NULL 欄位

`Required` 的驗證時機依操作而異：

- **建立（Create）**：必須提供該欄位且不可為空值。
  - **不可為 null 的值型別**（`int`、`long`、`decimal`、`double`、`float`、`bool`、`DateTime`）：建立時若省略該鍵，且寫入攔截器執行後屬性仍為型別預設值，會回傳 `400 BAD_USER_INPUT`（`Field '{name}' is required.`）。明確送出 `0`、`false` 或日期值都是合法的；屬性有非預設初始值，或由寫入攔截器填入非預設值，也能通過檢查。
  - **不可為 null 的 `Guid`**：`Guid.Empty` 同樣視為缺漏（且此型別無法傳入 `null`）。
- **更新（Update）**：驗證的是**合併後的實體**而非請求 body 本身。省略的鍵會沿用資料庫既有值並通過檢查（不套用上述值型別省略規則）；明確傳入 `null` 或空白字串（含純空白）才會失敗。
- **伺服器擁有的欄位**（`ReadOnly = true` 或系統欄位）：不受上述省略預設值規則限制，維持預設值即可照常儲存；用戶端送出的值會直接被忽略。

即使欄位未設 `Required`，只要它是可寫欄位（系統欄位與唯讀欄位除外）且對應的資料庫欄位為 `NOT NULL`，就無法存入 `null`：

- **字串或結構化欄位**：建立時傳入 `null` 或省略無初始值的欄位、更新時傳入 `null`，或還原含有 `null` 的快照，都會回傳 `400 BAD_USER_INPUT`（`Field '{name}' is required.`）。與 `Required` 的差異在於，非必填的 `NOT NULL` 字串欄位仍允許存入純空白字串。
- **不可為 null 的值型別**：明確傳入 `null` 或 `""` 會回傳 `400 BAD_USER_INPUT`（`Field '{name}' has an invalid value.`）。

資料庫欄位是否可為 null 由屬性宣告決定：`Nullable<T>`、`string?` 或 `[SugarColumn(IsNullable = true)]` 為可為 null（`make:migration` 亦依此產生 `.Nullable()`），其餘為 `NOT NULL`。對 `Nullable<T>` 或 `string?` 標註 `[SugarColumn(IsNullable = false)]` 會在啟動時被拒（其他衝突宣告見[第 6 章〈啟動時被擋的宣告〉](06-field-types.md#啟動時被擋的宣告)）。

以下為未設定 `Required` 的欄位在各種請求下的行為：

| 屬性宣告 | 請求內容 | 結果 |
|---|---|---|
| `string`（無初始值） | 建立時省略，或傳入 `null` | `400` |
| `string`（無初始值） | 更新時傳入 `null` | `400` |
| `string = ""` | 建立時省略 | `201`，存 `""` |
| `string = ""` | 傳入 `null` | `400` |
| `string?` | 省略，或傳入 `null` | 存 `null` |
| `string` 搭配 `IsNullable = true` | 省略，或傳入 `null` | 存 `null` |
| 結構化型別（如 `List<string>`，無初始值） | 建立時省略，或傳入 `null` | `400` |
| 結構化型別（如 `List<string>`，無初始值） | 更新時傳入 `null` | `400` |
| 任何型別 | 更新時省略 | 沿用既有值 |

### `Searchable`、`Sortable` 與非持久化屬性（`IsIgnore`）

- **`Searchable` 限制**：
  - `Hidden = true` 的欄位不會參與搜尋，因此同時標註 `Searchable = true` 與 `Hidden = true` 會在啟動時拋出 `MetadataException`（需移除其中一項）。相對地，使用 `FieldInterface.Hidden` 介面但未設 `Hidden = true` 的欄位仍可加入搜尋白名單。
  - 搜尋僅比對文字，因此 `Searchable = true` 只能用於 `string` 屬性，或實際儲存 JSON 文字的結構化欄位——即多值介面（`MultiSelect`、`CheckboxGroup`、`Tags`、`KeyValue`、`Files`、`Repeater`）上的屬性，或 `FieldInterface.Hidden` 上的結構化型別屬性（定義見[第 6 章](06-field-types.md#屬性怎麼決定欄位)）。用於其他型別會在啟動時拋出 `MetadataException`，需移除 `Searchable` 或改為 `string`。
  - `Repeater` 子欄位沒有獨立的資料庫欄位，也不支援搜尋，標註 `Searchable` 同樣會在啟動時被拒絕。
- **`Sortable` 作用範圍**：`Sortable` 僅控制管理後台清單的表頭能否點擊排序；查詢語法（Query DSL）的 `sort` 參數不看此旗標，任何已知的資料庫欄位皆可排序。
- **`[SugarColumn(IsIgnore = true)]` 屬性**：沒有對應的資料庫欄位，行為如下：
  - **查詢與 GraphQL**：可透過 `fields=` 選取，但不能用於篩選、排序、facet、彙總、全文搜尋，也不能作為關聯路徑的最後一段，且不會出現在 GraphQL 篩選輸入型別中。
  - **啟動檢查**：同時設定 `Searchable = true` 或 `Sortable = true` 會在啟動時拋出 `MetadataException`（需移除該旗標或移除 `IsIgnore`）。
  - **讀寫行為**：寫入請求包含此欄位仍會成功，但值不會存入資料庫；回應與後續讀取一律回傳屬性本身的計算或預設值。

### 名稱限制

欄位與關聯名稱不可使用以下五個查詢語法保留詞（無論是否帶有前導底線，如 `and` 與 `_and` 皆禁用，不分大小寫）：

- `and`
- `or`
- `some`
- `none`
- `junction`

使用上述保留詞會在啟動時拋出 `MetadataException` 並中止啟動。

此外，欄位與關聯名稱也不可命名為 `id` 或 `version`；若集合帶有翻譯 sidecar，則同時禁用 `translations`。CMS 會自動為每個項目加入這些名稱的欄位，若同一個 GraphQL 型別內出現重複名稱，啟動時會拋出 `MetadataException` 並指出衝突的兩個宣告（見[第 14 章](14-graphql.md)）。

## 欄位群組與選項清單

### 欄位群組（`[CmsFieldGroup]`）

`[CmsFieldGroup]` 標註在集合類別上，可在同一個類別重複標註多次，每次宣告一個群組。其成員包含 `Name`（建構子參數）、`Label` 與 `Sort`，欄位再透過 `[CmsField(Group = "SameName")]` 加入對應群組。範例中的 `Article` 即宣告了 `Content` 與 `SEO` 兩個群組：主體欄位使用 `Group = "Content"`，繼承自翻譯 sidecar 的三個 SEO 欄位則使用 `Group = "SEO"`。

::: info 說明
群組資訊會回傳給 REST 與 GraphQL 用戶端，但預設的管理後台表單不會依群組分區——它只將非系統欄位分為「共用」與「可翻譯」兩大區塊，各自依 `Sort` 排序，再將可翻譯欄位放入各語言分頁中。
:::

### 選項清單（`[CmsOptions]`）

`CmsOptionsAttribute` 接受 `params string[]`，每個項目格式為 `"value:label"` 或純 `"value"`（未指定標籤時以值本身作為標籤），切分時只認**第一個**冒號。空白的選項值會導致啟動掃描失敗。

`[CmsOptions]` 僅允許標註在以下五種介面上，用於其他介面將在啟動時遭到拒絕：

- `Select`
- `MultiSelect`
- `Radio`
- `CheckboxGroup`
- `Tags`

實務上，前四種介面需要透過選項清單提供可選值（其中 `MultiSelect` 與 `CheckboxGroup` 為強制要求）；`Tags` 則多半保留為自由輸入。例如部落格範例的 `Article.Keywords` 是未設選項清單的 `Tags`，而 `Article.Regions` 與 `Article.Audiences` 則皆有宣告選項。

## 內容專案的位置與載入方式

Fork 自己的集合與 migration 有兩種放法，兩者都支援：

- **直接放在主機專案**：將集合類別放在 `src/Struo.Api` 底下的 `Content/`、migration 放在 `Migrations/`。掃描器預設會涵蓋 API 主機專案（`Struo.Api`）與框架組件，不需要任何設定或額外參照。`src/Struo.Api` 內的 `Program.cs`、`Content/` 與 `Migrations/` 屬於 fork，上游範本會讓 `Content/` 與 `Migrations/` 保持空白（由範本儲存庫的 CI 檢查，不在 fork 執行），因此合併上游更新時不會動到這兩個目錄，fork 也可以放心把自己的內容提交進這兩個目錄。
- **獨立為內容類別庫**：若希望將內容模型抽離至獨立的類別庫，則必須同時完成兩項設定（缺一不可，僅將 DLL 放在輸出目錄旁不會被載入）：

1. 在 `Struo.Api` 加入指向該類別庫的 `ProjectReference`。
2. 在設定檔的 `Struo:ContentAssemblies` 陣列中加入該組件名稱。

兩種放法視團隊結構自由選擇。若 `Struo:ContentAssemblies` 列出了無法解析的組件，啟動時會中止並指出該項目名稱（見[第 4 章：設定參考](04-configuration.md)）。

獨立內容專案是一般的 .NET 類別庫，所需相依性如下：

- **僅宣告 entity**：最少需參照 `Struo.Domain`（取得 attribute 與列舉）與 `SqlSugarCore` 套件（使用 `[SugarTable]` 與 `[SugarColumn]`）。
- **同時包含 migration**：需額外參照 `Struo.Infrastructure`，因為自訂 migration 須繼承其中的 `StruoMigration`。

::: info 說明
Metadata 掃描僅在應用程式啟動時執行一次，新增內容專案或類別後必須重啟服務才會生效。任何被掃描的組件只要有型別載入失敗，啟動就會中止，錯誤訊息會列出組件名稱、失敗的型別數量與載入錯誤（見[第 4 章](04-configuration.md#struo-contentassemblies)）。
:::

## 建立資料表

StruoCMS 中的每一張資料表都來自一支 migration。一個集合可能對應多張資料表，包括主集合資料表、翻譯 sidecar 資料表，以及各個多對多關聯的 junction 資料表。請為每一張新表分別執行一次 `make:migration`，並在 `--entity` 指定該表的 entity 型別名稱：

```bash
./struo make:migration CreateAnnouncements --entity Announcement --output src/Acme.Content/Migrations
```

`--output` 指定的目錄必須事先建立（若集合直接放在主機專案 `src/Struo.Api`，則先建立其下的 `Migrations/` 目錄並指定該路徑）。透過 `./struo` 執行時，相對路徑以**下指令時所在的目錄**為基準（改用長寫法 `dotnet run --project src/Struo.Api` 時則以 `src/Struo.Api` 為基準）。產生的 migration 必須位於會被掃描的組件內（`Struo.Api` 本身，或列在 `Struo:ContentAssemblies` 的類別庫）。

接著檢視產生的檔案，可先執行 `migrate:preview` 檢視預計執行的 SQL，確認無誤後再執行 `migrate`：

```bash
./struo migrate
```

::: warning 注意
要修改已經存有資料的資料表，請另外撰寫一支新的 migration，切勿回頭修改已經套用過的 migration。詳細規範與拆步驟寫法請參閱[第 21 章〈撰寫 migration〉](21-schema-and-upgrades.md#撰寫-migration)。
:::

## 新增集合檢查清單

新增一個集合時，可依以下步驟逐項確認：

1. 決定內容類別存放位置：直接放在主機專案 `src/Struo.Api` 的 `Content/`（migration 放 `Migrations/`），或獨立為 `Struo.Api` 參照的類別庫。
2. 在 entity 類別上標註 `[SugarTable]`、`[CmsCollection]`（建議明確設定 `Name`），並宣告唯一一個帶 `[SugarColumn(IsPrimaryKey = true)]` 的主鍵屬性。
3. 為每個要對外公開的屬性標註 `[CmsField]`，並確認各 GraphQL 輸入型別皆至少有一個可寫項目；需要選項的介面加上 `[CmsOptions]`（`MultiSelect` 與 `CheckboxGroup` 為必填）。
4. 視需求實作 `ISoftDeletable`（軟刪除）或設定 `Revisions = true`（版本紀錄）。
5. 若有關聯，加上 `[CmsRelation]` 與 `[Navigate]`（見[第 8 章：關聯](08-relations.md)）。
6. 若直接放在主機專案則不需額外接線；若使用獨立類別庫，加入 `ProjectReference` 並將組件名稱寫入 `Struo:ContentAssemblies`。
7. 為每張新表各執行一次 `make:migration --entity`，檢視產生的檔案後執行 `migrate`。
8. 重新啟動應用程式，讓掃描器載入新集合。
9. 設定 RBAC 權限，否則一開始只有 super-admin 能夠存取。

## 接下來

集合宣告完成後，下一步是為每個欄位挑選合適的介面與資料型別——請繼續閱讀[第 6 章：欄位型別與編輯介面](06-field-types.md)。
