# 25. After Forking

This chapter is a practical checklist for what to customize once you fork StruoCMS. Several items carry the template author's identity, secret store, or reporting channel and should be replaced with your own. Items are grouped by topic and remain independent — apply the ones that fit your project.

## Repository and template cleanup

### `LICENSE`: keep the MIT notice and add your copyright line

The root `LICENSE` is MIT. MIT requires every copy to retain the original copyright notice and full license text, so **never remove the existing line**.

Add your own copyright line directly beneath `Copyright (c) …` — for example, `Copyright (c) <year> Your Name`. Code added in your fork belongs to you; the upstream framework remains copyrighted by the original author.

### `SECURITY.md`: replace the vulnerability reporting channel

The root `SECURITY.md` points users at GitHub's "Report a vulnerability" flow on the template repository, which is wrong for your fork. Enable private vulnerability reporting under **Settings → Code security** in your fork, and update `SECURITY.md` with your own reporting process, supported versions, and response targets.

### `UserSecretsId`: regenerate a fresh ID

`src/Struo.Api/Struo.Api.csproj` ships with a fixed `UserSecretsId`. Any clones sharing that ID on the same machine read and write the same user-secrets store, causing connection strings and OIDC secrets to overwrite each other.

Delete the `<UserSecretsId>` element from `Struo.Api.csproj`, then run:

```bash
dotnet user-secrets init --project src/Struo.Api
```

This writes a fresh GUID. Secrets stored under the original ID do not transfer automatically; configure them again.

### Blog sample and templates: clean up if unused

The template ships with no sample code in the host project by default; sample files exist in `src/Struo.Api` only if you ran `./struo sample:install`, and can be removed following "Removing the sample" in [Chapter 23: Blog Sample Walkthrough](23-sample-walkthrough.md). If your fork does not need the sample at all, you can also delete `templates/` and `frontend/e2e/sample/` (`tests/Struo.Tests.SampleTemplate` still builds after `templates/` is removed, and core `tests/` are unaffected).

### SonarQube Cloud: configure your own variables and secret

The `sonar-backend` and `sonar-frontend` jobs in `.github/workflows/ci.yml` read repository variables `SONAR_ORGANIZATION`, `SONAR_BACKEND_PROJECT_KEY`, and `SONAR_FRONTEND_PROJECT_KEY`, plus the secret `SONAR_TOKEN` (under **Settings → Secrets and variables → Actions**).

- If you do not use Sonar, leave `SONAR_ORGANIZATION` unset and both jobs skip automatically.
- Once `SONAR_ORGANIZATION` is set, configure all three remaining values or the jobs will fail.
- Pull requests from external forks and Dependabot cannot access secrets, so both jobs always skip for them.

## Development, testing, and bootstrap admin

### `Program.cs`: owned by your fork

`src/Struo.Api/Program.cs` belongs to your fork. Upstream keeps its host wiring inside `src/Struo.Api/Hosting/` behind `builder.AddStruoCms()` and `app.UseStruoCmsAsync()`, leaving `Program.cs` free for your customizations.

- Register custom services **after** `AddStruoCms()` to override core defaults.
- For core services registered with `TryAdd`, registrations placed **before** `AddStruoCms()` are preserved as well.
- Add extra configuration sources before calling `AddStruoCms()`.

See [Chapter 18: Extension Points](18-extension-points.md) for all supported seams.

### Tests: drop template guards and add your own project

`tests/Struo.Tests.Template` holds repository guards for the template itself (documentation conventions, template invariants, and CI/Docker/health rules). Nothing references it — delete the folder and its entry in `StruoCMS.slnx`, or keep whichever guards you want.

Create your own test project referencing `Struo.Tests.Support` and your content project (package versions are managed centrally in `Directory.Packages.props`, so omit `Version` attributes). Example for `tests/MyFork.Tests` and `src/MyFork.Content`:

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

Match `tests/Struo.Tests` by adding the `TestFramework` attribute, a `[ModuleInitializer]` calling `TestHostEnvironment.Pin` before any host starts, and a `StruoApiFactory` subclass listing publicly readable collections:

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

::: warning Run host-based test classes serially
Every test host runs `Program.cs` and resets the static Serilog `Log.Logger`, so test classes using a host must not execute in parallel. Group them with `[Collection("MyApi")]` and inject the factory via the constructor.
:::

See [Chapter 22: Testing and CI](22-testing.md) for details on `Struo.Tests.Support`; public API changes are announced in the [changelog](changelog.md).

### Bootstrap administrator: set a password and change the default email

The core seed creates one administrator on an empty database and requires `Auth__BootstrapAdmin__Password` in every environment (it never generates one). Provide it in the environment running `migrate` (or via `STRUO_ADMIN_PASSWORD` for Compose).

Because `admin@admin.com` is widely known, change `Auth__BootstrapAdmin__Email` to your own address ([Chapter 20: Deployment](20-deployment.md)).

::: tip Bootstrap password in custom test hosts
Any custom test host that runs core migrations also needs a bootstrap password; the template's own test hosts use `TestBootstrapAdmin.Password` from `Struo.Tests.Support`.
:::

### Admin UI default language

The admin UI defaults to `en`. To change it, set `VITE_DEFAULT_UI_LOCALE` at build time:

- The dev server reads `frontend/.env`.
- Image builds read a committed `frontend/.env.production` you add yourself.

