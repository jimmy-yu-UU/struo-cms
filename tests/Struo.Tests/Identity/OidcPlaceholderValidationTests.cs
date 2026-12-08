using AwesomeAssertions;
using Struo.Application.Security;
using Xunit;

namespace Struo.Tests.Identity;

// The shipped appsettings.json carries "REPLACE_ME" in the provider entries; an enabled provider must
// not start with one.
public class OidcPlaceholderValidationTests
{
    private static OidcOptions Options(Action<OidcProviderOptions>? mutate = null, bool enabled = true)
    {
        var provider = new OidcProviderOptions
        {
            Enabled = enabled,
            DisplayName = "Acme",
            Authority = "https://login.example.com/tenant/v2.0",
            ClientId = "client",
            ClientSecret = "secret",
        };
        mutate?.Invoke(provider);
        var options = new OidcOptions();
        options.Providers["acme"] = provider;
        return options;
    }

    private static string[] Failures(OidcOptions options) =>
        [.. new OidcOptionsValidator().Validate(null, options).Failures ?? []];

    [Theory]
    [InlineData("DisplayName", "Oidc__Providers__acme__DisplayName")]
    [InlineData("Authority", "Oidc__Providers__acme__Authority")]
    [InlineData("ClientId", "Oidc__Providers__acme__ClientId")]
    [InlineData("ClientSecret", "Oidc__Providers__acme__ClientSecret")]
    public void An_enabled_provider_rejects_the_placeholder_in_each_required_field(string field, string envVar)
    {
        var options = Options(p => typeof(OidcProviderOptions).GetProperty(field)!.SetValue(p, " replace_me "));

        Failures(options).Should().ContainSingle(f =>
            f.Contains($"Oidc:Providers:acme:{field}") && f.Contains("REPLACE_ME") && f.Contains(envVar));
    }

    [Fact]
    public void A_disabled_provider_may_keep_the_placeholders() =>
        Failures(Options(p => p.ClientId = "REPLACE_ME", enabled: false)).Should().BeEmpty();

    [Fact]
    public void An_enabled_provider_with_real_values_passes() =>
        Failures(Options()).Should().BeEmpty();

    [Fact]
    public void The_tenant_id_placeholder_is_rejected_in_the_authority() =>
        Failures(Options(p => p.Authority = "https://login.microsoftonline.com/REPLACE_TENANT_ID/v2.0"))
            .Should().Contain(f => f.Contains("Oidc:Providers:acme:Authority") && f.Contains("REPLACE_TENANT_ID"));

