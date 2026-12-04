using AwesomeAssertions;

namespace Struo.Tests.Template.Documentation;

/// <summary>Runs the narrative guard's scan against a fixture repository and an external manual.</summary>
public sealed class ManualNarrativeScanTests
{
    private const string StaleProse = "The page previously cached every response.\n";

    [Fact]
    public void A_stale_narrative_in_an_external_chapter_is_reported_under_a_manual_label()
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
    public void An_external_manual_replaces_the_in_repo_docs_guide()
    {
        using var repo = new TempTree();
        repo.Write("docs/guide/en/05-in-repo.md", StaleProse); // citation-guard:allow: literal fixture, not a real citation
        using var manual = new TempTree();
        manual.Write("en/guide/05-clean.md", "Clean text.\n");
        var location = ManualRoot.Decide(manual.Root, repo.Root);

        StaleNarrativeConventionTests.FindProseViolations(repo.Root, location).Should().BeEmpty();
    }

    [Fact]
    public void An_in_repo_manual_is_scanned_except_its_locale_changelogs()
    {
        using var repo = new TempTree();
        repo.Write("docs/guide/en/changelog.md", StaleProse); // citation-guard:allow: literal fixture, not a real citation
        repo.Write("docs/guide/en/05-a.md", StaleProse); // citation-guard:allow: literal fixture, not a real citation
        var location = ManualRoot.Decide(null, repo.Root);

        var violations = StaleNarrativeConventionTests.FindProseViolations(repo.Root, location);

        violations.Select(v => v.RelativePath).Should().Equal("docs/guide/en/05-a.md"); // citation-guard:allow: literal fixture, not a real citation
    }

    [Fact]
    public void An_external_changelog_is_not_exempt()
    {
        using var repo = new TempTree();
        using var manual = new TempTree();
        manual.Write("en/changelog.md", StaleProse);
        var location = ManualRoot.Decide(manual.Root, repo.Root);

        StaleNarrativeConventionTests.FindProseViolations(repo.Root, location).Should().ContainSingle();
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
