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
}
