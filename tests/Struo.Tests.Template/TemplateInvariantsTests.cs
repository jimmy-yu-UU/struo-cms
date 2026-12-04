// tests/Struo.Tests.Template/TemplateInvariantsTests.cs
using AwesomeAssertions;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Template;

/// <summary>
/// Guards two template-level invariants: the dependency rule ("framework code never references
/// sample content") and the core/sample boundary (the shipped template ships with no business content
/// wired in; the blog sample is files <c>sample:install</c> copies into the host). These are repo-shape checks — they inspect files on disk rather than exercising
/// <c>AddStruoMetadata</c> — so they live here rather than alongside the metadata-scanning tests.
/// </summary>
public sealed class TemplateInvariantsTests
{
    private const string HostDirectory = "src/Struo.Api";

    [Fact]
    public void Shipped_appsettings_declares_no_content_assemblies()
    {
        // The template ships without sample content wired in: Struo:ContentAssemblies is empty and the
        // host project has no reference to templates/. `sample:install` copies the sample in as source files.
        var appsettingsPath = Path.Combine(
            AppContext.BaseDirectory, "appsettings.json");
        var json = File.ReadAllText(appsettingsPath);
        using var doc = System.Text.Json.JsonDocument.Parse(json);

        var contentAssemblies = doc.RootElement
            .GetProperty("Struo").GetProperty("ContentAssemblies")
            .EnumerateArray().Select(e => e.GetString()).ToArray();

        contentAssemblies.Should().BeEmpty();
    }

    [Fact]
    public void Host_project_has_no_project_reference_into_templates()
    {
        // Dependency rule: framework code never references sample content. The appsettings check above
        // only proves no content assembly is configured - it says nothing about the project file. A
        // <ProjectReference> into templates/ would couple the host to the sample while leaving every
        // config-only check green. This test inspects the .csproj directly.
        var apiDir = FindApiDir();
        apiDir.Should().NotBeNull("the Struo.Api project directory must be locatable from the test output directory");
        var csprojPath = Path.Combine(apiDir!, "Struo.Api.csproj");
        File.Exists(csprojPath).Should().BeTrue($"expected to find {csprojPath}");

        var csproj = File.ReadAllText(csprojPath);
        var referencesTemplates = csproj.Split('\n')
            .Where(line => line.Contains("ProjectReference", StringComparison.Ordinal))
            .Any(line => line.Contains("templates", StringComparison.OrdinalIgnoreCase));

        referencesTemplates.Should().BeFalse(
            "Struo.Api must not reference templates/* (the dependency rule: framework code never " +
            "references sample content; the blog sample is copied into the host by sample:install).");
    }

    [Fact]
    public void No_test_project_has_a_project_reference_into_templates()
    {
        // The core suite exercises core through tests/Struo.Tests.Fixtures. A reference from any project
        // under tests/ into templates/ would couple it to sample content.
        var offenders = ProjectReferences(Path.Combine(RepoRoot.Find(), "tests"))
            .Where(x => ReferencesFolder(x.reference, "templates"))
            .Select(x => $"{x.project}: {x.reference}")
            .ToList();

        offenders.Should().BeEmpty("no project under tests/ may reference templates/*");
    }

    [Fact]
    public void Only_the_sample_template_test_project_names_templates_in_a_project_file()
    {
        // Struo.Tests.SampleTemplate compiles generated copies of the blog templates: its project file
        // reads templates/ without a ProjectReference. No other project file may name templates/.
        const string allowed = "Struo.Tests.SampleTemplate.csproj";
        var root = RepoRoot.Find();
        var offenders = ProjectDirectories
            .SelectMany(dir => Directory.EnumerateFiles(Path.Combine(root, dir), "*.csproj", SearchOption.AllDirectories))
            .Where(path => !path.Split(Separators).Contains("obj") && Path.GetFileName(path) != allowed)
            .Where(path => File.ReadAllText(path).Contains("templates", StringComparison.OrdinalIgnoreCase))
            .Select(path => Path.GetRelativePath(root, path))
            .ToList();

        offenders.Should().BeEmpty($"only {allowed} compiles generated copies of templates/*");
    }

