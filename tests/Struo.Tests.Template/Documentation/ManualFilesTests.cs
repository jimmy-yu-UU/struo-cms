using AwesomeAssertions;

namespace Struo.Tests.Template.Documentation;

public sealed class ManualFilesTests
{
    [Fact]
    public void An_external_manual_lists_chapters_of_both_layouts_with_manual_labels()
    {
        using var manual = new TempTree();
        manual.Write("en/index.md");
        manual.Write("en/guide/20-deployment.md");
        manual.Write("zh-TW/10-x.md");
        manual.Write("zh-TW/image.png");
        manual.Write("node_modules/pkg/readme.md");

        var files = ManualFiles.Enumerate(new ManualLocation(ManualKind.External, manual.Root));

        files.Select(f => f.Label).Should().Equal(
            "manual:en/guide/20-deployment.md", "manual:en/index.md", "manual:zh-TW/10-x.md");
        files.Select(f => f.RootRelativePath).Should().Equal(
            "en/guide/20-deployment.md", "en/index.md", "zh-TW/10-x.md");
        files.Should().OnlyContain(f => File.Exists(f.FullPath));
    }

    [Fact]
    public void An_external_manual_has_no_changelog_exemption()
    {
        using var manual = new TempTree();
        manual.Write("en/changelog.md");

        ManualFiles.Enumerate(new ManualLocation(ManualKind.External, manual.Root))
            .Should().ContainSingle().Which.IsLocaleChangelog.Should().BeFalse();
    }

    [Fact]
    public void An_in_repo_manual_keeps_repo_relative_labels_and_the_changelog_exemption()
    {
        using var repo = new TempTree();
        repo.Write("docs/guide/index.md"); // citation-guard:allow: literal fixture, not a real citation
        repo.Write("docs/guide/en/changelog.md"); // citation-guard:allow: literal fixture, not a real citation
        repo.Write("docs/guide/en/01-a.md"); // citation-guard:allow: literal fixture, not a real citation

        var files = ManualFiles.Enumerate(
            new ManualLocation(ManualKind.InRepo, Path.Combine(repo.Root, "docs", "guide")));

        files.Select(f => f.Label).Should().Equal(
            "docs/guide/en/01-a.md", "docs/guide/en/changelog.md", "docs/guide/index.md"); // citation-guard:allow: literal fixture, not a real citation
        files.Where(f => f.IsLocaleChangelog).Select(f => f.Label).Should().Equal("docs/guide/en/changelog.md"); // citation-guard:allow: literal fixture, not a real citation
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
