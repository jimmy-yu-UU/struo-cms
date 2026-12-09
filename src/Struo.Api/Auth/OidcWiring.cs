using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Struo.Application.Security;

namespace Struo.Api.Auth;

/// <summary>Registers one external OIDC scheme per enabled provider under <c>Oidc:Providers</c> (none
/// when nothing is enabled, so password login is unaffected). Binds <see cref="OidcOptions"/>. On a
/// validated token it resolves/JIT-provisions a local user under that provider's trust policy and
/// replaces the principal with a Cookie identity so the existing cookie SignInScheme (Redis-backed)
/// persists the session. Must be called AFTER AddStruoAuth (which registers the Cookie scheme used as
/// SignInScheme).</summary>
public static class OidcWiring
{
    public static IServiceCollection AddStruoOidc(this IServiceCollection services, IConfiguration config)
    {
        // Fail fast at boot: a half-configured enabled provider would otherwise only fail at the first
        // sign-in attempt. Disabled providers are never validated.
        services.AddOptions<OidcOptions>()
            .BindConfiguration(OidcOptions.SectionName)
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<OidcOptions>>(sp =>
            new OidcOptionsValidator(authority =>
                OidcAuthorityTransport.AllowsPlainHttp(sp.GetService<IHostEnvironment>(), authority)));
        services.AddSingleton<IValidateOptions<OidcOptions>, OidcReturnUrlDefaultValidator>();
        services.PostConfigure<OidcOptions>(options => options.ApplyCollectionDefaults());

        // AddOptions above only normalizes the container-resolved copy. This second bind is a SEPARATE
        // copy read straight off IConfiguration (not through the container), and it is this local copy
        // whose Scopes feed options.Scope below — so it needs its own ApplyCollectionDefaults call; a
        // PostConfigure on the container registration alone would never touch it.
        var opts = config.GetSection(OidcOptions.SectionName).Get<OidcOptions>() ?? new OidcOptions();
        opts.ApplyCollectionDefaults();

        // A provider with a blank Authority is skipped here; the validator fails startup for it.
        var enabled = opts.EnabledProviders().Where(p => !string.IsNullOrWhiteSpace(p.Options.Authority)).ToList();
        if (enabled.Count == 0)
            return services; // no scheme registered → /api/auth/login/oidc/{provider} returns 404

        var auth = services.AddAuthentication();
        foreach (var (id, provider) in enabled)
        {
            var scheme = AuthSchemes.OidcFor(id);
            auth.AddOpenIdConnect(scheme, options => ConfigureScheme(options, id, provider));
            // Https stays required for the metadata unless startup accepted this Authority over plain http.
            services.AddOptions<OpenIdConnectOptions>(scheme).Configure<IServiceProvider>((options, sp) =>
                options.RequireHttpsMetadata = !OidcAuthorityTransport.AllowsPlainHttp(
                    sp.GetService<IHostEnvironment>(), provider.Authority));
        }

        return services;
    }

    private static void ConfigureScheme(OpenIdConnectOptions options, string id, OidcProviderOptions provider)
    {
        options.Authority = provider.Authority;
        options.ClientId = provider.ClientId;
        options.ClientSecret = provider.ClientSecret;
        options.CallbackPath = provider.EffectiveCallbackPath(id);
        options.SignedOutCallbackPath = OidcProviderOptions.SignedOutCallbackPathFor(id);
        // No path: the handler answers only its callback and signed-out callback, so a remote sign-out request
        // reaches no endpoint and clears no session.
        options.RemoteSignOutPath = PathString.Empty;
        options.ResponseType = "code";
        options.UsePkce = true;
        options.SaveTokens = false;
        options.MapInboundClaims = false;          // keep short JWT claim names for OidcClaimsMapper
        options.SignInScheme = AuthSchemes.Cookie;  // the handler persists our rebuilt principal here
        options.GetClaimsFromUserInfoEndpoint = true;

        options.Scope.Clear();
        foreach (var s in provider.Scopes)
            options.Scope.Add(s);

        options.Events = BuildEvents(id, provider.Prompt);
    }