    [Theory]
    [InlineData("REPLACE_TENANT_ID")]
    [InlineData("replace_me")]
    public void An_enabled_provider_rejects_a_placeholder_pinned_tenant(string tenant) =>
        Failures(Options(p => p.AllowedTenantId = tenant)).Should().ContainSingle(f =>
            f.Contains("Oidc:Providers:acme:AllowedTenantId") && f.Contains("Oidc__Providers__acme__AllowedTenantId"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("11111111-2222-3333-4444-555555555555")]
    public void An_enabled_provider_accepts_no_tenant_pin_or_a_real_one(string? tenant) =>
        Failures(Options(p => p.AllowedTenantId = tenant)).Should().BeEmpty();

    [Fact]
    public void A_disabled_provider_may_keep_the_placeholder_tenant() =>
        Failures(Options(p => p.AllowedTenantId = "REPLACE_TENANT_ID", enabled: false)).Should().BeEmpty();

    [Theory]
    [InlineData(" ")]
    [InlineData("	")]
    public void An_enabled_provider_rejects_a_whitespace_only_tenant_pin(string tenant) =>
        Failures(Options(p => p.AllowedTenantId = tenant)).Should().ContainSingle(f =>
            f.Contains("Oidc:Providers:acme:AllowedTenantId") && f.Contains("Oidc__Providers__acme__AllowedTenantId"));

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void An_enabled_provider_rejects_an_empty_or_blank_domain_entry_naming_its_index(string entry) =>
        Failures(Options(p => p.AllowedEmailDomains = ["corp.example", entry])).Should().ContainSingle(f =>
            f.Contains("Oidc:Providers:acme:AllowedEmailDomains:1")
            && f.Contains("Oidc__Providers__acme__AllowedEmailDomains__1"));

    [Fact]
    public void An_enabled_provider_accepts_real_domains_and_none() =>
        Failures(Options(p => p.AllowedEmailDomains = ["corp.example", "other.example"])).Should().BeEmpty();

    [Theory]
    [InlineData("@corp.com")]
    [InlineData(" corp.com")]
    [InlineData("corp.com ")]
    [InlineData("*.corp.com")]
    [InlineData("corp .com")]
    public void An_enabled_provider_rejects_a_domain_entry_that_can_never_match(string entry)
    {
        var failures = Failures(Options(p => p.AllowedEmailDomains = ["other.example", entry]));

        failures.Should().ContainSingle(f =>
            f.Contains("Oidc:Providers:acme:AllowedEmailDomains:1")
            && f.Contains("Oidc__Providers__acme__AllowedEmailDomains__1")
            && !f.Contains(entry));
    }

    [Theory]
    [InlineData(" 11111111-2222-3333-4444-555555555555")]
    [InlineData("11111111-2222-3333-4444-555555555555 ")]
    public void An_enabled_provider_rejects_a_tenant_pin_with_surrounding_white_space(string tenant) =>
        Failures(Options(p => p.AllowedTenantId = tenant)).Should().ContainSingle(f =>
            f.Contains("Oidc:Providers:acme:AllowedTenantId") && f.Contains("Oidc__Providers__acme__AllowedTenantId")
            && !f.Contains("11111111"));

    [Fact]
    public void An_enabled_provider_accepts_a_clean_tenant_pin_and_domain_entry() =>
        Failures(Options(p =>
        {
            p.AllowedTenantId = "11111111-2222-3333-4444-555555555555";
            p.AllowedEmailDomains = ["corp.example"];
        })).Should().BeEmpty();

    [Theory]
    [InlineData("http://keycloak:8080/realms/main")]
    [InlineData("login.example.com/tenant")]
    [InlineData("/tenant")]
    public void An_enabled_provider_rejects_an_authority_that_is_not_an_absolute_https_url(string authority) =>
        Failures(Options(p => p.Authority = authority)).Should().ContainSingle(f =>
            f.Contains("Oidc:Providers:acme:Authority") && f.Contains("Oidc__Providers__acme__Authority")
            && !f.Contains(authority));

    [Fact]
    public void An_enabled_provider_accepts_an_https_authority() =>
        Failures(Options(p => p.Authority = "https://login.example.com/tenant")).Should().BeEmpty();

    [Fact]
    public void A_blank_authority_yields_only_the_required_field_failure() =>
        Failures(Options(p => p.Authority = "")).Should().ContainSingle(f => f.Contains("requires Authority"));

    [Fact]
    public void A_placeholder_authority_yields_only_the_placeholder_failure() =>
        Failures(Options(p => p.Authority = "REPLACE_ME")).Should()
            .ContainSingle(f => f.Contains("Oidc:Providers:acme:Authority") && f.Contains("REPLACE_ME"));

    [Fact]
    public void A_disabled_provider_may_keep_pins_and_an_authority_that_would_fail()
    {
        Failures(Options(p =>
        {
            p.Authority = "http://keycloak:8080/realms/main";
            p.AllowedTenantId = " x ";
            p.AllowedEmailDomains = ["@corp.com"];
        }, enabled: false)).Should().BeEmpty();
    }

    [Fact]
    public void A_disabled_provider_may_keep_blank_pins() =>
        Failures(Options(p =>
        {
            p.AllowedTenantId = " ";
            p.AllowedEmailDomains = [" "];
        }, enabled: false)).Should().BeEmpty();
}
