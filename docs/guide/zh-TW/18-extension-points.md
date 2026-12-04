# 18. 擴充點

StruoCMS 將搜尋引擎串接、寫入後通知、項目商業規則、自訂刪除、檔案儲存、領域錯誤與 GraphQL schema 擴充皆留為明確的擴充介面，讓 fork 在不修改核心程式碼的前提下接入自己的實作。

`search=` 的語法與內建 `LIKE` 掃描見[第 10 章：查詢：過濾、排序、分頁](10-query-basics.md)；版本紀錄與軟刪除規則見[第 9 章：版本紀錄與軟刪除](09-revisions-and-trash.md)。

## 擴充點在架構中的位置

本章涵蓋的擴充機制位於[第 2 章：系統架構](02-architecture.md)「什麼可以換、什麼不能換」所述的替換層。核心預設僅提供永遠不處理搜尋的 `NullSearchProvider` 與沒有監聽者的派送器 `ItemChangeNotifier`；fork 只需實作對應介面並完成 DI 註冊（或設定回呼），無需改動核心專案。

| 擴充點 | 用途 | 註冊方式 |
|---|---|---|
| `ISearchProvider` | 接手 `search=` 查詢 | 單一覆蓋（`TryAdd`） |
| `IItemChangeListener` | 寫入後下游通知 | 多個累加 |
| `IItemWriteInterceptor` | 通用寫入路徑的商業規則 | 多個累加 |
| `ICollectionDeleteHandler` | 取代特定集合的刪除流程 | 第一個符合者生效 |
| `IFileStorage` | 自訂檔案位元組儲存後端 | 單一覆蓋（`TryAdd`；`custom` 時必填） |
| `IXmlEncryptor` | 自訂 DataProtection 金鑰加密 | 覆蓋 `KeyManagementOptions` |
| `StruoDomainException` | 自訂 4xx 領域錯誤回應 | 繼承類別直接拋出 |
| `ConfigureGraphQl` | 擴充 GraphQL 查詢與變更 | `AddStruoCms` 回呼 |

## 服務註冊與覆蓋規則

fork 擁有自己的 `Program.cs`。核心透過兩個呼叫完成組裝：`builder.AddStruoCms()` 註冊所有核心服務，`app.UseStruoCmsAsync()` 建立請求管線並執行啟動檢查。fork 的自訂服務統一註冊於兩者之間（即 `AddStruoCms()` 之後）。

以下為 `src/Struo.Api/Program.cs` 的核心節錄（完整檔案另包含 bootstrap logger 與啟動錯誤處理）：

```csharp
var cli = MigrationCli.Parse(args);
var builder = WebApplication.CreateBuilder(cli.HostArgs);

builder.AddStruoCms();
builder.Services.AddScoped<ISearchProvider, MySearchProvider>();
builder.Services.AddScoped<IItemChangeListener, MyIndexer>();

var app = builder.Build();
if (await app.TryRunStruoCommandAsync(cli)) return;
await app.UseStruoCmsAsync();
await app.RunAsync();
```

::: warning 注意：設定載入順序與替換契約
- **設定來源須在 `AddStruoCms()` 之前加入**：`AddStruoCms()` 執行時會立即讀取設定以掃描 `Struo:ContentAssemblies`。自訂設定來源（例如 Azure Key Vault）必須先加入 `builder.Configuration`，否則掃描階段讀取不到。
- **覆蓋核心預設**：寫在 `AddStruoCms()` 之後的註冊一律覆蓋核心預設。此外，核心對 `ISearchProvider`、`IItemChangeNotifier`、`IHtmlSanitizer`、`IPasswordHasher`、`IFileAccessPolicy` 與 `IFileStorage` 皆使用 `TryAdd`，即使寫在 `AddStruoCms()` 之前也會被保留。
- **替換安全敏感介面時必須遵守契約**：
  - `IPasswordHasher`：必須相容驗證既有的 Argon2id 雜湊，且採常數時間比對。
  - `IHtmlSanitizer`：防止富文字欄位遭注入指令碼的唯一伺服器端防線。
  - `IFileAccessPolicy`：負責把關檔案下載權限。
:::

## 搜尋提供者：`ISearchProvider`

