# 25. Fork 之後要做的事

本章整理 fork StruoCMS 之後的設定與清理清單。儲存庫中部分項目帶有範本原作者的名稱、密鑰存放區或漏洞回報管道，fork 應替換為自己的資訊。各項彼此獨立，依主題分組，可視實際需求挑選執行。

## 儲存庫與範本清理

### `LICENSE`：保留 MIT 聲明並加上你的著作權行

根目錄的 `LICENSE` 採 MIT 授權。MIT 條款要求每份副本均須保留原始著作權聲明與授權全文，因此**不可刪除既有的著作權行**。

請在原有的 `Copyright (c) …` 下方新增一行自己的聲明，例如 `Copyright (c) <year> Your Name`。你在 fork 中新增的程式碼歸你所有，原始框架部分仍屬原作者。

### `SECURITY.md`：替換為你的漏洞回報管道

根目錄的 `SECURITY.md` 指向範本儲存庫的 GitHub「Report a vulnerability」回報管道，並不適用於你的 fork。請改寫為自己的聯絡或回報方式：在 fork 的 **Settings → Code security** 開啟 private vulnerability reporting，並調整支援版本範圍與回覆時限。

### `UserSecretsId`：重新產生獨立 ID

`src/Struo.Api/Struo.Api.csproj` 內含固定的 `UserSecretsId`。若同一台開發機器上有多個專案共用同一個 ID，彼此的 user secrets（資料庫連線字串、OIDC secret 等）會互相覆蓋。

請先刪除 `Struo.Api.csproj` 中的 `<UserSecretsId>` 元素，再執行：

```bash
dotnet user-secrets init --project src/Struo.Api
```

此指令會寫入一組全新的 GUID。先前存於舊識別碼底下的密鑰不會自動搬移，請重新設定。

### 部落格範例與範本檔：按需清理

範本預設不含任何範例程式碼，只有在你執行過 `./struo sample:install` 時才會在主機專案 `src/Struo.Api` 中產生範例檔案；若需要移除，請依[第 23 章：部落格範例導覽](23-sample-walkthrough.md)的「移除範例」步驟清理。確定不需參考部落格範例的 fork，也可直接刪除 `templates/` 與 `frontend/e2e/sample/`（`tests/Struo.Tests.SampleTemplate` 在刪掉 `templates/` 後仍可建置，核心 `tests/` 亦不受影響）。

### SonarQube Cloud：設定專屬變數與 Secret

`.github/workflows/ci.yml` 中的 `sonar-backend` 與 `sonar-frontend` 會從儲存庫變數讀取 `SONAR_ORGANIZATION`、`SONAR_BACKEND_PROJECT_KEY`、`SONAR_FRONTEND_PROJECT_KEY`，並從 secret 讀取 `SONAR_TOKEN`（設定路徑：GitHub 儲存庫的 **Settings → Secrets and variables → Actions**）。

- 若不使用 Sonar，維持 `SONAR_ORGANIZATION` 未設定即可，兩個 job 會自動跳過。
- 一旦設定了 `SONAR_ORGANIZATION`，其餘三個值皆必須補齊，否則 job 會因缺值失敗。
- 來自外部 fork 或 Dependabot 的 pull request 無法存取 secret，這兩種情況一律跳過。

## 開發、測試與初始管理員

### `Program.cs`：完全由 Fork 擁有

`src/Struo.Api/Program.cs` 歸你的 fork 自由編輯。範本自身的組裝邏輯封裝於 `src/Struo.Api/Hosting/` 內的 `builder.AddStruoCms()` 與 `app.UseStruoCmsAsync()` 之中，上游更新不會介入 `Program.cs` 的客製內容。

- 在 `AddStruoCms()` **之後**註冊你的服務，即可覆蓋核心預設實作。
- 核心以 `TryAdd` 註冊的服務，寫在 `AddStruoCms()` **之前**亦會被保留。
- 自訂設定來源請於呼叫 `AddStruoCms()` 之前加入。

所有可用擴充點見[第 18 章：擴充點](18-extension-points.md)。

### 測試專案：移除範本守衛並建立 Fork 測試

`tests/Struo.Tests.Template` 存放範本自身的儲存庫守衛（文件慣例、範本不變式、CI／Docker／健康檢查規範），檢查對象是範本儲存庫而非你的產品。沒有任何專案參照它，可直接刪除該資料夾與 `StruoCMS.slnx` 中的對應項目（或挑選想留下的守衛）。

