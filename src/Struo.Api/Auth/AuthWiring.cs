using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Struo.Api.Http;
using Struo.Application.Abstractions;
using Struo.Application.Configuration;
using Struo.Infrastructure.Identity;
using Struo.Application.Security;

namespace Struo.Api.Auth;

public static class AuthWiring
{
    // [Authorize]-attribute-level challenges run inside the cookie handler, before MVC
    // gets a chance to run — so EnvelopeResultFilter never sees these responses; without explicit
    // handling they would go out with an empty body, unlike in-action PermissionDeniedException
    // 401/403s (mapped by DomainErrorMap) which DO carry an envelope. OnRedirectToLogin/
    // OnRedirectToAccessDenied below write the same envelope shape directly, using the shared
    // camelCase options (see EnvelopeJsonOptionsHolder) rather than relying on DI to already agree.
    public static IServiceCollection AddStruoAuth(this IServiceCollection services, IConfiguration config, IWebHostEnvironment env)
    {
        services.AddHttpContextAccessor();
        services.Replace(ServiceDescriptor.Singleton<ICurrentUserAccessor, HttpContextCurrentUserAccessor>());

        // Session store backend: real Redis when configured, in-memory otherwise (test and dev fallback).
        var redis = config.GetValue<string>("Redis:ConnectionString");
        if (!string.IsNullOrWhiteSpace(redis))
            services.AddStackExchangeRedisCache(o => o.Configuration = redis);
        else
            services.AddDistributedMemoryCache();

        // Redis (when configured) counts login attempts with an atomic INCR shared by every instance;
        // otherwise the distributed-cache throttle registered by AddStruoInfrastructure serves. The
        // connection string is read when the throttle is first resolved, so late configuration counts.
        services.Replace(ServiceDescriptor.Singleton<ILoginAttemptThrottle>(sp =>
        {
            var connection = sp.GetRequiredService<IConfiguration>().GetValue<string>("Redis:ConnectionString");
            var accountOptions = sp.GetRequiredService<IOptions<LoginAccountRateLimitOptions>>();
            return string.IsNullOrWhiteSpace(connection)
                ? new DistributedCacheLoginAttemptThrottle(sp.GetRequiredService<IDistributedCache>(), accountOptions)
                : new RedisLoginAttemptThrottle(connection, accountOptions);
        }));

        services.AddStruoDataProtection();

        services.AddSingleton<DistributedCacheTicketStore>();
        services.AddSingleton<SessionRotation>();

        services.AddAuthentication(AuthSchemes.Adaptive)
            // The header alone decides — the cookie is never consulted here. A caller presenting
            // BOTH a session cookie and an Authorization: Bearer header is resolved as the bearer
            // identity, not the cookie identity: PolicyEvaluator still authenticates both named
            // schemes and merges principals on [Authorize(AuthenticationSchemes = CookieOrBearer)]
            // actions, but on every [Authorize]-free endpoint (item reads, /graphql, GET
            // /api/files/{id} and /content) this selector's choice is the only one that runs. A
            // bad/junk/revoked token therefore downgrades that caller to anonymous (the public
            // floor) on those endpoints rather than falling back to the cookie's own grants —
            // fail-closed by design, not a bug.
            .AddPolicyScheme(AuthSchemes.Adaptive, AuthSchemes.Adaptive, options =>
                options.ForwardDefaultSelector = context =>
                    AuthSchemes.HasBearerHeader(context.Request)
                        ? AuthSchemes.Bearer
                        : AuthSchemes.Cookie)
            .AddCookie(AuthSchemes.Cookie, options => ConfigureCookieOptions(options))
            .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, BearerTokenAuthenticationHandler>(
                AuthSchemes.Bearer, _ => { });

        // The Secure policy follows Auth:Cookie:RequireSecure, else the environment (Always outside
        // Development, SameAsRequest in Development). Cross-origin mode (SPA on a sibling subdomain)
        // forces the secure policy on and keeps SameSite=Lax: the SPA and the API are same-site, so the
        // cookie is sent on credentialed requests without SameSite=None.
        // Resolved lazily via IConfiguration from DI (not the `config` parameter captured above)
        // so that test hosts which append configuration after service registration (e.g.
        // WebApplicationFactory.ConfigureAppConfiguration) are still honored: CookieAuthenticationOptions
        // are materialized per-request by the auth handler, long after the app has fully built.
        services.AddOptions<CookieAuthenticationOptions>(AuthSchemes.Cookie)
            .Configure<IConfiguration>((options, resolvedConfig) =>
            {
                var alwaysSecure = EnvironmentGates.ResolveCookieRequireSecure(resolvedConfig, env)
                    || CorsWiring.HasConfiguredOrigins(resolvedConfig);
                options.Cookie.SecurePolicy = alwaysSecure ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
                // An unnamed cookie is __Host- prefixed exactly when it is always Secure.
                options.Cookie.Name = SessionCookieName.FromConfiguration(resolvedConfig, alwaysSecure);
                // A __Host- cookie needs Path=/. Left null, the cookie handler writes the request's PathBase,
                // which a fork that mounts the app under a path base would see the browser reject.
                if (options.Cookie.Name.StartsWith("__Host-", StringComparison.OrdinalIgnoreCase))
                    options.Cookie.Path = "/";
            });

        // The cookie's name and prefix rules are checked against these effective options (including a
        // fork's own later changes), at startup and by UseStruoCmsAsync before it touches the database.
        services.AddSingleton<IValidateOptions<CookieAuthenticationOptions>, SessionCookieOptionsValidator>();
        services.AddOptions<CookieAuthenticationOptions>(AuthSchemes.Cookie).ValidateOnStart();
        // Read by the CSRF and session-rotation middleware: the one place that knows the cookie's name.
        services.AddSingleton(sp =>
        {
            var monitor = sp.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>();
            return new SessionCookieName(() =>
            {
                var cookie = monitor.Get(AuthSchemes.Cookie).Cookie;
                return cookie.Name ?? (cookie.SecurePolicy == CookieSecurePolicy.Always
                    ? SessionCookieName.HostDefault
                    : SessionCookieName.Default);
            });
        });

        services.AddAuthorization();

        // FilesController's file-collection RBAC decisions, extracted off its constructor.
        // Scoped so it shares the per-request ICurrentPermissions/IPermissionService instances.
        services.TryAddScoped<IFileAccessPolicy, FileAccessPolicy>();

        return services;
    }