`ISearchProvider` 讓 fork 接入 Meilisearch、Elasticsearch、PostgreSQL 全文搜尋或其他搜尋引擎，由外部引擎回傳候選項目 id 來回應 `search=`，核心不需了解底層索引型態。

### 最小實作與註冊

以下範例僅對 `article` 集合轉交給自訂索引 `IMyIndex`（fork 自行提供的客戶端型別），其餘集合回傳 `NotHandled` 交由內建 `LIKE` 掃描處理：

```csharp
using Struo.Application.Search;

public sealed class MySearchProvider(IMyIndex index) : ISearchProvider
{
    public async Task<SearchOutcome> SearchAsync(SearchRequest request, CancellationToken ct = default)
    {
        if (request.Collection != "article") return SearchOutcome.NotHandled;

        IReadOnlyList<string> ids = await index.LookupAsync(request.Term, request.Locale, ct);
        return SearchOutcome.Candidates(ids);   // 空清單代表「已處理、零筆命中」
    }
}
```

在 `Program.cs` 的 `AddStruoCms()` 之後註冊：

```csharp
builder.Services.AddScoped<ISearchProvider, MySearchProvider>();
```

### 契約與查詢組合

`ISearchProvider` 僅有一個方法：`Task<SearchOutcome> SearchAsync(SearchRequest request, CancellationToken ct = default)`。

- **`SearchRequest` 成員**：
  - `Collection`：集合的正式 camelCase 名稱（已正規化，不受 REST 路由大小寫影響）。
  - `Term`：`search=` 的原始字串（不裁切空白、不轉小寫）。
  - `Locale`：本次查詢的生效語言（有帶 `locale=` 用該值，否則用站台預設，即使集合無翻譯也會計算）。
  - `SearchableFields`：核心算出的 `Searchable` 且非 `Hidden` 欄位清單（僅供參考，提供者可自由依自身索引查詢）。
- **`SearchOutcome` 兩種狀態**（透過 `Handled` 與可為 `null` 的 `Ids` 讀取）：
  - `SearchOutcome.NotHandled`：退回核心內建的 `LIKE` 掃描（內建 `NullSearchProvider` 恆回傳此值）。
  - `SearchOutcome.Candidates(ids)`：直接以候選 root id 取代 `LIKE` 搜尋。**空清單 `Candidates([])` 代表「已處理但零筆命中」**，而非退回 `LIKE`；傳入 `null` 會立即拋出例外。
- **呼叫時機與組合規則**：
  - 僅在「清單查詢」且 `search=` 非空白時呼叫一次；單筆 `GET` 與關聯展開絕不呼叫。
  - 候選集會與 `filter` 以 AND 組合，並受 `deleted=` 模式約束（垃圾桶資料列不會被候選集繞過）；結果順序由 `sort=`（或預設排序）決定，不受候選集順序影響。
  - 集合層級的讀取權限在呼叫提供者之前即已完成檢查（候選 id 無逐列授權）；清單本身、所有 facet 與彙總共用同一份候選集（見[第 11 章](11-query-advanced.md)）。
- **註冊位置與覆蓋**：核心以 `TryAdd` 註冊預設，fork 在 `AddStruoCms()` 前後註冊皆優先。實作類別只需放在 `Struo.Api` 參照的組件中，不需加入 `Struo:ContentAssemblies`（該清單僅掃描 `[CmsCollection]`）。
- **生命週期建議**：此位置僅解析單一實作，建議使用 `Scoped` 或 `Transient`（除非完全無狀態，勿用 `Singleton`，避免捕獲 scoped 相依導致啟動失敗或跨請求污染）。索引同步請交由下一節的 `IItemChangeListener`。

::: warning 注意：候選 id 是信任邊界與引擎故障處理
- **信任邊界**：
  - **支援的主鍵與上限**：候選 id 會轉換為型別化 SQL 字面值組成 `id IN (…)`（非參數化），僅支援 `Guid` 與整數主鍵（`long`、`int`、`short`），數量上限為 `Query:MaxSearchCandidates`（見[第 4 章](04-configuration.md)）。
  - **違約錯誤行為**：無法解析的 id、不支援的主鍵型別或超過上限皆屬提供者違反契約，一律回傳 `500` `INTERNAL_SERVER_ERROR`（非 `400`），伺服器以 Error 等級記錄詳情，對外僅回傳遮罩後的通用訊息。
  - **去重與邊界防護**：重複 id 會靜默去重；候選 id 不經過查詢驗證器，驗證器亦會在請求開頭主動清空任何外部混入的候選欄位。
