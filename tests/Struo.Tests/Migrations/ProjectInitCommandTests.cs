using System.Text;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Struo.Infrastructure.Migrations.Commands;
using Xunit;

namespace Struo.Tests.Migrations;

public sealed class ProjectInitCommandTests : IDisposable
{
    private const string TemplateId = "146a8519-b264-4411-8481-b400175e4944";
    private const string FixedId = "11111111-2222-3333-4444-555555555555";
    private const string OtherId = "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "project-init-" + Guid.NewGuid().ToString("N"));
    private string Host => Path.Combine(_root, "src", "Acme.Host");
    private string PropsPath => Path.Combine(_root, "struo.project.props");

    public ProjectInitCommandTests()
    {
        Directory.CreateDirectory(Host);
        File.WriteAllText(Path.Combine(Host, "Acme.Host.csproj"), "<Project />");
        File.WriteAllText(Path.Combine(_root, "StruoCMS.slnx"), "<Solution />");
        WritePropsText(Props("StruoCMS", TemplateId, "\n"));
    }

    public void Dispose() => Directory.Delete(_root, true);

    private static string Props(string name, string id, string eol) =>
        string.Join(eol, "<Project>", "  <PropertyGroup>", $"    <StruoProjectName>{name}</StruoProjectName>",
            $"    <StruoUserSecretsId>{id}</StruoUserSecretsId>", "  </PropertyGroup>", "</Project>", "");

    private void WritePropsText(string text) => File.WriteAllBytes(PropsPath, new UTF8Encoding(false).GetBytes(text));

    private string PropsText() => File.ReadAllText(PropsPath);

    private string[] RootSolutions() =>
        Directory.EnumerateFiles(_root, "*.slnx").Select(Path.GetFileName).Cast<string>().ToArray();

    private static ProjectInitCommand.Seams FixedGuid(Action<string>? beforeStep = null) =>
        new(() => Guid.Parse(FixedId), beforeStep);

    private async Task<(int Code, string Out, string Err)> Run(
        string[] args, ProjectInitCommand.Seams? seams = null, string? host = null)
    {
        var (o, e) = (new StringWriter(), new StringWriter());
        var code = await ProjectInitCommand.RunAsync(args, o, e, host ?? Host, seams ?? FixedGuid());
        return (code, o.ToString(), e.ToString());
    }

    [Fact]
    public void The_command_is_known_and_listed_among_the_available_commands()
    {
        MigrationCli.IsKnownCommand("project:init").Should().BeTrue();
        MigrationCli.UnknownCommandMessage("nope").Should().Contain("project:init");
    }

    [Fact]
    public async Task A_valid_name_renames_the_solution_sets_the_name_and_a_new_secrets_id()
    {
        var (code, stdout, stderr) = await Run(["Acme.Site-1_x"]);

        code.Should().Be(MigrationCli.Success, stderr);
        stderr.Should().BeEmpty();
        RootSolutions().Should().Equal("Acme.Site-1_x.slnx");
        PropsText().Should().Be(Props("Acme.Site-1_x", FixedId, "\n"));
        stdout.Should().Contain("StruoCMS.slnx").And.Contain("Acme.Site-1_x.slnx").And.Contain(FixedId)
            .And.Contain("user secrets").And.Contain("DataProtection__ApplicationName");
    }

    [Fact]
    public async Task The_default_guid_is_a_lower_case_D_format_guid_that_is_not_the_template_id()
    {
        var (o, e) = (new StringWriter(), new StringWriter());
        var code = await ProjectInitCommand.RunAsync(["Acme"], o, e, Host);

        code.Should().Be(MigrationCli.Success, e.ToString());
        var id = System.Xml.Linq.XDocument.Parse(PropsText()).Descendants("StruoUserSecretsId").Single().Value;
        Guid.TryParseExact(id, "D", out _).Should().BeTrue();
        id.Any(char.IsUpper).Should().BeFalse();
        id.Should().NotBe(TemplateId);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("-Acme")]
    [InlineData(".Acme")]
    [InlineData("_Acme")]
    [InlineData("Ac me")]
    [InlineData("Ac/me")]
    [InlineData("Ac\\me")]
    [InlineData("Acme:1")]
    [InlineData("Acmé")]
    [InlineData("專案")]
    [InlineData("Acme\n")]
    [InlineData("Acme.")]
    [InlineData("Acme-")]
    [InlineData("Acme_")]
    [InlineData("a.")]
    public async Task An_invalid_name_is_a_usage_error_and_changes_nothing(string name)
    {
        var (code, stdout, stderr) = await Run([name]);

        code.Should().Be(MigrationCli.Usage);
        stdout.Should().BeEmpty();
        stderr.Should().Contain("Usage: project:init <Name>");
        RootSolutions().Should().Equal("StruoCMS.slnx");
        PropsText().Should().Be(Props("StruoCMS", TemplateId, "\n"));
    }

