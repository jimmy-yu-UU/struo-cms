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

    public static IServiceCollection AddStruoCors(this IServiceCollection services)
    {
        // Fails startup for an entry the policy cannot serve; see CorsOriginsValidator.
        services.AddOptions<StruoCorsOptions>()
            .BindConfiguration(StruoCorsOptions.SectionName)
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<StruoCorsOptions>, CorsOriginsValidator>();

        // Registration is unconditional so the policy is always resolvable by name. The policy reads the
        // DI-resolved IConfiguration when it is first built, the same final configuration UseStruoCors
        // reads, not the `config` captured here at registration time. The policy itself is empty (matches
        // nothing) unless cross-origin is actually configured, which keeps the default-off behavior
        // byte-for-byte: UseStruoCors only calls app.UseCors(...) when HasConfiguredOrigins is true, so
        // an empty policy is never invoked.
        services.AddCors();
        services.AddOptions<Microsoft.AspNetCore.Cors.Infrastructure.CorsOptions>()
            .Configure<IConfiguration>((options, resolvedConfig) =>
            {
                options.AddPolicy(PolicyName, policy =>
                {
                    var origins = ConfiguredOrigins(resolvedConfig);
                    if (origins.Length == 0) return;
                    policy.WithOrigins(origins)
                          .AllowCredentials()
                          .AllowAnyHeader()
                          .AllowAnyMethod();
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