請為你的 fork 建立專屬測試專案，參照 `Struo.Tests.Support` 與你的內容專案（測試套件版本統一由 `Directory.Packages.props` 管理，`PackageReference` 不寫版本）。以下以 `tests/MyFork.Tests` 搭配 `src/MyFork.Content` 為例：

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <IsPackable>false</IsPackable>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="coverlet.collector" />
    <PackageReference Include="Microsoft.NET.Test.Sdk" />
    <PackageReference Include="xunit" />
    <PackageReference Include="xunit.runner.visualstudio" />
  </ItemGroup>
  <ItemGroup>
    <ProjectReference Include="..\Struo.Tests.Support\Struo.Tests.Support.csproj" />
    <ProjectReference Include="..\..\src\MyFork.Content\MyFork.Content.csproj" />
  </ItemGroup>
</Project>
```

比照 `tests/Struo.Tests` 完成 `TestFramework` 屬性、`[ModuleInitializer]`（在任何主機建置前以 `TestHostEnvironment.Pin` 固定指定內容組件），以及繼承 `StruoApiFactory` 的主機類別：

```csharp
using System.Runtime.CompilerServices;
using Struo.Tests.Support;
using Xunit;

[assembly: TestFramework("Struo.Tests.Support.StruoTestFramework", "Struo.Tests.Support")]

namespace MyFork.Tests;

internal static class ContentAssemblyBootstrap
{
    [ModuleInitializer]
    internal static void Pin() => TestHostEnvironment.Pin("MyFork.Content");
}

public sealed class MyApiFactory : StruoApiFactory
{
    protected override IReadOnlyList<string> PublicReadCollections => ["post"];
}

[CollectionDefinition("MyApi")]
public sealed class MyApiCollection : ICollectionFixture<MyApiFactory>;
```

::: warning 主機測試類別須序列執行
每個測試主機都會執行 `Program.cs` 並重設靜態的 Serilog `Log.Logger`，因此使用主機的測試類別不可平行執行。請一律加上 `[Collection("MyApi")]` 並透過建構函式注入 factory。
:::

`Struo.Tests.Support` 的完整用法見[第 22 章：測試與 CI](22-testing.md)，公開 API 異動會公告於[版本紀錄](changelog.md)。

### Bootstrap 管理員：設定密碼並更換預設 Email

核心 seed migration 在空資料庫建立初始管理員時，於任何環境皆強制要求 `Auth__BootstrapAdmin__Password`（系統不自動產生密碼）。請於執行 `migrate` 的環境設定此變數（Compose 環境則設 `STRUO_ADMIN_PASSWORD`）。

預設 email `admin@admin.com` 過於容易猜測，正式環境請將 `Auth__BootstrapAdmin__Email` 改為你的管理員地址（詳見[第 20 章：部署](20-deployment.md)）。

::: tip 自訂測試主機的 Bootstrap 密碼
若你的 fork 自行撰寫會執行核心 migration 的測試主機，同樣必須提供 bootstrap 密碼；範本內建的測試主機皆使用 `Struo.Tests.Support` 提供的 `TestBootstrapAdmin.Password`。
:::

### 後台預設介面語言

後台 UI 預設語言為 `en`。若要調整預設值，請於建置期設定 `VITE_DEFAULT_UI_LOCALE`：

- 開發伺服器讀取 `frontend/.env`。
- 容器映像建置讀取自行建立並納入版控的 `frontend/.env.production`。

使用者於介面語言切換器選定的語言永遠優先於此預設值。註冊新語系與完整設定見[第 19 章：後台客製化](19-admin-customization.md)的「UI 語言」。

## 認證、安全與部署設定

### 單一登入（OIDC）提供者與重新導向網址

範本在 `src/Struo.Api/appsettings.json` 的 `Oidc:Providers` 下內建了停用中的 `microsoft` 與 `google` 兩筆範例。保留需要的項目、移除不用的項目，並為其他 OpenID Connect 提供者新增設定。每筆項目皆須具備唯一 id、`DisplayName`、`Authority`、`ClientId` 與 `ClientSecret`。

::: warning 切勿將 OIDC `ClientSecret` 提交至版本控制
請透過 `Oidc__Providers__<id>__ClientSecret` 等環境變數或密鑰管理系統注入密鑰，絕不寫入版控檔案。
:::

- **按鈕圖示**：依項目的 `Icon` 對應顯示（內建 `microsoft` 與 `google`）。若使用其他品牌，請在 `frontend/src/lib/ssoIcons.ts` 的 `ICONS` 新增 SVG 並將其名稱填入 `Icon`，再重新建置後台；查無對應時會顯示通用鑰匙圖示。
- **登記重新導向網址**：到各提供者主控台登記「來源 + 回呼路徑（`CallbackPath`，未設時預設為 `/signin-oidc-<id>`）」，涵蓋正式環境、測試環境，以及開發環境 `http://localhost:5173`。
- **自訂 `CallbackPath` 轉發**：若自訂的 `CallbackPath` 位於 `/api/` 之外，須同步於 `frontend/nginx/default.conf.template` 新增 `location` 區塊，並於 `frontend/vite.proxy.ts` 加入開發代理項目。各提供者設定細節見[第 16 章：認證與 SSO](16-authentication.md)。