    [Fact]
    public async Task A_name_of_64_characters_is_accepted_and_one_of_65_is_not()
    {
        (await Run([new string('a', 65)])).Code.Should().Be(MigrationCli.Usage);
        (await Run([new string('a', 64)])).Code.Should().Be(MigrationCli.Success);
    }

    [Theory]
    [InlineData("a")]
    [InlineData("A1")]
    [InlineData("a.b")]
    [InlineData("a-b_c.d9")]
    public async Task Names_that_start_and_end_with_a_letter_or_digit_are_accepted(string name)
    {
        var (code, _, stderr) = await Run([name]);

        code.Should().Be(MigrationCli.Success, stderr);
        RootSolutions().Should().Equal(name + ".slnx");
    }

    [Fact]
    public async Task The_usage_error_for_an_invalid_name_says_it_must_end_with_a_letter_or_digit()
    {
        var (_, _, stderr) = await Run(["Acme."]);

        stderr.Should().Contain("starting and ending with a letter or digit");
    }

    [Theory]
    [InlineData("  Acme ", "Acme")]
    [InlineData("\tAcme\r\n  ", "Acme")]
    public async Task A_name_that_equals_the_request_apart_from_whitespace_is_unchanged(string stored, string requested)
    {
        File.Move(Path.Combine(_root, "StruoCMS.slnx"), Path.Combine(_root, "Acme.slnx"));
        var content = Props(stored, OtherId, "\n");
        WritePropsText(content);

        var (code, stdout, stderr) = await Run([requested]);

        code.Should().Be(MigrationCli.Success, stderr);
        stdout.Should().Contain("Nothing to change");
        PropsText().Should().Be(content);
    }

    [Fact]
    public async Task A_changed_name_is_written_bare_over_a_padded_one()
    {
        WritePropsText(Props("  Old  ", OtherId, "\n"));

        var (code, _, stderr) = await Run(["Acme"]);

        code.Should().Be(MigrationCli.Success, stderr);
        PropsText().Should().Be(Props("Acme", OtherId, "\n"));
    }

    [Fact]
    public async Task A_write_that_fails_after_truncating_the_file_is_restored()
    {
        var before = await File.ReadAllBytesAsync(PropsPath);
        var seams = new ProjectInitCommand.Seams(() => Guid.Parse(FixedId), null, (path, bytes) =>
        {
            File.WriteAllBytes(path, bytes[..5]);
            throw new IOException("disk full");
        });

        var (code, _, stderr) = await Run(["Acme"], seams);

        code.Should().Be(MigrationCli.Failure);
        stderr.Should().Contain("disk full");
        (await File.ReadAllBytesAsync(PropsPath)).Should().Equal(before);
        RootSolutions().Should().Equal("StruoCMS.slnx");
    }

    [Fact]
    public async Task A_case_only_rename_whose_second_move_fails_puts_the_solution_back()
    {
        var seams = new ProjectInitCommand.Seams(() => Guid.Parse(FixedId), null, null, (from, to) =>
        {
            if (to.EndsWith("struocms.slnx", StringComparison.Ordinal)) throw new IOException("locked");
            File.Move(from, to);
        });

        var (code, _, stderr) = await Run(["struocms"], seams);

        code.Should().Be(MigrationCli.Failure);
        stderr.Should().StartWith("project:init failed: ").And.Contain("locked");
        RootSolutions().Should().Equal("StruoCMS.slnx");
        Directory.EnumerateFiles(_root).Select(Path.GetFileName).Should().NotContain(n => n!.EndsWith(".tmp"));
    }

    [Fact]
    public async Task When_the_solution_cannot_be_moved_back_the_message_names_where_it_is()
    {
        var seams = new ProjectInitCommand.Seams(() => Guid.Parse(FixedId), null, null, (from, to) =>
        {
            if (!from.EndsWith(".slnx", StringComparison.Ordinal) || to.EndsWith("struocms.slnx", StringComparison.Ordinal))
                throw new IOException("locked");
            File.Move(from, to);
        });

        var (code, _, stderr) = await Run(["struocms"], seams);

        code.Should().Be(MigrationCli.Failure);
        stderr.Should().Contain("locked").And.Contain(".tmp");
    }

