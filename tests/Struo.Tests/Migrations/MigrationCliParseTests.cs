using AwesomeAssertions;
using Struo.Infrastructure.Migrations.Commands;
using Xunit;

namespace Struo.Tests.Migrations;

public sealed class MigrationCliParseTests
{
    [Fact]
    public void Make_migration_is_a_command_and_keeps_its_arguments()
    {
        var inv = MigrationCli.Parse(["make:migration", "CreatePosts", "--entity", "Post", "--output", "Migrations",
            "--Database:TablePrefix=acme_"]);
        inv.Command.Should().Be("make:migration");
        inv.CommandArgs.Should().Equal("CreatePosts", "--entity", "Post", "--output", "Migrations");
        inv.HostArgs.Should().Equal("--Database:TablePrefix=acme_");
    }

    [Fact]
    public void Host_key_without_equals_takes_the_next_token_as_its_value()
    {
        var inv = MigrationCli.Parse(["migrate:check", "--Database:DbType", "Sqlite"]);
        inv.CommandArgs.Should().BeEmpty();
        inv.HostArgs.Should().Equal("--Database:DbType", "Sqlite");
    }

    private static readonly string[] UrlsHostArgs = ["--urls=http://localhost:5221"];

    [Fact]
    public void Web_host_args_are_untouched() =>
        MigrationCli.Parse(["--urls=http://localhost:5221"]).Should()
            .BeEquivalentTo(new { Command = (string?)null, HostArgs = UrlsHostArgs });

    [Fact]
    public void Web_host_args_have_no_command_args() =>
        MigrationCli.Parse(["--urls=http://localhost:5221"]).CommandArgs.Should().BeEmpty();

    [Theory]
    [InlineData("migrateX")]
    [InlineData("migrat")]
    [InlineData("migrate-status")]
    [InlineData("migrate:statuss")]
    [InlineData("bogus:cmd")]
    [InlineData("make:migrations")]
    [InlineData("files:sweeep")]
    [InlineData("bogus")]
    public void A_bare_first_word_is_a_command_token_and_an_unknown_one_is_not_known(string token)
    {
        var inv = MigrationCli.Parse([token, "--Database:DbType=Sqlite"]);

        inv.Command.Should().Be(token);
        MigrationCli.IsKnownCommand(inv.Command).Should().BeFalse();
        inv.HostArgs.Should().Equal("--Database:DbType=Sqlite");
    }

    [Theory]
    [InlineData("--urls")]
    [InlineData("--urls=http://localhost:5221")]
    [InlineData("--Key:Sub=v")]
    [InlineData("--Key:Sub")]
    [InlineData("/Key:Sub=v")]
    [InlineData("/Key:Sub")]
    [InlineData("Key:Sub=v")]
    [InlineData("urls=http://localhost:5221")]
    [InlineData("-x")]
    [InlineData("")]
    public void A_first_argument_shaped_like_host_configuration_reaches_the_host(string first)
    {
        var inv = MigrationCli.Parse([first]);

        inv.Command.Should().BeNull();
        inv.CommandArgs.Should().BeEmpty();
        inv.HostArgs.Should().Equal(first);
    }

    [Fact]
    public void A_host_switch_and_its_value_reach_the_host_untouched()
    {
        var inv = MigrationCli.Parse(["--urls", "http://x"]);
        inv.Command.Should().BeNull();
        inv.HostArgs.Should().Equal("--urls", "http://x");
    }

