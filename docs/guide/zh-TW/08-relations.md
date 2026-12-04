# 8. 關聯

本章說明集合之間如何建立參照、如何讀寫關聯資料與 junction payload，以及刪除目標資料時的連動規則。

## 三種關聯

在 StruoCMS 中，每個關聯都宣告在一個 `public` 實例 navigation 屬性上，並同時標註兩個 attribute：SqlSugar 的 `[Navigate]` 用於定義 join 形狀，`[CmsRelation]` 負責 CMS 層的行為與介面設定。

`RelationKind` 共有三種——`ManyToOne`、`OneToMany`、`ManyToMany`。掃描器會依屬性型別與 `[Navigate]` 參數自動判斷：

- 單一實體（或可為 `null` 的單一實體）屬性 → **多對一（`ManyToOne`）**
- 清單屬性 → 預設為**一對多（`OneToMany`）**
- 清單屬性且 `[Navigate]` 第一個參數為 junction 型別 → **多對多（`ManyToMany`）**

### 多對一（Many-to-One）——`File.Folder`

框架與範例中，多對一慣用 `NavigateType.OneToOne`，一對多慣用 `NavigateType.OneToMany`（實際種類由屬性是否為清單及 `[Navigate]` 第一參數決定）。以下是框架內建的 `File.Folder`：

```csharp
[SugarColumn(IsNullable = true)]
public Guid? FolderId { get; set; }

[Navigate(NavigateType.OneToOne, nameof(FolderId))]
[CmsRelation(Interface = RelationInterface.TreeSelect, DisplayTemplate = "{Name}", OnDelete = OnDelete.Restrict)]
[SugarColumn(IsIgnore = true)]
public MediaFolder? Folder { get; set; }
```

`MediaFolder.Parent` 採用相同寫法來建立資料夾樹狀結構。多對一關聯必須能解析出有效外鍵，且目標集合必須存在，否則啟動時會中止並拋出錯誤：

- `M2O relation '{collection}.{relation}' has no foreign key.`
- `Relation '{collection}.{relation}' targets unknown collection '{target}'.`

::: info 說明：自我參照多對一的循環守衛
指向自身的自我參照多對一關聯（例如 `MediaFolder.Parent`）會在 metadata 上標記 `SelfReferencing`，並在更新交易內執行循環檢查：

- **未變更父層**：僅鎖定被更新的那一列。
- **變更父層**：先鎖定被搬動的列，再沿新父層的祖先鏈逐層向上走訪並鎖定每一列（包含垃圾桶內的祖先），依據鎖定讀取的值判斷是否構成循環。

形成循環的更新會被拒絕並回傳 `400`（建立不受影響）。若兩個併發搬動合起來會構成循環，至多只有一個會成功；在資料庫死結中失敗的一方會收到 `409 CONFLICT`，重試即可。守衛自身的走訪上限為 64 層（防呆機制，與查詢語法的關聯深度上限無關）。
:::

### 一對多（One-to-Many）——`Category.Articles` 與 `Category.Children`

以下為部落格範例中的 `Category.Children` 與 `Category.Articles`：

```csharp
[Navigate(NavigateType.OneToMany, nameof(ParentId))]
[CmsRelation(Interface = RelationInterface.RelatedList, DisplayTemplate = "{Name}")]
[SugarColumn(IsIgnore = true)]
public List<Category> Children { get; set; } = [];

[Navigate(NavigateType.OneToMany, nameof(Article.CategoryId))]
[CmsRelation(Interface = RelationInterface.RelatedList, DisplayTemplate = "{Title}")]
[SugarColumn(IsIgnore = true)]
public List<Article> Articles { get; set; } = [];
```

一對多本身不持有外鍵：metadata 中的 `ForeignKey` 記錄的是子項那一端 `[Navigate]` 指定的反向外鍵屬性名稱，查詢層藉此知道要以目標集合的哪個欄位回頭篩選。

### 多對多（Many-to-Many）——`User.Roles`

以下為框架內建的 `User.Roles`，透過 `UserRole` 作為 junction entity：

