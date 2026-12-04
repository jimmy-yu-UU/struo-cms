using AwesomeAssertions;

namespace Struo.Tests.Template.Documentation;

/// <summary>Runs the citation guard's scan against a fixture repository and an external manual.</summary>
public sealed class ManualCitationScanTests
{
    private static ManualLocation External(TempTree manual) => new(ManualKind.External, manual.Root);

    [Fact]
    public void An_external_manual_is_scanned_and_the_in_repo_docs_guide_is_not()
    {
        using var repo = new TempTree();
        repo.Write("AGENTS.md");
        repo.Write("docs/guide/en/01-in-repo.md"); // citation-guard:allow: literal fixture, not a real citation
        using var manual = new TempTree();
        manual.Write("en/guide/01-external.md");

        var (files, _) = CodeCitationConventionTests.CollectScanSet(repo.Root, External(manual));

        files.Select(f => f.Label).Should().Equal("AGENTS.md", "manual:en/guide/01-external.md");
    }

    [Fact]
    public void An_in_repo_manual_is_scanned_under_its_repo_relative_path_and_its_changelog_is_exempt()
    {
        using var repo = new TempTree();
        repo.Write("docs/guide/en/01-in-repo.md"); // citation-guard:allow: literal fixture, not a real citation
        repo.Write("docs/guide/en/changelog.md"); // citation-guard:allow: literal fixture, not a real citation
        var location = ManualRoot.Decide(null, repo.Root);

        var (files, _) = CodeCitationConventionTests.CollectScanSet(repo.Root, location);

        files.Select(f => f.Label).Should().Equal("docs/guide/en/01-in-repo.md", "docs/guide/en/changelog.md"); // citation-guard:allow: literal fixture, not a real citation
        files.Single(f => f.Label.EndsWith("changelog.md")).ExemptFromBarePaths.Should().BeTrue();
        files.Single(f => f.Label.EndsWith("01-in-repo.md")).ExemptFromBarePaths.Should().BeFalse();
    }

    [Fact]
    public void A_line_citation_of_a_sibling_chapter_file_name_in_an_external_manual_is_reported()
    {
        using var repo = new TempTree();
        using var manual = new TempTree();
        manual.Write("en/guide/05-a.md", "See 08-relations.md:12 for it.\n"); // citation-guard:allow: literal fixture, not a real citation
        manual.Write("en/guide/08-relations.md");
        var (files, index) = CodeCitationConventionTests.CollectScanSet(repo.Root, External(manual));

        var findings = CodeCitationConventionTests.LineNumberFindings(files, index);

        findings.Should().ContainSingle().Which.Should()
            .StartWith("manual:en/guide/05-a.md:1").And.Contain("'08-relations.md' exists in this repository");
    }

    [Fact]
    public void A_dead_bare_path_citation_in_an_external_manual_is_reported_and_a_live_one_is_not()
    {
        using var repo = new TempTree();
        repo.Write("src/Real.cs"); // citation-guard:allow: literal fixture, not a real citation
        using var manual = new TempTree();
        manual.Write("zh-TW/10-a.md", "See `src/Real.cs` and `src/Gone.cs`.\n"); // citation-guard:allow: literal fixture, not a real citation
        var (files, _) = CodeCitationConventionTests.CollectScanSet(repo.Root, External(manual));

        var findings = CodeCitationConventionTests.BarePathFindings(files, repo.Root);

        findings.Should().Equal("manual:zh-TW/10-a.md:1 → src/Gone.cs"); // citation-guard:allow: literal fixture, not a real citation
    }

    [Fact]
    public void A_missing_manual_root_fails_the_scan_with_the_one_line_message()
    {
        using var repo = new TempTree();
        var location = ManualRoot.Decide(Path.Combine(repo.Root, "absent"), repo.Root);

        var act = () => CodeCitationConventionTests.CollectScanSet(repo.Root, location);

        act.Should().Throw<InvalidOperationException>().WithMessage("STRUO_MANUAL_ROOT*absent");
    }
}
