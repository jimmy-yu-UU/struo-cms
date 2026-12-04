# 6. 欄位型別與編輯介面

當你為集合新增欄位時，`[CmsField]` 的 `Interface` 設定會同時決定三件事：資料庫欄位的型別、REST 與 GraphQL 對外公開的欄位資訊，以及管理後台使用的編輯器元件。本章完整整理所有內建介面、欄位對應規則、驗證邏輯與自訂編輯器的寫法。

## 介面總覽

StruoCMS 的欄位介面依用途分為七組。請注意，關聯並非欄位介面，而是透過 `[CmsRelation]` 宣告（見[第 8 章：關聯](08-relations.md)）。`Interface` 必須明確指定，未設定時一律預設為 `Text`（見[第 5 章：定義集合](05-collections.md)）。哪些介面不可設為可翻譯，請參閱[第 7 章：多語內容](07-i18n.md)。

::: info 說明：表格中的資料庫欄位簡稱
以下各組表格使用的資料庫欄位簡稱如下：

- **`varchar(255)`**：未指定長度的 `string`，`make:migration` 會輸出 `AsString(255)`；在 SQL Server 上對應為 `nvarchar(255)`。
- **長文字**：套用 `ColumnShape.LongText` 後的結果，由各資料庫後端對應至各自的長文字型別。
- **JSON**：儲存 JSON 文字的長文字欄位，整個 CLR 值由 SqlSugar 直接序列化與反序列化。
- **CLR 預設**：數值、`bool`、`Guid` 沿用 FluentMigrator 與 SqlSugar 的標準對應，不會改動寬度；`DateTime` 在各後端的對應見〈日期時間〉。
:::