```csharp
[Navigate(typeof(UserRole), nameof(UserRole.UserId), nameof(UserRole.RoleId))]
[CmsRelation(Interface = RelationInterface.TagSelect, DisplayTemplate = "{Name}")]
[SugarColumn(IsIgnore = true)]
public List<Role> Roles { get; set; } = [];
```

透過 API 寫入多對多關聯時，以關聯的 camelCase 名稱為鍵，傳入目標 ID 的陣列：

- **型別解析與上限**：每個 ID 會先轉型為目標主鍵型別（`Guid` 或數字；JSON 數字與同值的數字字串視為同一個 ID），格式不符回傳 `400`（`One or more ids in '{relation}' are not valid.`）。陣列長度超過 `Query:MaxRelationLinks`（預設 `1000`）時回傳 `400` 且不寫入任何資料（版本還原不受此限）。
- **存在性檢查**：每個 ID 都會確認存在於目標集合，否則整批拒絕：`One or more ids in '{relation}' do not exist in '{target}'.`。
- **差異同步**：系統會比對既有 junction 資料列——移除消失的目標、新增未連結的目標，並保留既有目標原本的 junction 主鍵（不會整批刪除重建）。請求 body 中的三種情形處理如下：
  - 鍵未出現：略過不動。
  - 鍵存在但值非陣列：略過不動。
  - 明確傳入 `[]`：刪除該關聯的所有 junction 列。

::: warning 注意：無資料庫層級外鍵約束
StruoCMS 的資料表結構不包含資料庫層級的 FOREIGN KEY 約束——`OnDelete` 與參照完整性檢查全在應用層執行。直接操作資料庫或外部 ETL 會繞過這些檢查，可能留下懸空的子列。
:::

### `[Navigate]` 宣告規範與啟動驗證

掃描器在標註 `[CmsRelation]` 的屬性上只接受以下兩種 `[Navigate]` 建構子形式：

- **多對一與一對多**：`[Navigate(NavigateType.…, 外鍵屬性)]`（`OneToOne` 與 `ManyToOne` 用於單一實體屬性，`OneToMany` 用於清單屬性）。
- **多對多**：`[Navigate(junction 型別, 父端鍵, 目標端鍵)]`（用於清單屬性）。

鍵的型別必須與所指向的主鍵型別完全一致（兩邊各自忽略 `?`，因此 `long?` 可對應 `long`，但 `int` 無法對應 `long`）：

| 關聯種類 | 鍵屬性位置 | 型別必須等於 |
|---|---|---|
| 多對一 | 宣告端實體上的外鍵 | 目標集合的主鍵 |
| 一對多 | 目標集合類別上的外鍵 | 宣告端實體的主鍵 |
| 多對多 | junction 的父端鍵 | 宣告端實體的主鍵 |
| 多對多 | junction 的目標端鍵 | 目標集合的主鍵 |

任何不符的配對都會在啟動時中止，錯誤訊息會列出關聯、鍵與主鍵各自的型別以及建議宣告的型別（既有資料表欄位若需修改型別，請透過 migration 處理）。

