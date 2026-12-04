# 19. 後台客製化

StruoCMS 後台是一個 Vue 3 SPA，多數客製化需求僅靠後端 metadata 即可完成。本章說明何時才需要修改 `frontend/src`、專案目錄結構，以及主題、圖示、富文本編輯器、介面語言與代理設定的調整方式。

## 先問 metadata 夠不夠

只要在後端定義掛上 `[CmsCollection]` 與 `[CmsField]` 的集合類別，後台就會自動產生側欄導覽項、schema 驅動的分頁清單與新增／編輯表單，全程不需修改一行 Vue 程式碼。所有欄位、清單欄與顯示標籤都來自單一來源 `GET /api/schema`。

下列項目皆屬後端 metadata 管轄，不需更動 `frontend/src`：

- 集合顯示名稱、`Icon`（對應 `ICON_MAP` 鍵名，未登錄名稱自動退回通用檔案圖示，見[第 5 章：定義集合](05-collections.md)）
- 欄位編輯介面與驗證規則（[第 6 章：欄位型別與編輯介面](06-field-types.md)）
- 欄位與集合層級的 `Hidden`、關聯設定（[第 8 章：關聯](08-relations.md)）與 RBAC 權限（[第 17 章：角色與權限](17-roles-and-permissions.md)）

真正需要修改 `frontend/src` 的情境僅限以下四類：

1. 某欄位需要現有內建介面以外的自訂編輯器。
2. 品牌視覺需要更換的不只是名稱與 Logo。
3. 後台介面本身需要支援新的操作語言。
4. 特定業務流程無法套用通用的清單／表單樣板。

## `frontend/src` 目錄導覽

根目錄包含 `App.vue` 與 `main.ts`，其餘按職責劃分子目錄；單元測試檔（`.test.ts`）通常與對應模組並列擺放：

- `api/`：各 REST 資源的 API 模組，以及解析統一回應格式的共用 fetch 包裝器。
- `assets/`：全站視覺樣式來源——`tokens.css` 與 `theme.css`。
- `components/`：`ItemForm.vue` 位於此層，其餘依用途分子目錄，包含隨專案複製納管（vendored）的 `ui/` 元件。
- `composables/`：跨元件共用邏輯（`useConfirm.ts`、`useToast.ts`）。
- `i18n/`：連接至 `locales/` 的 `vue-i18n` 實例。
- `layouts/`：`AppShell.vue`，登入後所有頁面共用的頂列／側欄／內容後台主版面。
- `lib/`：不依賴 Vue 的純 TypeScript 工具，包含 `fieldTypes/` 欄位介面 registry 與圖示表。
- `locales/`：後台介面訊息目錄（`en.ts`、`zh-TW.ts`），獨立於內容多語系。
- `router/`：路由表與「找不到頁面」畫面（附回到儀表板按鈕）、認證與權限導覽守衛、chunk 404 自動重載補救機制與路由 meta 型別。
- `stores/`：Pinia stores（`authStore`、`appConfigStore`、`schemaStore`、`themeStore`、`uiLocaleStore`、`languageStore`、`confirmStore`）。
- `theme/`：在 Pinia 與 Vue 掛載前即讀取 `localStorage` 與媒體查詢，決定初始深淺色與介面語言。
- `types/`：後端 DTO 的 TypeScript 對應型別與表單型別。
- `views/`：各路由對應頁面（dashboard、集合清單、表單、媒體庫、設定、登入）。

接下來依序說明主題配色、側欄圖示、`ui/` 元件、富文本編輯器、介面語言、品牌設定、欄位編輯器與開發代理設定。

## Design Token 與主題

`tokens.css` 與 `theme.css` 共同透過根元素上的 `.app-dark` class 切換深淺色，無須維護第二套同步機制。

- **`tokens.css`**：Tailwind CSS 進入點與 shadcn 語意化 token 層（`--background`、`--foreground`、`--primary`、`--radius` 與側欄 token 等），分別宣告於 `:root` 與 `.app-dark`，並由 `@theme inline` 對應至 Tailwind utility class（`bg-background`、`text-primary` 等），供 vendored `ui/` 與後台自寫元件共用。檔案內也將 shadcn 慣用的 `.dark` 對應至 `.app-dark`——e2e 測試與 Vue 掛載前繪製腳本皆依賴 `.app-dark`，請勿更名。
- **`theme.css`**：**未包在任何 Tailwind layer 內**的全域樣式，宣告後台自寫 scoped CSS 使用的自訂屬性（頁面／表面／前景、狀態色、陰影、遮罩與字型），外加 `html`／`body` reset 與主題切換過場規則。

