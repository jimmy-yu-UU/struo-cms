// tests/Struo.Tests.Template/ReleaseVersionConventionTests.cs
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Template;

/// <summary>
/// The backend and the admin UI are released under one version: <c>Directory.Build.props</c> and
/// <c>frontend/package.json</c> carry the same string, and each SonarQube Cloud scan in
/// <c>.github/workflows/ci.yml</c> reads its version from the file its own stack is released from.
/// </summary>
public sealed partial class ReleaseVersionConventionTests
{
    [GeneratedRegex(@"<Version>(?<version>[^<]+)</Version>")]
    private static partial Regex PropsVersion();

    [GeneratedRegex("^\\s*\"version\"\\s*:\\s*\"(?<version>[^\"]+)\"", RegexOptions.Multiline)]
    private static partial Regex PackageVersion();

    private static string Read(params string[] segments) =>
        File.ReadAllText(Path.Combine([RepoRoot.Find(), .. segments]));

    [Fact]
    public void The_backend_props_and_the_frontend_package_carry_the_same_version()
    {
        var backend = PropsVersion().Match(Read("Directory.Build.props")).Groups["version"].Value;
        var frontend = PackageVersion().Match(Read("frontend", "package.json")).Groups["version"].Value;

        backend.Should().NotBeEmpty("Directory.Build.props sets <Version>");
        frontend.Should().Be(backend, "a release sets both files to the same version");
    }

    [Fact]
    public void The_backend_scan_is_given_the_version_of_the_props_file()
    {
        var workflow = Read(".github", "workflows", "ci.yml");

        workflow.Should().Contain("Directory.Build.props)\" >> \"$GITHUB_ENV\"")
            .And.Contain("/v:\"$PROJECT_VERSION\"");
    }

    [Fact]
    public void The_frontend_scan_is_given_the_version_of_the_package_file()
    {
        var workflow = Read(".github", "workflows", "ci.yml");

        workflow.Should().Contain("require('./package.json').version")
            .And.Contain("-Dsonar.projectVersion=$version");
    }
}
