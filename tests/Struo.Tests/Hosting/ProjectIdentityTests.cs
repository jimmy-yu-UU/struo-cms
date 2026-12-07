using System.Reflection;
using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.UserSecrets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Options;
using Struo.Api.Auth;
using Struo.Api.Hosting;
using Struo.Application.Configuration;
using Xunit;

namespace Struo.Tests.Hosting;

public sealed class ProjectIdentityTests
{
    private const string TemplateId = "146a8519-b264-4411-8481-b400175e4944";

    private static ServiceProvider Build(Dictionary<string, string?> settings, ProjectIdentity? identity = null)
    {
        var services = new ServiceCollection()
            .AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(settings).Build())
            .AddSingleton<IHostEnvironment>(new HostingEnvironment { ContentRootPath = Path.GetTempPath() });
        if (identity is not null) services.AddSingleton(identity);
        services.AddStruoOptions();
        services.AddStruoDataProtection();
        return services.BuildServiceProvider();
    }

    [Fact]
    public void The_host_assembly_carries_the_project_name_and_the_user_secrets_id_of_the_props_file()
    {
        var assembly = typeof(Program).Assembly;

        ProjectIdentity.FromAssembly(assembly).Name.Should().Be("StruoCMS");
        assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Should().ContainSingle(a => a.Key == "StruoProjectName" && a.Value == "StruoCMS");
        assembly.GetCustomAttribute<UserSecretsIdAttribute>()!.UserSecretsId.Should().Be(TemplateId);
    }

    [Fact]
    public void An_assembly_without_the_metadata_gives_the_name_StruoCMS()
    {
        ProjectIdentity.FromAssembly(typeof(object).Assembly).Name.Should().Be("StruoCMS");
        ProjectIdentity.FromAssembly(null).Name.Should().Be("StruoCMS");
    }

    [Fact]
    public void With_nothing_configured_both_names_are_the_project_name()
    {
        using var provider = Build([], new ProjectIdentity("Acme"));

        provider.GetRequiredService<IOptions<BrandingOptions>>().Value.Name.Should().Be("Acme");
        provider.GetRequiredService<IOptions<StruoDataProtectionOptions>>().Value.ApplicationName.Should().Be("Acme");
    }

    [Fact]
    public void A_configured_value_wins_over_the_project_name()
    {
        using var provider = Build(
            new() { ["Branding:Name"] = "Configured Brand", ["DataProtection:ApplicationName"] = "configured-app" },
            new ProjectIdentity("Acme"));

        provider.GetRequiredService<IOptions<BrandingOptions>>().Value.Name.Should().Be("Configured Brand");
        provider.GetRequiredService<IOptions<StruoDataProtectionOptions>>().Value.ApplicationName.Should().Be("configured-app");
    }

    [Fact]
    public void Without_a_registered_identity_both_names_are_StruoCMS()
    {
        using var provider = Build([]);

        provider.GetRequiredService<IOptions<BrandingOptions>>().Value.Name.Should().Be("StruoCMS");
        provider.GetRequiredService<IOptions<StruoDataProtectionOptions>>().Value.ApplicationName.Should().Be("StruoCMS");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void A_blank_configured_application_name_still_fails_validation(string blank)
    {
        using var provider = Build(new() { ["DataProtection:ApplicationName"] = blank }, new ProjectIdentity("Acme"));

        var act = () => provider.GetRequiredService<IOptions<StruoDataProtectionOptions>>().Value;

        act.Should().Throw<OptionsValidationException>()
            .Which.Failures.Should().ContainSingle(f => f.Contains("DataProtection:ApplicationName must not be blank."));
    }
}
