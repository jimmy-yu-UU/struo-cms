using AwesomeAssertions;

namespace Struo.Tests.Template.Documentation;

public sealed class ManualFilesTests
{
    [Fact]
    public void A_manual_lists_chapters_of_both_layouts_with_manual_labels()
    {
        using var manual = new TempTree();
        manual.Write("en/index.md");
        manual.Write("en/guide/20-deployment.md");
        manual.Write("zh-TW/guide/10-x.md");
        manual.Write("zh-TW/image.png");
        manual.Write("node_modules/pkg/readme.md");

        var files = ManualFiles.Enumerate(new ManualLocation(ManualKind.External, manual.Root));

        files.Select(f => f.Label).Should().Equal(
            "manual:en/guide/20-deployment.md", "manual:en/index.md", "manual:zh-TW/guide/10-x.md");
        files.Select(f => f.RootRelativePath).Should().Equal(
            "en/guide/20-deployment.md", "en/index.md", "zh-TW/guide/10-x.md");
        files.Should().OnlyContain(f => File.Exists(f.FullPath));
    }

    [Fact]
    public void A_markdown_extension_matches_whatever_its_case()
    {
        using var manual = new TempTree();
        manual.Write("en/guide/05-a.MD");

        ManualFiles.Enumerate(new ManualLocation(ManualKind.External, manual.Root))
            .Should().ContainSingle().Which.Label.Should().Be("manual:en/guide/05-a.MD");
    }

    [Fact]
    public void No_manual_lists_nothing()
    {
        ManualFiles.Enumerate(new ManualLocation(ManualKind.None, null)).Should().BeEmpty();
    }

    [Fact]
    public void A_missing_manual_root_throws_one_line_naming_variable_and_path()
    {
        var location = ManualRoot.Decide(Path.Combine(Path.GetTempPath(), "struo-no-such-manual"), Path.GetTempPath());

        var act = () => ManualFiles.Enumerate(location);

        var thrown = act.Should().Throw<InvalidOperationException>().Which;
        thrown.Message.Should().Contain("STRUO_MANUAL_ROOT").And.Contain("struo-no-such-manual");
        thrown.Message.Should().NotContain("\n");
    }
}
