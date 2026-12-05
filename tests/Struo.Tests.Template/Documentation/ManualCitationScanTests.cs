using AwesomeAssertions;

namespace Struo.Tests.Template.Documentation;

/// <summary>Runs the citation guard's scan against a fixture repository and an external manual.</summary>
public sealed class ManualCitationScanTests
{
    private static ManualLocation External(TempTree manual) => new(ManualKind.External, manual.Root);

    [Fact]
    public void A_manual_is_scanned_under_manual_labels_after_the_repository_files()
    {
        using var repo = new TempTree();
        repo.Write("AGENTS.md");
        using var manual = new TempTree();
        manual.Write("en/guide/01-external.md");

        var (files, _) = CodeCitationConventionTests.CollectScanSet(repo.Root, External(manual));

        files.Select(f => f.Label).Should().Equal("AGENTS.md", "manual:en/guide/01-external.md");
    }

    [Fact]
    public void The_root_changelogs_are_outside_both_citation_checks()
    {
        using var repo = new TempTree();
        repo.Write("AGENTS.md");
        const string citing = "See `src/Gone.cs` and Program.cs:12.\n"; // citation-guard:allow: literal fixture, not a real citation
        repo.Write("CHANGELOG.md", citing);
        repo.Write("CHANGELOG.zh-TW.md", citing);
        repo.Write("src/Struo.Api/Program.cs");
        var location = ManualRoot.Decide(null, repo.Root);

        var (files, index) = CodeCitationConventionTests.CollectScanSet(repo.Root, location);

        files.Select(f => f.Label).Should().NotContain(["CHANGELOG.md", "CHANGELOG.zh-TW.md"]).And.Contain("AGENTS.md");
        CodeCitationConventionTests.LineNumberFindings(files, index).Should().BeEmpty();
        CodeCitationConventionTests.BarePathFindings(files, repo.Root).Should().BeEmpty();
    }

    [Fact]
    public void A_line_citation_of_a_sibling_chapter_file_name_in_a_manual_is_reported()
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
    public void A_dead_bare_path_citation_in_a_manual_is_reported_and_a_live_one_is_not()
    {
        using var repo = new TempTree();
        repo.Write("src/Real.cs"); // citation-guard:allow: literal fixture, not a real citation
        using var manual = new TempTree();
        manual.Write("zh-TW/guide/10-a.md", "See `src/Real.cs` and `src/Gone.cs`.\n"); // citation-guard:allow: literal fixture, not a real citation
        var (files, _) = CodeCitationConventionTests.CollectScanSet(repo.Root, External(manual));

        var findings = CodeCitationConventionTests.BarePathFindings(files, repo.Root);

        findings.Should().Equal("manual:zh-TW/guide/10-a.md:1 \u2192 src/Gone.cs"); // citation-guard:allow: literal fixture, not a real citation
    }

    [Fact]
    public void A_manual_file_named_changelog_is_checked_for_dead_paths()
    {
        using var repo = new TempTree();
        using var manual = new TempTree();
        manual.Write("en/changelog.md", "See `src/Gone.cs`.\n"); // citation-guard:allow: literal fixture, not a real citation
        var (files, _) = CodeCitationConventionTests.CollectScanSet(repo.Root, External(manual));

        CodeCitationConventionTests.BarePathFindings(files, repo.Root).Should().ContainSingle();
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
