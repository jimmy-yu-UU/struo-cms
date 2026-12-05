namespace Struo.Tests.Template.Documentation;

/// <summary>
/// Decides which repo-relative paths the "current state only" guard reads. The root changelogs,
/// <c>CHANGELOG.md</c> and <c>CHANGELOG.zh-TW.md</c>, are outside the scan: their subject is the
/// difference between versions. Of the root files only <c>AGENTS.md</c> and <c>CLAUDE.md</c> are read.
/// Rule text: <c>docs/ai/conventions.md</c>, "The changelog".
/// </summary>
internal static class NarrativeScanScope
{
    public static bool Includes(string relativePath)
    {
        if (relativePath is "AGENTS.md" or "CLAUDE.md")
            return true;

        var ext = Path.GetExtension(relativePath).ToLowerInvariant();
        if (ext == ".md" && StartsWith(relativePath, "docs/"))
            return true;
        if (ext == ".cs" && (StartsWith(relativePath, "src/") || StartsWith(relativePath, "tests/")))
            return true;
        if (relativePath.EndsWith(".cs.template", StringComparison.OrdinalIgnoreCase) && StartsWith(relativePath, "templates/"))
            return true;
        if ((ext == ".ts" || ext == ".vue") && StartsWith(relativePath, "frontend/"))
            return true;
        return false;
    }

    private static bool StartsWith(string path, string prefix) =>
        path.StartsWith(prefix, StringComparison.Ordinal);
}