屬性的 CLR 型別必須與所選介面**完全一致**——例如 `MultiSelect` 只接受 `List<string>`，不接受 `string[]` 或 `IList<string>`。不符的宣告會在主機啟動時遭到拒絕（見[啟動時被擋的宣告](#啟動時被擋的宣告)）。

::: tip 提示
在 MySQL／MariaDB 上，文字欄位會沿用資料庫的預設字元集，建立資料庫時請務必指定 `utf8mb4`（見[第 21 章〈各後端的差異〉](21-schema-and-upgrades.md#各後端的差異)）。
:::

### 文字

| 介面 | CLR 型別 | 資料庫欄位 | 後台編輯器 |
|---|---|---|---|
| `Text` | `string`／`Guid`／`Guid?` | `varchar(255)`；`Guid` 為 CLR 預設 | `TextField` |
| `Textarea` | `string` | 長文字 | `TextareaField` |
| `RichText` | `string` | 長文字 | `RichTextField` |
| `Markdown` | `string` | 長文字 | `TextareaField` |
| `Code` | `string` | 長文字 | `TextareaField` |
| `Slug` | `string` | `varchar(255)` | `TextField` |
| `Email` | `string` | `varchar(255)` | `TextField` |
| `Url` | `string` | `varchar(255)` | `TextField` |
| `Password` | `string` | `varchar(255)` | `PasswordField` |
| `Color` | `string` | `varchar(255)` | `TextField` |
| `Phone` | `string` | `varchar(255)` | `TextField` |

- **欄位寬度**：長文字介面包含 `Textarea`、`RichText`、`Markdown`、`Code` 與後文的 `Json`；其餘 `string` 介面皆預設為 `varchar(255)`（詳見〈屬性怎麼決定欄位〉）。
- **後台編輯器細節**：`Markdown` 與 `Code` 皆為純文字方塊（不含預覽與語法高亮）；`Color` 為純文字輸入框（不含色票選擇器）；`Password` 使用遮罩輸入框（附顯示／隱藏切換與 `autocomplete="new-password"`），且完全不會出現在 GraphQL schema 中。

::: warning 注意：`Password` 介面僅影響後台輸入框
伺服器端不會雜湊、也不會自動隱藏 `Password` 欄位。若沒有同時標註 `Hidden = true`，所有具備該集合讀取權限的呼叫者都會從 REST 讀取端點收到明文（GraphQL 不輸出 `Password` 欄位）。主機啟動時，每發現一個未設 `Hidden = true` 的 `Password` 欄位都會記錄一則警告。真正的憑證或密鑰應使用專用的寫入端點，不要直接存成一般內容欄位。
:::

除 `Required` 與 `MaxLength` 外，只有 `Email` 與 `Url` 具備內建格式驗證；包括 `Phone` 在內的其他 `string` 介面皆接受任意文字：

- **`Email`**：必須恰好包含一個 `@`、`@` 前方有文字、網域部分包含一個既非首字也非尾字的 `.`，且任何位置皆不可含空白。不符時回傳 `400 BAD_USER_INPUT`：`Field '{name}' must be a valid email address.`。
- **`Url`**：必須是包含主機名稱且不含空白的絕對 `http` 或 `https` 網址。不符時回傳 `400 BAD_USER_INPUT`：`Field '{name}' must be a valid http or https URL.`。若需儲存相對路徑，請改用 `Text` 介面。
- **空值與套用範圍**：
  - **空值與純空白**：`null` 與空字串會略過格式檢查；標註 `Required` 的欄位若填入純空白字串也會略過格式檢查，改由 `Required` 回報缺漏；非必填欄位的純空白字串則會因格式不符而失敗。
  - **檢查時機與範圍**：已存入的值在讀取時不會重新驗證，僅在寫入送出該欄位時檢查。相同規則同時適用於翻譯值與 `Repeater` 內的 `Email`／`Url` 子欄位。
  - **junction payload 例外**：junction payload 列不會執行 `Required` 檢查，因此 `Required` 欄位的空字串或純空白不會在該處被擋下，但傳入 `null` 至 `NOT NULL` 欄位仍會遭到拒絕（見[第 8 章](08-relations.md)）。

::: details 進階細節：多重驗證錯誤的回報順序
當單一欄位值同時違反多條規則時，優先回報的錯誤依寫入路徑而異：

- **Root 欄位**：先回報 `MaxLength`，再回報格式錯誤，最後回報 `Required`。
- **翻譯欄位**：先回報所有語系的 `Required`，再回報格式錯誤，最後回報 `MaxLength`。
- **`Repeater` 子欄位**：先回報 `Required`，再回報 `MaxLength`，最後回報格式錯誤。
:::

### 數字與布林

| 介面 | CLR 型別 | 資料庫欄位 | 後台編輯器 |
|---|---|---|---|
| `Number` | `int`／`long`／`decimal`／`double`／`float` | CLR 預設 | `NumberField` |
| `Slider` | 同 `Number` | CLR 預設 | `NumberField` |
| `Rating` | 同 `Number` | CLR 預設 | `NumberField` |
| `Boolean` | `bool`／`bool?` | CLR 預設 | `BooleanField` |
| `Checkbox` | `bool`／`bool?` | CLR 預設 | `BooleanField` |

數值型別皆支援對應的 `Nullable<T>`（如 `int?`、`decimal?`）；不接受 `short`、`byte` 與無號整數，請改用 `int` 或 `long`。後台編輯器中，`Slider` 與 `Rating` 共用 `NumberField`（沒有獨立的滑桿或星等元件），`Checkbox` 共用 `BooleanField`。

### 日期時間

| 介面 | CLR 型別 | 資料庫欄位 | 後台編輯器 |
|---|---|---|---|
| `Date` | `DateTime`／`DateTime?` | CLR 預設 | `DateField` |
| `Time` | `DateTime`／`DateTime?` | CLR 預設 | `DateField` |
| `DateTime` | `DateTime`／`DateTime?` | CLR 預設 | `DateField` |

三者共用 `DateField` 編輯器，但儲存格式與時區處理不同：

- **`Date`**：後台將所選日期存成 UTC 午夜（例如 `2026-05-10T00:00:00Z`），讀取與清單顯示都取 UTC 的年月日，讓不同時區的編輯者看到同一天。
- **`Time`**：後台將時間存成 `1970-01-01THH:mm:00Z`，讀取與清單顯示都取 UTC 的時與分。
- **`DateTime`**：代表實際的瞬時時刻，後台以編輯者的當地時區輸入與顯示。

系統不會自動改寫儲存值。凡是以非 UTC 午夜寫入的 `Date` 值（例如以 UTC+8 的當地午夜寫入 5 月 10 日），後台會依該時刻的 UTC 日期顯示（因此顯示成 5 月 9 日）；落於 UTC 午夜的值則在各時區顯示同一天。若欄位需要具備時區語意，請在屬性上額外標註 `[ColumnShape(ColumnShape.TimestampWithTimeZone)]`。

`DateTime` 屬性在各資料庫後端的實際欄位型別如下：

| 後端 | 一般 `DateTime` | 加上 `TimestampWithTimeZone` |
|---|---|---|
| PostgreSQL | `timestamp` | `timestamptz` |
| SQL Server | `datetime` | `datetimeoffset` |
| MySQL／MariaDB | `datetime(6)` | `datetime(6)` |
| SQLite | `datetime` | `timestamptz` |
| Oracle | FluentMigrator 預設（未驗證） | `timestamp with time zone` |

- **精度差異**：在 MySQL／MariaDB 上，未指定形狀的 `DateTime` 會預設套用 `ColumnShape.Timestamp`（對應 `datetime(6)`），以保留微秒精度，確保同一秒內的兩次寫入仍能區分先後（MySQL 的 `datetime` 只精確到整秒）。在其他後端上顯式宣告 `Timestamp` 不會改變對應型別；SQLite 不檢查型別名稱，會直接接受 `timestamptz`。
- **時區讀寫行為**：`TimestampWithTimeZone` 欄位儲存的是 UTC 時刻，不受 PostgreSQL 伺服器的 `TimeZone` 或 API 主機時區影響。在 PostgreSQL 與 SQL Server 上，讀回的值一律為 `DateTimeKind.Utc`；寫入時 `Local` 會先轉為 UTC，`Unspecified` 則視為 UTC。MySQL、MariaDB 與 SQLite 會原樣儲存時鐘數值，寫入前請由應用程式自行轉為 UTC。
- **查詢篩選**：對此類欄位使用比較運算子或 `_in`／`_nin` 時，系統會以時刻比對（帶 `Z` 或時區位移的值依實際時刻比對，無時區值視為 UTC）。使用 `_contains`、`_starts_with`、`_ends_with` 會回傳 `400`；若要比對特定日期，請改用 `_gte` 搭配 `_lt` 的區間條件。Oracle 尚未實作這層處理且未經驗證。

### 選擇

| 介面 | CLR 型別 | 資料庫欄位 | 後台編輯器 |
|---|---|---|---|
| `Select` | `string` | `varchar(255)` | `SelectField` |
| `MultiSelect` | `List<string>` | JSON | `MultiSelectField` |
| `Radio` | `string` | `varchar(255)` | `RadioField` |
| `CheckboxGroup` | `List<string>` | JSON | `CheckboxGroupField` |
| `Tags` | `List<TagItem>` | JSON | `TagsField` |

- **`[CmsOptions]` 規範**：`MultiSelect` 與 `CheckboxGroup` 必須標註包含至少一個項目的 `[CmsOptions]`，否則啟動時會中止（沒有選項會導致所有寫入都被拒絕）。`Select` 與 `Radio` 需透過 `[CmsOptions]` 提供選項清單；`Tags` 可選擇性搭配 `[CmsOptions]`，實務上通常保留為自由輸入。宣告語法見[第 5 章：定義集合](05-collections.md)。
- **寫入驗證**：`MultiSelect`、`CheckboxGroup`、`Select` 與 `Radio` 在寫入時皆會逐一比對選項清單。`Select` 與 `Radio` 的值必須與某個選項值完全一致（區分大小寫），否則回傳 `400`：`Field '{name}' value '{value}' is not in its options.`。此檢查適用於頂層欄位、翻譯值與 `Repeater` 子欄位。未宣告 `[CmsOptions]` 的 `Select` 或 `Radio` 接受任意字串；`null` 與空字串略過檢查。
- **固定值請勿使用列舉**：欲限制固定集合的值，請宣告為 `string` 並搭配 `[CmsOptions]`，系統不接受 CLR `enum` 型別屬性。

### `Json`、`KeyValue` 與 `Repeater`

| 介面 | CLR 型別 | 資料庫欄位 | 後台編輯器 |
|---|---|---|---|
| `Json` | `string`（原始 JSON 文字） | 長文字 | `JsonField` |
| `KeyValue` | `Dictionary<string,string>` | JSON | `KeyValueField` |
| `Repeater` | `List<TChild>` | JSON | `RepeaterField` |

- **`Json` 與真正 JSON 欄位的差異**：`Json` 介面對應的是存放原始 JSON 文字的 `string` 屬性，由 API 層在讀取時重新解析、寫入時重新序列化。真正由 SqlSugar 直接序列化與反序列化整個 CLR 物件的 JSON 欄位，來自六種多值介面與 `Hidden` 介面上的結構化型別屬性；這些屬性無須額外標註 `[SugarColumn(IsJson = true)]`。
- **`KeyValue` 限制**：鍵不可為空白字串。
- **型別邊界**：結構化型別屬性只能用於多值介面或 `Hidden`，放在其他介面會導致啟動失敗；`Json` 介面的屬性必須是 `string`；任何介面皆不接受 `object`、內含 `object` 或元素無型別的集合（詳見[啟動時被擋的宣告](#啟動時被擋的宣告)）。

#### `Repeater` 子型別規範

`Repeater` 的元素型別 `TChild` 必須遵守以下規則，違反任一項都會在啟動時拋出 `MetadataException` 並指出該欄位：

- `TChild` 必須是類別（不可為 `string`），且至少宣告一個 `[CmsField]`。
- **可寫子欄位**：必須具備 `public` setter（`set` 或 `init`），或由 `TChild` 唯一的 `public` 建構式中同名、同型別的參數賦值。
- **唯讀子欄位**：標註 `ReadOnly = true` 的子欄位必須確保無法被請求 body 寫入——不可有 `public` setter、不可有對應的建構式參數，也不可標註 `[JsonInclude]`；否則啟動時會遭到拒絕，避免請求傳入的值仍被寫入。
- **值型別子欄位必須可為 null**：凡可由請求設定的值型別子欄位（`int`、`long`、`decimal`、`double`、`float`、`bool`、`DateTime`、`Guid`），都必須宣告成可為 null（例如 `int?`、`Guid?`），否則啟動失敗並拋出 `MetadataException`（指出該 `Repeater`、子欄位與型別）；`string` 與只有 getter 的計算屬性不受此限。這是為了避免省略該欄位時自動落為型別預設值，導致 `Required` 永遠不會觸發、空白列也無法被丟棄。
- **`Guid?` 子欄位的 `Guid.Empty`**：標註 `Required` 的 `Guid?` 子欄位若值為 `Guid.Empty` 會視為缺漏，回傳 `Repeater field '{field}' row {N}: '{sub}' is required.`；若某一列只有 `Guid.Empty` 是唯一的非 null 值，該列會被視為空白列而丟棄。
- **不可翻譯**：子欄位不可設為可翻譯，其屬性型別同樣依各介面規範檢查。
- **允許的子欄位介面**（範圍較單一值介面窄）：`Text`、`Textarea`、`Markdown`、`Code`、`Slug`、`Email`、`Url`、`Color`、`Phone`、`Number`、`Slider`、`Rating`、`Boolean`、`Checkbox`、`Date`、`Time`、`DateTime`、`Select`、`Radio`。
- **禁止的子欄位介面**：巢狀 `Repeater`、`RichText`、`Json`、`KeyValue`、`File`、`Image`、`Files`、`Password`、`Hidden`、`Uuid`、`Divider`。

### 媒體與檔案

| 介面 | CLR 型別 | 資料庫欄位 | 後台編輯器 |
|---|---|---|---|
| `File` | `Guid`／`Guid?` | CLR 預設 | `FileField` |
| `Image` | `Guid`／`Guid?` | CLR 預設 | `FileField` |
| `Files` | `List<Guid>` | JSON | `FilesField` |

`File` 與 `Image` 共用 `FileField`，`Image` 額外提供圖片預覽。寫入時會檢查檔案 ID：呼叫端需有 `file` 的讀取授權，且該檔案必須存在（見[第 8 章〈連結的寫入要求〉](08-relations.md#連結的寫入要求)）。若關聯的檔案日後被永久清除，管理後台的 picker 會退回顯示原始 ID。

### 顯示用與識別碼

| 介面 | CLR 型別 | 資料庫欄位 | 後台編輯器 |
|---|---|---|---|
| `Hidden` | 單一值或結構化型別（不含 `object`） | 依型別；結構化型別存 JSON | `ReadonlyField` |
| `Divider` | 單一值型別，或掛 `IsIgnore = true` | 依型別；`IsIgnore` 則無欄位 | `DividerField` |
| `Uuid` | `Guid`／`Guid?` | CLR 預設 | `ReadonlyField` |

- `Hidden` 介面接受的單一值型別包含 `string`、數值型別、`bool`、`DateTime`、`Guid`、其可為 null 形式與 `byte[]`；`Divider` 接受相同集合，但不含 `byte[]`。
- 請區分 `FieldInterface.Hidden` 與 `[CmsField(Hidden = true)]`：前者是渲染唯讀顯示元件的介面型別，後者則是可套用於任何介面的隱藏旗標（詳見〈必填、唯讀、隱藏與系統欄位〉）。
- `Divider` 會忽略屬性值，實務上通常搭配 `[SugarColumn(IsIgnore = true)]` 避免建立實際資料表欄位。`Uuid` 僅供唯讀顯示 GUID。

### 清單欄位與 GraphQL 的排除

管理後台的清單頁最多顯示 6 欄，僅從非系統、非隱藏、且介面具備清單欄位格式化器的欄位中挑選；若 `DefaultDisplayField` 符合條件則固定排在第一欄，其餘依 API 回應的欄位順序排列。

- **不會出現在後台清單的介面**（無清單格式化器）：`Password`、`Markdown`、`Code`、`RichText`、`Divider`、`File`、`Image`、`Files`、`Hidden`、`Uuid`。若整個集合僅使用這些介面，清單畫面將沒有可顯示的欄位。
- **完全排除於 GraphQL schema 的介面**：`Hidden`、`Divider`、`Password`。

## 屬性怎麼決定欄位

以下規則與啟動驗證常提到五組分類術語，先統一界定如下：

- **`ColumnShape`**：僅有三個成員——`LongText`、`TimestampWithTimeZone` 與 `Timestamp`，不包含數值專用的欄位形狀。
- **多值介面**：`MultiSelect`、`CheckboxGroup`、`Tags`、`KeyValue`、`Files`、`Repeater` 六種介面，其值一律存為單一 JSON 欄位。
- **單一值介面**：除多值介面、`Hidden` 與 `Json` 以外的所有介面。
- **單一值型別**：`string`、`bool`、`int`、`long`、`decimal`、`double`、`float`、`Guid`、`DateTime`、`byte[]`，以及上述值型別的 `Nullable<T>`。
- **結構化型別**：不屬於基本型別、列舉、`string`、`decimal`、`Guid`、日期時間或 `byte[]` 的型別，例如 `List<>`、`HashSet<>`、`Dictionary<,>`、陣列、自訂類別與結構。

屬性上的宣告同時決定資料庫欄位定義，以及未明寫 `MaxLength` 時的預設輸入長度上限：

| 屬性宣告 | 建出的資料庫欄位 | 預設 `MaxLength` |
|---|---|---|
| 一般 `string` | `varchar(255)` | 255 |
| 長文字介面上的 `string` | 長文字 | 不限 |
| 多值介面 | 長文字（存 JSON） | 不適用 |
| `Hidden` 上的結構化型別屬性 | 長文字（存 JSON） | 不適用 |
| `[ColumnShape(ColumnShape.LongText)]` | 長文字 | 不限 |
| `[SugarColumn(Length = n)]` | `varchar(n)` | `n` |
| `[SugarColumn(ColumnDataType = "t", Length = n)]` | 型別 `t`，長度 `n` | `n` |
| `[SugarColumn(ColumnDataType = "t")]` | 型別 `t`（照字面） | 不限 |
| 結構化型別加 `[SugarColumn(IsJson = true)]` | 長文字（存 JSON） | 不適用 |

說明如下：

- **長文字介面**：`Textarea`、`RichText`、`Markdown`、`Code`、`Json`。
- **`varchar` 在 SQL Server**：`varchar(255)` 與 `varchar(n)` 在 SQL Server 上一律建立為 `nvarchar`。
- **「不限」與「不適用」**：「不限」表示沒有預設長度上限；「不適用」表示屬性非 `string`，不能設定 `MaxLength`（相同宣告用於 `string` 時則為「不限」）。
- **長文字介面搭配 `Length`**：在長文字介面上單獨寫 `Length` 不生效，必須同時搭配 `ColumnDataType`（即 `[SugarColumn(ColumnDataType = "t", Length = n)]`）才會套用。
- **顯式 `ColumnDataType`**：設定 `ColumnDataType` 後，整個欄位定義由開發者自行負責。寫在型別字串內的長度（例如 `varchar(500)`）不會被解析為欄位寬度；如需指定寬度，請另外設定 `Length`。

### 啟動時被擋的宣告

當屬性上的宣告彼此矛盾，或屬性型別與介面／欄位形狀不符時，主機在任何環境下都會於啟動階段直接中止並拋出 `MetadataException`，訊息會指出類別、屬性與錯誤宣告：

| 衝突的宣告 | 修正方式 |
|---|---|
| 多值介面、`IsJson = true` 或結構化型別搭配形狀／欄位型別 | 移除 `[ColumnShape]` 或 `ColumnDataType` |
| 單一值介面上的結構化型別屬性 | 改用多值介面或 `Hidden` |
| `Json` 介面上非 `string` 屬性 | 將屬性宣告為 `string` |
| `object`，或巢狀包含 `object`／無型別集合的型別 | 改宣告為具體型別 |
| 同時指定 `[ColumnShape]` 與 `ColumnDataType` | 兩者僅保留其一 |
| `Nullable<T>` 或 `string?` 搭配 `IsNullable = false` | 屬性改為不可為 null，或移除 `IsNullable = false` |
| 屬性型別不屬於該介面接受的清單 | 改宣告符合的型別，或更換介面 |
| 任何介面都不接受的屬性型別 | 見〈不支援的屬性型別〉 |
| `ColumnDataType` 與屬性型別衝突 | 見〈與屬性型別衝突的欄位型別〉 |
| 單一值型別屬性標註 `IsJson = true` | 移除 `IsJson` |
| `[ColumnShape(LongText)]` 用於非 `string` 屬性 | 移除形狀，或改為 `string` |
| `Timestamp`／`TimestampWithTimeZone` 用於非 `DateTime` | 移除形狀，或改為 `DateTime` |
| `MultiSelect`／`CheckboxGroup` 缺少 `[CmsOptions]` | 補上 `[CmsOptions]` 列出選項 |

補充細節：

- **精確 CLR 型別匹配**：例如 `Tags` 必須為 `List<TagItem>`（宣告 `List<string>` 會被擋下），`string[]` 或 `IList<string>` 也不能取代 `List<string>`。錯誤訊息會列出目前型別、該介面可接受的型別，以及支援該型別的介面。
- **`IsJson` 與結構化型別**：單一值介面上的結構化型別無論是否標註 `IsJson` 都會被拒絕；多值介面與 `Hidden` 上的結構化型別自動存為 JSON，無須標註 `IsJson`。

::: info 說明：宣告檢查的套用範圍
- 上述檢查（含下文兩節）涵蓋集合、翻譯實體與 junction payload 上的 `[CmsField]` 屬性；`[ColumnShape]` 搭配長文字介面照常可用。
- `Nullable<T>` 與 `string?` 對應可為 null 欄位的推斷規則見[第 5 章](05-collections.md)；`List<string>?` 與 `byte[]?` 等其他可為 null 參考型別不在此項檢查範圍內。
- `Repeater` 子欄位儲存於父層的 JSON 欄位內，沒有獨立資料表欄位，因此會略過欄位宣告檢查（`[ColumnShape]`、`ColumnDataType`），但仍會執行介面型別相容性與 `object`／無型別容器檢查。
- 標註 `[SugarColumn(IsIgnore = true)]` 的屬性不受上述宣告檢查約束（若 `Repeater` 標註了它，其子欄位型別也不會受檢），但 GraphQL 對 `Repeater` 必須具備可寫子欄位的要求仍照常套用（見[第 5 章](05-collections.md)）。
:::

### 與屬性型別衝突的欄位型別

下表的 `ColumnDataType` 同樣讓主機啟動失敗（`Nullable<T>` 視同 `T`）。未列入下表的自訂型別名稱（例如 `timestamp with local time zone`）則照常放行：

| 屬性型別 | 禁止的 `ColumnDataType` | 建議改法 |
|---|---|---|
| `DateTime` | `timestamptz`、`timestamp with time zone`、`datetimeoffset` | 改用 `ColumnShape`，移除 `ColumnDataType` |
| `int` | `bigint` | 屬性改 `long`，或移除 `ColumnDataType` |
| `int` | `smallint` | 移除 `ColumnDataType`，或改用 `int` |
| `long` | `int`、`integer` | 屬性改 `int`，或移除 `ColumnDataType` |
| `long` | `smallint` | 移除 `ColumnDataType`，或改用 `bigint` |
| `int`、`long` | `tinyint(1)` | 改寫不帶長度的 `tinyint`，或移除 |
| `decimal` | `real`、`float`、`float4`、`float8` | 改用 `decimal(18,4)`，或移除 |
| `decimal` | `double`、`double precision` | 改用 `decimal(18,4)`，或移除 |
| `decimal` | 不帶括號的 `decimal`、`numeric`、`dec`、`fixed` | 明寫精度與小數位數，或移除 |
| `bool` | `varchar`、`nvarchar`、`char`、`nchar` | 移除，或改用 `boolean`／`bit` |
| `bool` | `character`、`character varying`、`bpchar` | 移除，或改用 `boolean`／`bit` |
| `bool` | `text`、`ntext`、`tinytext`、`mediumtext`、`longtext` | 移除，或改用 `boolean`／`bit` |

::: details 進階細節：型別名稱比對規則與各後端實測原因
#### 型別名稱比對方式
系統以單字為單位、不分大小寫比對 `ColumnDataType`：

- 括號內的長度或精度預設略過，但有兩項例外：`tinyint` 僅在帶 `(1)` 時被擋；`decimal`、`numeric`、`dec`、`fixed` 僅在**沒有括號**時被擋。
- 以中括號、雙引號或反引號完整包覆的片段視為單一單字（因此 `[bigint]` 等同 `bigint`，`"int custom"` 不等同 `int`）。
- `double precision` 視為 `double`；`character varying` 視為 `character`。
- 名稱後方的額外字詞依下表判定：

| 後接字詞 | 接於哪些名稱後方 | 判定結果 |
|---|---|---|
| `unsigned`、`zerofill` | `real`、`float`、`double` | 欄位修飾（如 `float unsigned` 視為 `float`） |
| `unsigned`、`zerofill` | `decimal`、`numeric`、`dec`、`fixed` | 欄位修飾 |
| `unsigned`、`zerofill` | 其他名稱 | 視為不同型別（如 `int unsigned` 非 `int`） |
| `array` 或中括號（如 `int[]`） | 任何名稱 | 視為不同型別 |
| 其他字詞（如 `not null`） | 任何名稱 | 欄位修飾（如 `bigint not null` 視為 `bigint`） |

#### 各類衝突背後的實測行為

1. **`DateTime` 與時區欄位（PostgreSQL 17／SQL Server 2022，主機時區 UTC+8 與 UTC）**：
   使用 `[ColumnShape(ColumnShape.TimestampWithTimeZone)]`（見[日期時間](#日期時間)）才能在 PostgreSQL 與 SQL Server 正確以 UTC 時刻讀寫。沒有形狀時，資料庫僅取時鐘數值（PostgreSQL 依伺服器時區解讀，SQL Server 當作 UTC），會導致：
   - PostgreSQL 伺服器時區非 UTC（例如 `Asia/Taipei`）時，`Kind = Utc`（包含 API JSON 請求解析出的日期時間）與 `Kind = Unspecified` 會存成錯誤時刻（UTC 05:06 被存為前一天 UTC 21:06）；僅在 PostgreSQL 伺服器為 UTC 或使用 SQL Server 時正常。
   - 由伺服器端程式碼（hook、攔截器、seed）寫入的 `Kind = Local` 值，在 SQL Server 與 UTC 時區的 PostgreSQL 上會偏移主機時差（UTC+8 主機上的本地 13:06／UTC 05:06 會被存成 UTC 13:06）。
   - PostgreSQL 每次讀回都會將該欄位回傳為 `Kind = Local`（使用形狀則回傳 `Kind = Utc`），導致與 `DateTime.UtcNow` 比對時出錯。
   - 在 SQL Server 上，同一服務行程中對該欄位與一般無時區 `DateTime` 欄位執行 facet（不論先後順序），會彼此引發綁定錯誤而失敗。
   （除第二點需由伺服器端程式碼寫入外，其餘三點皆會在一般 API 寫入時發生。）

2. **整數寬度不符**：
   `bigint`、`int`（同義詞 `integer`）與 `smallint` 在 SQL Server 上由 ORM 讀取快取共用同一項目。若整數屬性對應不同寬度的欄位，在 SQL Server 上同一個行程若先對符合屬性寬度的欄位執行過 facet，該欄位的 facet 就會失敗（讀取與篩選仍正常）。雖然僅 SQL Server 會觸發，但啟動檢查在所有後端統一執行。`tinyint` 對應其他讀取型別，而 `mediumint`、`int2`、`int4`、`int8` 不存在於 SQL Server，故皆放行。

3. **MySQL／MariaDB 的 `tinyint(1)`**：
   MySQL 驅動程式在 MySQL 與 MariaDB 上都會將 `tinyint(1)` 讀為布林值：`int` 或 `long` 存入 `7` 時，讀取與 facet 皆回傳 `1`（僅篩選 `7` 仍可命中該列）。請改寫不帶長度的 `tinyint`。

4. **`decimal` 搭配二進位浮點數**：
   在 PostgreSQL 17、SQL Server 2022、MySQL 8.4 與 MariaDB 11.8 上實測：單精度（PostgreSQL／SQL Server 的 `real`、MySQL／MariaDB 的 `float`）會將 `12345.6789` 捨入為 `12345.68` 或 `12345.7`；雙精度會將 `12345678901234.5678` 捨入為 `12345678901234.6`，連帶使篩選筆數、facet 分組與加總失準。不指定 `ColumnDataType` 時，`decimal` 在 SQL Server、MySQL 與 MariaDB 預設為 `decimal(18,4)`，在 PostgreSQL 為不限精度的 `numeric`。另需注意，在 SQLite 上無論怎麼宣告（包含預設與 `decimal(18,4)`），有效位數超過 15 位的 `decimal` 讀回時皆會捨入至 15 位（`12345678901234.5678` 變為 `12345678901234.6`），篩選與加總亦會受影響。

5. **未帶精度與小數位數的 `decimal`／`numeric`／`dec`／`fixed`**：
   在 MySQL 與 MariaDB 上會建立為 `decimal(10,0)`，在 SQL Server 上 `numeric` 與 `dec` 的小數位數為 0，導致 `12345.6789` 讀回為 `12346`（小數全數遺失）。儘管 PostgreSQL 的三者與 SQL Server 的 `decimal` 會保留小數，但啟動檢查在各後端一致執行。顯式加上括號（如 `decimal(18,4)`，後方可接 `unsigned`／`zerofill`）即可通過並照寫建立。

6. **`bool` 搭配字串欄位**：
   值會存成 `0`／`1`（PostgreSQL 為 `false`／`true`）。即使資料庫允許寫入，讀取該列與執行 facet 在 SQLite、PostgreSQL、SQL Server、MySQL 與 MariaDB 全數失敗，在 PostgreSQL 上篩選也會失敗。若需明寫型別，PostgreSQL、MySQL、MariaDB 請寫 `boolean`，SQL Server 請寫 `bit`，或直接省略 `ColumnDataType` 由框架自動挑選。
:::

### 不支援的屬性型別

以下型別（含各自的 `Nullable<T>`）沒有任何欄位介面支援，宣告在 `[CmsField]` 上將在啟動時遭到拒絕：

| 不支援的型別 | 建議改用 |
|---|---|
| `DateOnly`、`DateTimeOffset` | `DateTime`（搭配 `Date`、`Time` 或 `DateTime`） |
| `TimeOnly`、`TimeSpan` | `DateTime`（`Time`）或存文字的 `string`（`Text`） |
| `char` | `string` |
| 列舉（`enum`） | `string`（`Select`／`Radio` 搭配 `[CmsOptions]`） |
| `short`、`byte`、無號整數 | `int` 或 `long`（`Number`） |

此外，所有介面（含多值介面與 `Hidden`）皆禁止使用 `object` 與無型別容器，因為 `object` 讀回時會成為 JSON 節點而非原始值：

- 禁止型別本身為 `object`，以及任何深度下的型別參數（如 `Dictionary<string, object>`、`List<object>`）、陣列元素型別，或自訂類別／結構（含 `Repeater` 子型別）的公開屬性（不論有無 `[CmsField]`）出現 `object`。
- 禁止非泛型容器（`ArrayList`、`Hashtable`、`IList`，以及僅實作 `IEnumerable` 而未實作 `IEnumerable<T>` 的型別）；`string` 與 `byte[]` 不在此限。錯誤訊息會指出問題所在的確切位置。

### 存長文字與加寬既有欄位

- **儲存長文字**：請選用長文字介面，或在屬性上標註 `[ColumnShape(ColumnShape.LongText)]`。切勿撰寫 `[SugarColumn(ColumnDataType = "text")]`，使用 `ColumnShape` 才能在所有資料庫後端維持一致行為。
- **加寬既有資料表的欄位**：若修改宣告使欄位變寬，既有資料表必須另外撰寫一支包含 `Alter.Column` 的 migration，否則 `migrate:check` 會將寬度不符報為錯誤。反之，調低 `MaxLength`，或在既有欄位本來就足夠寬的情況下補上 `[SugarColumn(Length = n)]`，則不需要 migration。

## `MaxLength` 的行為

`MaxLength` 以 UTF-16 code unit 計算，管理後台輸入框（會綁定至原生 `maxlength` 屬性）與伺服器寫入驗證皆以此為準，超過上限時回傳 `400`。

未指定（或設為 `0`）時，預設上限依〈屬性怎麼決定欄位〉表格決定，且與介面無關——例如 `Hidden` 介面上的 `string` 與 `Text` 一樣預設上限為 255。若表格中標示「不限」的欄位需要加上限制，可在 `[CmsField]` 明確設定 `MaxLength`。

啟動階段會對 `MaxLength` 執行以下檢查（範圍涵蓋集合、翻譯實體與 junction payload）：

- **負值或用於非 `string` 屬性**：拋出 `MetadataException`。
- **超過資料庫欄位寬度**：拋出 `MetadataException`，訊息會指出類別、屬性、`MaxLength` 與實際欄位寬度；等於或小於欄位寬度則合法。
- **略過寬度比對的情況**：無欄位寬度上限的屬性（表格中「不限」與「不適用」列）、`Repeater` 子欄位，以及標註 `[SugarColumn(IsIgnore = true)]` 的屬性。

若需儲存比預設寬度更長的內容，請參閱〈存長文字與加寬既有欄位〉。

## 必填、唯讀、隱藏與系統欄位

### 必填（`Required`）

- 建立時必須帶入該欄位（不可為 null 的值型別欄位在建立時若省略，且寫入攔截器執行後仍為預設值也會驗證失敗）；更新時則針對合併後的實體檢查（細節見[第 5 章：定義集合](05-collections.md)）。
- `MultiSelect`、`CheckboxGroup`、`Tags`、`Files`、`KeyValue` 與 `Repeater` 在寫入清理後若為空，前後端皆不通過必填檢查；只有 `Json` 介面接受空的 `[]` 或 `{}`。
- `RichText` 內容經清理後若在視覺上為空白，會先轉為 `null` 再執行 `Required` 檢查，因此看似有標籤的內容仍可能未通過必填檢查；`<img>` 與 `<hr>` 視為有效內容。
- 建立時會優先回報 `Required` 錯誤；更新時若請求 body 同時違反長度或結構驗證，則會先回報長度／結構錯誤。

### 唯讀（`ReadOnly`）與系統欄位

- **`ReadOnly = true`**（可讀不可寫）：
  - **API 與 GraphQL**：建立、更新與還原時，請求傳入的對應鍵會被直接忽略（即使該欄位同時是多對一關聯的外鍵亦同）；GraphQL 的建立與更新輸入也不會列出該鍵。
  - **建立時的初始值**：建立項目時會寫入屬性的初始值（例如 `public string Source { get; set; } = "import";` 會寫入 `import`，無初始值則存該型別預設值），除非由寫入攔截器另外指定。
  - **後台表單行為**：管理後台輸入框也會停用。表單不會對使用者無法編輯的欄位（`ReadOnly = true`、`Hidden` 介面、`Uuid` 介面）執行必填或長度檢查，也不會顯示必填星號；因此同時標註 `Required` 與 `ReadOnly` 的欄位，只要透過初始值或寫入攔截器填入即可正常儲存。
- **系統稽核欄位**：四個稽核欄位由掃描器自動註冊為唯讀系統欄位（時間欄位使用 `DateTime` 介面，使用者欄位使用 `Text` 介面）。建立時由框架填寫四個欄位，更新時僅更新 `UpdatedAt` 與 `UpdatedBy`，用戶端傳入的任何值都會被忽略。讀取時照常回傳，但不會出現在後台表單與清單中。

### 隱藏欄位（`Hidden = true`）

`[CmsField(Hidden = true)]` 可套用於任何介面（例如範例的 `Article.InternalNote` 是設為隱藏的 `Text` 欄位），其效果如下：

- **全面隱藏讀取與查詢**：從 `GET /api/schema`、GraphQL schema、項目讀取回應、查詢語法（Query DSL）允許欄位與搜尋白名單、集合的 `translation.fields` 清單，以及對外回傳的版本快照中完全移除（資料庫的原始快照列仍保留該值以供還原）。
- **兼作多對一外鍵時**：
  - **無法以欄位名稱存取**：GraphQL 建立／更新／篩選輸入皆不列出它；REST 的 `filter`、`sort`、`fields`、`facets`、`aggregate` 對它一律回傳 `Unknown field`。
  - **關聯本身照常運作**：`deep` 展開、經由 `relation.field` 的篩選與排序、對關聯做 facet 皆正常運作，`GET /api/schema` 的關聯資訊仍會列出 `foreignKey` 名稱。

::: danger 重要安全提醒
`[CmsField(Hidden = true)]` **不是寫入權限邊界**！REST 的建立與更新寫入邏輯不會檢查 `Hidden`，任何已知欄位名稱的用戶端仍可正常寫入該欄位。若欄位必須禁止用戶端修改，請務必同時搭配 `ReadOnly = true`。
:::

### 寫入時的自動整理

寫入請求在寫入資料庫前會進行以下整理：

- **未知欄位**：請求 body 中不認識的鍵會被靜默忽略而不會報錯——拼錯欄位名稱仍會回傳成功，但該值不會寫入資料庫。
- **選項與標籤**：`MultiSelect` 與 `CheckboxGroup` 會去除重複值並保留首次出現者；`Tags` 會拒絕空白值並去除重複項。
- **檔案與 Repeater**：`Files` 會移除 `Guid.Empty` 與重複項目；`Repeater` 會移除整列空白的資料列，但若發生驗證錯誤，錯誤訊息中的列號仍依原始輸入順序（含被移除的空白列）從 1 起算。

## `RichText` 存下來的 HTML

所有透過 API 寫入的 `RichText` 內容——無論來自管理後台編輯器、直接呼叫 REST／GraphQL，或外部腳本——都會經過同一個伺服器端 sanitizer（`GanssHtmlSanitizer`）。標籤、屬性與 URL scheme 各自採用白名單管理，不在白名單內的一律移除；移除標籤時會連同其整個子樹一併清除（編輯器側的對應注意事項請參閱[第 19 章：後台客製化](19-admin-customization.md)）。

- **標籤白名單**：基本文字格式、`h2` 起的標題、連結、圖片、簡易表格、`sub`／`sup` 與 `span`（不包含 `h1` 與 `div`）。
- **URL scheme 白名單**：絕對網址僅允許 `http`、`https` 與 `mailto`，相對路徑（例如編輯器上傳的圖片）照常保留。若網址遭拒絕，僅會移除該屬性，不會刪除整個元素。

### 連結的 `target` 與 `rel`

`rel` 不會直接保留用戶端輸入的值，而是由伺服器依 `target` 自動推導：

| 輸入內容 | 實際儲存內容 |
|---|---|
| `<a href="…" target="_blank">` | `<a href="…" target="_blank" rel="noopener">` |
| 其他任何 `target` 寫法 | `<a href="…">` |

只有完全符合、區分大小寫的 `_blank` 會被保留；`_Blank`、`_self`，或是 `href` 已被移除的連結，都會同時移除 `target` 與 `rel`。雖然 `target` 也在全域屬性白名單中，但僅對 `<a>` 有效，其他任何元素上的 `target` 一律會被清除。

### 圖片的 `width` 與 `height`

- **`width`**：僅允許保留在 `<img>` 上，且值必須完整符合正規表示式 `\A[1-9][0-9]{0,4}\z`（1 至 5 位數、無前導零的純像素整數，不含單位、百分比或空白）。其他元素上的 `width` 一律清除。
- **`height`**：不在白名單內，任何來源的 `height` 屬性都不會被儲存。若同時輸出寬高並搭配 `max-width: 100%` 的版面樣式，圖片會變形壓扁；前端渲染 `RichText` 圖片時只需設定 `max-width: 100%` 且不限制高度，單靠保留的 `width` 即可維持原比例縮放。

::: info 說明
上述規則皆集中於 `GanssHtmlSanitizer` 中實作。若你的專案希望允許 `noreferrer`、百分比寬度或保留 `height`，請直接修改該 sanitizer 類別，而非編輯器對話框。同一個 sanitizer 也負責正規化表格的 `<thead>`，詳見[第 19 章](19-admin-customization.md)。
:::

## 新增自訂欄位編輯器

以下示範如何將 `Color` 介面預設的 `TextField` 替換為原生的色票選擇器。每個欄位編輯器元件都遵守統一的 props 與 event 介面：接收 `field`（已解析的欄位 metadata）、`modelValue`（表單目前的值）與可選的 `disabled`，值變更時發出 `update:modelValue`：

```ts
defineProps<{ field: FieldMeta; modelValue: unknown; disabled?: boolean }>()
defineEmits<{ (e: 'update:modelValue', v: unknown): void }>()
```

**步驟 1：建立元件**——新增 `frontend/src/components/fields/ColorSwatchField.vue`： <!-- citation-guard:allow: 本段步驟要讀者自己建立的檔案 -->

```vue
<script setup lang="ts">
import { Input } from '@/components/ui/input'
import type { FieldMeta } from '../../types/schema'

defineProps<{ field: FieldMeta; modelValue: unknown; disabled?: boolean }>()
const emit = defineEmits<{ (e: 'update:modelValue', v: unknown): void }>()

// 原生 color input 使用「#rrggbb」格式；欄位仍為空值時回退到黑色。
function onPick(e: Event): void {
  emit('update:modelValue', (e.target as HTMLInputElement).value)
}
</script>

<template>
  <div class="flex items-center gap-2">
    <input
      type="color"
      :value="(modelValue as string) || '#000000'"
      :disabled="disabled"
      class="border-input h-9 w-12 shrink-0 cursor-pointer rounded-md border p-0.5"
      @input="onPick"
    />
    <Input
      :model-value="(modelValue as string)"
      :disabled="disabled"
      :maxlength="field.maxLength ?? undefined"
      @update:model-value="(v) => emit('update:modelValue', v)"
    />
  </div>
</template>
```

**步驟 2：向 registry 註冊**——修改 `frontend/src/lib/fieldTypes/registry.ts` 中 `color` 項目的元件。其他設定（預設值、剖析、序列化、清單格式化器）沿用純字串欄位行為即可：

```ts
import ColorSwatchField from '../../components/fields/ColorSwatchField.vue'
// …
color: def({ component: ColorSwatchField, listColumn: asString }),
```

`FieldInput.vue` 會依 `field.interface` 查詢 registry，因此所有集合的 `Color` 欄位都會自動套用新編輯器，無需逐集合設定。

**步驟 3：檢視結果**——重啟前端開發伺服器，開啟任一包含 `Color` 欄位的項目，輸入框旁即會顯示色票選擇器。

::: tip 提示：編輯器實作細節
- **fallthrough `id` 屬性**：`FieldInput.vue` 會以 fallthrough attribute 方式轉發 `id`（不在編輯器 prop 清單中）。若元件的根元素是原生表單控制項，會自動接住該 `id` 與外層 `<label>` 配對；若根元素是外包 `div`，`id` 會落在 `div` 上而無法對應內部控制項，需自行處理標籤關聯。
- **空白值送出慣例**：數值、布林與 `Uuid` 等非字串欄位（`number`、`slider`、`rating`、`boolean`、`checkbox`、`uuid` 等）留白時送出 `null`；文字類介面刻意送出空字串 `""`，才能確實清空欄位內容。
:::

::: warning 注意：新增全新 `FieldInterface` 成員
`frontend/src/lib/fieldTypes/types.ts` 中的 `FieldInterface` 聯集型別是封閉集合。若不只是替換既有介面的編輯器，而是要新增全新的 `FieldInterface` 成員，必須同步更新後端 `FieldInterface` enum、前端聯集型別與 registry 各處。前後端的 schema 契約測試會雙向攔截不同步的情況（後端新增而前端未跟上，或前端留有過期項目）。

若需重新產生契約測試比對用的快照，可執行一次帶有 `UPDATE_SCHEMA_SNAPSHOT=1` 的後端測試，並於完成後立即清除該環境變數，避免後續無關測試意外改寫快照而非驗證快照。
:::

## 接下來

挑選好欄位介面與型別之後，下一步是為欄位加入多語系翻譯支援——請繼續閱讀[第 7 章：多語內容](07-i18n.md)。
