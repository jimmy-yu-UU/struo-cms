using AwesomeAssertions;
using FluentMigrator.Runner.Processors;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Struo.Application.Configuration;
using Struo.Infrastructure.Metadata;
using Struo.Infrastructure.Migrations;
using Xunit;

namespace Struo.Tests.Migrations;

/// <summary>
/// <c>Database:MigrationCommandTimeoutSeconds</c> reaches the runner's <see cref="ProcessorOptions.Timeout"/>,
/// which the provider processors apply to every command they create. FluentMigrator leaves the command
/// timeout at the provider default when it is null and sets it to the given seconds otherwise, so 0 is
/// passed as a zero timeout, which the ADO.NET providers read as no timeout.
/// </summary>
public sealed class MigrationCommandTimeoutTests
{
    private static ProcessorOptions ResolvedOptions(MigrationHostOptions options)
    {
        var host = new MigrationHost(options, NullLoggerFactory.Instance);
        using var sp = host.BuildRunner(preview: true, NullLoggerFactory.Instance);
        using var scope = sp.CreateScope();
        return scope.ServiceProvider.GetRequiredService<IOptionsSnapshot<ProcessorOptions>>().Value;
    }

    private static MigrationHostOptions HostOptions(int? seconds)
    {
        var options = new MigrationHostOptions(
            StruoDbType.Sqlite, "Data Source=:memory:", "struo_", [typeof(MigrationHost).Assembly], LockTimeoutSeconds: 5);
        return seconds is { } s ? options with { CommandTimeoutSeconds = s } : options;
    }

    [Theory]
    [InlineData(45, 45)]
    [InlineData(86400, 86400)]
    public void The_configured_seconds_become_the_runner_command_timeout(int seconds, int expected) =>
        ResolvedOptions(HostOptions(seconds)).Timeout.Should().Be(TimeSpan.FromSeconds(expected));

    [Fact]
    public void Zero_is_passed_as_a_zero_timeout_not_left_to_the_provider_default() =>
        ResolvedOptions(HostOptions(0)).Timeout.Should().Be(TimeSpan.Zero);

    [Fact]
    public void A_negative_timeout_built_in_code_is_refused_with_a_clear_message()
    {
        var host = new MigrationHost(HostOptions(-1), NullLoggerFactory.Instance);

        var act = () => host.BuildRunner(preview: true, NullLoggerFactory.Instance);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*CommandTimeoutSeconds must be 0 or greater*0 means no timeout*");
    }

    [Fact]
    public void Without_a_configured_value_the_runner_uses_the_option_default_of_300_seconds() =>
        ResolvedOptions(HostOptions(null)).Timeout.Should().Be(TimeSpan.FromSeconds(300));

    [Fact]
    public void The_host_options_built_from_configuration_carry_the_database_option()
    {
        using var services = new ServiceCollection()
            .AddSingleton(Options.Create(new DatabaseOptions
            {
                DbType = StruoDbType.Sqlite, ConnectionString = "Data Source=:memory:", MigrationCommandTimeoutSeconds = 77,
            }))
            .AddSingleton(new ScannedAssemblies([typeof(MigrationHost).Assembly]))
            .BuildServiceProvider();

        MigrationHostOptions.FromServices(services, includeSeed: false).CommandTimeoutSeconds.Should().Be(77);
    }

    [Fact]
    public void The_request_command_timeout_is_a_separate_option_with_its_own_default()
    {
        var options = new DatabaseOptions();

        options.CommandTimeoutSeconds.Should().Be(300);
        options.MigrationCommandTimeoutSeconds.Should().Be(300);
    }
}
