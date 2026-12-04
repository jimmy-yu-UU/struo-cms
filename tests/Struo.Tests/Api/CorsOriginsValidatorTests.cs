using AwesomeAssertions;
using Struo.Api.Auth;
using Xunit;

namespace Struo.Tests.Api;

// The CORS policy allows credentials, so every Struo:Cors:AllowedOrigins entry is an explicit origin:
// scheme, host and an optional port. Other shapes either throw on the first request or match nothing.
public class CorsOriginsValidatorTests
{
    private static string[] Failures(params string[] origins) =>
        [.. new CorsOriginsValidator().Validate(null, new StruoCorsOptions { AllowedOrigins = origins }).Failures ?? []];

    [Fact]
    public void Bare_wildcard_is_rejected_because_credentials_are_allowed() =>
        Failures("*").Should().ContainSingle(f =>
            f.Contains("Struo:Cors:AllowedOrigins:0")
            && f.Contains("Struo__Cors__AllowedOrigins__0")
            && f.Contains("credentials")
            && f.Contains("explicit"));

    [Theory]
    [InlineData("https://*.example.com")]
    [InlineData("*.example.com")]
    [InlineData("https://admin.example.com/")]
    [InlineData("https://admin.example.com/app")]
    [InlineData("admin.example.com")]
    [InlineData("ftp://admin.example.com")]
    [InlineData("https://user@admin.example.com")]
    [InlineData("https://admin.example.com?x=1")]
    [InlineData("https://admin.example.com#top")]
    [InlineData("https://admin.example.com:443")]
    [InlineData("http://admin.example.com:80")]
    [InlineData("HTTPS://Admin.Example.com:443")]
    [InlineData("https://admin.example.com:0443")]
    [InlineData("https://admin.example.com:")]
    [InlineData("https://admin.example.com:08080")]
    [InlineData("http://admin.example.com:080")]
    [InlineData("https://[::1]:443")]
    [InlineData("")]
    [InlineData("  ")]
    public void An_entry_that_is_not_an_absolute_origin_is_rejected(string origin) =>
        Failures(origin).Should().ContainSingle(f =>
            f.Contains("Struo:Cors:AllowedOrigins:0") && f.Contains("Struo__Cors__AllowedOrigins__0"));

    [Theory]
    [InlineData("https://admin.example.com")]
    [InlineData("http://localhost:5173")]
    [InlineData("https://admin.example.com:8443")]
    [InlineData("http://127.0.0.1:3000")]
    [InlineData("http://[::1]:5173")]
    [InlineData("HTTPS://Admin.Example.com")]
    [InlineData("https://admin.example.com:80")]
    [InlineData("https://[::1]:8443")]
    [InlineData("http://admin.example.com:443")]
    public void An_absolute_origin_is_accepted(string origin) =>
        Failures(origin).Should().BeEmpty();

    [Fact]
    public void No_origins_is_accepted_and_every_bad_entry_is_reported_by_index() =>
        (Failures().Length, Failures("https://a.example.com", "*", "b.example.com").Length).Should().Be((0, 2));

    [Fact]
    public void A_default_port_is_rejected_with_the_instruction_to_drop_it() =>
        Failures("https://admin.example.com:443").Should().ContainSingle(f =>
            f.Contains("default port") && f.Contains("omit") && f.Contains("Struo:Cors:AllowedOrigins:0")
            && !f.Contains("match nothing"));

    [Fact]
    public void A_failure_never_echoes_the_entry_which_may_carry_credentials() =>
        Failures("https://user:s3cret@admin.example.com").Should().ContainSingle(f => !f.Contains("s3cret"));

    [Fact]
    public void The_failure_for_a_later_entry_names_its_index() =>
        Failures("https://a.example.com", "*").Should().ContainSingle(f => f.Contains("Struo:Cors:AllowedOrigins:1"));
}