::: details 進階細節：完整啟動驗證清單（`[Navigate]`、外鍵、`SortField`）
- **屬性與繼承**：同時缺少 `[Navigate]` 的 `[CmsRelation]`，或將其標在 `static`／非 `public` 屬性上，啟動會失敗並指出該屬性。覆寫或以 `new` 隱藏基底類別的 navigation 屬性時必須重複標註 `[CmsRelation]`（不具繼承性）。只有 `[Navigate]` 而無 `[CmsRelation]` 的屬性不會成為關聯並會被略過——但若是多對多寫法，掃描器仍會讀取其 junction 型別，檢查 junction 集合是否將兩個鍵宣告為可寫欄位，以及每個 junction 型別是否恰好宣告一個主鍵。
- **不支援的 `[Navigate]` 多載**：系統假設外鍵一律指向目標主鍵，以下寫法皆會導致啟動失敗——`NavigateType` 後傳入兩個鍵（即使第二個恰好是目標主鍵）、傳入 `whereSql` 或 `mappingSql`（即使為 `null`）、多對多額外傳入兩個類別鍵、未列出的 `NavigateType` 或屬性形狀、為 `null`／空白的鍵或 junction 型別，以及自訂 `Navigate` 子類別。
- **鍵屬性存在性**：`[Navigate]` 內的每個鍵名都必須與目標型別上的屬性名稱**完全相符**（區分大小寫；多對一／一對一找宣告端實體，一對多找目標集合類別，多對多的兩個鍵須為 junction 型別上兩個不同的屬性），且鍵屬性不可標註 `[SugarColumn(IsIgnore = true)]`。若發現僅大小寫不同的屬性，錯誤訊息也會特別提示。
- **多對一外鍵同時標註 `[CmsField]`**：
  - GraphQL 的建立、更新與篩選輸入只會列出該鍵一次，並採用該欄位的型別（例如 `Number` 介面的 `int?` 會成為 `Int`／`IntFilter`，而非 `ID`／`IdFilter`）；若欄位設為 `Hidden = true` 則完全不列（見[第 6 章](06-field-types.md)）。
  - 若一對多關聯的子項外鍵以此方式設為隱藏，子集合必須在該鍵上宣告指回父集合的多對一關聯（供後台關聯清單篩選），否則啟動失敗；該反向關聯運作方式與一般多對一相同（`OnDelete` 預設 `Restrict`，子項表單亦顯示輸入框）。
  - `File` 或 `Image` 欄位本身會解析成檔案，不可同時作為關聯鍵，否則啟動失敗。
- **`SortField` 驗證**：僅能用於多對多關聯。該名稱必須完全對應 junction 型別上某個具資料庫欄位、有 setter 的屬性，不可為兩個外鍵之一或 junction 主鍵，型別須為 `short`、`ushort`、`int`、`uint`、`long`、`ulong`、`float`、`double`、`decimal` 或 `string`（可為 nullable）。其餘寫法皆會中止啟動並點名關聯與屬性。
:::

## `[CmsRelation]` 選項

`[CmsRelation]` 所有選項皆為具名參數（無建構子）。

### 顯示與挑選選項

| 成員 | CLR 型別 | 預設值 | 說明 |
|---|---|---|---|
| `Interface` | `RelationInterface` | `Dropdown` | 管理後台使用的關聯 picker |
| `DisplayTemplate` | `string?` | `null` | `{欄位}` 樣板，無法解析時退回 ID |
| `PickerQuery` | `string?` | `null` | 寫入 metadata（後台目前未讀取） |
| `SortField` | `string?` | `null` | 僅多對多；junction 的排序欄位 |
| `HelpText` | `string?` | `null` | 輸入框下方說明文字，適用任何介面 |

### 寫入與刪除選項

| 成員 | CLR 型別 | 預設值 | 說明 |
|---|---|---|---|
| `OnDelete` | `OnDelete` | `Restrict` | 僅多對一；目標刪除時的連動行為 |
| `Editable` | `bool` | `true` | 後台 picker 是否允許編輯 |