- **搜尋引擎故障**：當底層引擎斷線、逾時或索引不存在時，應拋出 `SearchUnavailableException`——REST 回傳 `503` `SEARCH_UNAVAILABLE`（[第 12 章](12-rest-conventions.md)），GraphQL 回傳 HTTP `200` 搭配同錯誤代碼（[第 14 章](14-graphql.md)），例外訊息（可能含內部主機名）僅記於伺服器日誌，不洩漏給用戶端。若希望優雅降級，提供者也可自行捕獲例外並回傳 `NotHandled` 退回 `LIKE` 掃描。
:::

## 寫入通知：`IItemChangeListener`

`IItemChangeListener` 讓 fork 在項目建立、更新、丟進垃圾桶、復原或永久清除之後，執行同步搜尋索引、發送 webhook 或清除快取等下游工作。

### 最小實作與註冊

以下範例將 `Trashed` 與 `Purged` 統一自外部搜尋索引移除：

```csharp
using Struo.Application.Changes;

public sealed class MyChangeListener(IMyIndex index) : IItemChangeListener
{
    public async Task OnChangedAsync(IReadOnlyList<ItemChange> changes, CancellationToken ct = default)
    {
        foreach (var change in changes)
        {
            // 丟進垃圾桶的列會被所有讀取過濾，因此一併自索引刪除
            if (change.Kind is ItemChangeKind.Purged or ItemChangeKind.Trashed)
                await index.DeleteAsync(change.Collection, change.Id, ct);
            else
                await index.UpsertAsync(change.Collection, change.Id, ct);
        }
    }
}
```

可註冊任意數量的監聽者，建議使用 `Scoped`；若改用 `Singleton`，建構式不可注入 scoped 相依：

```csharp
builder.Services.AddScoped<IItemChangeListener, MyChangeListener>();
```

### 契約與涵蓋範圍

`IItemChangeListener` 僅有一個方法：`Task OnChangedAsync(IReadOnlyList<ItemChange> changes, CancellationToken ct = default)`。`ItemChange` record 包含正式集合名稱 `Collection`、字串主鍵 `Id`（`Guid` 一律小寫）與變更類型 `Kind`：

| Kind | 觸發時機 |
|---|---|
| `Created` | 建立一筆項目 |
| `Updated` | 更新項目或還原版本（本質為更新） |
| `Trashed` | 移至垃圾桶，且實際影響至少一列 |
| `Restored` | 從垃圾桶復原，且實際影響至少一列 |
| `Purged` | 永久清除目標列與所有級聯刪除列 |

- **無異動不重複發送**：對已在垃圾桶的項目再丟一次垃圾桶，或對已上線的項目再復原，在 SQL 層級影響零列，不會發出通知。
- **永久清除的連動通知**：除了清除目標與級聯子列（`Purged`），任何外鍵被設為 `null` 的存活列以及因 junction 列移除而失去關聯的存活父列，都會收到 `Updated`（例如清除一個標籤時，所有原本掛上該標籤的存活文章都會收到 `Updated`）。已在垃圾桶的子列若外鍵被設為 `null` 則略過（日後復原時會收到 `Restored`）。同一列在同一次清除中若同時被設 `null` 又遭清除，僅以 `Purged` 出現一次。
- **協定與檔案一致性**：REST 與 GraphQL 共用同一寫入邏輯，通知完全一致；檔案上傳、丟進垃圾桶、復原與清除亦各自發出 `Created`、`Trashed`、`Restored`、`Purged`（見[第 15 章](15-files-and-media.md)）。
- **不涵蓋的寫入**：
  - 帳號／憑證／token／密碼／登入等專屬端點與站台設定會直接寫入專屬 store，不觸發監聽者（但透過通用項目 API 寫入 `user`、`role`、`permission`、`userRole` 照常觸發）。
  - 多對多關聯變更僅通知主動修改的那一側。
  - 繞過 API 的外部 ETL 或直接寫庫不會觸發通知。

