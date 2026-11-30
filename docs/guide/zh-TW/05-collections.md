# 5. 定義集合

想幫 StruoCMS 加一個新的內容型別，這一章示範一個 C# 類別要寫成什麼樣子，才能同時變成資料表、
REST／GraphQL 端點與後台表單。新增集合不會動到任何框架程式碼，只在你自己的內容專案裡加一個類
別，外加建表的 migration：API 不會照類別自己建表，`make:migration` 從類別產生 migration，
`migrate` 套用它們。

## 最小集合

集合是一個掛 `[CmsCollection]`（`Struo.Domain.Metadata.Attributes` 底下）的類別，一個類別只
能掛一次。最小可編譯的集合只需要三樣東西：一個 `[SugarTable]`，一個帶
`[SugarColumn(IsPrimaryKey = true)]` 的屬性，以及至少一個 `[CmsField]`。繼承 `AuditableEntity`
是推薦寫法，不是必要條件——框架自帶的 `Language` 直接實作 `IAuditable`，搭配一個 `long` 自增主
鍵。範例的 `ArticleTag` 完全沒有基底類別。

下面的 `Announcement` 放在一個叫 `Acme.Content` 的內容專案裡，名字取什麼都行（專案要參照什麼
見本章後面）。這個範例比最低要求多了幾樣常用設定。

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

產生並套用它的 migration（見本章後面〈建立資料表〉）、再重啟 API 之後，這個類別就變成一張
`announcements` 資料表、側欄 Content 群組下的一個 Announcement、一組 REST 與 GraphQL 端點，以及
一張有四個輸入的後台表單。剛宣告好的集合還沒有任何 RBAC 授權，所以一開始只有 super-admin 看得
到它。

在 Development，集合宣告了、表卻還沒建的話，啟動時的結構檢查會回報缺表並拒絕啟動。

`AuditableEntity` 把 `Id` 宣告成 `abstract`，忘記覆寫是編譯期錯誤；覆寫上要帶
`[SugarColumn(IsPrimaryKey = true)]`，因為繼承來的 `Id` 上沒有 attribute，SqlSugar 認不出它
是主鍵。一個集合要剛好有一個這樣標記的屬性：一個都沒有，或有兩個以上，主機啟動時就停下並丟出
`MetadataException`，訊息點名類別。`AuditableEntity` 同時供應 `CreatedAt`／`CreatedBy`／
`UpdatedAt`／`UpdatedBy`，四個都不用加 `[CmsField]`——掃描器自動把它們變成系統欄位。

`AuditableEntity` 還有一個樂觀鎖定用的 `Version`，不用加 `[CmsField]`。項目回應裡的 `version`
只有繼承 `AuditableEntity` 的集合才有，`Language`、`ArticleTag` 這類集合沒有。

`[CmsField]` 要掛在 public 的 instance 屬性上；掛在非 public 或 static 的屬性上，啟動就失敗，訊息
點名那個屬性。下面五種宣告也在啟動時失敗，訊息各自說明該怎麼改：

| 宣告 | 該怎麼寫 |
|---|---|
| 覆寫或用 `new` 遮住帶 `[CmsField]` 的屬性，自己沒標 | 在它上面重複標 `[CmsField]` |
| 覆寫帶 `[SugarColumn]` 的屬性，自己沒標 | 在覆寫上重複標 `[SugarColumn]` |
| 可寫的欄位沒有 public 的 setter | 加 public 的 `set` 或 `init`，或標 `ReadOnly = true` |
| 覆寫或用 `new` 遮住帶 `[CmsRelation]` 的屬性，自己沒標 | 連同 `[Navigate]`、`[SugarColumn]` 重複標 |
| 翻譯類別的欄位標 `ReadOnly = true` | 拿掉，或把屬性移到上層 entity |

`[CmsField]`、`[CmsRelation]` 都不會繼承，ORM 也只讀屬性自己的 `[SugarColumn]`，所以覆寫時每個都
要重複。`ReadOnly = true` 是給伺服器自己算出或設定的值用的：只有 getter 的計算屬性標上它就能當唯讀
欄位；只有 getter、帶初始值的屬性，讀出來永遠是那個初始值，不管欄位裡存什麼。集合類別的非 public
setter 帶 `[JsonInclude]` 也收得到值。翻譯類別的欄位一律要有 setter，也不能標 `ReadOnly`：
`translations` 的 payload 會寫入這個類別的每一個欄位。Repeater 子型別的欄位見
[第 6 章](06-field-types.md)。