樣式表於 `main.ts` 依序匯入：`tokens.css` 在前，接著是 `theme.css` 與不會自動載入樣式的 toast 套件樣式表。`themeStore` 負責切換根元素的 `.app-dark` 並寫入 `localStorage`（`struo.theme`）；初始主題於 Vue 掛載前即依序以 `localStorage` → `prefers-color-scheme` → 淺色決定。

調整配色時請留意三點：

- **修改位置**：主要調整 `tokens.css` 中 `:root` 與 `.app-dark` 的語意化自訂屬性；若涉及側欄或麵包屑等後台主版面元件，請一併更新 `theme.css` 的對應屬性。
- **深色模式凹陷表面**：深色模式下卡片與頁面背景會收斂為同值，因此更下一層的凹陷表面色在 `tokens.css` 另設獨立 token。
- **色票不在部署設定中**：`Branding:Name` 與 `Branding:LogoUrl` 僅能更換名稱與 Logo，色票屬於原始碼預設值，不透過執行期設定調整。

::: warning 注意：未包 layer 的樣式一律勝過 Tailwind layer
由於 `theme.css` 的宣告不在任何 CSS `@layer` 中，在同一元素上不論 Tailwind utility class 的優先權多高，未包 layer 的規則都會勝出（除非 utility 側加上 `!important`）。若發現手寫 CSS 覆寫靜默失效，九成原因就是踩到此層疊規則。
:::

## 新增側欄圖示

`ICON_MAP` 將固定鍵名對應至 Lucide 元件。集合的 `Icon` 屬性會由 `resolveIcon` 查表（同時相容鍵名本身與舊式 `pi …`／`pi-…` class 字串），查無對應時自動退回通用檔案圖示，不會導致側欄異常。

內建鍵名按用途分類如下：

- **導覽／版面**：`th-large`、`images`、`cog`、`bars`、`user`、`sign-out`、`sun`、`moon`、`angle-down`、`angle-left`、`angle-right`、`chevron-left`
- **動作**：`plus`、`search`、`pencil`、`eye`、`trash`、`undo`、`check`、`times`、`upload`、`copy`、`history`、`replay`
- **排序／對齊**：`arrow-up`、`arrow-down`、`align-left`、`align-center`、`align-right`、`align-justify`
- **富文本清單／表格**：`list`、`sort-numeric-down`、`table`
- **檔案／媒體種類**：`file`、`file-edit`、`file-pdf`、`file-word`、`file-excel`、`image`、`video`、`volume-up`、`folder`、`folder-plus`
- **集合語意名稱**：`article`、`tag`、`megaphone`

新增圖示步驟：在 `frontend/src/lib/icons.ts` 匯入 Lucide 元件並加入 `ICON_MAP`，再將鍵名填進集合的 `[CmsCollection(Icon = ...)]`。前端有一項覆蓋測試會檢查原始碼中所有 `pi-` token 是否皆存在於 `ICON_MAP`（缺少對應會使測試失敗；多出未使用的鍵不影響測試）。

## 重新設計 `ui/` 元件

`frontend/src/components/ui/` 包含 33 個 vendored、由工具產生的唯讀元件目錄（如 `button`、`dialog`、`table`、`select`、`sidebar`）。

::: warning 注意：切勿直接修改 `ui/` 或使用深層選擇器
不要直接改動 `ui/` 內的檔案，也不要試圖以深層選擇器（deep selector）覆寫內部樣式：Vue 的 scope id 只會套在子元件的**根元素**上，無法命中其內部渲染的節點；唯一能穿透內部節點的機制是語意化 CSS token 層。
:::

調整樣式時請依序由外而內選擇合適層級，並避免使用 `!important`：