::: warning 注意：執行時機、失敗規則、成本與遞迴風險
- **執行時機與請求延遲**：監聽者僅在交易 commit 後執行，且派送器 `ItemChangeNotifier` 會依註冊順序**同步等待**所有監聽者完成後才送出 HTTP 回應。派送固定使用 `CancellationToken.None`，不因用戶端中途斷線而取消。耗時或需要耐久保證的下游作業，請在監聽者內寫入自有佇列。
- **錯誤隔離**：每個監聽者皆在獨立 `try/catch` 中執行；任一監聽者拋出例外僅記錄 Error 日誌（含型別名稱、筆數與各 Kind 統計），不中斷其他監聽者、不重試也不向外拋出。
- **後續步驟仍可能失敗**：監聽者順利完成不代表請求必然成功（例如刪除 `user` 後還會執行 session 撤銷，復原後還會重讀資料列組裝回應）。
- **執行成本**：未註冊任何監聽者時，建立、更新、丟進垃圾桶與復原皆零額外開銷；清除則一律須先查詢受影響關聯列（每個指向它的 SetNull 關聯多一次型別化讀取，每個指向它的多對多 junction 多兩次），此為清除本身的固有成本。
- **無遞迴保護**：若監聽者內部再次透過通用路徑寫入項目（如寫入稽核紀錄），將觸發新一輪通知，設計時請自行避免無限循環。
:::

## 寫入攔截器：`IItemWriteInterceptor`

`IItemWriteInterceptor` 讓 fork 在通用寫入路徑中注入商業規則（例如自動產生 slug、跨欄位檢核、寫入稽核資料列或限制集合為唯新增），同時涵蓋 REST 與 GraphQL，無需修改 `ItemService`。核心對 `file`、`user` 與 `language` 的規則亦採此機制。

### 最小範例：自動產生 Slug

以下攔截器於建立 `article` 時自動由標題產生 slug：

```csharp
using System.Text.RegularExpressions;
using Struo.Application.Query;

public sealed class ArticleSlugInterceptor : IItemWriteInterceptor
{
    public bool AppliesTo(string collection) => collection == "article";

    public Task BeforeWriteAsync(ItemWriteContext context, CancellationToken ct)
    {
        if (context.Operation != ItemWriteOperation.Create) return Task.CompletedTask;

        var article = (Article)context.Entity;
        if (string.IsNullOrWhiteSpace(article.Slug))
            article.Slug = Regex.Replace(article.Title.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        return Task.CompletedTask;
    }
}
```

於 `Program.cs` 的 `AddStruoCms()` 之後累加註冊（同一集合可套用多個攔截器）：

```csharp
builder.AddStruoCms();
builder.Services.AddScoped<IItemWriteInterceptor, ArticleSlugInterceptor>();
```

### 契約與掛鉤時機

實作 `bool AppliesTo(string collection)`（接收正式集合名稱）並依需求覆寫以下三個預設為空操作的掛鉤：

| 掛鉤 | 執行時機 | 拋出例外的效果 |
|---|---|---|
| `BeforeWriteAsync` | 交易之外，body 合併進實體之後 | 拒絕寫入 |
| `InTransactionAsync` | 交易之內，列／關聯／翻譯寫畢後 | 整筆寫入回滾 |
| `AfterCommitAsync` | commit 之後、通知監聽者之前 | 交易已提交，錯誤仍會回傳呼叫端 |

`InTransactionAsync` 執行於擷取版本紀錄之前。三個掛鉤皆接收 `ItemWriteContext`：

- `Operation`：`Create`、`Update`、`Revert`、`Trash`、`Restore` 或 `Purge`（還原版本標記為 `Revert`）。
- `Meta`：集合 metadata。
- `Entity`：建立／更新／還原時為合併 body 後的實體（可在 `BeforeWriteAsync` 修改）；丟進垃圾桶／復原／清除時為既有資料列。
- `Id`：字串主鍵（建立的 `BeforeWriteAsync` 階段為 `null`）。
- `Existing`：更新與還原時的合併前舊資料列（僅當集合有適用攔截器時才載入；其餘操作為 `null`）。
- `BodyKeys` 與 `Body`：請求 body 頂層屬性名與 body 本體（丟進垃圾桶／復原／清除時為空／`null`）。
- `Changed`：於 `AfterCommitAsync` 中，若丟進垃圾桶或復原未實際異動資料列則為 `false`。

