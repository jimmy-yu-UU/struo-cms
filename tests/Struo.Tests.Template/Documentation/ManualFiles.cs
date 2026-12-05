namespace Struo.Tests.Template.Documentation;

/// <summary>
/// A manual file to scan. <see cref="Label"/> names it in failure messages as
/// <c>manual:&lt;path under the manual root&gt;</c>. <see cref="RootRelativePath"/> is the forward-slash
/// path under the manual root.
/// </summary>
internal sealed record ManualFile(string Label, string FullPath, string RootRelativePath);

/// <summary>Lists the <c>.md</c> files of the manual at a <see cref="ManualLocation"/>, ordinally sorted.</summary>
internal static class ManualFiles
{
    private const string LabelPrefix = "manual:";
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

        var files = new List<ManualFile>();
        Walk(new DirectoryInfo(location.Directory), location.Directory, LabelPrefix, files);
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