1. **Token 層**：修改 `tokens.css` 的語意化自訂屬性，一次套用至所有引用處。
2. **使用端 `class` prop**：每個具樣式的 vendored 元件皆透過共用 class 輔助函式合併 `class` prop，傳入 Tailwind utility class 即可針對單一使用點微調。
3. **自訂包裝元件**：當上述兩者不足時，撰寫包裝元件並在其 scoped style 中定義樣式（scoped style 同樣未包 layer，可穩定覆寫）。

## 富文本編輯器

`richText` 欄位包含五種互動介面：常駐顯示的**工具列**、選取文字時浮現的**泡泡選單**、針對表格或圖片的**右鍵選單**、物件直接操作的 **node view**，以及鍵盤觸發的 **slash 選單**。

### 指令登記表與 Slash 選單

指令集中定義於 `richTextCommands.ts` 陣列，每筆結構為 `{ id, labelKey, group, icon, glyph, glyphTag, isActive, run }`，`group` 可為 `inline`、`align`、`block`、`insert` 或 `history`：

- **工具列**：渲染整張登記表，外加三個形狀不符單一指令的控制項（標題層級、顏色、自選尺寸插入表格）。
- **泡泡選單**：僅收錄 `inline` 群組，於選取文字時出現。
- **Slash 選單**：依固定四段順序組合——標題層級（`richTextHeadings.ts` 的 `HEADING_LEVELS`，H2–H6）→ `block` 群組 → 手寫的固定 3×3 含表頭表格項目 → `insert` 群組。往登記表新增 `block` 或 `insert` 項目會自動同步出現在工具列與 slash 選單。
  - 所有別名必須為**小寫 ASCII**（搜尋字會先轉小寫，別名則按原樣比對）。`/` 觸發與鍵盤操作由 `richTextSlashExtension.ts` 負責。

### 常用檔案對照

除了 `tokens.css`，下列檔案皆位於 `frontend/src/components/fields/` 底下：

- 指令與工具列／泡泡選單：`richTextCommands.ts`
- Slash 選單項目與別名：`richTextSlashCommands.ts`
- 標題層級：`richTextHeadings.ts`
- 連結對話框：`RichTextLinkDialog.vue`
- 表格與圖片右鍵動作：`richTextTableActions.ts`、`richTextImageActions.ts`
- 圖片縮放行為與控點樣式：`RichTextInput.vue`
- 排版樣式：`tokens.css`

::: danger 重要安全提醒：伺服器 Sanitizer 會移除非白名單標籤及其整棵子樹
伺服器端 HTML sanitizer 在遇到非白名單標籤時，會**連同整個子樹一併刪除**而非僅剝除標籤。客製化編輯器時請特別注意兩個陷阱：

1. **表格包裝 `<div>` 選項**：表格擴充功能提供「產生包裝用 `<div>`」選項；若未先將 `div` 加入 sanitizer 白名單就開啟，儲存時**所有表格會整段消失**。
2. **在 Slash 選單開放 `<h1>`**：白名單從 `h2` 開始（頁面標題本身即 H1），寫入的 `<h1>` 會連同內文遭整個移除。若確實需要開放，必須先更新 sanitizer 白名單，再放寬標題層級型別，並於所有 locale 檔補上對應 label key。
:::

::: details 進階細節：手寫 Slash 項目、連結、圖片縮放、排版與 `<thead>` 補齊
- **手寫 Slash 項目注意事項**：若項目的 `labelKey` 未出現在 `EN_LABELS`（於模組載入時由標題層級、登記表與表格項目組合），開啟 slash 選單時會立即拋出例外；且 `enLabel` 必須透過共用解析器取得，不可直接用 `t(key)`（否則切換非英文介面時英文別名搜尋會悄悄失效）。
- **連結對話框（`RichTextLinkDialog.vue`）**：由工具列與泡泡選單的 `link` 指令共用，提供網址、「另開分頁」勾選框及既有連結的移除按鈕。對話框僅設定 `target`，`rel` 屬性由伺服器端 sanitizer 依 `target` 自動推導（見[第 6 章](06-field-types.md)）。
- **圖片縮放**：點選圖片後顯示 8 個拖曳控點（四角＋四邊中點）。最小寬度、八向縮放與比例鎖定由上游擴充功能控制；控點外觀與 10×10 px 點擊熱區（小於 WCAG 2.2 建議的 24×24）定義於 `RichTextInput.vue` 的 scoped style。欄位將 `height` 覆寫為不序列化，儲存的 `<img>` 僅保留寬度，高度依原比例呈現。
- **排版樣式**：編輯區套用 `class="prose dark:prose-invert"`，如需覆寫排版細節，請於 `tokens.css` 以**未包 layer** 的規則覆寫 `--tw-prose-*` 自訂屬性。
- **表格表頭 `<thead>`**：編輯器 schema 不含 `thead` 節點，因此伺服器端 sanitizer 會在每次 `RichText` 寫入時檢查：若表格第一列的每一格皆為 `<th>` 且尚無 `<thead>`，即自動包入 `<thead>`（僅套用於後續儲存，不回填舊資料）。透過右鍵選單將非第一列標為表頭列時，該列仍留在 `<tbody>` 內且在編輯器與發布後皆以一般資料列呈現。
:::

