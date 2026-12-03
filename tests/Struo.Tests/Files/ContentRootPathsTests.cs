using AwesomeAssertions;
using Struo.Application.Configuration;
using Xunit;

namespace Struo.Tests.Files;

public sealed class ContentRootPathsTests
{
    private sealed class WindowsOnlyFactAttribute : FactAttribute
    {
        public WindowsOnlyFactAttribute()
        {
            if (!OperatingSystem.IsWindows()) Skip = "drive-relative and root-relative paths exist on Windows only";
        }
    }

    private static string ContentRoot => Path.Combine(Path.GetTempPath(), "struo-content-root");

    [Fact]
    public void A_relative_path_resolves_under_the_content_root() =>
        ContentRootPaths.Resolve(Path.Combine("data", "x"), ContentRoot).Should().Be(Path.Combine(ContentRoot, "data", "x"));

    [Fact]
    public void A_fully_qualified_path_is_returned_as_given()
    {
        var absolute = Path.Combine(Path.GetTempPath(), "elsewhere", "x");

        ContentRootPaths.Resolve(absolute, ContentRoot).Should().Be(absolute);
    }

    [WindowsOnlyFact]
    public void A_root_relative_path_resolves_on_the_drive_of_the_content_root() =>
        ContentRootPaths.Resolve(@"\uploads", ContentRoot)
            .Should().Be(Path.Combine(Path.GetPathRoot(ContentRoot)!, "uploads"));

    [WindowsOnlyFact]
    public void A_drive_relative_path_is_refused()
    {
        var act = () => ContentRootPaths.Resolve("C:uploads", ContentRoot);

        act.Should().Throw<ArgumentException>().WithMessage("*C:uploads*working directory of drive 'C:'*");
    }
}
