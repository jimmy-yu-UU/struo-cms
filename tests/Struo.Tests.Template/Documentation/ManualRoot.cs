namespace Struo.Tests.Template.Documentation;

/// <summary>Where the user manual is, as decided by <see cref="ManualRoot.Decide"/>.</summary>
internal enum ManualKind
{
    /// <summary>No manual is configured; the guards scan everything else.</summary>
    None,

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
/// Decides which directory the documentation guards read as the user manual. This repository holds no
/// manual; it is written in its own repository. A non-blank <c>STRUO_MANUAL_ROOT</c> names the manual
/// root: an absolute path, or a path relative to the repository root. When the variable is set but
/// names no existing directory the location is <see cref="ManualKind.Missing"/>, which the guards turn
/// into a failure. A blank or unset variable means there is no manual to scan.
/// </summary>
internal static class ManualRoot
{
    public const string VariableName = "STRUO_MANUAL_ROOT";

    public static ManualLocation Current(string repoRoot) =>
        Decide(Environment.GetEnvironmentVariable(VariableName), repoRoot);

    public static ManualLocation Decide(string? variableValue, string repoRoot)
    {
        if (string.IsNullOrWhiteSpace(variableValue))
            return new ManualLocation(ManualKind.None, null);

        var path = Path.GetFullPath(variableValue.Trim(), repoRoot);
        if (Directory.Exists(path))
            return new ManualLocation(ManualKind.External, path);

        var reason = File.Exists(path) ? "is not a directory" : "names a directory that does not exist";
        return new ManualLocation(ManualKind.Missing, path, $"{VariableName} {reason}: {path}");
    }
}
