namespace Struo.Tests.Template.Documentation;

/// <summary>Where the user manual is, as decided by <see cref="ManualRoot.Decide"/>.</summary>
internal enum ManualKind
{
    /// <summary>The repository holds no manual; the guards scan everything else.</summary>
    None,

    /// <summary>The manual is <c>docs/guide</c> in this repository.</summary>
    InRepo,

    /// <summary>The manual is the directory named by <c>STRUO_MANUAL_ROOT</c>.</summary>
    External,

    /// <summary><c>STRUO_MANUAL_ROOT</c> names a path that is not an existing directory.</summary>
    Missing,
}

/// <summary>A decided manual location. <see cref="Directory"/> is absolute, or null for <see cref="ManualKind.None"/>.</summary>
internal sealed record ManualLocation(ManualKind Kind, string? Directory, string Problem = "")
{
    public bool IsExternal => Kind == ManualKind.External;
}

/// <summary>
/// Decides which directory the documentation guards read as the user manual. A non-blank
/// <c>STRUO_MANUAL_ROOT</c> names the manual root: an absolute path, or a path relative to the
/// repository root. It replaces <c>docs/guide</c>, which is then not scanned as manual. When the
/// variable is set but names no existing directory the location is <see cref="ManualKind.Missing"/>,
/// which the guards turn into a failure. A value that resolves to this repository's own
/// <c>docs/guide</c> is the in-repo manual, as if the variable were unset. A blank or unset variable selects <c>docs/guide</c> when the
/// repository has it, otherwise there is no manual.
/// </summary>
internal static class ManualRoot
{
    public const string VariableName = "STRUO_MANUAL_ROOT";
    private const string InRepoRelativePath = "docs/guide";

    public static ManualLocation Current(string repoRoot) =>
        Decide(Environment.GetEnvironmentVariable(VariableName), repoRoot);

    public static ManualLocation Decide(string? variableValue, string repoRoot)
    {
        var inRepo = Path.GetFullPath(Path.Combine(repoRoot, InRepoRelativePath));
        if (string.IsNullOrWhiteSpace(variableValue))
        {
            return Directory.Exists(inRepo)
                ? new ManualLocation(ManualKind.InRepo, inRepo)
                : new ManualLocation(ManualKind.None, null);
        }

        var path = Path.GetFullPath(variableValue.Trim(), repoRoot);
        if (Directory.Exists(path))
            return SamePath(path, inRepo)
                ? new ManualLocation(ManualKind.InRepo, inRepo)
                : new ManualLocation(ManualKind.External, path);

        var reason = File.Exists(path) ? "is not a directory" : "names a directory that does not exist";
        return new ManualLocation(ManualKind.Missing, path, $"{VariableName} {reason}: {path}");
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(
            Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b),
            OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal);
}
