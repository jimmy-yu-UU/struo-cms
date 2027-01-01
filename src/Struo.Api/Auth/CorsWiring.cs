// src/Struo.Api/Auth/CorsWiring.cs
using Microsoft.Extensions.Options;

namespace Struo.Api.Auth;

public static class CorsWiring
{
    public const string PolicyName = "StruoSpa";

    public static string[] ConfiguredOrigins(IConfiguration config) =>
        config.GetSection("Struo:Cors:AllowedOrigins").Get<string[]>() ?? [];

    public static bool HasConfiguredOrigins(IConfiguration config) =>
        ConfiguredOrigins(config).Length > 0;

    public static IServiceCollection AddStruoCors(this IServiceCollection services, IConfiguration config)
    {
        // Fails startup for an entry the policy cannot serve; see CorsOriginsValidator.
        services.AddOptions<StruoCorsOptions>()
            .BindConfiguration(StruoCorsOptions.SectionName)
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<StruoCorsOptions>, CorsOriginsValidator>();

        // Registration is unconditional so the policy is always resolvable by name. The policy callback
        // reads `config` when CorsOptions is first resolved, not here, so it sees the origins the host's
        // configuration holds at that point, the same ones UseStruoCors checks. The policy is empty
        // (matches nothing) unless cross-origin is configured, and UseStruoCors only calls
        // app.UseCors(...) when HasConfiguredOrigins is true, so an empty policy is never invoked.
        services.AddCors();
        services.Configure<Microsoft.AspNetCore.Cors.Infrastructure.CorsOptions>(options =>
        {
            options.AddPolicy(PolicyName, policy =>
            {
                var origins = ConfiguredOrigins(config);
                if (origins.Length == 0) return;
                policy.WithOrigins(origins)
                      .AllowCredentials()
                      .AllowAnyHeader()
                      .AllowAnyMethod()
                      .WithExposedHeaders("Content-Disposition", "Retry-After");
            });
        });
        return services;
    }

    public static IApplicationBuilder UseStruoCors(this IApplicationBuilder app, IConfiguration config)
    {
        if (HasConfiguredOrigins(config)) app.UseCors(PolicyName);
        return app;
    }
}