沒有 `[CmsField]`、也不叫那四個稽核名稱的屬性，掃描器直接略過。可以在同一個
entity 上放你自己要用的一般屬性。新項目的主鍵由框架自己指派，是 version 7 GUID，不用自己產生。
資料表的基底名
統一是小寫、複數、snake_case，由 `[SugarTable]` 明寫；框架自帶的表另外套上 `Database:TablePrefix`
（見[第 4 章：設定參考](04-configuration.md)），你自己的集合不加。欄位名稱則照 SqlSugar 對 CLR
屬性名稱的小寫轉換。

可為 null 的屬性（`DateTime?`、`Guid?`、`int?`、`string?`）會自動對到可為 null 的欄位：
entity 的 metadata 已經記下這件事，`make:migration` 照它寫出 `.Nullable()`，`migrate:check` 也拿
它比對，不需要再加 `[SugarColumn(IsNullable = true)]`。要得到不可為 null 的欄位，就把屬性
宣告成不可為 null：用 `Guid`，不用 `Guid?`；用 `string`，不用 `string?`。`Nullable<T>` 或
`string?` 屬性再加 `[SugarColumn(IsNullable = false)]`，啟動時會被擋下，見
[第 6 章〈啟動時被擋的宣告〉](06-field-types.md#啟動時被擋的宣告)。
`[SugarColumn(IsNullable = true)]` 能讓不可為 null 的 `string` 屬性得到可為 null 的欄位。

GraphQL 有三種輸入型別，各自至少要有一個計入的項目，否則主機啟動時停下，訊息點名對象與不計入的欄位，
並說明怎麼改；寫得進去的欄位，指沒設 `Hidden = true`、沒設 `ReadOnly = true`，介面也不是 `Hidden`、
`Divider`、`Password` 的欄位：

| 輸入型別 | 計入的欄位 | 計入的關聯 | 啟動回報 |
|---|---|---|---|
| 集合的建立輸入 | 不可翻譯的可寫欄位 | 可寫的多對一外鍵、多對多關聯 | `Collection '<name>' has nothing GraphQL can write ...` |
| 翻譯輸入（有翻譯 sidecar） | 可翻譯的可寫欄位 | 無 | `Collection '<name>' has a translation sidecar, ...` |
| `Repeater` 的項目輸入 | 可寫的子欄位，`Repeater` 自己設 `Hidden = true` 也要有 | 無 | `Repeater '<collection>.<field>' has no sub-field ...` |

## `[CmsCollection]` 選項

`[CmsCollection]` 可以設的成員：

| 成員 | 型別 | 預設 | 作用 |
|---|---|---|---|
| `Label` | `string` | 建構子參數 | 側欄與頁面標題 |
| `Icon` | `string?` | `null` | 側欄圖示，名稱見下 |
| `Group` | `string?` | `null` | 側欄導覽分組 |
| `Name` | `string?` | camelCase 類別名稱 | 集合名稱，見下 |
| `DefaultDisplayField` | `string?` | `null` | 項目顯示標題 |
| `AdminOnly` | `bool` | `false` | 一般 CRUD 寫入一律要求 super-admin |
| `Hidden` | `bool` | `false` | 只從後台側欄移除；REST、GraphQL、權限與 schema 不受影響 |
| `Creatable` | `bool` | `true` | `false` 讓通用項目 API 拒絕建立 |
| `Revisions` | `bool` | `false` | 啟用版本紀錄 |

`Name` 是集合的身分：REST 路由片段、GraphQL 名稱，以及存在權限授予、版本紀錄與其他資料列裡的值。
沒設時就是 camelCase 的類別名稱，所以重新命名類別會讓那些資料無聲地失去對應。fork 應該在集合有資料之前，
替自己的每個集合設好 `Name`。名稱必須符合 `^[a-z][A-Za-z0-9]*$`，且在所有集合（含框架內建的）之間不可
重複；不符合就在啟動時丟出 `MetadataException`。GraphQL schema 由它衍生出的名稱，也不能跟其他集合或內建
名稱撞在一起（見[第 14 章：GraphQL](14-graphql.md)），那同樣會讓啟動中止。`Name` 不影響翻譯 sidecar
的慣例：sidecar 的外鍵屬性仍叫 `{類別名稱}Id`，所以重新命名類別時要一起改。

`DefaultDisplayField` 名稱要對得上某個欄位，比對時看 camelCase 之後的名字，對不上就在啟動時
丟出 `MetadataException`。

`AdminOnly = true` 只管一般 CRUD 的寫入，不論該集合的 RBAC 授予了什麼都要求 super-admin；讀取
仍照一般 RBAC 走。

`Creatable = false` 給列是由自己專屬流程產生的集合，就像 `file` 的列來自上傳。`POST
api/items/{collection}` 會在檢視 body 之前就回 `400` `BAD_USER_INPUT`，GraphQL 的 `create`
mutation 回 `200` 配 `BAD_USER_INPUT` 錯誤，`/api/schema` 回報 `creatable: false`，後台據此隱藏
「新增」按鈕。讀取、更新與刪除不受影響。核心的 `file` 與 `user` 集合就設了它。

軟刪除和版本紀錄是兩個各自獨立的開關：軟刪除讓集合實作 `ISoftDeletable`，版本紀錄在
`[CmsCollection]` 上設 `Revisions = true`。

### 側欄圖示怎麼填

`Icon` 的值會拿去查前端固定對照表 `frontend/src/lib/icons.ts` 裡的 `ICON_MAP`；能用的名稱
就是這張表目前有的鍵，例如 `article`、`tag`、`folder`、`megaphone`、`image`、`file`、
`user`、`table`。

查不到的名稱、或整個沒填，畫面一律退回通用的檔案圖示，側欄不會因此壞掉。想用表裡沒有的圖
示，得先在 `ICON_MAP` 加一個新的鍵——這是後台要改的地方，屬於管理後台 SPA 客製化的範圍。

## `[CmsField]` 選項

`[CmsField]` 的每個設定都用具名參數寫：

| 成員 | 型別 | 預設 | 作用 |
|---|---|---|---|
| `Label` | `string?` | `null` | 欄位標籤，未設定時用 PascalCase 屬性名 |
| `Interface` | `FieldInterface` | `Text` | 決定欄位型別、GraphQL 型別、後台編輯器 |
| `Required` | `bool` | `false` | 必填檢查（見下文） |
| `Searchable` | `bool` | `false` | 加入全文搜尋白名單 |
| `Sortable` | `bool` | `false` | 後台清單表頭可點排序 |
| `Sort` | `int` | `0` | 表單與清單裡的欄位順序 |
| `ReadOnly` | `bool` | `false` | 唯讀保護，並停用後台輸入 |
| `Hidden` | `bool` | `false` | 從 schema／API 隱藏，寫入不受影響 |
| `HelpText` | `string?` | `null` | 後台表單輸入下方的說明文字 |
| `Translatable` | `bool` | `false` | 併入翻譯 sidecar |
| `Group` | `string?` | `null` | 所屬的 `[CmsFieldGroup]` |
| `MaxLength` | `int` | `0`（未設定） | 輸入長度上限（以 UTF-16 code unit 計） |

- `Interface` 沒有任何依 CLR 型別推斷的邏輯——一個 `int` 上掛 `[CmsField]` 卻不寫
  `Interface`，就是一個 `Text` 欄位，不是 `Number`。
- `Sort` 決定它在後台表單與清單欄位裡的順序——依 `Sort` 由小到大排，同值再依宣告順序排，四
  個稽核欄位固定排在 `Sort = 1000`，宣告了更大 `Sort` 值的欄位才會排在它們後面。
- `MaxLength` 是 CMS 層的輸入長度上限，不能大於屬性宣告的欄位寬度，否則啟動失敗；預設值與細節見
  [第 6 章](06-field-types.md)。

`Required` 在更新時驗證的是合併後的 entity，不是請求 body：省略某個欄位會沿用資料庫既有值並
通過檢查，明確傳入 `null` 或空白字串（含只有空格）才會失敗；建立時則一定要帶這個欄位。對一個
不可為 null 的 `Guid` 欄位，`Guid.Empty` 也算缺漏，而且這種欄位本來就傳不了 `null`。

可寫入的欄位（唯讀欄位與系統欄位不檢查），資料庫欄位不可為 null 時就存不進 null：建立時帶
`null` 或省略沒有初始值的欄位，更新時帶 `null`，都回 `400` `BAD_USER_INPUT`，訊息與 `Required`
的相同：`Field '{name}' is required.` 還原一份帶 null 的快照也是這樣。資料庫欄位可不可為 null
看屬性宣告（見[第 6 章〈啟動時被擋的宣告〉](06-field-types.md#啟動時被擋的宣告)）：型別是
`Nullable<T>`、宣告成 `string?`，或掛了
`[SugarColumn(IsNullable = true)]`，欄位就可為 null，其餘都不可。和 `Required` 不同的是，只有空白的
字串照常存入。下表是沒有設 `Required` 的欄位：

| 宣告 | 請求 | 結果 |
|---|---|---|
| `string`，沒有初始值 | 建立時省略，或帶 `null` | `400` |
| `string`，沒有初始值 | 更新時帶 `null` | `400` |
| `string = ""` | 建立時省略 | `201`，存 `""` |
| `string = ""` | 帶 `null` | `400` |
| `string?` | 省略，或帶 `null` | 存 `null` |
| `string` 加 `[SugarColumn(IsNullable = true)]` | 省略，或帶 `null` | 存 `null` |
| 結構化型別（如 `List<string>`），沒有初始值 | 建立時省略，或帶 `null` | `400` |
| 結構化型別（如 `List<string>`），沒有初始值 | 更新時帶 `null` | `400` |
| 任何型別 | 更新時省略 | 沿用既有值 |

`Hidden = true` 的欄位不會被搜尋，所以掃描拒絕 `Searchable` 加上 `Hidden = true`：主機啟動時就停下並
丟出 `MetadataException`，訊息點名屬性；兩個拿掉一個。放在 `Hidden` 介面上、沒有那個旗標的欄位，和
其他欄位一樣進搜尋白名單。搜尋比對的是文字，所以 `Searchable` 只能用在 `string` 屬性，或欄位存 JSON
文字的結構化欄位：多值介面（`MultiSelect`、`CheckboxGroup`、`Tags`、`KeyValue`、`Files`、
`Repeater`）上的屬性，或 `Hidden` 上結構化型別的屬性
（兩個詞的定義見[第 6 章](06-field-types.md#介面總覽)）。用在其他欄位，主機啟動時就停下並丟出
`MetadataException`，訊息點名屬性；拿掉 `Searchable`，或把屬性改成 `string`。`Repeater` 子欄位沒有
自己的欄位、也不會被搜尋，掃描同樣拒絕在上面設 `Searchable`；把它拿掉。`Sortable` 決定後台清單的
表頭能不能點著排序；查詢語法的 `sort` 不看這個旗標，任何已知欄位都排得動。

屬性帶 `[SugarColumn(IsIgnore = true)]` 的 `[CmsField]` 沒有欄位。`fields=` 選得到它，但不能拿來
篩選、排序、做 facet、彙總、搜尋，也不能當關聯路徑的最後一段；GraphQL 的篩選輸入型別也沒有它。這種
屬性上設 `Searchable = true` 或 `Sortable = true`，主機啟動時就停下並丟出 `MetadataException`，
訊息點名屬性；拿掉旗標，或拿掉 `IsIgnore` 讓屬性有自己的欄位。寫入時帶著這種欄位，請求會成功，
回應裡是送進來的值；這個值不會存下來，之後讀到的是屬性自己的值。

欄位對外的鍵名是 CLR 屬性名稱的 camelCase 形式；退回 PascalCase 屬性名時，不會自動加空格或
改大小寫。

### 名稱限制

欄位和關聯的名稱不能用這五個詞，前面加不加底線都不行（`and` 和 `_and` 都算），比對不分大小
寫——這些字查詢語法自己要用：

- `and`
- `or`
- `some`
- `none`
- `junction`

用到保留詞，啟動時就會被 `MetadataException` 擋下來。

欄位和關聯也不能叫 `id` 或 `version`；有翻譯 sidecar 的集合還不能叫 `translations`。CMS 自己會
在每個項目上加這些名稱的欄位，而同一個 GraphQL 型別裡名稱宣告兩次，啟動時就會被
`MetadataException` 擋下來，訊息點名兩個宣告（見[第 14 章](14-graphql.md)）。

## 欄位群組與選項清單

`[CmsFieldGroup]` 掛在類別上，同一個類別可以掛多次，一次宣告一個群組。成員是 `Name`（建構子
參數）、`Label`、`Sort`。欄位用 `[CmsField(Group = "SameName")]` 加入群組。範例的 `Article`
宣告了 `Content`、`SEO` 兩個群組：自己的欄位用 `Group = "Content"`，翻譯 sidecar 繼承的三個
SEO 欄位用 `Group = "SEO"`。

群組會回傳給 REST 與 GraphQL 呼叫端，但預設的後台表單不照群組分區——它只把非系統欄位分成共
用和可翻譯兩組，各自依 `Sort` 排序，可翻譯的那組放進各語言分頁裡。

`CmsOptionsAttribute` 接受 `params string[]`，每一項是 `"value:label"` 或單純的 `"value"`（標籤退回
用值本身）；切割只看**第一個**冒號。空白的選項值會讓掃描失敗。`[CmsOptions]` 只能
掛在下列五種介面上，掛在別的介面上一樣是啟動失敗：

- `Select`
- `MultiSelect`
- `Radio`
- `CheckboxGroup`
- `Tags`

實務上前四種幾乎都要宣告選項清單，沒有選項就沒有值可選；`Tags` 通常留自由輸入。範例
`Article.Keywords` 是 `Tags`，沒有宣告選項；`Article.Regions`、`Article.Audiences` 都有。

## 內容專案放哪、怎麼被找到

掃描一律涵蓋 API 專案（`Struo.Api`）本身與框架自己的組件，不需要任何設定——內容類別可以直
接寫在 API 專案裡。想放進一個獨立的類別庫也行，API 專案要有指到它的 `ProjectReference`，
而且要把組件名稱列進 `Struo:ContentAssemblies`——兩者缺一不可，單純把 DLL 放在旁邊不會被載
入。放 API 專案裡還是獨立類別庫，選哪一種是你的事。解析不到列出的組件就啟動失敗，訊息會點
名那個項目（見[第 4 章：設定參考](04-configuration.md)）。

內容專案是一個普通的類別庫。只宣告 entity 的話，最低限度只需要參照 `Struo.Domain`（取得
attribute 與列舉）與 `SqlSugarCore` 套件（讓 `[SugarTable]`／`[SugarColumn]` 能用）。這個專案
如果也放自己的 migration，還要參照 `Struo.Infrastructure`，因為 migration 繼承它的
`StruoMigration`；範例專案就是這樣。

掃描只在啟動時跑一次，加了新的內容專案要重啟才會生效；就算某個組件裡有型別載入失敗，掃描也
只是拿到成功載入的那些型別，不會整個中止。

## 建立資料表

每一張表都來自一支 migration。一個集合可能需要好幾張表：集合自己的表、它的翻譯 sidecar，以及
它宣告的每一張多對多 junction 表。每一張各跑一次 `make:migration`，`--entity` 接那張表的
entity 型別名稱：

```bash
dotnet run --project src/Struo.Api -- make:migration CreateAnnouncements --entity Announcement --output <目錄>
```

`--output` 的目錄要先建好，相對路徑從 `src/Struo.Api` 算起。Migration 要放在會被掃描的組件
裡：API 專案本身，或列在 `Struo:ContentAssemblies` 的類別庫。

檢查產生出來的檔案，用 `migrate:preview` 看要執行的 SQL，再跑 `migrate`：

```bash
dotnet run --project src/Struo.Api -- migrate
```

要改一張已經有資料的表，另外寫一支新的 migration，不要回頭改已經套用過的那支。規則與拆步驟的
寫法見[第 21 章〈撰寫 migration〉](21-schema-and-upgrades.md#撰寫-migration)。

## 檢查清單

新增一個集合，依序做這些事：

1. 決定內容類別放哪：直接放進 API 專案，或放進 API 專案參照的類別庫。
2. 在 entity 上掛 `[SugarTable]`、`[CmsCollection]`，並有一個掛了
   `[SugarColumn(IsPrimaryKey = true)]` 的主鍵。
3. 幫每個要曝露的屬性加 `[CmsField]`，並讓 GraphQL 的輸入型別都有計入的項目（見〈最小集合〉的表）；
   需要選項清單的介面加上 `[CmsOptions]`，`MultiSelect` 與 `CheckboxGroup` 一定要有。
4. 需要的話實作 `ISoftDeletable`，或設 `Revisions = true`。
5. 有關聯的話加 `[CmsRelation]` 和 `[Navigate]`（見[第 8 章：關聯](08-relations.md)）。
6. 加專案參照，並把項目加進 `Struo:ContentAssemblies`（獨立類別庫才需要）。
7. 每張新表跑一次 `make:migration --entity`，檢查產生的檔案，再跑 `migrate`。
8. 重啟行程，讓掃描抓到新集合。
9. 授予 RBAC 權限，不然只有 super-admin 能用它。

## 接下來

集合宣告好之後，下一步是把每個欄位的介面選對——這是
[第 6 章：欄位型別與編輯介面](06-field-types.md)的主題。