## UI 語言

後台介面語言與內容多語系完全獨立：選定的介面語言不會送往 API，可用清單取決於前端已登錄的訊息目錄，而非伺服器設定（見[第 7 章：多語內容](07-i18n.md)）。

系統使用非 legacy 模式的 `vue-i18n`，所有目錄集中登錄於 `frontend/src/locales/index.ts` 的 `catalogs` 物件（預設內附 `zh-TW.ts` 與 `en.ts`，採按畫面分層的巢狀命名空間，如 `nav`、`login`、`itemForm`、`settings` 與 `fields.richtext`）。`UiLocale` 型別、i18n 訊息表、切換器選項與鍵集合對稱測試皆由該登錄表自動推導。

- **預設語言與建置期覆寫**：預設為 `en`，可在建置時透過 `VITE_DEFAULT_UI_LOCALE` 指定任一已登錄代碼（dev server 讀 `frontend/.env`，映像建置讀提交的 `frontend/.env.production`）；若值無對應目錄則於主控台記錄警告並退回 `en`。`en` 為系統 fallback 目錄，不可自登錄表移除（移除將導致型別檢查失敗）。
- **執行期初始化與切換**：掛載前若 `localStorage` 的 `struo.uiLocale` 指向已登錄的目錄則採用，否則使用預設；i18n fallback 指向預設語言，`<html lang>` 跟隨實際生效的語言。`uiLocaleStore.set()` 會同時切換 i18n、更新 `<html lang>`、持久化選擇並拒絕未登錄的值。
- **語言切換器顯示規則**：後台主版面中的 `UiLanguageSwitcher` 是 `uiLocaleStore.set()` 的唯一呼叫端；當登錄表僅有一份目錄時會自動隱藏。

### 新增介面語言步驟

1. 建立與既有目錄結構一致的新目錄檔。
2. 於 `frontend/src/locales/index.ts` 的 `catalogs` 中登錄。
3. 在**每一份**目錄中補上對應的 `lang.<code>` 鍵（顯示於語言切換器）。
4. 若要設為預設語言，設定 `VITE_DEFAULT_UI_LOCALE`。
5. 重新建置 SPA（登錄表與環境變數皆於建置期讀取）。

單元測試會逐鍵比對登錄表中所有目錄的對稱性，任一目錄漏鍵皆會讓前端測試失敗；執行期若發生缺鍵，則退回預設語言目錄。

### 核心集合與稽核欄位翻譯

核心集合名稱、欄位與關聯標籤、`file.status` 選項與 `System` 群組名稱皆收錄於各目錄的 `core` 命名空間：

- 當伺服器送來的標籤與 `en` 目錄的值一致時，後台自動顯示目前介面語言的翻譯；若不相符（fork 修改了核心標籤）或 `core` 中無對應鍵（fork 自訂集合／欄位或尚未翻譯的鍵），則直接顯示伺服器原值，不退回預設語言目錄。
- 有兩類翻譯套用於**所有集合（包含 fork 自訂集合）**：群組名稱依文字對照（放入 `System` 群組的自訂集合同樣顯示翻譯後群組名），以及四個系統稽核欄位（`createdAt`、`createdBy`、`updatedAt`、`updatedBy`，讀取 `core.audit`）。
- `frontend/tests/coreLabels.test.ts` 會與 `schema/core-collections.json` 逐鍵比對，驗證 `en` 等於 snapshot 英文且 `zh-TW` 具備非空翻譯。

