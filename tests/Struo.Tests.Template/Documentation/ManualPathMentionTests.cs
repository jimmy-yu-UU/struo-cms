using AwesomeAssertions;
using Struo.Tests.Support;

namespace Struo.Tests.Template.Documentation;

/// <summary>
/// The user manual is written in its own repository, so no file of this repository may name a path
/// inside the manual's former in-repository directory. The two root changelogs are the only files
/// exempt: they describe past versions. The walk skips the directories the other documentation guards
/// skip plus <c>.worktrees</c>, and every file that holds a NUL byte, so it works the same in a
/// <c>git archive</c> copy with no <c>.git</c> directory.
/// </summary>
public sealed class ManualPathMentionTests
{
    // Built from parts so this file does not name the path it forbids.
    private static readonly string Needle = string.Join('/', "docs", "guide");
    private const string ManualSite = "https://jimmy-yu-uu.github.io/struo-cms-official-site/";
    private static readonly string[] ExemptFiles = ["CHANGELOG.md", "CHANGELOG.zh-TW.md"];
    private static readonly string[] SkippedDirNames = ["obj", "bin", "node_modules", ".git", ".worktrees"];
    private const string ArchivePrefix = "docs/_archive-local";
    private const int BinarySniffBytes = 8000;

    [Fact]
    public void No_file_names_a_path_inside_the_manuals_former_directory()
    {
        var mentions = Find(RepoRoot.Find());

        mentions.Should().BeEmpty(BuildFailureMessage(mentions));
    }

    [Fact]
    public void A_mention_is_reported_with_file_and_line_but_not_the_line_text()
    {
        using var repo = new TempTree();
        repo.Write("README.md", $"first\nsecond mentions {Needle}/en/x.md here\n");

        var mentions = Find(repo.Root);

        mentions.Should().Equal(("README.md", 2));
        BuildFailureMessage(mentions).Should().Contain("README.md:2").And.Contain(ManualSite) // citation-guard:allow: literal fixture, not a real citation
            .And.NotContain("second mentions");
    }

    [Fact]
    public void Every_mention_in_every_file_is_listed_in_path_and_line_order()
    {
        using var repo = new TempTree();
        repo.Write("src/B.cs", $"// {Needle}\n// {Needle}\n"); // citation-guard:allow: literal fixture, not a real citation
        repo.Write("AGENTS.md", $"{Needle}\n");

        Find(repo.Root).Should().Equal(("AGENTS.md", 1), ("src/B.cs", 1), ("src/B.cs", 2)); // citation-guard:allow: literal fixture, not a real citation
    }

    [Fact]
    public void The_two_root_changelogs_are_exempt_and_other_changelogs_are_not()
    {
        using var repo = new TempTree();
        repo.Write("CHANGELOG.md", Needle);
        repo.Write("CHANGELOG.zh-TW.md", Needle);
        repo.Write("docs/ai/CHANGELOG.md", Needle); // citation-guard:allow: literal fixture, not a real citation

        Find(repo.Root).Should().Equal(("docs/ai/CHANGELOG.md", 1)); // citation-guard:allow: literal fixture, not a real citation
    }

    [Fact]
    public void Skipped_directories_and_binary_files_are_not_read()
    {
        using var repo = new TempTree();
        repo.Write("bin/a.txt", Needle);
        repo.Write("obj/a.txt", Needle);
        repo.Write("frontend/node_modules/p/a.txt", Needle);
        repo.Write(".git/a.txt", Needle);
        repo.Write(".worktrees/w/a.txt", Needle);
        repo.Write("docs/_archive-local/a.md", Needle);
        repo.Write("image.bin", $"\0{Needle}");

        Find(repo.Root).Should().BeEmpty();
    }

    [Fact]
    public void A_directory_whose_name_only_starts_like_the_archive_is_read()
    {
        using var repo = new TempTree();
        repo.Write("docs/_archive-local-notes/a.md", Needle);

        Find(repo.Root).Should().Equal(("docs/_archive-local-notes/a.md", 1));
    }

    private static string BuildFailureMessage(IReadOnlyList<(string Path, int Line)> mentions) =>
        $"{mentions.Count} mention(s) of the manual's former directory; the manual is written in its own " +
        $"repository and published at {ManualSite} (English chapters under guide/, Traditional Chinese under " +
        "zh-TW/guide/). Link the chapter's URL instead:\n" +
        string.Join("\n", mentions.Select(m => $"{m.Path}:{m.Line}"));

    internal static IReadOnlyList<(string Path, int Line)> Find(string repoRoot)
    {
        var mentions = new List<(string Path, int Line)>();
        Walk(new DirectoryInfo(repoRoot), repoRoot, mentions);
        return mentions
            .OrderBy(m => m.Path, StringComparer.Ordinal)
            .ThenBy(m => m.Line)
            .ToList();
    }

    private static void Walk(DirectoryInfo dir, string repoRoot, List<(string Path, int Line)> mentions)
    {
        foreach (var file in dir.EnumerateFiles())
        {
            var relative = Path.GetRelativePath(repoRoot, file.FullName).Replace(Path.DirectorySeparatorChar, '/');
            if (ExemptFiles.Contains(relative, StringComparer.Ordinal))
                continue;
            AddMentions(file.FullName, relative, mentions);
        }

        foreach (var sub in dir.EnumerateDirectories())
        {
            if (SkippedDirNames.Contains(sub.Name, StringComparer.OrdinalIgnoreCase))
                continue;
            var relative = Path.GetRelativePath(repoRoot, sub.FullName).Replace(Path.DirectorySeparatorChar, '/');
            if (relative == ArchivePrefix)
                continue;
            Walk(sub, repoRoot, mentions);
        }
    }

    private static void AddMentions(string fullPath, string relative, List<(string Path, int Line)> mentions)
    {
        var bytes = File.ReadAllBytes(fullPath);
        if (Array.IndexOf(bytes, (byte)0, 0, Math.Min(bytes.Length, BinarySniffBytes)) >= 0)
            return;

        var lines = System.Text.Encoding.UTF8.GetString(bytes).Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (lines[i].Contains(Needle, StringComparison.Ordinal))
                mentions.Add((relative, i + 1));
        }
    }
}
