using AwesomeAssertions;

namespace Struo.Tests.Template.Documentation;

/// <summary>Runs the narrative guard's scan against a fixture repository and an external manual.</summary>
public sealed class ManualNarrativeScanTests
{
    private const string StaleProse = "The page previously cached every response.\n";

    [Fact]
    public void A_stale_narrative_in_a_manual_chapter_is_reported_under_a_manual_label()
    {
        using var repo = new TempTree();
        using var manual = new TempTree();
        manual.Write("en/guide/05-a.md", "# Title\n\n" + StaleProse);
        var location = ManualRoot.Decide(manual.Root, repo.Root);

        var violations = StaleNarrativeConventionTests.FindProseViolations(repo.Root, location);

        violations.Should().ContainSingle().Which.Should().Match<StaleNarrativeRules.Violation>(
            v => v.RelativePath == "manual:en/guide/05-a.md" && v.LineNumber == 3 && v.Rule == 1);
    }

    [Fact]
    public void A_manual_file_named_changelog_is_scanned()
    {
        using var repo = new TempTree();
        using var manual = new TempTree();
        manual.Write("en/changelog.md", StaleProse);
        var location = ManualRoot.Decide(manual.Root, repo.Root);

        StaleNarrativeConventionTests.FindProseViolations(repo.Root, location).Should().ContainSingle();
    }

    [Fact]
    public void The_root_changelogs_are_outside_the_scan()
    {
        using var repo = new TempTree();
        repo.Write("CHANGELOG.md", StaleProse);
        repo.Write("CHANGELOG.zh-TW.md", StaleProse);
        var location = ManualRoot.Decide(null, repo.Root);

        StaleNarrativeConventionTests.FindProseViolations(repo.Root, location).Should().BeEmpty();
    }

    [Fact]
    public void The_rest_of_the_repository_is_still_scanned_when_there_is_no_manual()
    {
        using var repo = new TempTree();
        repo.Write("AGENTS.md", StaleProse);
        var location = ManualRoot.Decide(null, repo.Root);

        StaleNarrativeConventionTests.FindProseViolations(repo.Root, location).Select(v => v.RelativePath)
            .Should().Equal("AGENTS.md");
    }
}
