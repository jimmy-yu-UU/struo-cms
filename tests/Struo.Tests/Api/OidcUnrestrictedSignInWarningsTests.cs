using AwesomeAssertions;
using Microsoft.Extensions.Logging;
using Struo.Api.Auth;
using Struo.Application.Security;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Api;

public sealed class OidcUnrestrictedSignInWarningsTests
{
    private static OidcProviderOptions Provider(
        bool requireVerified = false, string? tenant = null, string[]? domains = null, bool enabled = true) =>
        new()
        {
            Enabled = enabled, Authority = "https://idp.example.test", ClientSecret = "s3cret-value",
            RequireEmailVerified = requireVerified, AllowedTenantId = tenant, AllowedEmailDomains = domains ?? [],
        };

    private static ListLogger Run(params (string Id, OidcProviderOptions Options)[] providers)
    {
        var options = new OidcOptions();
        foreach (var (id, provider) in providers) options.Providers[id] = provider;
        var logger = new ListLogger();
        OidcUnrestrictedSignInWarnings.Log(options, logger);
        return logger;
    }

    [Fact]
    public void A_provider_with_no_verification_tenant_or_domain_warns_once_naming_the_keys()
    {
        var entry = Run(("acme", Provider())).Entries.Should().ContainSingle().Which;

        entry.Level.Should().Be(LogLevel.Warning);
        entry.Message.Should().Contain("acme")
            .And.Contain("Oidc:Providers:acme:RequireEmailVerified").And.Contain("Oidc__Providers__acme__RequireEmailVerified")
            .And.Contain("Oidc:Providers:acme:AllowedTenantId").And.Contain("Oidc__Providers__acme__AllowedTenantId")
            .And.Contain("Oidc:Providers:acme:AllowedEmailDomains").And.Contain("Oidc__Providers__acme__AllowedEmailDomains");
        entry.Message.Should().NotContain("s3cret-value");
    }

    [Fact]
    public void Required_verification_logs_nothing() =>
        Run(("a", Provider(requireVerified: true))).Entries.Should().BeEmpty();

    [Fact]
    public void A_tenant_pin_logs_nothing() =>
        Run(("a", Provider(tenant: "tenant-1"))).Entries.Should().BeEmpty();

    [Fact]
    public void An_email_domain_pin_logs_nothing() =>
        Run(("a", Provider(domains: ["corp.example"]))).Entries.Should().BeEmpty();

    [Fact]
    public void Blank_pins_do_not_count()
    {
        Run(("a", Provider(tenant: " ", domains: [" "]))).Entries.Should().ContainSingle();
    }

    [Fact]
    public void A_disabled_provider_logs_nothing() =>
        Run(("a", Provider(enabled: false))).Entries.Should().BeEmpty();

    [Fact]
    public void Each_offending_provider_gets_its_own_warning()
    {
        var logger = Run(("one", Provider()), ("two", Provider()), ("three", Provider(requireVerified: true)));

        logger.Entries.Should().HaveCount(2);
        logger.Entries.Select(e => e.Message).Should().Contain(m => m.Contains("one"))
            .And.Contain(m => m.Contains("two"));
    }
}