    [Fact]
    public async Task A_props_file_that_cannot_be_read_is_a_one_line_failure()
    {
        await using var held = new FileStream(PropsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var (code, stdout, stderr) = await Run(["Acme"]);

        code.Should().Be(MigrationCli.Failure);
        stdout.Should().BeEmpty();
        stderr.TrimEnd().Split('\n').Should().ContainSingle();
        stderr.Should().StartWith("project:init failed: ");
        RootSolutions().Should().Equal("StruoCMS.slnx");
    }

    [Fact]
    public async Task The_root_search_stops_at_the_first_directory_holding_dot_git()
    {
        var inner = Directory.CreateDirectory(Path.Combine(_root, "inner")).FullName;
        Directory.CreateDirectory(Path.Combine(inner, ".git"));
        var host = Directory.CreateDirectory(Path.Combine(inner, "src", "Host")).FullName;

        var (code, stdout, stderr) = await Run(["Acme"], host: host);

        code.Should().Be(MigrationCli.Failure);
        stdout.Should().BeEmpty();
        stderr.Should().StartWith("project:init failed: ").And.Contain("struo.project.props").And.Contain("source tree");
        RootSolutions().Should().Equal("StruoCMS.slnx");
    }

    [Fact]
    public async Task The_directory_holding_dot_git_is_searched_for_the_props_file_before_the_walk_stops()
    {
        await File.WriteAllTextAsync(Path.Combine(_root, ".git"), "gitdir: elsewhere");

        var (code, _, stderr) = await Run(["Acme"]);

        code.Should().Be(MigrationCli.Success, stderr);
    }

    private sealed class StubHostEnvironment(string contentRoot) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "Acme.Host";
        public string ContentRootPath { get; set; } = contentRoot;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    /// <summary>Seams that refuse to write or move anything outside the temporary tree, so a wrong root cannot change a real file.</summary>
    private ProjectInitCommand.Seams ConfinedToTheTemporaryTree()
    {
        void Confine(string path)
        {
            if (!Path.GetFullPath(path).StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                throw new IOException($"refused: '{path}' is outside the test tree");
        }

        return new ProjectInitCommand.Seams(
            () => Guid.Parse(FixedId), null,
            (path, bytes) => { Confine(path); File.WriteAllBytes(path, bytes); },
            (from, to) => { Confine(from); Confine(to); File.Move(from, to); });
    }

    [Fact]
    public async Task Through_the_dispatcher_the_root_search_starts_at_the_content_root_of_the_host()
    {
        using var services = new ServiceCollection().AddSingleton<IHostEnvironment>(new StubHostEnvironment(Host)).BuildServiceProvider();
        var (o, e) = (new StringWriter(), new StringWriter());

        var code = await MigrationCli.RunAsync(
            new MigrationCliInvocation("project:init", ["Acme"], []), services, o, e, ConfinedToTheTemporaryTree(), CancellationToken.None);

        code.Should().Be(MigrationCli.Success, e.ToString());
        RootSolutions().Should().Equal("Acme.slnx");
    }

    [Fact]
    public async Task Through_the_dispatcher_a_content_root_outside_any_source_tree_fails_in_one_line()
    {
        var elsewhere = Path.Combine(Path.GetTempPath(), "project-init-elsewhere-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(elsewhere);
        try
        {
            using var services = new ServiceCollection().AddSingleton<IHostEnvironment>(new StubHostEnvironment(elsewhere)).BuildServiceProvider();
            var (o, e) = (new StringWriter(), new StringWriter());

            var code = await MigrationCli.RunAsync(
                new MigrationCliInvocation("project:init", ["Acme"], []), services, o, e, ConfinedToTheTemporaryTree(), CancellationToken.None);

            code.Should().Be(MigrationCli.Failure);
            e.ToString().Should().Contain(elsewhere);
            RootSolutions().Should().Equal("StruoCMS.slnx");
        }
        finally
        {
            Directory.Delete(elsewhere, true);
        }
    }

    [Fact]
    public async Task A_missing_name_is_a_usage_error()
    {
        var (code, _, stderr) = await Run([]);

        code.Should().Be(MigrationCli.Usage);
        stderr.Should().Contain("Usage: project:init <Name>");
    }

    [Fact]
    public async Task An_extra_argument_is_a_usage_error()
    {
        var (code, _, stderr) = await Run(["Acme", "More"]);

        code.Should().Be(MigrationCli.Usage);
        stderr.Should().Contain("'More'").And.Contain("Usage: project:init <Name>");
        RootSolutions().Should().Equal("StruoCMS.slnx");
    }

    [Theory]
    [InlineData("--force")]
    [InlineData("-x")]
    public async Task An_option_is_a_usage_error(string option)
    {
        var (code, _, stderr) = await Run([option]);

        code.Should().Be(MigrationCli.Usage);
        stderr.Should().Contain(option).And.Contain("Usage: project:init <Name>");
    }

    [Fact]
    public async Task No_solution_file_fails_naming_what_was_found()
    {
        File.Delete(Path.Combine(_root, "StruoCMS.slnx"));

        var (code, _, stderr) = await Run(["Acme"]);

        code.Should().Be(MigrationCli.Failure);
        stderr.Should().StartWith("project:init failed: ").And.Contain(".slnx");
        PropsText().Should().Be(Props("StruoCMS", TemplateId, "\n"));
    }

    [Fact]
    public async Task Two_solution_files_fail_naming_both_and_change_nothing()
    {
        await File.WriteAllTextAsync(Path.Combine(_root, "Other.slnx"), "<Solution />");

        var (code, _, stderr) = await Run(["Acme"]);

        code.Should().Be(MigrationCli.Failure);
        stderr.Should().StartWith("project:init failed: ").And.Contain("StruoCMS.slnx").And.Contain("Other.slnx");
        RootSolutions().Order().Should().Equal("Other.slnx", "StruoCMS.slnx");
        PropsText().Should().Be(Props("StruoCMS", TemplateId, "\n"));
    }

    [Fact]
    public async Task A_solution_that_already_has_the_name_is_left_alone()
    {
        var (code, stdout, stderr) = await Run(["StruoCMS"]);

        code.Should().Be(MigrationCli.Success, stderr);
        RootSolutions().Should().Equal("StruoCMS.slnx");
        stdout.Should().NotContain("Renamed").And.NotContain("Set the project name");
        PropsText().Should().Be(Props("StruoCMS", FixedId, "\n"));
    }

    [Fact]
    public async Task A_secrets_id_that_is_not_the_template_id_is_kept()
    {
        WritePropsText(Props("StruoCMS", OtherId, "\n"));

        var (code, stdout, _) = await Run(["Acme"]);

        code.Should().Be(MigrationCli.Success);
        PropsText().Should().Be(Props("Acme", OtherId, "\n"));
        stdout.Should().NotContain("user secrets").And.NotContain(OtherId).And.Contain("DataProtection__ApplicationName");
    }

    [Fact]
    public async Task The_template_id_is_recognised_whatever_its_case()
    {
        WritePropsText(Props("StruoCMS", TemplateId.ToUpperInvariant(), "\n"));

        var (code, _, _) = await Run(["Acme"]);

        code.Should().Be(MigrationCli.Success);
        PropsText().Should().Be(Props("Acme", FixedId, "\n"));
    }

    [Fact]
    public async Task A_changed_value_is_reported_to_take_effect_at_the_next_build()
    {
        var (_, stdout, _) = await Run(["Acme"]);

        stdout.Should().Contain("next build").And.Contain("--no-build");
    }

    [Fact]
    public async Task A_rename_of_the_solution_alone_does_not_mention_the_build()
    {
        WritePropsText(Props("Acme", OtherId, "\n"));

        var (code, stdout, stderr) = await Run(["Acme"]);

        code.Should().Be(MigrationCli.Success, stderr);
        stdout.Should().Contain("Renamed").And.NotContain("next build");
    }

    [Fact]
    public async Task A_second_identical_run_changes_nothing_says_so_and_succeeds()
    {
        (await Run(["Acme"])).Code.Should().Be(MigrationCli.Success);
        var before = await File.ReadAllBytesAsync(PropsPath);

        var (code, stdout, stderr) = await Run(["Acme"], new ProjectInitCommand.Seams(() => Guid.NewGuid(), null));

        code.Should().Be(MigrationCli.Success, stderr);
        stderr.Should().BeEmpty();
        stdout.Should().Contain("Nothing to change");
        stdout.Should().NotContain("Renamed").And.NotContain("user secrets");
        (await File.ReadAllBytesAsync(PropsPath)).Should().Equal(before);
        RootSolutions().Should().Equal("Acme.slnx");
    }

    [Fact]
    public async Task A_missing_props_file_is_a_failure_in_one_line()
    {
        File.Delete(PropsPath);

        var (code, stdout, stderr) = await Run(["Acme"]);

        code.Should().Be(MigrationCli.Failure);
        stdout.Should().BeEmpty();
        stderr.TrimEnd().Split('\n').Should().ContainSingle();
        stderr.Should().StartWith("project:init failed: ").And.Contain("struo.project.props").And.Contain("source tree");
        RootSolutions().Should().Equal("StruoCMS.slnx");
    }

    [Theory]
    [InlineData("<Project><PropertyGroup><StruoUserSecretsId>x</StruoUserSecretsId></PropertyGroup></Project>", "StruoProjectName")]
    [InlineData("<Project><PropertyGroup><StruoProjectName>a</StruoProjectName></PropertyGroup></Project>", "StruoUserSecretsId")]
    [InlineData("<Project><PropertyGroup><StruoProjectName>a</StruoProjectName><StruoProjectName>b</StruoProjectName><StruoUserSecretsId>x</StruoUserSecretsId></PropertyGroup></Project>", "StruoProjectName")]
    [InlineData("<Project><PropertyGroup><StruoProjectName>a</StruoProjectName><StruoUserSecretsId>x</StruoUserSecretsId><StruoUserSecretsId>y</StruoUserSecretsId></PropertyGroup></Project>", "StruoUserSecretsId")]
    public async Task A_missing_or_duplicated_element_fails_and_changes_nothing(string content, string element)
    {
        WritePropsText(content);

        var (code, _, stderr) = await Run(["Acme"]);

        code.Should().Be(MigrationCli.Failure);
        stderr.Should().StartWith("project:init failed: ").And.Contain(element);
        PropsText().Should().Be(content);
        RootSolutions().Should().Equal("StruoCMS.slnx");
    }

    [Theory]
    [InlineData("name")]
    [InlineData("secrets-id")]
    public async Task A_failing_later_step_undoes_the_rename_and_the_edits(string failingStep)
    {
        var before = await File.ReadAllBytesAsync(PropsPath);
        var seams = FixedGuid(step =>
        {
            if (step == failingStep) throw new IOException("disk full");
        });

        var (code, stdout, stderr) = await Run(["Acme"], seams);

        code.Should().Be(MigrationCli.Failure);
        stdout.Should().BeEmpty();
        stderr.Should().StartWith("project:init failed: ").And.Contain("disk full");
        RootSolutions().Should().Equal("StruoCMS.slnx");
        (await File.ReadAllBytesAsync(PropsPath)).Should().Equal(before);
    }

    [Fact]
    public async Task A_failing_first_step_leaves_everything_as_it_was()
    {
        var before = await File.ReadAllBytesAsync(PropsPath);
        var seams = FixedGuid(step =>
        {
            if (step == "solution") throw new UnauthorizedAccessException("denied");
        });

        var (code, _, stderr) = await Run(["Acme"], seams);

        code.Should().Be(MigrationCli.Failure);
        stderr.Should().Contain("denied");
        RootSolutions().Should().Equal("StruoCMS.slnx");
        (await File.ReadAllBytesAsync(PropsPath)).Should().Equal(before);
    }

    [Theory]
    [InlineData(false, "\n")]
    [InlineData(false, "\r\n")]
    [InlineData(true, "\n")]
    [InlineData(true, "\r\n")]
    public async Task The_props_file_keeps_its_bom_state_and_line_endings(bool bom, string eol)
    {
        var encoding = new UTF8Encoding(bom);
        var original = encoding.GetPreamble().Concat(encoding.GetBytes(Props("StruoCMS", TemplateId, eol))).ToArray();
        await File.WriteAllBytesAsync(PropsPath, original);

        var (code, _, stderr) = await Run(["Acme"]);

        code.Should().Be(MigrationCli.Success, stderr);
        var expected = encoding.GetPreamble().Concat(encoding.GetBytes(Props("Acme", FixedId, eol))).ToArray();
        (await File.ReadAllBytesAsync(PropsPath)).Should().Equal(expected);
    }

    [Fact]
    public async Task A_case_only_rename_changes_the_name_of_the_file_on_disk()
    {
        var (code, _, stderr) = await Run(["struocms"]);

        code.Should().Be(MigrationCli.Success, stderr);
        RootSolutions().Should().Equal("struocms.slnx");
    }

    [Fact]
    public async Task A_failing_step_after_a_case_only_rename_restores_the_original_case()
    {
        var seams = FixedGuid(step =>
        {
            if (step == "name") throw new IOException("boom");
        });

        var (code, _, _) = await Run(["struocms"], seams);

        code.Should().Be(MigrationCli.Failure);
        RootSolutions().Should().Equal("StruoCMS.slnx");
    }

    [Fact]
    public async Task The_root_is_found_by_walking_up_from_the_host_directory()
    {
        var deep = Directory.CreateDirectory(Path.Combine(Host, "bin", "Debug")).FullName;

        var (code, _, stderr) = await Run(["Acme"], host: deep);

        code.Should().Be(MigrationCli.Success, stderr);
        RootSolutions().Should().Equal("Acme.slnx");
    }
}