    /// <summary>
    /// Logs one warning when Production runs without Redis: sessions and the login throttle then live
    /// in process memory, so only a single replica works and a restart signs everyone out.
    /// </summary>
    public static void WarnIfSessionsAreInMemory(IConfiguration config, IHostEnvironment env, ILogger logger)
    {
        if (!env.IsProduction() || !string.IsNullOrWhiteSpace(config.GetValue<string>("Redis:ConnectionString")))
            return;
        logger.LogWarning(
            "Redis:ConnectionString is empty in Production: sessions and login throttling are kept in process memory. " +
            "Run a single replica only; every restart signs all users out. Set Redis:ConnectionString for multi-instance or durable sessions.");
    }

    private static void ConfigureCookieOptions(CookieAuthenticationOptions options)
    {
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.SlidingExpiration = true;
        options.ExpireTimeSpan = AuthSchemes.SessionLifetime;
        // API, not MVC views: return 401/403 with an error envelope instead of redirecting.
        // Body added alongside the pre-existing status-code-only behavior (which is
        // preserved verbatim) so attribute-level challenges match the in-action error shape.
        options.Events.OnRedirectToLogin = OnRedirectToLoginAsync;
        options.Events.OnRedirectToAccessDenied = OnRedirectToAccessDeniedAsync;
        // Per-request liveness check, mirroring what BearerTokenAuthenticationHandler already does
        // on every bearer request: re-verifies IsActive on every cookie request too, so a
        // deactivated account's session dies on its very next request — regardless of how
        // IsActive got flipped (the generic item-update endpoint, a direct database write, ...).
        // The same read compares the ticket's session generation with the stored one.
        // Resolved from RequestServices (this delegate runs per-request, inside the pipeline's own
        // scope) rather than constructor-injected, so it carries none of
        // DistributedCacheTicketStore's singleton/scoped resolution constraint (see that class's
        // doc comment). RejectPrincipal() alone would only refuse this one request; SignOutAsync
        // additionally calls ITicketStore.RemoveAsync, so the ticket is actually gone from the
        // store afterward, not merely denied. Guarded by HasStarted the same way
        // BearerTokenAuthenticationHandler.HandleChallengeAsync/HandleForbiddenAsync are: this
        // event can in principle run after a downstream handler already began writing the
        // response, and SignOutAsync writes a Set-Cookie header — which throws once the response
        // has started.
        options.Events.OnValidatePrincipal = OnValidatePrincipalAsync;
    }

    private static Task OnRedirectToLoginAsync(RedirectContext<CookieAuthenticationOptions> ctx)
    {
        ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return ctx.Response.WriteAsJsonAsync(
            Envelope.Error(Struo.Api.Http.ErrorCodes.Unauthorized, "Authentication required.",
                traceId: Struo.Api.Http.RequestTraceId.For(ctx.HttpContext)),
            EnvelopeJsonOptionsHolder.Instance);
    }

    private static Task OnRedirectToAccessDeniedAsync(RedirectContext<CookieAuthenticationOptions> ctx)
    {
        ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
        return ctx.Response.WriteAsJsonAsync(
            Envelope.Error(Struo.Api.Http.ErrorCodes.Forbidden, "Forbidden.",
                traceId: Struo.Api.Http.RequestTraceId.For(ctx.HttpContext)),
            EnvelopeJsonOptionsHolder.Instance);
    }

    private static async Task OnValidatePrincipalAsync(CookieValidatePrincipalContext ctx)
    {
        var userIdClaim = ctx.Principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        var credentials = ctx.HttpContext.RequestServices.GetRequiredService<IUserCredentialStore>();
        var cred = Guid.TryParse(userIdClaim, out var userId)
            ? await credentials.FindByIdAsync(userId, ctx.HttpContext.RequestAborted)
            : null;
        // A ticket issued under another session generation is dead, like one of an inactive account.
        if (cred is null || !cred.IsActive || cred.SessionGeneration != SessionGenerationClaim.Read(ctx.Principal))
        {
            ctx.RejectPrincipal();
            if (!ctx.HttpContext.Response.HasStarted)
                await ctx.HttpContext.SignOutAsync(AuthSchemes.Cookie);
        }
    }
}