    [Fact]
    public void The_tracked_tree_holds_nothing_under_the_forks_content_and_migrations_directories()
    {
        // Content/ and Migrations/ of the host project belong to the fork. The template ships nothing
        // there; `sample:install` writes into them in a working tree, so the check reads the git index
        // and not the file system.
        var root = RepoRoot.Find();
        if (!GitCli.HasMetadata(root)) return; // a `git archive` copy carries no index

        // xunit 2 has no runtime skip, so an unavailable git ends the assertion early.
        if (!GitCli.TryRun(root, out var exitCode, out var output, out var error,
                "ls-files", "--", $"{HostDirectory}/Content", $"{HostDirectory}/Migrations")) return;

        exitCode.Should().Be(0, $"git ls-files failed: {error}");
        output.Trim().Should().BeEmpty("the host project's Content/ and Migrations/ directories are the fork's own; the template tracks no file in them");
    }

    [Fact]
    public void Shipped_src_projects_have_no_project_reference_into_tests()
    {
        // Test fixtures and test support never ship; framework code must not depend on them.
        var offenders = ProjectReferences(Path.Combine(RepoRoot.Find(), "src"))
            .Where(x => ReferencesFolder(x.reference, "tests"))
            .Select(x => $"{x.project}: {x.reference}")
            .ToList();

        offenders.Should().BeEmpty("src/ must not reference tests/* (fixtures and support are non-shipping)");
    }

    [Theory]
    [InlineData(@"..\..\tests\Struo.Tests.Fixtures\Struo.Tests.Fixtures.csproj", "tests", true)]
    [InlineData("../../tests/Struo.Tests.Fixtures/Struo.Tests.Fixtures.csproj", "tests", true)]
    [InlineData(@"..\..\templates\samples\blog\Blog.csproj", "templates", true)]
    [InlineData("../../templates/samples/blog/Blog.csproj", "templates", true)]
    [InlineData(@"..\Struo.Domain\Struo.Domain.csproj", "tests", false)]
    [InlineData("../Struo.Application/Struo.Application.csproj", "templates", false)]
    [InlineData(@"..\Struo.Tests.Support\Struo.Tests.Support.csproj", "tests", false)]
    public void ReferencesFolder_matches_either_separator_on_any_os(string reference, string folder, bool expected) =>
        ReferencesFolder(reference, folder).Should().Be(expected);

    // Both csproj separators, so the checks do not depend on the OS running the test.
    private static readonly char[] Separators = [(char)92, (char)47];
    private static readonly string[] ProjectDirectories = ["src", "tests"];

    // True when a path segment of the reference is exactly the folder name, whichever separator the
    // csproj uses and whichever OS runs the test.
    private static bool ReferencesFolder(string reference, string folder) =>
        reference.Split(Separators).Any(segment => segment.Equals(folder, StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<(string project, string reference)> ProjectReferences(string directory) =>
        Directory.EnumerateFiles(directory, "*.csproj", SearchOption.AllDirectories)
            .Where(path => !path.Split(Separators).Contains("obj"))
            .SelectMany(path => System.Xml.Linq.XDocument.Load(path)
                .Descendants("ProjectReference")
                .Select(e => e.Attribute("Include")?.Value)
                .OfType<string>()
                .Select(include => (Path.GetFileName(path), include)));

    // Same walk-up-from-BaseDirectory approach as LiveDatabases.FindApiDir - see
    // tests/Struo.Tests.Support/LiveDatabases.cs.
    private static string? FindApiDir()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "src", "Struo.Api");
            if (Directory.Exists(candidate)) return candidate;
        }
        return null;
    }
}
