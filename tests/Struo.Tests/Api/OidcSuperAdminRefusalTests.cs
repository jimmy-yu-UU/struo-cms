using System.Security.Claims;
using AwesomeAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Struo.Api.Auth;
using Struo.Application.Security;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Api;

/// <summary>A super-admin refused at a provider is logged server-side by provider key and user id, and the
/// provider's <c>AllowSuperAdminSignIn</c> key binds from configuration.</summary>
public sealed class OidcSuperAdminRefusalTests
{
    private sealed class RefusingLogin(Guid userId) : IExternalLoginService
    {
        public ExternalLoginPolicy? Policy { get; private set; }

        public Task<ExternalLoginResult> ResolveOrProvisionAsync(
            ExternalIdentity identity, ExternalLoginPolicy policy, CancellationToken ct = default)
        {
            Policy = policy;
            return Task.FromResult(ExternalLoginResult.Fail(ExternalLoginFailure.SuperAdminNotAllowed, userId));
        }
    }

    private sealed class ListLoggerFactory(ILogger logger) : ILoggerFactory
    {
        public void AddProvider(ILoggerProvider provider) { }
        public ILogger CreateLogger(string categoryName) => logger;
        public void Dispose() { }
    }

    private static OidcOptions Bind(string? allowSuperAdmin)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Oidc:Providers:acme:Enabled"] = "true",
            ["Oidc:Providers:acme:AllowSuperAdminSignIn"] = allowSuperAdmin,
        };
        var config = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        return config.GetSection(OidcOptions.SectionName).Get<OidcOptions>()!;
    }

    [Fact]
    public async Task A_refused_super_admin_is_logged_with_provider_and_user_id_only()
    {
        var userId = Guid.CreateVersion7();
        var login = new RefusingLogin(userId);
        var logger = new ListLogger();
        using var services = new ServiceCollection()
            .AddSingleton<IExternalLoginService>(login)
            .AddSingleton<ILoggerFactory>(new ListLoggerFactory(logger))
            .AddSingleton(Options.Create(Bind(null)))
            .BuildServiceProvider();
        var http = new DefaultHttpContext { RequestServices = services };
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim("email", "root@corp.example")]));

        var result = await OidcWiring.ResolveLocalPrincipalAsync(http, principal, "acme");

        result.Principal.Should().BeNull();
        result.Failure.Should().Be(ExternalLoginFailure.SuperAdminNotAllowed);
        login.Policy!.AllowSuperAdminSignIn.Should().BeFalse();
        var entry = logger.Entries.Should().ContainSingle().Which;
        entry.Level.Should().Be(LogLevel.Warning);
        entry.Message.Should().Contain("acme").And.Contain(userId.ToString())
            .And.Contain("Oidc:Providers:acme:AllowSuperAdminSignIn");
        entry.Message.Should().NotContain("root@corp.example");
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("false", false)]
    [InlineData("true", true)]
    public void The_option_binds_from_configuration_and_defaults_to_false(string? value, bool expected) =>
        Bind(value).Providers["acme"].AllowSuperAdminSignIn.Should().Be(expected);
}
