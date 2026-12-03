using AwesomeAssertions;
using Struo.Application.Configuration;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Files;

public sealed class ContentRootPathsTests
{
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

    [WindowsOnlyFact("drive-relative and root-relative paths exist on Windows only")]
    public void A_root_relative_path_resolves_on_the_drive_of_the_content_root() =>
        ContentRootPaths.Resolve(@"\uploads", ContentRoot)
            .Should().Be(Path.Combine(Path.GetPathRoot(ContentRoot)!, "uploads"));

    [WindowsOnlyFact("drive-relative and root-relative paths exist on Windows only")]
    public void A_root_relative_path_is_normalised()
    {
        ContentRootPaths.Resolve(@"\a/b\..\c", ContentRoot)
            .Should().Be(Path.Combine(Path.GetPathRoot(ContentRoot)!, "a", "c"));
    }

    [WindowsOnlyFact("drive-relative and root-relative paths exist on Windows only")]
    public void A_forward_slash_root_relative_path_resolves_on_the_drive_of_the_content_root() =>
        ContentRootPaths.Resolve("/uploads", ContentRoot)
            .Should().Be(Path.Combine(Path.GetPathRoot(ContentRoot)!, "uploads"));

    [WindowsOnlyFact("drive-relative and root-relative paths exist on Windows only")]
    public void A_unc_path_is_returned_as_given() =>
        ContentRootPaths.Resolve(@"\\server\share\uploads", ContentRoot).Should().Be(@"\\server\share\uploads");

    [Fact]
    public void On_a_non_Windows_system_a_backslash_or_drive_looking_name_is_an_ordinary_relative_name()
    {
        if (OperatingSystem.IsWindows()) return;

        ContentRootPaths.Resolve(@"\x", ContentRoot).Should().Be(Path.Combine(ContentRoot, @"\x"));
        ContentRootPaths.Resolve("C:x", ContentRoot).Should().Be(Path.Combine(ContentRoot, "C:x"));
        ContentRootPaths.IsDriveRelative("C:x").Should().BeFalse();
    }

    [WindowsOnlyFact("drive-relative and root-relative paths exist on Windows only")]
    public void IsDriveRelative_is_true_only_for_a_drive_without_a_directory_separator()
    {
        ContentRootPaths.IsDriveRelative("C:x").Should().BeTrue();
        ContentRootPaths.IsDriveRelative(@"\x").Should().BeFalse();
        ContentRootPaths.IsDriveRelative(@"C:\x").Should().BeFalse();
        ContentRootPaths.IsDriveRelative("x").Should().BeFalse();
    }

    [WindowsOnlyFact("drive-relative and root-relative paths exist on Windows only")]
    public void A_drive_relative_path_is_refused()
    {
        var act = () => ContentRootPaths.Resolve("C:uploads", ContentRoot);

        act.Should().Throw<ArgumentException>().WithMessage("*C:uploads*working directory of its drive*");
    }
}
