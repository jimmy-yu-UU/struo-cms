using System.Reflection;
using System.Reflection.Emit;
using System.Text.RegularExpressions;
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
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Hosting;

public sealed class ProjectIdentityTests
{
    private static ServiceProvider Build(
        Dictionary<string, string?> settings, ProjectIdentity? identity = null, Action<IServiceCollection>? afterRegistration = null)
    {
        var services = new ServiceCollection()
            .AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(settings).Build())
            .AddSingleton<IHostEnvironment>(new HostingEnvironment { ContentRootPath = Path.GetTempPath() });
        if (identity is not null) services.AddSingleton(identity);
        services.AddStruoOptions();
        services.AddStruoDataProtection();
        afterRegistration?.Invoke(services);
        return services.BuildServiceProvider();
    }

    private static string PropsValue(string element) =>
        Regex.Match(File.ReadAllText(Path.Combine(RepoRoot.Find(), "struo.project.props")), $"<{element}>([^<]*)</{element}>")
            .Groups[1].Value.Trim();

    private static Assembly AssemblyWithName(string? value)
    {
        var assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("Dyn" + Guid.NewGuid().ToString("N")), AssemblyBuilderAccess.Run);
        if (value is null) return assembly;
        var constructor = typeof(AssemblyMetadataAttribute).GetConstructor([typeof(string), typeof(string)])!;
        assembly.SetCustomAttribute(new CustomAttributeBuilder(constructor, [ProjectIdentity.MetadataKey, value]));
        return assembly;
    }

    [Fact]
    public void The_host_assembly_carries_the_project_name_and_the_user_secrets_id_of_the_props_file()
    {
        var assembly = typeof(Program).Assembly;
        var name = PropsValue("StruoProjectName");
        var id = PropsValue("StruoUserSecretsId");

        name.Should().NotBeEmpty();
        ProjectIdentity.FromAssembly(assembly).Name.Should().Be(name);
        assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Should().ContainSingle(a => a.Key == "StruoProjectName" && a.Value == name);
        assembly.GetCustomAttribute<UserSecretsIdAttribute>()!.UserSecretsId.Should().Be(id);
    }

    [Fact]
    public void Every_assembly_built_in_the_tree_carries_the_project_name()
    {
        typeof(Struo.Tests.Support.RepoRoot).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Should().ContainSingle(a => a.Key == "StruoProjectName" && a.Value == PropsValue("StruoProjectName"));
    }

    [Fact]
    public void An_assembly_without_the_metadata_gives_the_default_name()
    {
        ProjectIdentity.FromAssembly(typeof(object).Assembly).Name.Should().Be(ProjectIdentity.DefaultName);
        ProjectIdentity.FromAssembly(null).Name.Should().Be(ProjectIdentity.DefaultName);
        ProjectIdentity.FromAssembly(AssemblyWithName(null)).Name.Should().Be(ProjectIdentity.DefaultName);
    }

    [Theory]
    [InlineData("Acme", "Acme")]
    [InlineData("  Acme 	", "Acme")]
    [InlineData("   ", ProjectIdentity.DefaultName)]
    [InlineData("", ProjectIdentity.DefaultName)]
    public void The_name_is_the_trimmed_metadata_value(string value, string expected) =>
        ProjectIdentity.FromAssembly(AssemblyWithName(value)).Name.Should().Be(expected);

    [Fact]
    public void The_entry_assembly_of_the_test_process_carries_no_project_name()
    {
        var entry = Assembly.GetEntryAssembly();

        entry.Should().NotBeNull();
        entry!.GetCustomAttributes<AssemblyMetadataAttribute>().Should().NotContain(
            a => a.Key == ProjectIdentity.MetadataKey,
            "the test process's entry assembly is now built in this tree, so test hosts would take this project's name " +
            $"instead of '{ProjectIdentity.DefaultName}' and the tests that assert the default name would fail in a fork " +
            "that ran project:init; the runner must start the tests from an assembly built outside the tree");
        ProjectIdentity.FromHost().Name.Should().Be(ProjectIdentity.DefaultName);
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
    public void Without_a_registered_identity_both_names_are_the_host_name()
    {
        using var provider = Build([]);

        provider.GetRequiredService<IOptions<BrandingOptions>>().Value.Name.Should().Be(ProjectIdentity.FromHost().Name);
        provider.GetRequiredService<IOptions<StruoDataProtectionOptions>>().Value.ApplicationName.Should().Be(ProjectIdentity.FromHost().Name);
    }

    [Fact]
    public void A_value_the_fork_sets_in_code_wins_over_configuration_and_the_project_name()
    {
        using var provider = Build(
            new() { ["Branding:Name"] = "Configured Brand", ["DataProtection:ApplicationName"] = "configured-app" },
            new ProjectIdentity("Acme"),
            services =>
            {
                services.Configure<BrandingOptions>(o => o.Name = "Code Brand");
                services.Configure<StruoDataProtectionOptions>(o => o.ApplicationName = "code-app");
            });

        provider.GetRequiredService<IOptions<BrandingOptions>>().Value.Name.Should().Be("Code Brand");
        provider.GetRequiredService<IOptions<StruoDataProtectionOptions>>().Value.ApplicationName.Should().Be("code-app");
    }

    [Fact]
    public void A_value_the_fork_sets_in_code_wins_when_nothing_is_configured()
    {
        using var provider = Build(
            [], new ProjectIdentity("Acme"),
            services =>
            {
                services.Configure<BrandingOptions>(o => o.Name = "Code Brand");
                services.Configure<StruoDataProtectionOptions>(o => o.ApplicationName = "code-app");
            });

        provider.GetRequiredService<IOptions<BrandingOptions>>().Value.Name.Should().Be("Code Brand");
        provider.GetRequiredService<IOptions<StruoDataProtectionOptions>>().Value.ApplicationName.Should().Be("code-app");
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