    private static OpenIdConnectEvents BuildEvents(string providerId, string? configuredPrompt)
    {
        var prompt = string.IsNullOrWhiteSpace(configuredPrompt) ? null : configuredPrompt.Trim();
        return new OpenIdConnectEvents
        {
            OnRedirectToIdentityProvider = ctx =>
            {
                if (prompt is not null) ctx.ProtocolMessage.Prompt = prompt;
                return Task.CompletedTask;
            },

            OnTokenValidated = async ctx =>
            {
                var (principal, failure) = await ResolveLocalPrincipalAsync(ctx.HttpContext, ctx.Principal!, providerId);
                if (principal is null)
                {
                    ctx.Fail($"external_login_{failure}");
                    return;
                }

                // The handler signs THIS into the cookie SignInScheme (→ Redis ticket store).
                ctx.Principal = principal;
            },

            OnRemoteFailure = OnRemoteFailure,
            OnAccessDenied = OnAccessDenied
        };
    }

    private const string FailedCode = "external_login_failed";
    private const string DeniedCode = "external_login_denied";

    private static readonly HashSet<string> RefusalCodes = Enum.GetNames<ExternalLoginFailure>()
        .Select(RefusalCode)
        .ToHashSet(StringComparer.Ordinal);

    private static string RefusalCode(string failure) => $"external_login_{failure}";

    /// <summary>Ends a failed sign-in (provider error, or a refusal raised by OnTokenValidated) on the SPA
    /// login page, on the admin origin when cross-origin hosting is configured. Only a fixed code reaches
    /// the URL, never the exception text.</summary>
    public static Task OnRemoteFailure(RemoteFailureContext ctx)
    {
        var message = ctx.Failure?.Message;
        var code = message is not null && RefusalCodes.Contains(message) ? message : FailedCode;
        return RedirectToLogin(ctx, ctx.Properties, code);
    }

    /// <summary>Ends a sign-in the user declined at the provider on the SPA login page.</summary>
    public static Task OnAccessDenied(AccessDeniedContext ctx) => RedirectToLogin(ctx, ctx.Properties, DeniedCode);

    private static Task RedirectToLogin(
        HandleRequestContext<RemoteAuthenticationOptions> ctx, AuthenticationProperties? properties, string code)
    {
        var services = ctx.HttpContext.RequestServices;
        var origins = CorsWiring.ConfiguredOrigins(services.GetRequiredService<IConfiguration>());
        var defaultUrl = services.GetRequiredService<IOptions<OidcOptions>>().Value.ReturnUrlDefault;
        ctx.Response.Redirect(LocalRedirect.LoginFailureUrl(code, properties?.RedirectUri, defaultUrl, origins));
        ctx.HandleResponse();
        return Task.CompletedTask;
    }

    /// <summary>Resolves/JIT-provisions the local user for a validated external principal and returns the
    /// local Cookie principal that replaces it, revoking the session the request presented. The trust
    /// policy is the one of <paramref name="providerId"/>. Returns a null principal and the failure reason
    /// when the external login is refused; a provider that is not enabled is refused as
    /// <see cref="ExternalLoginFailure.Inactive"/>.</summary>
    public static async Task<(ClaimsPrincipal? Principal, ExternalLoginFailure? Failure)> ResolveLocalPrincipalAsync(
        HttpContext http, ClaimsPrincipal external, string providerId)
    {
        var oidc = http.RequestServices.GetRequiredService<IOptions<OidcOptions>>().Value;
        if (!oidc.TryGetEnabled(providerId, out var provider))
            return (null, ExternalLoginFailure.Inactive);

        var svc = http.RequestServices.GetRequiredService<IExternalLoginService>();
        var policy = provider.ToPolicy();

        var identity = OidcClaimsMapper.Map(external);
        var result = await svc.ResolveOrProvisionAsync(identity, policy, http.RequestAborted);
        if (!result.Succeeded)
        {
            if (result.Failure == ExternalLoginFailure.SuperAdminNotAllowed)
                http.RequestServices.GetService<ILoggerFactory>()?.CreateLogger(typeof(OidcWiring)).LogWarning(
                    "External sign-in through OIDC provider {Provider} refused for super-admin user {UserId}; " +
                    "set {Key} to true to allow it.",
                    providerId, result.UserId, $"Oidc:Providers:{providerId}:AllowSuperAdminSignIn");
            return (null, result.Failure);
        }

        await http.RequestServices.GetRequiredService<SessionRotation>().RevokePresentedAsync(http);

        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, result.UserId!.Value.ToString()),
            SessionGenerationClaim.Create(result.SessionGeneration),
        };
        return (new ClaimsPrincipal(new ClaimsIdentity(claims, AuthSchemes.Cookie)), null);
    }
}