對於丟進垃圾桶、復原與清除：不存在的 id 不會進入攔截器；`BeforeWriteAsync` 帶著既有資料列與空 body 執行；`InTransactionAsync` 僅在資料列實際變動時執行；`AfterCommitAsync` 只要資料列存在即執行（請視需要檢查 `Changed`）。

::: details 進階細節：執行順序、驗證位置、例外對應與排除範圍
- **執行順序**：符合條件的攔截器依註冊順序執行（核心內建排最前）。單次寫入依序跑：所有 `BeforeWriteAsync` → 交易（含所有 `InTransactionAsync`）→ 所有 `AfterCommitAsync` → `IItemChangeListener`（若走刪除處理器路徑，則由處理器先通知監聽者，再執行 `AfterCommitAsync`）。
- **例外對應**：
  - `BeforeWriteAsync` 與 `InTransactionAsync`：拋出 `StruoDomainException` 或 `QueryException` 會回傳對應 4xx（`ConflictException` → `409`、`PermissionDeniedException` → `401`/`403`、`QueryException` → `400`，其餘未對應例外為 `500`）；在 `InTransactionAsync` 拋出例外會回滾整筆交易。
  - `AfterCommitAsync`：此時資料已 commit，拋出例外會略過後續的 `AfterCommitAsync` 掛鉤，但監聽者仍照常執行，最後例外仍傳回用戶端。其 `CancellationToken` 不綁定請求生命週期；請用於清快取等收尾工作並避免拋出例外。
- **建立時的驗證順序**：權限 → `Creatable` → body 結構 → `MaxLength` 與欄位驗證器 → `BeforeWriteAsync` → 純量 `Required` 檢查。
  - 掛鉤可替純量必填欄位補值（如上述 slug 範例），但列表型別必填欄位在掛鉤前即檢查而無法補值。
  - `ReadOnly` 欄位此時為類別初始值，掛鉤可覆寫。
  - **掛鉤寫入的值不再重跑 `MaxLength` 或欄位驗證器**，掛鉤須自行保證值合法。
- **不觸發攔截器的情境**：專屬端點（如 `POST /api/files`、`POST /api/users`）不經過 `ItemService`；級聯清除帶走的子列亦不跑攔截器（若需回應請改用 `IItemChangeListener`）。
:::

## 刪除處理器：`ICollectionDeleteHandler`

攔截器只能為刪除附加行為，無法取代刪除流程。當某集合的刪除涉及通用管線無法表達的副作用（例如移除外部 blob——核心 `file` 集合即採用此介面），請實作 `ICollectionDeleteHandler`。

- **方法**：`AppliesTo(string collection)`、`TrashAsync(string id, CancellationToken ct)` 與 `PurgeAsync(string id, CancellationToken ct)`（列存在時回傳 `true`），以及選用的 `IsValidId(string id)`（格式不合法時回傳 `false`，直接回覆找不到而不查詢資料庫）。
- **優先權**：第一個適用的處理器勝出。核心的 `file` 處理器註冊於 `AddStruoCms()` 內部，若需替換 `file` 處理器，必須在 `AddStruoCms()` **之前**註冊。
- **責任劃分**：`ItemService` 先檢查權限與列存在性並執行 `BeforeWriteAsync`，隨後將控制權完全交給處理器。交易、移除資料列與通知 `IItemChangeNotifier` 皆由處理器全權負責，不執行 `InTransactionAsync`。當處理器回傳 `true` 時，`AfterCommitAsync` 會以 `Changed = true` 執行（處理器無法表達「無異動丟垃圾桶」）。

以下示範如何結合核心的 `IItemRepository`、`ItemPurgePipeline`（`Struo.Application.Query`）與 `IItemChangeNotifier`、`ItemChangeSet`（`Struo.Application.Changes`）實作自訂刪除處理器（`ItemPurgePipeline` 會自動套用 Restrict 防護、SetNull、級聯子列、junction、翻譯與版本清理，並收集變更清單）：

