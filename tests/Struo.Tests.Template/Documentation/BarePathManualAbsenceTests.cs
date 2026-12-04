using AwesomeAssertions;

namespace Struo.Tests.Template.Documentation;

public sealed class BarePathManualAbsenceTests
{
    [Fact]
    public void A_path_into_docs_guide_resolves_when_the_repository_holds_no_manual()
    {
        using var repo = new TempTree();
        repo.Dir("docs/ai");

        BarePathCitations.Exists(repo.Root, "docs/guide/en/01-a.md").Should().BeTrue(); // citation-guard:allow: literal fixture, not a real citation
        BarePathCitations.Exists(repo.Root, "docs/guide").Should().BeTrue(); // citation-guard:allow: literal fixture, not a real citation
    }

    [Fact]
    public void A_path_into_docs_guide_is_checked_when_the_repository_holds_the_manual()
    {
        using var repo = new TempTree();
        repo.Write("docs/guide/en/01-a.md"); // citation-guard:allow: literal fixture, not a real citation

        BarePathCitations.Exists(repo.Root, "docs/guide/en/01-a.md").Should().BeTrue(); // citation-guard:allow: literal fixture, not a real citation
        BarePathCitations.Exists(repo.Root, "docs/guide/en/02-gone.md").Should().BeFalse(); // citation-guard:allow: literal fixture, not a real citation
    }

    [Fact]
    public void A_path_outside_docs_guide_is_still_checked_when_the_repository_holds_no_manual()
    {
        using var repo = new TempTree();

        BarePathCitations.Exists(repo.Root, "docs/ai/gone.md").Should().BeFalse(); // citation-guard:allow: literal fixture, not a real citation
    }
}
