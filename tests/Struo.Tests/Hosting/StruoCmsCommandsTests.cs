// tests/Struo.Tests/Hosting/StruoCmsCommandsTests.cs
using AwesomeAssertions;
using Struo.Api.Hosting;
using Struo.Infrastructure.Migrations.Commands;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Hosting;

/// <summary>
/// <c>TryRunStruoCommandAsync</c> runs the command named on the command line and reports it, or does
/// nothing when there is none. The commands themselves are covered by the migration CLI tests.
/// </summary>
[Collection("ApiIntegration")]
public class StruoCmsCommandsTests
{
    [SqliteOnlyFact("starts a full host on a SQLite temp database")]
    public async Task A_named_command_runs_sets_the_exit_code_and_returns_true()
    {
        await using var host = await ForkHost.StartAsync();
        var previousExitCode = Environment.ExitCode;
        var previousOut = Console.Out;
        var captured = new StringWriter();
        try
        {
            Environment.ExitCode = 99;
            Console.SetOut(captured);

            var ran = await host.App.TryRunStruoCommandAsync(MigrationCli.Parse(["migrate:status"]));

            ran.Should().BeTrue();
            Environment.ExitCode.Should().Be(0);
            captured.ToString().Should().Contain("applied").And.Contain("0 pending");
        }
        finally
        {
            Console.SetOut(previousOut);
            Environment.ExitCode = previousExitCode;
        }
    }

    [SqliteOnlyFact("starts a full host on a SQLite temp database")]
    public async Task Without_a_command_it_returns_false_and_leaves_the_exit_code_alone()
    {
        await using var host = await ForkHost.StartAsync();
        var previousExitCode = Environment.ExitCode;
        try
        {
            Environment.ExitCode = 77;

            var ran = await host.App.TryRunStruoCommandAsync(MigrationCli.Parse([]));

            ran.Should().BeFalse();
            Environment.ExitCode.Should().Be(77);
        }
        finally
        {
            Environment.ExitCode = previousExitCode;
        }
    }

    [Theory]
    [InlineData("migrat")]
    [InlineData("migrate-status")]
    [InlineData("bogus:cmd")]
    [InlineData("make:migrations")]
    [InlineData("files:sweeep")]
    public void An_unknown_command_is_rejected_before_the_host_is_built(string command)
    {
        var previousExitCode = Environment.ExitCode;
        var stderr = new StringWriter();
        try
        {
            Environment.ExitCode = 0;

            var rejected = StruoCmsCommands.TryRejectUnknownCommand(MigrationCli.Parse([command]), stderr);

            rejected.Should().BeTrue();
            Environment.ExitCode.Should().Be(MigrationCli.Usage);
            stderr.ToString().Should().StartWith($"Unknown command '{command}'. Available: ");
        }
        finally
        {
            Environment.ExitCode = previousExitCode;
        }
    }

    [Theory]
    [InlineData("migrate")]
    [InlineData("make:migration")]
    public void A_known_command_is_not_rejected(string command)
    {
        var stderr = new StringWriter();

        StruoCmsCommands.TryRejectUnknownCommand(MigrationCli.Parse([command]), stderr).Should().BeFalse();

        stderr.ToString().Should().BeEmpty();
    }

    [Theory]
    [InlineData("--urls=http://localhost:5221")]
    [InlineData("Key:Sub=v")]
    public void Host_arguments_are_not_rejected(string first) =>
        StruoCmsCommands.TryRejectUnknownCommand(MigrationCli.Parse([first]), new StringWriter()).Should().BeFalse();

    [Fact]
    public void A_scan_failure_under_an_unknown_command_reports_the_command_not_the_scan()
    {
        var cli = MigrationCli.Parse(["bogus:cmd"]);
        var stderr = new StringWriter();

        var handled = StruoCmsCommands.TryReportStartupFailure(cli, new Struo.Domain.Metadata.MetadataException("bad"), stderr);

        handled.Should().BeTrue();
        stderr.ToString().Should().StartWith("Unknown command 'bogus:cmd'.").And.NotContain("failed");
        StruoCmsCommands.StartupFailureExitCode(cli).Should().Be(MigrationCli.Usage);
        StruoCmsCommands.StartupFailureExitCode(MigrationCli.Parse(["migrate"])).Should().Be(MigrationCli.Failure);
    }
}