```csharp
public sealed class AttachmentDeleteHandler(
    IItemRepository repository, ItemPurgePipeline purge, IItemChangeNotifier notifier,
    IMyBlobs blobs, ILogger<AttachmentDeleteHandler> log) : ICollectionDeleteHandler
{
    public bool AppliesTo(string collection) => collection == "attachment";

    public bool IsValidId(string id) => Guid.TryParse(id, out _);

    public async Task<bool> TrashAsync(string id, CancellationToken ct) => await PurgeAsync(id, ct);

    public async Task<bool> PurgeAsync(string id, CancellationToken ct)
    {
        var changes = new ItemChangeSet();
        var removed = await repository.InTransactionAsync(
            () => purge.PurgeCoreAsync("attachment", id, new HashSet<(string Collection, string Id)>(), changes, ct), ct);
        if (!removed) return false;

        await notifier.NotifyAsync(changes.ToList(), CancellationToken.None);
        try
        {
            await blobs.RemoveAsync(id, CancellationToken.None);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Deleting the blob {Id} failed; the bytes are orphaned.", id);
        }
        return true;
    }
}
```

blob 移除於 commit 後盡力執行，失敗僅記警告而不將已完成的刪除回報為錯誤。於 `Program.cs` 註冊：

```csharp
builder.Services.AddScoped<ICollectionDeleteHandler, AttachmentDeleteHandler>();
```

## 禁止通用建立的集合

若某集合必須走 fork 自己的專屬建立端點（而非通用項目 API），可在集合上標註 `[CmsCollection(Creatable = false)]`。標註後，通用項目 API 在檢查請求 body 前就會對該集合的新增請求直接回傳 `400`。核心將其套用於 `file`（須走 `POST /api/files`）與 `user`（須走 `POST /api/users`）。屬性定義見[第 5 章：定義集合](05-collections.md)，`/api/schema` 的 `creatable` 欄位見[第 13 章](13-rest-endpoints.md)。

## 自訂檔案儲存：`IFileStorage`

若要將 `file` 集合的位元組存入內建 `local`／`s3` 以外的服務，請將 `Struo:Files:Backend` 設為 `custom`（例如 `Struo__Files__Backend=custom`），並於 `AddStruoCms()` 之後註冊自己的 `IFileStorage`（未註冊時主機啟動會失敗並指出該設定鍵）。

實作須遵守三項契約：

1. 找不到 key 時必須拋出 `FileBlobNotFoundException`，不得直接透傳後端例外。
2. `ListAsync` 須串流列舉所有儲存中的 blob。
3. `Describe()` 回傳供 `files:sweep` 印出的目標說明，**切勿包含金鑰或連線字串**。

以下為 Azure Blob 儲存的最小範例（`Azure.Storage.Blobs` 套件屬 fork 自行引入；假設容器已存在且不實作 SAS presigned URL）：

```csharp
using System.Runtime.CompilerServices;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Struo.Application.Files;
using Struo.Domain.Query;

public sealed class AzureBlobFileStorage(BlobContainerClient container) : IFileStorage
{
    public bool SupportsPresignedUrls => false;

    public Task<string?> GetPresignedUrlAsync(string key, TimeSpan ttl, CancellationToken ct = default) =>
        Task.FromResult<string?>(null);

    public async Task SaveAsync(string key, Stream content, string contentType, CancellationToken ct = default) =>
        await container.GetBlobClient(key).UploadAsync(
            content, new BlobUploadOptions { HttpHeaders = new BlobHttpHeaders { ContentType = contentType } }, ct);

    public async Task<Stream> OpenReadAsync(string key, CancellationToken ct = default)
    {
        try
        {
            return await container.GetBlobClient(key).OpenReadAsync(cancellationToken: ct);
        }
        catch (RequestFailedException ex) when (ex.ErrorCode == BlobErrorCode.BlobNotFound)
        {
            throw new FileBlobNotFoundException(key);   // 契約：找不到 key 必須拋出 FileBlobNotFoundException
        }
    }

    public async Task DeleteAsync(string key, CancellationToken ct = default) =>
        await container.GetBlobClient(key).DeleteIfExistsAsync(cancellationToken: ct);

    public async IAsyncEnumerable<StoredBlob> ListAsync([EnumeratorCancellation] CancellationToken ct = default)
    {
        await foreach (var blob in container.GetBlobsAsync(cancellationToken: ct))
            yield return new StoredBlob(blob.Name, blob.Properties.LastModified?.UtcDateTime ?? DateTime.MaxValue);
    }

    // files:sweep 會印出此行：僅列容器與帳號，切勿放金鑰或連線字串
    public string Describe() => $"azure blob, container {container.Name}, account {container.AccountName}";
}
```

