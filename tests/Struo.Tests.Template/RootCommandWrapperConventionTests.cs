// tests/Struo.Tests.Template/RootCommandWrapperConventionTests.cs
using AwesomeAssertions;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Template;

/// <summary>
/// Guards the repository-root command wrappers: <c>struo</c> (POSIX <c>sh</c>, LF, executable in the git
/// index) and <c>struo.cmd</c> (Windows batch, CRLF), which run a StruoCMS command without naming the
/// host project.
/// </summary>
public sealed class RootCommandWrapperConventionTests
{
    private static string RootFile(string name) => Path.Combine(RepoRoot.Find(), name);

    [Theory]
    [InlineData("struo")]
    [InlineData("struo.cmd")]
    public void Wrapper_exists_at_the_repository_root(string name) =>
        File.Exists(RootFile(name)).Should().BeTrue($"{name} must sit next to struo.project.props");

    [Fact]
    public void The_shell_wrapper_has_no_carriage_return()
    {
        File.ReadAllBytes(RootFile("struo")).Should().NotContain((byte)'\r', "sh rejects a CR in the shebang and in every line");
    }

    [Fact]
    public void The_batch_wrapper_ends_every_line_with_CRLF()
    {
        var bytes = File.ReadAllBytes(RootFile("struo.cmd"));

        var bareLineFeeds = bytes.Select((b, i) => (b, i)).Count(x => x.b == '\n' && (x.i == 0 || bytes[x.i - 1] != '\r'));
        bareLineFeeds.Should().Be(0, "cmd.exe mis-parses labels and multi-line blocks in an LF-only batch file");
    }

    [Fact]
    public void Gitattributes_declares_the_batch_wrapper_as_CRLF()
    {
        var lines = File.ReadAllLines(RootFile(".gitattributes")).Select(l => l.Trim());

        lines.Should().Contain("*.cmd text eol=crlf");
    }

    [Fact]
    public void The_shell_wrapper_is_executable_in_the_working_tree()
    {
        if (OperatingSystem.IsWindows()) return; // Windows file systems carry no execute bit

        File.GetUnixFileMode(RootFile("struo")).HasFlag(UnixFileMode.UserExecute)
            .Should().BeTrue("the wrapper must be runnable as ./struo");
    }

    [Fact]
    public void The_shell_wrapper_is_executable_in_the_git_index()
    {
        var root = RepoRoot.Find();
        if (!GitCli.HasMetadata(root)) return; // a `git archive` copy carries no index

        // xunit 2 has no runtime skip, so an unavailable git ends the assertion early.
        if (!GitCli.TryRun(root, out var exitCode, out var output, out var error, "ls-files", "--stage", "--", "struo")) return;

        exitCode.Should().Be(0, $"git ls-files failed: {error}");
        output.Should().StartWith("100755 ", "the wrapper must be runnable as ./struo after a clone");
    }
}
