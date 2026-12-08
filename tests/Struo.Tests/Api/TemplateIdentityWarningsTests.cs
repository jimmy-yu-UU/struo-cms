using AwesomeAssertions;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging;
using Struo.Api.Auth;
using Struo.Api.Hosting;
using Struo.Application.Configuration;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Api;

// A project that kept the template's identity shares its DataProtection application name, and with Redis
// its key ring, with every other such project. The values are injected: the test host's entry assembly is
// the test runner, and this tree's own props file is not the template's in a fork.
public sealed class TemplateIdentityWarningsTests
{
    private const string OwnName = "Acme";
    private const string OwnId = "0b6f3c1e-2d4a-4a57-9d1e-5f3a8c7b9e10";

    private static List<string> Run(string environment, string applicationName, string? userSecretsId)
    {
        var logger = new ListLogger();
        TemplateIdentityWarnings.Log(
            applicationName, userSecretsId, new HostingEnvironment { EnvironmentName = environment }, logger);
        logger.Entries.Should().OnlyContain(e => e.Level == LogLevel.Warning);
        return logger.Entries.Select(e => e.Message).ToList();
    }

    private static void AssertNamesTheWayOut(string message) =>
        message.Should().Contain("./struo project:init <Name>")
            .And.Contain("DataProtection:ApplicationName").And.Contain("DataProtection__ApplicationName")
            .And.Contain(DataProtectionWiring.RedisKeyRingKey);

    [Fact]
    public void Production_with_the_default_application_name_warns_once()
    {
        var message = Run("Production", ProjectIdentity.DefaultName, OwnId).Should().ContainSingle().Subject;

        message.Should().Contain("DataProtection:ApplicationName").And.Contain("default project name");
        AssertNamesTheWayOut(message);
    }

    [Fact]
    public void Production_with_a_configured_application_name_does_not_warn_about_the_name() =>
        Run("Production", OwnName, OwnId).Should().BeEmpty();

    [Theory]
    [InlineData("Development")]
    [InlineData("Staging")]
    public void Outside_Production_the_default_name_is_not_warned_about(string environment) =>
        Run(environment, ProjectIdentity.DefaultName, OwnId).Should().BeEmpty();

    [Fact]
    public void Production_with_the_template_user_secrets_id_warns_once()
    {
        var message = Run("Production", OwnName, TemplateIdentity.StoreId).Should().ContainSingle().Subject;

        message.Should().Contain("user-secrets id").And.Contain("./struo project:init <Name>")
            .And.NotContain(DataProtectionWiring.RedisKeyRingKey);
    }

    [Theory]
    [InlineData(OwnId)]
    [InlineData(null)]
    public void Production_with_another_or_no_user_secrets_id_does_not_warn_about_the_id(string? id) =>
        Run("Production", OwnName, id).Should().BeEmpty();

    [Theory]
    [InlineData("Development")]
    [InlineData("Staging")]
    public void Outside_Production_the_template_user_secrets_id_is_not_warned_about(string environment) =>
        Run(environment, OwnName, TemplateIdentity.StoreId).Should().BeEmpty();

    [Fact]
    public void Both_conditions_give_one_warning_each() =>
        Run("Production", ProjectIdentity.DefaultName, TemplateIdentity.StoreId).Should().HaveCount(2);

    [Fact]
    public void The_id_comparison_ignores_case_and_surrounding_space() =>
        Run("Production", OwnName, $"  {TemplateIdentity.StoreId.ToUpperInvariant()} ").Should().ContainSingle();
}