於 `Program.cs` 的 `AddStruoCms()` 之後註冊：

```csharp
builder.AddStruoCms();
builder.Services.AddSingleton(new BlobContainerClient(builder.Configuration["Azure:Storage:ConnectionString"], "media"));
builder.Services.AddSingleton<IFileStorage, AzureBlobFileStorage>();
```

內建後端行為與 `files:sweep` 請參閱[第 15 章：檔案、媒體與圖片轉換](15-files-and-media.md)。

## 金鑰保護：`IXmlEncryptor`

若 fork 不使用 `DataProtection:Certificate` 而想以其他方式加密 DataProtection 金鑰圈，可在 `AddStruoCms()` 之後設定 `KeyManagementOptions.XmlEncryptor` 註冊自訂 `IXmlEncryptor`（其回傳的 `EncryptedXmlInfo` 須指定對應的 `IXmlDecryptor`）。

::: info 說明
核心的啟動警告與 `RequireKeyProtection` 僅檢查 `DataProtection:Certificate:Path`，因此採用自訂加密器的 fork 在啟動時仍會看到該警告，且應保持 `RequireKeyProtection` 關閉。
:::

## 自訂領域錯誤：`StruoDomainException`

需要向用戶端回傳自訂 4xx 錯誤時，請繼承 `StruoDomainException` 並提供錯誤代碼、400–499 狀態碼與訊息；REST 與 GraphQL 皆會原樣輸出。詳細定義方式與代碼規範請參閱[第 12 章](12-rest-conventions.md#自己的錯誤代碼)。

## 擴充 GraphQL Schema：`ConfigureGraphQl`

`ConfigureGraphQl` 是 builder 上的設定掛鉤，於核心 schema 註冊完成後、伺服器建置前接收 HotChocolate 的 `IRequestExecutorBuilder`，讓 fork 直接透過 HotChocolate API 擴充查詢、變更與自訂物件型別。

```csharp
using HotChocolate.Types;

public sealed record BuildInfo(string Version);

[ExtendObjectType("Query")]
public sealed class BuildInfoQuery
{
    public BuildInfo GetBuildInfo() => new("1.4.2");
}
```

於 `Program.cs` 透過 `AddStruoCms()` 回呼註冊：

```csharp
builder.AddStruoCms(cms => cms.ConfigureGraphQl(graphQl => graphQl
    .AddTypeExtension<BuildInfoQuery>()));
```

完成後即可透過 `/graphql` 查詢 `{ buildInfo { version } }`。

::: danger 重要安全提醒：自訂 Mutation 必須自行檢查驗證與權限
StruoCMS 的登入與權限檢查掛載在「核心產生的欄位」上，**並非**掛載在整個 `Mutation` 型別上。因此 fork 自行新增至 `Mutation` 的欄位預設可由匿名用戶端執行，必須於 resolver 中明確驗證身分與權限（HTTP 層的 CSRF 中介層仍照常生效）。

此外，你的回呼執行於核心之後，對 builder 修改的設定（如 introspection、成本／深度規則、DI 範圍）會直接覆蓋核心預設。
:::

要求已登入呼叫方的自訂 mutation 範例：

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

自訂欄位與型別名稱不可與核心產生的 schema 衝突，否則主機啟動失敗並顯示 `GraphQL name collision`。若自訂查詢較複雜，可於設定中調高 `GraphQl:MaxExecutionDepth`、`GraphQl:MaxFieldCost`、`GraphQl:MaxTypeCost`、`GraphQl:MaxFieldCycleDepth`（單一路徑同欄位最大重複次數）或 `GraphQl:MaxBatchSize`（單次請求的最大變數組數），詳見[第 14 章：GraphQL API](14-graphql.md)。

## 接下來

後端擴充點到此告一段落；下一章[第 19 章：後台客製化](19-admin-customization.md) 回到前端，說明哪些後台外觀與行為僅靠 metadata 就能調整，哪些才需要修改 `frontend/src`。