A language selected in the UI switcher always takes precedence. See "UI language" in [Chapter 19: Admin Customization](19-admin-customization.md) for registering additional locales.

## Authentication, security, and deployment

### Single sign-on providers: add yours and register redirect URIs

`src/Struo.Api/appsettings.json` ships two disabled `Oidc:Providers` entries (`microsoft` and `google`). Keep what you need, remove the rest, and add an entry for each OpenID Connect provider your users sign in with. Each requires a unique id, `DisplayName`, `Authority`, `ClientId`, and `ClientSecret`.

::: warning Never commit OIDC `ClientSecret` values
Inject client secrets via environment variables such as `Oidc__Providers__<id>__ClientSecret` or a secret manager — never in committed files.
:::

- **Button icons**: Each button renders the icon named by `Icon` (built-ins: `microsoft` and `google`). For other brands, add an SVG to `ICONS` in `frontend/src/lib/ssoIcons.ts`, reference its key in `Icon`, and rebuild the admin SPA; unmatched icons fall back to a generic key glyph.
- **Register redirect URIs**: In each provider's console, register `<origin><callbackPath>` (using `CallbackPath` or default `/signin-oidc-<id>`) for production, staging, and `http://localhost:5173` for local development.
- **Custom `CallbackPath` forwarding**: Any custom `CallbackPath` outside `/api/` also requires a `location` block in `frontend/nginx/default.conf.template` and a proxy entry in `frontend/vite.proxy.ts`. See [Chapter 16: Authentication and SSO](16-authentication.md).

### Shared parent domains: the `__Host-` cookie prefix

Whenever the environment forces `Secure` cookies (every environment outside Development, plus any deployment with CORS origins configured), the login cookie defaults to `__Host-struo.session`; otherwise it defaults to `struo.session`.

If your production site sits on a subdomain under a shared parent domain (for example, `app.example.com` alongside sibling subdomains controlled by others), sibling subdomains could write a cookie of the same name for the parent domain to overwrite or plant session cookies. The `__Host-` prefix forces browsers to reject such cookies: a `__Host-` cookie must carry `Secure`, `Path=/`, and **no `Domain`**, blocking sibling subdomains from setting it.

Keep these rules in mind:

- **Only the browser-facing origin requires HTTPS**: Outside Development, the cookie always carries `Secure` regardless of the scheme the API sees, so nginx can still talk to the API over plain HTTP.
- **Name fallback and validation with `RequireSecure = false`**: Setting `Auth:Cookie:RequireSecure` to `false` (`SameAsRequest`) reverts an unnamed cookie to `struo.session`; explicitly specifying a `__Host-` or `__Secure-` name in that mode fails startup and names `Auth:Cookie:Name`.
- **Local Development runs**: In Development, `Auth:Cookie:RequireSecure` resolves to `SameAsRequest` (default name `struo.session`). Setting `Auth__Cookie__RequireSecure=true` locally or for E2E switches the name to `__Host-struo.session` with `Secure` (Chrome and Firefox accept `Secure` cookies on `http://localhost`; browsers that do not, such as Safari, require HTTPS locally).
- **Explicit names always win**: Setting `Auth:Cookie:Name` explicitly uses that name regardless of the default.

::: warning Trade-off when sharing cookies across subdomains
If your fork must share session cookies across subdomains (by setting `Domain` in code), you cannot use a `__Host-` prefix — set `Auth:Cookie:Name` explicitly (for example, `struo.session`). The trade-off is that sibling subdomains could inject a cookie of the same name and force users to sign out.
:::

### Images or API on another origin: `CSP_IMG_EXTRA` and `CSP_CONNECT_EXTRA`

The admin image's `Content-Security-Policy` allows only its own origin by default. Images served from another origin (a CDN, presigned bucket URLs, or an external `Branding:LogoUrl`) or direct SPA calls to an API on another host will be blocked by the browser.

Pass space-separated origins (such as `https://cdn.example.com`) at container startup via:

- `CSP_IMG_EXTRA` (appended to `img-src`)
- `CSP_CONNECT_EXTRA` (appended to `connect-src`)

Because the nginx template renders at container startup, no image rebuild is needed. See "The admin SPA image" in [Chapter 20: Deployment](20-deployment.md).

### Reverse proxies and `ForwardedHeaders`

The API ignores `X-Forwarded-For`, `X-Forwarded-Proto`, and `X-Forwarded-Host` by default. Without trusting your proxy, the API sees only its direct caller's IP (breaking IP-based login rate limiting) and generates `http` OIDC redirect URIs when TLS terminates upstream.

Set `ForwardedHeaders__Enabled=true` and list the API's proxy in `ForwardedHeaders__KnownProxies__0` or `ForwardedHeaders__KnownNetworks__0`:

- When the admin image sits in front of the API, the API's direct caller is the admin nginx container: list that container's address (or a dedicated network's CIDR range), not just your outer proxy — at the default `ForwardLimit=1`, an outer proxy is a second hop the API does not honor.
- For multi-hop setups (outer load balancer + nginx), raise `ForwardedHeaders:ForwardLimit` and trust every proxy in the chain. See "Behind a reverse proxy, enable `ForwardedHeaders`" in [Chapter 20: Deployment](20-deployment.md) for full details and outer-proxy header requirements.
