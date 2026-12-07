namespace Struo.Tests.Support;

/// <summary>
/// Locates the repository root by walking up from the test binary's directory
/// (bin/&lt;config&gt;/net10.0) until it finds the directory holding struo.project.props, the fork-owned project identity file at the
/// repository root. The solution file's name is not used: a fork may rename it.
/// Throws rather than falling back to a guess: a wrong root would make the schema-snapshot
/// gate compare against — or overwrite — the wrong file, which is exactly the kind of silent
/// failure that gate exists to prevent.
/// </summary>
public static class RepoRoot
{
    private const string RootMarkerFileName = "struo.project.props";

    public static string Find() => Find(AppContext.BaseDirectory);

    /// <summary>
    /// Overload seam for testing the fail-loud behavior: lets a test point the walk at a
    /// directory with no struo.project.props ancestor without needing to relocate the real test binary.
    /// </summary>
    public static string Find(string startDirectory)
    {
        for (var dir = new DirectoryInfo(startDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, RootMarkerFileName)))
                return dir.FullName;
        }

        throw new InvalidOperationException(
            $"Could not locate the repository root: no '{RootMarkerFileName}' in any ancestor of " +
            $"'{startDirectory}'.");
    }

    public static string SchemaSnapshotPath() =>
        Path.Combine(Find(), "schema", "core-collections.json");

    public static string InterfacesSnapshotPath() =>
        Path.Combine(Find(), "schema", "interfaces.json");

    public static string GraphQlSnapshotPath() =>
        Path.Combine(Find(), "schema", "core-graphql.graphql");
}
