using System.Text;
using AwesomeAssertions;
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
        var id = System.Text.RegularExpressions.Regex.Match(PropsText(), "<StruoUserSecretsId>(.*)</StruoUserSecretsId>").Groups[1].Value;
        Guid.TryParseExact(id, "D", out _).Should().BeTrue();
        id.Should().Be(id.ToLowerInvariant()).And.NotBe(TemplateId);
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
        File.WriteAllText(Path.Combine(_root, "Other.slnx"), "<Solution />");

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
