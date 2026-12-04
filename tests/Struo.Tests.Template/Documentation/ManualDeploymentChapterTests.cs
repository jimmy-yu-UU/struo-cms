using AwesomeAssertions;

namespace Struo.Tests.Template.Documentation;

public sealed class ManualDeploymentChapterTests
{
    private static ManualLocation External(TempTree manual) => new(ManualKind.External, manual.Root);

    [Fact]
    public void The_deployment_chapter_is_found_in_both_layouts()
    {
        using var manual = new TempTree();
        manual.Write("en/20-deployment.md");
        manual.Write("zh-TW/guide/20-deployment.md");
        manual.Write("zh-TW/guide/21-other.md");

        var chapters = StaticHostHeadersGuideTests.FindChapters(External(manual));

        chapters.Select(c => (c.Locale, c.Label)).Should().Equal(
            ("en", "manual:en/20-deployment.md"), ("zh-TW", "manual:zh-TW/guide/20-deployment.md"));
    }

    [Fact]
    public void A_manual_without_the_zh_TW_chapter_reports_it_missing()
    {
        using var manual = new TempTree();
        manual.Write("en/guide/20-deployment.md");
        var location = External(manual);

        var chapters = StaticHostHeadersGuideTests.FindChapters(location);

        StaticHostHeadersGuideTests.MissingLocales(chapters, location).Should().Equal("zh-TW");
    }

    [Fact]
    public void An_in_repo_manual_labels_chapters_by_repo_relative_path()
    {
        using var repo = new TempTree();
        repo.Write("docs/guide/en/20-deployment.md"); // citation-guard:allow: literal fixture, not a real citation
        repo.Write("docs/guide/zh-TW/20-deployment.md"); // citation-guard:allow: literal fixture, not a real citation
        var location = ManualRoot.Decide(null, repo.Root);

        var chapters = StaticHostHeadersGuideTests.FindChapters(location);

        chapters.Select(c => c.Label).Should().Equal(
            "docs/guide/en/20-deployment.md", "docs/guide/zh-TW/20-deployment.md"); // citation-guard:allow: literal fixture, not a real citation
        StaticHostHeadersGuideTests.MissingLocales(chapters, location).Should().BeEmpty();
    }

    [Fact]
    public void No_manual_has_no_chapters_and_nothing_missing()
    {
        var none = new ManualLocation(ManualKind.None, null);

        var chapters = StaticHostHeadersGuideTests.FindChapters(none);

        chapters.Should().BeEmpty();
        StaticHostHeadersGuideTests.MissingLocales(chapters, none).Should().BeEmpty();
    }
}
