// tests/Struo.Tests.Template/RootCommandWrapperConventionTests.cs
using System.ComponentModel;
using System.Diagnostics;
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
        File.Exists(RootFile(name)).Should().BeTrue($"{name} must sit next to StruoCMS.slnx");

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
        if (!HasGitMetadata(root)) return; // a `git archive` copy carries no index

        // xunit 2 has no runtime skip, so an unavailable git ends the assertion early.
        if (!TryRunGit(root, out var exitCode, out var output, out var error, "ls-files", "--stage", "--", "struo")) return;

        exitCode.Should().Be(0, $"git ls-files failed: {error}");
        output.Should().StartWith("100755 ", "the wrapper must be runnable as ./struo after a clone");
    }

    private static bool HasGitMetadata(string root) =>
        Directory.Exists(Path.Combine(root, ".git")) || File.Exists(Path.Combine(root, ".git"));

    private static bool TryRunGit(string workingDirectory, out int exitCode, out string output, out string error, params string[] args)
    {
        var info = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var arg in args) info.ArgumentList.Add(arg);

        Process? process;
        try { process = Process.Start(info); }
        catch (Win32Exception) { (exitCode, output, error) = (0, "", ""); return false; }

        using (process)
        {
            var stderr = process!.StandardError.ReadToEndAsync();
            output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            error = stderr.GetAwaiter().GetResult();
            exitCode = process.ExitCode;
            return true;
        }
    }
}