- **關聯顯示標籤**：關聯在 metadata 中的標籤一律採用 PascalCase CLR 屬性名稱，無法透過 attribute 覆寫。
- **唯讀外鍵優先於 `Editable`**：當多對一關聯的外鍵是 `ReadOnly` 或系統稽核欄位時，無論 `Editable` 設為何值，schema 一律將該關聯回報為不可編輯（伺服器不會從請求寫入該鍵，見[第 6 章](06-field-types.md)）。
- **深度上限**：關聯本身不提供個別深度設定。REST 的 `deep` 與關聯路徑統一受全域 `Query:MaxRelationDepth` 管制（見〈用 `deep` 讀取關聯資料〉）；GraphQL 選擇集另受[第 14 章〈深度與成本上限〉](14-graphql.md#深度上限)規範。

## junction entity 與 payload

junction entity 是一般的 SqlSugar entity，不一定需要掛 `[CmsCollection]`，自身也不帶 `[CmsRelation]`。但所有 junction 型別都必須符合以下規則：

- **單一主鍵**：必須宣告**恰好一個** `[SugarColumn(IsPrimaryKey = true)]` 屬性（同步邏輯依主鍵更新資料列），缺主鍵或複合鍵都會在啟動時失敗：`Junction type '{type}' (used by '{owner}.{relation}') must declare exactly one [SugarColumn(IsPrimaryKey = true)] property; the M2M sync updates junction rows by primary key.`。
- **雙外鍵唯一性**：框架不會自動替兩個外鍵建立唯一索引——`UserRole` 手動宣告了唯一索引，而範例的 `ArticleTag` 沒有，因此未宣告就沒有資料庫層級的重複保護。

### Junction collection 與連結 payload

當 junction 型別同時標註 `[CmsCollection]` 時，即成為可讀寫的 **junction collection**。除了兩個外鍵、`SortField` 指定的欄位，以及任何 `IsSystem`／`ReadOnly` 欄位之外，其餘所有 `[CmsField]` 都會自動成為該關聯的 **payload**（屬於「這條連結本身」的附加資料）。這份 payload 清單在系統內僅計算一次，在寫入、`_junction` 投影、版本快照與 GraphQL links 上完全一致。

::: warning 注意：junction collection 的外鍵必須可寫
junction collection 的兩個外鍵都必須宣告為**可寫的** `[CmsField]`（不限介面，例如 `UserRole` 用 `Text`、`ArticleTag` 用 `Uuid`），否則啟動失敗：`Junction collection '{junction}' (used by '{owner}.{relation}') must declare its foreign keys '{fkA}' and '{fkB}' as writable [CmsField]s (e.g. Interface = FieldInterface.Uuid); otherwise items created through the API store empty keys.`。

`ReadOnly`、稽核欄位、軟刪除欄位或 `Hidden = true` 的外鍵皆不符合要求（即使 junction 上另宣告指向它的多對一關聯亦同）。
:::

junction collection 可加上 `Hidden = true`（僅從後台側欄隱藏，仍完整出現在 `/api/schema`、RBAC 權限表與 GraphQL schema 中，見[第 5 章：定義集合](05-collections.md)）。框架內建的 `UserRole` 是權限表例外——它沿用 `user` 的授權（見[第 17 章](17-roles-and-permissions.md)）；範例的 `ArticleTag` 則如一般集合獨立授權。關聯的 schema 資訊會列出 junction collection 名稱、payload 欄位與排序欄位，讓用戶端得知還需要該 junction collection 的寫入授權。

以下是部落格範例的 `ArticleTag`：

```csharp
[CmsCollection("Article tag", Icon = "tag", Group = "Content", Hidden = true)]
public sealed class ArticleTag
{
    [SugarColumn(IsPrimaryKey = true)] public Guid Id { get; set; }

    [CmsField(Label = "Article", Interface = FieldInterface.Uuid, Required = true, Sort = 1)]
    public Guid ArticleId { get; set; }

    [CmsField(Label = "Tag", Interface = FieldInterface.Uuid, Required = true, Sort = 2)]
    public Guid TagId { get; set; }

    [SugarColumn(IsNullable = true)]
    [CmsField(Label = "Note", Interface = FieldInterface.Text, MaxLength = 200, Sort = 3)]
    public string? Note { get; set; }

    [CmsField(Label = "Sort", Interface = FieldInterface.Number, Sort = 4)]
    public int Sort { get; set; }
}
```

此處只有 `Note` 屬於 payload（兩個外鍵負責連結，`Sort` 是 `Article.Tags` 的 `SortField`）。GraphQL 會額外公開 `<rel>Links: [<Parent><Rel>Link!]`（每筆為 `{ node, junction }`），原有 `<rel>` 欄位不受影響。

### 寫入 payload 的規則

- **混合陣列格式**：陣列元素可以是純 ID（僅連結，不動既有 payload），或物件 `{ id, ...payload }`（連結並合併指定 payload 欄位），其餘形狀一律拒絕。若同一 ID 多次出現，物件優先於純 ID、較晚出現的物件覆蓋較早者，順序則以首次出現的位置為準。
- **排序欄同步**：junction 的 `SortField` 會自動改寫為元素在合併後陣列中的索引，陣列順序即排序順序。
- **授權優先**：在綁定任何 payload 值之前會先檢查 junction collection 的寫入授權（若為 `AdminOnly` 還須為 super-admin），權限不足直接回傳 `403`，不會洩漏欄位驗證產生的 `400`。
- **驗證規則**：
  - payload 欄位的 `MaxLength` 錯誤會加上前綴：`Relation 'tags', target '<id>': Field 'note' exceeds maximum length 200.`。
  - payload 欄位**不執行 `Required` 檢查**，省略的欄位維持原值。
  - 對應 NOT NULL 資料庫欄位的 payload 欄位（規則見[第 5 章](05-collections.md)）不可存入 `null`：物件元素設為 `null` 會被拒絕；連結一個尚未連結的新目標時，沒有初始值的 NOT NULL 欄位必須提供值（純 ID 或未帶該欄位的物件都會被拒絕，訊息為 `Relation '{relation}', target '{id}': Field '{name}' is required.`）。已連結的目標若省略該欄位則保留原值。

## `OnDelete` 的每個值

`OnDelete` 決定目標項目被刪除時的連動行為（僅適用多對一關聯；在一對多或多對多上設定 `Cascade` 或 `SetNull` 會在啟動時失敗）。丟進垃圾桶（軟刪除）與清除（`?purge=true` 永久刪除）為不同階段，下表以**清除**行為為準：

| 值 | 清除時的行為 |
|---|---|
| `Restrict`（預設） | 仍有未入垃圾桶的參照列時拒絕刪除，回傳 `409 CONFLICT` |
| `SetNull` | 清除前將所有參照列的外鍵設為 `null` |
| `Cascade` | 遞迴清掉所有參照列及其附屬資料 |

- **`Restrict`**：
  - **拒絕訊息與範圍**：被阻擋時回傳 `Cannot delete '{collection}/{id}': referenced by '{sourceCollection}'.`。此檢查在丟進垃圾桶與清除的每一層遞迴中皆會執行，但不會鎖定資料列（併發交易間仍可能產生競速）。junction entity 自身宣告的多對一關聯（例如指向第三個集合）同樣預設為 `Restrict`。
  - **自我參照資料列**：丟進垃圾桶時會先執行軟刪除的 `UPDATE` 再檢查 `Restrict`（有參照列則整筆回滾），因此外鍵指向自己的資料列可以順利丟進垃圾桶；但直接永久刪除尚未進垃圾桶的自我參照資料列仍會被拒絕。
  - **垃圾桶內的參照列**：清除時，已在垃圾桶內的參照列不會阻擋——若其外鍵可為 `null` 會先改設為 `null`，僅當外鍵不可為 `null` 時才會拒絕清除（見[第 9 章](09-revisions-and-trash.md)）。
- **`SetNull`**：僅在清除時執行，單純丟進垃圾桶不會更動參照列（範例的 `Article.Category` 與 `Category.Parent` 皆採此設定）。
- **`Cascade`**：會連帶清除各參照列的 junction、翻譯與版本紀錄，具備防循環保護；讀取參照列時會繞過軟刪除過濾器，已在垃圾桶內的參照列同樣會被一併清除。框架與範例目前皆無關聯使用 `Cascade`。

## 連結的寫入要求

在寫入請求中指定任何連結時，除了被寫入集合的寫入授權外，還須通過兩道檢查：**目標集合的讀取授權**與**目標資料列的存在性**。

### 第一道檢查：目標集合讀取授權

| 請求 body 中的鍵 | 需具備讀取授權的集合 |
|---|---|
| 多對多關聯（包含空陣列 `[]`） | 關聯的目標集合 |
| 多對一外鍵（包含 `null`） | 關聯的目標集合 |
| junction 列的任一外鍵 | 該外鍵指向的集合 |
| `File`、`Image`、`Files` 欄位 | `file` |
| `translations` 內的檔案／圖片欄位 | `file` |
| 上傳檔案時的 `folderId` | `mediaFolder` |

缺少對應讀取授權時，寫入會直接回傳 `403`（`Read not permitted on '{target}'.`）。這道檢查在檢視任何 ID 之前就執行，因此存在、不存在、在垃圾桶或無效格式的 ID 都會得到相同回應，避免洩漏資料存在性。

以下情況不觸發授權檢查（super-admin 則可讀取所有集合）：

- body 未帶入該鍵（維持既有連結）。
- 伺服器原本就不會從請求寫入的鍵：`ReadOnly`、系統欄位（見[第 6 章](06-field-types.md)）及可軟刪除集合的 `deletedAt`／`deletedBy`。
- **更新時原值放行**：更新請求中，若 `File`／`Image`／`Files`（含 `translations` 內）、junction 列外鍵，或同時為宣告欄位的多對一外鍵送入的值**與已存值完全相同**（body 中該鍵的所有拼法皆須一致），系統會放行，以便後台表單原樣回傳已讀取的欄位。此放行不適用於 `Hidden` 欄位，也不適用於建立請求。
- 以 `null` 刪除整個非預設 locale 時，會一併移除其中的檔案連結，無須 `file` 讀取授權。

### 第二道檢查：目標資料列存在性

通過讀取授權後，系統會驗證目標資料列確實存在（且不在垃圾桶中）：

- 多對多 ID 檢查見前文〈多對多〉。
- 多對一外鍵、junction 外鍵或單一檔案 ID 指向不存在或垃圾桶中的資料列時，回傳 `400`：`The id in '{key}' does not exist in '{target}'.`；`Files` 清單則回傳 `One or more ids in '{field}' do not exist in 'file'.`。
- 建立時檢查每一個送入的 ID；更新時僅檢查「既有值中未包含的新 ID」，讓原本已含懸空 ID 的項目仍能正常存檔。
- **「無連結」空值不檢查**：GUID 鍵中的全零 GUID（`Guid.Empty`）、字串鍵中的空字串 `""`，以及不可為 `null` 數字鍵中的 `0` 皆表示無連結。但對 GUID 鍵傳入空字串 `""` 屬於格式錯誤，回傳 `400`：`Field '{key}' has an invalid value.`。
- 版本還原不檢查外鍵、junction 鍵與檔案 ID（見[第 9 章](09-revisions-and-trash.md)）。

管理後台表單若發現登入者無權讀取某個關聯或檔案欄位的目標集合，會將該欄位顯示為停用狀態並附上說明，儲存時也不會送出該欄位。

## 用 `deep` 讀取關聯資料

REST 展開關聯資料統一使用 `deep` 參數。展開採逐關聯、逐頁批次查詢（刻意不用 ORM 的 eager-include，避免 N+1 問題）：

- 多對一：額外 1 次查詢
- 一對多：額外 1 次查詢
- 多對多：額外 2 次查詢（junction 列 1 次、目標集合 1 次）
- 目標集合具備翻譯 sidecar 時：每組被展開的資料列對每個目標集合多 1 次翻譯查詢（同一組父列上指向同一目標的多個關聯共用該次查詢；巢狀 `deep` 另計）。總查詢數與列數無關，上限取決於 `deep` 樹中的關聯節點數。

### 查詢語法與行為細節

- **查詢字串 vs. JSON 查詢**：查詢字串僅支援單層、逗號分隔的關聯名稱（如 `?deep=folder,tags`）。針對特定關聯的欄位篩選、巢狀 `filter`／`sort`／`limit`／`offset` 以及多層巢狀，需使用查詢端點的 JSON 格式（完整規則與上限見[第 11 章](11-query-advanced.md)）。對多對一關聯傳入 `filter`、`sort`、`limit` 或 `offset` 會回報：`filter/sort/limit/offset are only supported on to-many relations; '{relation}' on '{collection}' is many-to-one.`。
- **巢狀分頁**：巢狀 `limit` 會夾緊至 `Query:MaxLimit`；未提供 `limit` 時會回傳每個父列底下的全部子列（一對多／多對多皆不受預設頁數限制）。
- **巢狀排序與同分規則**：逐父列的排序與分頁在記憶體內執行（`null` 排最前，無法比較的值視為相等以維持穩定順序）：
  - 有指定巢狀排序時：一對多清單同分時以主鍵 `id` 遞增排序，多對多清單同分時維持 junction 的手動順序。
  - 未指定巢狀排序時：一對多沿用抓取順序，多對多依 `SortField` 或插入順序。
  - SQL Server 差異：單一父列帶 `limit` 時採資料庫 SQL 排序，多個父列則採記憶體排序，因此同分列的 `Guid` 排序結果在這兩種情況下可能不同。
- **前置驗證與深度上限**：整棵 `deep` 樹在執行搜尋與根查詢前即完成驗證（即使結果頁為空亦同），超過 `Query:MaxRelationDepth`（預設 `6`）、未知關聯（`Unknown relation '{name}' on '{collection}'.`）、負數 `limit`／`offset` 或跨關聯點號巢狀排序皆會直接拒絕（其餘上限與錯誤訊息見[第 11 章](11-query-advanced.md)）。
- **權限處理差異**：`deep` 遇到無讀取權限的關聯會**靜默略過**（在驗證巢狀 `filter`／`sort` 之前先修剪，若全部修剪完畢仍正常回傳無展開結果）；相對地，帶點號的篩選或排序路徑遇到無權限集合會在解析路徑前直接回傳 `403`（`Read not permitted on '{target}'.`），防止藉此探測隱藏集合的欄位。

以下為一對多展開範例（因 `article` 有翻譯 sidecar，每筆展開項目皆帶 `translations`）：

<!-- capture: ch8-deep-category-articles -->
```text
$ GET /api/items/category/01a2079c-92b5-7fb2-bff9-eaa797cceb59?deep=articles
{"success":true,"data":{"id":"01a2079c-92b5-7fb2-bff9-eaa797cceb59","version":0,"name":"Tutorials","createdAt":"2026-11-23T08:53:51.413705Z","createdBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","updatedAt":"2026-11-23T08:53:51.413748Z","updatedBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","articles":[{"id":"01a2079c-92ba-755f-8900-59ac7908e3cc","version":0,"status":"draft","publishedAt":null,"heroImageId":null,"regions":[],"audiences":[],"keywords":[],"attributes":null,"meta":{},"gallery":[],"faqs":[],"createdAt":"2026-11-23T08:53:51.418788Z","createdBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","updatedAt":"2026-11-23T08:53:51.418794Z","updatedBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","translations":{"en":{"title":"Getting started with StruoCMS","body":"<p>Run the API and the admin SPA.</p>","seoTitle":null,"seoMetaDescription":null,"seoOgImageId":null,"seoOgImage":null},"zh-TW":{"title":"開始使用 StruoCMS","body":"<p>先把 API 與後台跑起來。</p>","seoTitle":null,"seoMetaDescription":null,"seoOgImageId":null,"seoOgImage":null}}}]}}
HTTP_STATUS:200
```

展開帶有 payload 的多對多關聯時，每筆目標列會多出一個固定保留鍵 `_junction`，內含該連結非 `Hidden` 的 payload 欄位（以 camelCase 鍵名呈現）；不帶 payload 的關聯不會有此鍵。若呼叫方沒有 junction collection 的讀取授權，`_junction` 會整個省略（而非回傳 `null`）。`_junction` 僅透過 `deep` 取得：

<!-- capture: ch8-deep-article-tags -->
```text
$ GET /api/items/article/01a2079c-92ba-755f-8900-59ac7908e3cc?deep=tags
{"success":true,"data":{"id":"01a2079c-92ba-755f-8900-59ac7908e3cc","version":0,"status":"draft","publishedAt":null,"heroImageId":null,"regions":[],"audiences":[],"keywords":[],"attributes":null,"meta":{},"gallery":[],"faqs":[],"createdAt":"2026-11-23T08:53:51.418788Z","createdBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","updatedAt":"2026-11-23T08:53:51.418794Z","updatedBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","tags":[{"id":"01a2079c-7ed1-7d66-b800-7ed99f652340","version":0,"name":"howto","createdAt":"2026-11-23T08:53:46.321861Z","createdBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","updatedAt":"2026-11-23T08:53:46.321939Z","updatedBy":"01a2079c-556b-7ef5-8f54-b890ea6ae21b","_junction":{"note":"primary tag"}}],"translations":{"en":{"title":"Getting started with StruoCMS","body":"<p>Run the API and the admin SPA.</p>","seoTitle":null,"seoMetaDescription":null,"seoOgImageId":null,"seoOgImage":null},"zh-TW":{"title":"開始使用 StruoCMS","body":"<p>先把 API 與後台跑起來。</p>","seoTitle":null,"seoMetaDescription":null,"seoOgImageId":null,"seoOgImage":null}}}}
HTTP_STATUS:200
```

## 關聯的篩選（概要）

篩選條件中帶有點號的路徑代表跨關聯條件，會直接下推（pushdown）為巢狀子查詢而非先撈出 ID 清單，因此增加多個關聯條件不會增加資料庫查詢次數。指向不存在關聯的路徑會回報 `Unknown relation '{name}' on '{collection}' in path '{path}'.`。

多條獨立的點號條件可分別由不同關聯列滿足；若要求落在同一筆關聯列，需使用 `_some`／`_none` 量詞語法。junction payload 也有專屬的篩選語法，而跨關聯排序僅在整條路徑皆為多對一時支援（完整語法詳見查詢語法與進階查詢章節）。

## 後台的關聯 picker 與 junction 列表編輯器

`RelationInterface` 提供四種值，各自對應一個管理後台元件：

- **`Dropdown`**：單值下拉選單，對目標集合進行延遲觸發（debounced）搜尋。
- **`TreeSelect`**：單值樹狀選擇器，從自我參照的多對一關聯載入目標列並建構樹狀清單，最多載入 1,000 筆（達到上限時會顯示提示），並提供清除按鈕可將關聯設為空。
- **`RelatedList`**：唯讀、分頁且延遲載入的關聯目標清單（目標集合有指回父集合的多對一關聯時經由它篩選，否則依反向外鍵篩選）。點擊各列可跳轉至該項目的編輯頁，僅在父項目儲存過後顯示。
- **`TagSelect`**：依 junction 是否具備可見 payload 或 `SortField`，自動切換為「單純標籤選擇器」或「逐列連結編輯器」。

### `TagSelect` 的兩種模式

- **無可見 payload 且無 `SortField`**：呈現為單純多值標籤選擇器——已選值以標籤顯示在框內（每個標籤附移除按鈕，點擊空白處開啟目標清單；無權變更的值不顯示移除按鈕）。
- **具備可見 payload 或 `SortField`**：切換為包覆於單一外框內的逐列連結編輯器（`HelpText` 顯示於外框下方）：
  - **欄位與排序控制**：表頭依序包含順序（有 `SortField` 才顯示）、目標集合標籤、各可見 payload 欄位與移除欄。每列提供上下移動鍵（第一列上移與最後一列下移自動停用）、目標顯示文字、由標準欄位 registry 渲染的 payload 輸入框與移除按鈕；窄螢幕時自動直向堆疊。
  - **新增列與唯讀模式**：最底列為「新增 {目標}」按鈕（點擊展開下拉選單新增項目；尚無連結時僅顯示此列）。唯讀模式下隱藏新增列並停用所有按鈕。

### 後台 payload 授權層級與表單驗證

- **無 junction 讀取授權**：仍顯示已連結的目標列，但不顯示任何 payload 欄位（伺服器原本即省略 `_junction`）。
- **有讀取但無寫入授權**（或 junction 為 `AdminOnly` 且非 super-admin）：payload 欄位為唯讀，儲存時僅送出純 ID（只更新成員清單與排序）。
- **具備寫入授權**：payload 欄位可完整編輯。

表單互動與驗證細節如下：

- **停用優先權與隱藏欄位**：父層表單本身的停用狀態優先於以上所有層級。隱藏的 junction payload 欄位因 API 不回傳於 `_junction`，不會出現在後台。
- **驗證與空值**：前端在送出前預先檢查 payload 的必填與長度上限，伺服器端驗證錯誤則顯示於表單頂部。數字或布林型的 payload 欄位留白時會傳送 `null`（而非空字串），因此建議在 entity 上宣告為可為 `null` 或標註 `Required`。

## 接下來

熟悉集合之間的關聯讀寫後，下一步是設定版本快照與軟刪除垃圾桶機制——請繼續閱讀[第 9 章：版本紀錄與軟刪除](09-revisions-and-trash.md)。