    [Theory]
    [InlineData("migrate")]
    [InlineData("migrate:status")]
    [InlineData("migrate:preview")]
    [InlineData("migrate:check")]
    [InlineData("migrate:baseline")]
    [InlineData("make:migration")]
    [InlineData("files:sweep")]
    [InlineData("auth:unlock")]
    public void Every_runnable_command_is_known(string command) =>
        MigrationCli.IsKnownCommand(command).Should().BeTrue();

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("migrate:typo")]
    public void Anything_else_is_not_a_known_command(string? command) =>
        MigrationCli.IsKnownCommand(command).Should().BeFalse();

    [Fact]
    public async Task Running_an_unknown_command_prints_the_message_and_exits_2()
    {
        var (stdout, stderr) = (new StringWriter(), new StringWriter());

        var code = await MigrationCli.RunAsync(MigrationCli.Parse(["bogus:cmd"]), null!, stdout, stderr, CancellationToken.None);

        code.Should().Be(MigrationCli.Usage);
        stderr.ToString().Should().StartWith("Unknown command 'bogus:cmd'. Available: migrate, migrate:status");
        stdout.ToString().Should().BeEmpty();
    }

    [Fact]
    public void Standard_host_switch_with_a_separate_value_is_a_host_arg()
    {
        var inv = MigrationCli.Parse(["migrate", "--environment", "Production"]);
        inv.HostArgs.Should().Equal("--environment", "Production");
        inv.CommandArgs.Should().BeEmpty();
    }

    [Fact]
    public void Standard_host_switch_with_equals_is_a_host_arg()
    {
        var inv = MigrationCli.Parse(["make:migration", "X", "--urls=http://x", "--output", "d"]);
        inv.HostArgs.Should().Equal("--urls=http://x");
        inv.CommandArgs.Should().Equal("X", "--output", "d");
    }

    [Fact]
    public void Host_key_followed_by_another_option_has_no_value()
    {
        var inv = MigrationCli.Parse(["migrate:check", "--Database:DbType", "--Database:TablePrefix=x"]);
        inv.HostArgs.Should().Equal("--Database:DbType", "--Database:TablePrefix=x");
        inv.CommandArgs.Should().BeEmpty();
    }

    [Fact]
    public void Host_key_as_the_last_token_has_no_value()
    {
        var inv = MigrationCli.Parse(["migrate:check", "--Database:DbType"]);
        inv.HostArgs.Should().Equal("--Database:DbType");
        inv.CommandArgs.Should().BeEmpty();
    }

    [Fact]
    public void Host_key_value_pairs_between_command_args_keep_their_order()
    {
        var inv = MigrationCli.Parse(["make:migration", "--Database:DbType", "Sqlite", "X", "--Database:TablePrefix=p_", "--output", "d"]);
        inv.HostArgs.Should().Equal("--Database:DbType", "Sqlite", "--Database:TablePrefix=p_");
        inv.CommandArgs.Should().Equal("X", "--output", "d");
    }

    [Fact]
    public void Slash_key_with_equals_is_a_host_arg()
    {
        var inv = MigrationCli.Parse(["migrate:check", "/Database:TablePrefix=acme_"]);
        inv.HostArgs.Should().Equal("/Database:TablePrefix=acme_");
        inv.CommandArgs.Should().BeEmpty();
    }

    [Fact]
    public void Slash_key_without_equals_takes_the_next_token_as_its_value()
    {
        var inv = MigrationCli.Parse(["migrate:check", "/Database:DbType", "Sqlite"]);
        inv.HostArgs.Should().Equal("/Database:DbType", "Sqlite");
        inv.CommandArgs.Should().BeEmpty();
    }

    [Fact]
    public void Bare_key_with_equals_is_a_host_arg()
    {
        var inv = MigrationCli.Parse(["make:migration", "X", "Database:TablePrefix=acme_", "--output", "d"]);
        inv.HostArgs.Should().Equal("Database:TablePrefix=acme_");
        inv.CommandArgs.Should().Equal("X", "--output", "d");
    }

    [Theory]
    [InlineData("/tmp/out:dir")]
    [InlineData(@"C:\out\dir")]
    [InlineData(@"C:\out=1")]
    [InlineData("Name")]
    public void Paths_and_plain_names_stay_command_args(string token)
    {
        var inv = MigrationCli.Parse(["make:migration", token]);
        inv.CommandArgs.Should().Equal(token);
        inv.HostArgs.Should().BeEmpty();
    }

    [Theory]
    [InlineData("migrate")]
    [InlineData("migrate:check")]
    [InlineData("make:migration")]
    public void Known_commands_are_recognised(string command) =>
        MigrationCli.Parse([command]).Command.Should().Be(command);
}
