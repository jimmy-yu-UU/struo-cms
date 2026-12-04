namespace Struo.Tests.Template.Documentation;

/// <summary>
/// A manual file to scan. <see cref="Label"/> names it in failure messages: the repo-relative path for
/// an in-repo manual, <c>manual:&lt;path under the manual root&gt;</c> for an external one.
/// <see cref="RootRelativePath"/> is the forward-slash path under the manual root.
/// </summary>
internal sealed record ManualFile(string Label, string FullPath, string RootRelativePath)
{
    // An external manual has no changelog.
    public bool IsLocaleChangelog => NarrativeScanScope.IsLocaleChangelog(Label);
}

/// <summary>Lists the <c>.md</c> files of the manual at a <see cref="ManualLocation"/>, ordinally sorted.</summary>
internal static class ManualFiles
{
    private const string ExternalLabelPrefix = "manual:";
    private const string InRepoLabelPrefix = "docs/guide/";
    // The extension matches whatever its case, on every platform.
    private static readonly EnumerationOptions MarkdownMatching = new() { MatchCasing = MatchCasing.CaseInsensitive };
    private static readonly string[] ExcludedDirNames = ["obj", "bin", "node_modules", ".git"];

    /// <summary>Throws one line naming <c>STRUO_MANUAL_ROOT</c> and the path when the location is missing or not a directory.</summary>
    public static IReadOnlyList<ManualFile> Enumerate(ManualLocation location)
    {
        if (location.Kind == ManualKind.Missing)
            throw new InvalidOperationException(location.Problem);
        if (location.Directory is null)
            return [];

        var prefix = location.IsExternal ? ExternalLabelPrefix : InRepoLabelPrefix;
        var files = new List<ManualFile>();
        Walk(new DirectoryInfo(location.Directory), location.Directory, prefix, files);
        return files.OrderBy(f => f.Label, StringComparer.Ordinal).ToList();
    }

    private static void Walk(DirectoryInfo dir, string root, string labelPrefix, List<ManualFile> files)
    {
        foreach (var file in dir.EnumerateFiles("*.md", MarkdownMatching))
        {
            var relative = Path.GetRelativePath(root, file.FullName).Replace('\\', '/');
            files.Add(new ManualFile(labelPrefix + relative, file.FullName, relative));
        }

        foreach (var sub in dir.EnumerateDirectories())
        {
            if (!ExcludedDirNames.Contains(sub.Name, StringComparer.OrdinalIgnoreCase))
                Walk(sub, root, labelPrefix, files);
        }
    }
}
