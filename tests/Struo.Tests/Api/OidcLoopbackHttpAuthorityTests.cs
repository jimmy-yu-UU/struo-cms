using AwesomeAssertions;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Struo.Api.Auth;
using Struo.Application.Security;
using Xunit;

namespace Struo.Tests.Api;

/// <summary>
/// An enabled provider's Authority is an absolute https URL, except that the Development environment accepts
/// http for a loopback host; the OpenID Connect handler then stops requiring https for that provider alone.
/// </summary>
public sealed class OidcLoopbackHttpAuthorityTests
{
    private const string Key = "Oidc:Providers:local:Authority";

    private sealed class FakeEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "Struo.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static ServiceProvider Build(string? environment, params (string Id, string Authority)[] providers)
    {
        var settings = new Dictionary<string, string?>();
        foreach (var (id, authority) in providers)
        {
            settings[$"Oidc:Providers:{id}:Enabled"] = "true";
            settings[$"Oidc:Providers:{id}:DisplayName"] = id;
            settings[$"Oidc:Providers:{id}:Authority"] = authority;
            settings[$"Oidc:Providers:{id}:ClientId"] = "client";
            settings[$"Oidc:Providers:{id}:ClientSecret"] = "secret";
            settings[$"Oidc:Providers:{id}:AllowedEmailDomains:0"] = "example.com";
        }
        var config = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        if (environment is not null) services.AddSingleton<IHostEnvironment>(new FakeEnvironment(environment));
        services.AddLogging();
        services.AddDataProtection();
        services.AddStruoOidc(config);
        return services.BuildServiceProvider();
    }

    private static string[] Failures(ServiceProvider provider)
    {
        var act = () => provider.GetRequiredService<IOptions<OidcOptions>>().Value;
        return act.Should().Throw<OptionsValidationException>().Which.Failures.ToArray();
    }

    [Theory]
    [InlineData("http://localhost:8080/realms/struo")]
    [InlineData("http://localhost./realms/struo")]
    [InlineData("http://127.0.0.1:8080/realms/struo")]
    [InlineData("http://[::1]:8080/realms/struo")]
    public void Development_starts_with_an_http_loopback_authority_and_relaxes_the_handler(string authority)
    {
        using var provider = Build(Environments.Development, ("local", authority));

        provider.GetRequiredService<IOptions<OidcOptions>>().Value.Providers.Should().ContainKey("local");
        provider.GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>()
            .Get(AuthSchemes.OidcFor("local")).RequireHttpsMetadata.Should().BeFalse();
    }

    [Theory]
    [InlineData("http://localhost.example.com/realms/struo")]
    [InlineData("http://127.0.0.1.nip.io/realms/struo")]
    [InlineData("http://192.168.1.10/realms/struo")]
    [InlineData("http://example.com/realms/struo")]
    public void Development_refuses_an_http_authority_that_is_not_loopback(string authority)
    {
        using var provider = Build(Environments.Development, ("local", authority));

        Failures(provider).Should().ContainSingle(f => f.Contains(Key));
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    [InlineData(null)]
    public void Outside_Development_http_is_refused_even_for_localhost(string? environment)
    {
        using var provider = Build(environment, ("local", "http://localhost:8080/realms/struo"));

        Failures(provider).Should().ContainSingle(f => f.Contains(Key));
    }

    [Fact]
    public void The_refusal_names_the_key_and_states_the_exception()
    {
        using var provider = Build(Environments.Production, ("local", "http://localhost:8080/realms/struo"));

        var message = Failures(provider).Single();

        message.Should().Contain(Key).And.Contain("https").And.Contain("Development").And.Contain("loopback");
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public void An_https_authority_is_accepted_and_keeps_the_handler_strict(string environment)
    {
        using var provider = Build(environment, ("local", "https://login.example.test/realms/struo"));

        provider.GetRequiredService<IOptions<OidcOptions>>().Value.Providers.Should().ContainKey("local");
        provider.GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>()
            .Get(AuthSchemes.OidcFor("local")).RequireHttpsMetadata.Should().BeTrue();
    }

    [Fact]
    public void Only_the_qualifying_provider_is_relaxed()
    {
        using var provider = Build(
            Environments.Development,
            ("local", "http://localhost:8080/realms/struo"), ("remote", "https://login.example.test/realms/struo"));

        provider.GetRequiredService<IOptions<OidcOptions>>().Value.Providers.Should().HaveCount(2);
        var monitor = provider.GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>();
        monitor.Get(AuthSchemes.OidcFor("local")).RequireHttpsMetadata.Should().BeFalse();
        monitor.Get(AuthSchemes.OidcFor("remote")).RequireHttpsMetadata.Should().BeTrue();
    }
}
