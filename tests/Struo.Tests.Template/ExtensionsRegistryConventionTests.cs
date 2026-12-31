// tests/Struo.Tests.Template/ExtensionsRegistryConventionTests.cs
using AwesomeAssertions;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Template;

/// <summary>
/// Guards the fork-owned extension registry. The template ships <c>frontend/src/extensions/</c> with
/// exactly one file, <c>index.ts</c>, registering nothing; a fork fills it in.
/// </summary>
public sealed class ExtensionsRegistryConventionTests
{
    private const string Folder = "frontend/src/extensions";

    private const string Because =
        "the template ships an empty registry; a project that keeps this test project deletes this guard"
        + " when it registers actions";

    private static string[] TrackedFiles(string root)
    {
        // A `git archive` copy carries no index; it holds only tracked files, so the directory is the list.
        if (GitCli.HasMetadata(root)
            && GitCli.TryRun(root, out var exitCode, out var output, out var error, "ls-files", "--", Folder))
        {
            exitCode.Should().Be(0, $"git ls-files failed: {error}");
            return output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        }
        var directory = Path.Combine(root, Folder.Replace('/', Path.DirectorySeparatorChar));
        return Directory.GetFiles(directory, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
            .ToArray();
    }

    [Fact]
    public void The_shipped_extensions_folder_holds_only_index_ts()
    {
        TrackedFiles(RepoRoot.Find()).Should().Equal(
            [$"{Folder}/index.ts"], Because);
    }

    [Fact]
    public void The_shipped_index_registers_nothing()
    {
        var path = Path.Combine(RepoRoot.Find(), Folder.Replace('/', Path.DirectorySeparatorChar), "index.ts");
        File.ReadAllText(path).Should().Contain("defineExtensions({})", Because);
    }
}
