using System.Text.RegularExpressions;

namespace Struo.Tests.Template.Documentation;

/// <summary>
/// Finds bare repo-relative path citations (a path with no <c>:line</c> suffix) that name no existing file
/// or directory. A token is a candidate when it starts at one of the roots
/// <see cref="CodeCitationConventionTests"/> resolves <c>file:line</c> citations against
/// (<c>ResolutionRootDirs</c> and <c>ResolutionRootFiles</c>); it may or may not carry an extension and
/// must resolve as a file or a directory. A token that starts anywhere else is treated as upstream or
/// prose, as an unresolvable basename is on the <c>:line</c> side. Skipped: globs, placeholders, example
/// paths (a whole segment equal to, or starting with <c>Name.</c>, one of <see cref="ExampleNames"/>),
/// anything under the excluded archive prefix.
/// </summary>
internal static class BarePathCitations
{
    private static readonly string[] ExampleNames = ["MyFork", "MyApp", "MyProject", "Acme"];

    // Candidate token: starts at a path boundary, runs over path characters. Trailing punctuation is
    // trimmed afterwards. A following ":<digits>" / "#L<digits>" means the :line check owns the cite.
    private static readonly Regex Candidate = new(
        $@"(?<![A-Za-z0-9_./\{{}}<>*~-])(?<path>(?:{string.Join('|', CodeCitationConventionTests.ResolutionRootDirs.Select(Regex.Escape))})/[A-Za-z0-9_./*<>{{}}~-]*|(?:{string.Join('|', CodeCitationConventionTests.ResolutionRootFiles.Select(Regex.Escape))}))(?<next>[:：]\s?L?\d|#L\d)?",
        RegexOptions.Compiled);

    /// <summary>
    /// Returns every candidate path on <paramref name="line"/> for which <paramref name="exists"/> (given a
    /// forward-slash repo-relative path, no trailing slash) is false, in order of appearance.
    /// </summary>
    public static IReadOnlyList<string> FindUnresolved(string line, Func<string, bool> exists)
    {
        var unresolved = new List<string>();
        foreach (Match match in Candidate.Matches(line))
        {
            if (match.Groups["next"].Success)
                continue;

            var path = match.Groups["path"].Value.TrimEnd('.', ',', ';', ')');
            if (!IsCheckable(path))
                continue;
            if (!exists(path.TrimEnd('/')))
                unresolved.Add(path);
        }
        return unresolved;
    }

    /// <summary>
    /// True when <paramref name="relativePath"/> names a file or directory under <paramref name="repoRoot"/>,
    /// or when <c>&lt;path&gt;.example</c> does: a gitignored local file (such as
    /// <c>appsettings.Development.json</c>) is tracked as its <c>.example</c> and is absent on a clean checkout.
    /// A path into <c>docs/guide</c> resolves when the repository holds no <c>docs/guide</c>, since the
    /// manual is then read from elsewhere (see <see cref="ManualRoot"/>) and cannot be checked here.
    /// </summary>
    public static bool Exists(string repoRoot, string relativePath)
    {
        if (IsManualPath(relativePath) && !Directory.Exists(Path.Combine(repoRoot, ManualPath)))
            return true;
        var full = Path.Combine(repoRoot, relativePath);
        return File.Exists(full) || Directory.Exists(full) || File.Exists(full + ".example");
    }

    private const string ManualPath = "docs/guide";

    private static bool IsManualPath(string path) =>
        path == ManualPath || path.StartsWith(ManualPath + "/", StringComparison.Ordinal);

    private static bool IsCheckable(string path)
    {
        if (path.IndexOfAny(['*', '<', '>', '{', '}', '~']) >= 0)
            return false;
        if (path.Split('/').Any(IsExampleSegment))
            return false;
        if (path.StartsWith(CodeCitationConventionTests.ExcludedRelativePrefix, StringComparison.Ordinal))
            return false;
        return true;
    }

    private static bool IsExampleSegment(string segment) =>
        ExampleNames.Any(name =>
            segment.Equals(name, StringComparison.Ordinal) ||
            segment.StartsWith(name + ".", StringComparison.Ordinal));
}
