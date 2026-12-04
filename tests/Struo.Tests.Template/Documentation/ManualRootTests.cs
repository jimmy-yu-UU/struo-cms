using AwesomeAssertions;

namespace Struo.Tests.Template.Documentation;

public sealed class ManualRootTests
{
    [Fact]
    public void A_set_variable_naming_an_existing_directory_is_the_manual_root_even_when_docs_guide_exists()
    {
        using var repo = new TempTree();
        repo.Dir("docs/guide");
        using var manual = new TempTree();

        var location = ManualRoot.Decide(manual.Root, repo.Root);

        location.Kind.Should().Be(ManualKind.External);
        location.Directory.Should().Be(manual.Root);
    }

    [Fact]
    public void A_set_variable_naming_a_missing_directory_is_reported_in_one_line_naming_variable_and_path()
    {
        using var repo = new TempTree();
        repo.Dir("docs/guide");
        var missing = Path.Combine(repo.Root, "no-such-manual");

        var location = ManualRoot.Decide(missing, repo.Root);

        location.Kind.Should().Be(ManualKind.Missing);
        location.Problem.Should().Contain("STRUO_MANUAL_ROOT").And.Contain(missing);
        location.Problem.Should().NotContain("\n");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void An_unset_or_blank_variable_selects_docs_guide_when_the_repository_has_it(string? value)
    {
        using var repo = new TempTree();
        var guide = repo.Dir("docs/guide");

        var location = ManualRoot.Decide(value, repo.Root);

        location.Kind.Should().Be(ManualKind.InRepo);
        location.Directory.Should().Be(guide);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("\t ")]
    public void An_unset_or_blank_variable_without_docs_guide_means_no_manual(string? value)
    {
        using var repo = new TempTree();
        repo.Dir("docs/ai");

        var location = ManualRoot.Decide(value, repo.Root);

        location.Kind.Should().Be(ManualKind.None);
        location.Directory.Should().BeNull();
    }

    [Fact]
    public void A_relative_value_is_resolved_against_the_repository_root()
    {
        using var repo = new TempTree();
        var site = repo.Dir("site");

        ManualRoot.Decide("site", repo.Root).Should().BeEquivalentTo(
            new ManualLocation(ManualKind.External, site));
        ManualRoot.Decide("nope", repo.Root).Kind.Should().Be(ManualKind.Missing);
    }

    [Fact]
    public void A_root_that_is_a_file_is_reported_as_not_a_directory_in_one_line()
    {
        using var repo = new TempTree();
        var file = repo.Write("manual.md");

        var location = ManualRoot.Decide(file, repo.Root);

        location.Kind.Should().Be(ManualKind.Missing);
        location.Problem.Should().Contain("STRUO_MANUAL_ROOT").And.Contain("not a directory").And.Contain(file);
        location.Problem.Should().NotContain("\n");
    }

    [Theory]
    [InlineData("docs/guide")]
    [InlineData("docs/guide/")]
    [InlineData("./docs/guide")]
    [InlineData("docs/ai/../guide")]
    public void A_relative_value_naming_the_in_repo_manual_is_the_in_repo_manual(string value)
    {
        using var repo = new TempTree();
        var guide = repo.Dir("docs/guide");

        var location = ManualRoot.Decide(value, repo.Root);

        location.Kind.Should().Be(ManualKind.InRepo);
        location.Directory.Should().Be(guide);
        location.IsExternal.Should().BeFalse();
    }

    [Fact]
    public void An_absolute_value_naming_the_in_repo_manual_is_the_in_repo_manual_with_or_without_a_trailing_separator()
    {
        using var repo = new TempTree();
        var guide = repo.Dir("docs/guide");

        ManualRoot.Decide(guide, repo.Root).Kind.Should().Be(ManualKind.InRepo);
        ManualRoot.Decide(guide + Path.DirectorySeparatorChar, repo.Root).Kind.Should().Be(ManualKind.InRepo);
    }

    [Fact]
    public void A_sibling_directory_with_a_matching_prefix_is_external()
    {
        using var repo = new TempTree();
        repo.Dir("docs/guide");
        var other = repo.Dir("docs/guide-other"); // citation-guard:allow: literal fixture, not a real citation

        ManualRoot.Decide(other, repo.Root).Kind.Should().Be(ManualKind.External);
    }
}