## 品牌設定

品牌名稱與 Logo 分為兩層：站台設定（Site Settings）中儲存的值優先，`Branding:Name` 與 `Branding:LogoUrl` 則作為部署期預設值（鍵名見[第 4 章](04-configuration.md)的 `Branding` 一節）。

- **站台編輯**：僅超級管理員可見的表單，送出品牌名稱與 Logo 的檔案 id，並取回解析後的網址。
- **快取與即時失效**：匿名 `GET /api/config` 逐欄位計算有效值，於各執行個體記憶體快取 30 秒。儲存設定，或 Logo 檔案有任何已提交的變更（丟進垃圾桶、永久刪除、還原、編輯或換檔）時，處理該請求的執行個體會立即清除快取（其他副本則於 30 秒 TTL 到期後更新）。
- **Logo 發布狀態檢查**：存檔時會拒絕未發布的 Logo；每次重算有效值時也會重新確認該檔案仍為 `published`，僅當檔案不再是 `published`（草稿）或不存在時，端點才會退回部署期預設值，避免提供失效連結（見[第 15 章](15-files-and-media.md)）。
- **前端即時同步**：SPA 於掛載前拉取設定存入 `appConfigStore`（無有效 Logo 網址時顯示單字母標記），並以 watcher 持續同步瀏覽器分頁標題。站內更名立即生效，僅修改部署期預設值時才需重啟 API。

## 自訂欄位編輯器

若需替換某個欄位介面的預設編輯元件，只需修改 `frontend/src/lib/fieldTypes/registry.ts` 中該項目的元件參照，完整步驟請參閱[第 6 章：欄位型別與編輯介面](06-field-types.md)。

## 開發代理與 `VITE_API_BASE_URL`

本機開發時，`frontend/vite.config.ts` 的 `server` 設定（節錄）控制 Vite 開發伺服器行為：

```ts
  server: {
    port: 5173,
    host: '127.0.0.1',
    proxy: devProxy, // from frontend/vite.proxy.ts
  },
```

- **綁定 `127.0.0.1`**：避免部分 Windows 環境將 `localhost` 優先解析為 IPv6（`[::1]`）導致瀏覽器無法連線 `http://localhost:5173`。
- **同源開發代理**：`frontend/vite.proxy.ts` 的 `devProxy` 將 `/api` 及 OIDC 相關路徑（`/signin-oidc`、`/signin-oidc-{id}`、`/signout-callback-oidc-{id}`）轉發至 `:5221` 上的 API 且**不啟用 `changeOrigin`**，讓 API 看到瀏覽器原本的 `Host` 並組出指向 `:5173` 的 OIDC 重新導向網址。這也是[第 3 章：快速開始](03-getting-started.md)完全不需設定 CORS 的原因。
- **切換開發目標 API**：修改 `frontend/vite.proxy.ts` 的 `API_TARGET`。若遠端 API 依主機名稱路由，須於 `/api` 規則補上 `changeOrigin: true`（注意：此舉會使 OIDC `redirect_uri` 改指向該遠端主機，須同步於提供者端登記）。

::: warning 注意：跨來源部署與 `VITE_API_BASE_URL`
僅當 SPA 與 API 部署於不同來源時，才需於 `frontend/.env`（自 `frontend/.env.example` 複製）設定建置期變數 `VITE_API_BASE_URL`。這個值必須包含 `/api` 路徑（例如 `https://api.example.com/api`），結尾斜線會自動忽略；未設定時由 `apiClient.ts` 退回相對路徑 `/api`，修改後須重開 dev server 或重新建置。

跨來源模式同時需要後端設定 `Struo:Cors:AllowedOrigins`：一旦啟用 CORS，session cookie 會強制帶 `Secure`（雙邊須走 HTTPS），且僅支援 SPA 與 API 為同一主網域下的兄弟子網域（見[第 4 章](04-configuration.md)）。靜態託管服務的完整部署方式與必要回應標頭，請參閱[第 20 章](20-deployment.md)的〈後台放在靜態託管服務〉。
:::

## 接下來

掌握後台客製化方式後，請前往[第 20 章：部署](20-deployment.md) 了解正式環境的容器部署、反向代理、HTTPS 與維運檢查。