### 共用上層網域下的 `__Host-` Cookie 前綴

當環境一律強制 `Secure` cookie 時（包含所有非 Development 環境，以及任何設定了 CORS 允許來源的部署），登入 cookie 預設命名為 `__Host-struo.session`；否則為 `struo.session`。

若正式站台位於共用上層網域下（例如 `app.example.com`，同上層網域下還有他人控制的子網域），其他兄弟子網域可對整個上層網域寫入同名 cookie 來覆蓋或植入 session cookie。`__Host-` 前綴可迫使瀏覽器拒收這類 cookie——帶此前綴的 cookie 必須同時具備 `Secure`、`Path=/` 且**不可指定 `Domain`**，從而阻斷兄弟子網域的寫入。

使用時請留意以下規則：

- **僅面向瀏覽器的來源需為 HTTPS**：在開發環境之外，無論 API 自身收到的是何種協定，cookie 都會帶 `Secure`，因此 nginx 與 API 之間仍可走明文 HTTP。
- **`RequireSecure = false` 的名稱回退與啟動檢查**：將 `Auth:Cookie:RequireSecure` 設為 `false`（即 `SameAsRequest`）時，未指定名稱會回退為 `struo.session`；若同時明確指定帶 `__Host-` 或 `__Secure-` 前綴的名稱，啟動會失敗並指出 `Auth:Cookie:Name`。
- **開發環境本機測試**：在 Development 中，`Auth:Cookie:RequireSecure` 預設解析為 `SameAsRequest`（預設名稱為 `struo.session`）。若於本機或 E2E 主機設為 `Auth__Cookie__RequireSecure=true`，名稱會切換為 `__Host-struo.session` 並附帶 `Secure`（Chrome 與 Firefox 接受 `http://localhost` 上的 `Secure` cookie；不接受的瀏覽器如 Safari 則須在本機啟用 HTTPS）。
- **自訂名稱優先**：若明確設定了 `Auth:Cookie:Name`，一律採用指定值。

::: warning 跨子網域共用 Cookie 的取捨
若你的 fork 必須跨子網域共用 session cookie（在程式碼中為 cookie 設定 `Domain`），則不能使用 `__Host-` 前綴，須明確將 `Auth:Cookie:Name` 設為無前綴名稱（如 `struo.session`）。其代價是兄弟子網域仍可能注入同名 cookie 導致使用者被登出。
:::

### 圖片或 API 位於其他來源：`CSP_IMG_EXTRA` 與 `CSP_CONNECT_EXTRA`

後台映像送出的 `Content-Security-Policy` 預設僅放行同來源。當圖片來自外部來源（CDN、儲存桶 presigned URL、外部主機的 `Branding:LogoUrl`），或 SPA 直接呼叫其他來源的 API 時，瀏覽器會予以攔截。

在容器啟動時透過環境變數傳入空白分隔的額外來源（例如 `https://cdn.example.com`）：

- `CSP_IMG_EXTRA`：附加至 `img-src`
- `CSP_CONNECT_EXTRA`：附加至 `connect-src`

由於 nginx 範本在容器啟動時才動態渲染，修改這兩個變數無須重新建置映像。完整說明見[第 20 章：部署](20-deployment.md)的「後台 SPA 映像」。

### 反向代理與 `ForwardedHeaders`

API 預設忽略 `X-Forwarded-For`、`X-Forwarded-Proto` 與 `X-Forwarded-Host`。若未啟用信任，API 看到的用戶端位址將停留在直接連線它的上一跳，導致 IP 層登入限流失準，且 TLS 終結於代理時 OIDC 會產生 `http` 重新導向網址。

請設 `ForwardedHeaders__Enabled=true`，並透過 `ForwardedHeaders__KnownProxies__0` 或 `ForwardedHeaders__KnownNetworks__0` 列出 API 的前置代理：

- 當 API 前方是後台映像時，直接呼叫 API 的即為該 nginx 容器，應列出該容器位址（或兩者專用網路的 CIDR 範圍），而非僅列最外層代理——在預設 `ForwardLimit=1` 下，外層代理屬第二跳，API 不會採信。
- 若需信任多層代理（外層負載平衡器 + nginx），請同時調整 `ForwardedHeaders:ForwardLimit` 並信任鏈上每一層代理。完整設定與外層代理標頭要求見[第 20 章：部署](20-deployment.md)的「反向代理後方必須啟用 `ForwardedHeaders`」。
