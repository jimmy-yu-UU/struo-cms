namespace Struo.Application.Configuration;

/// <summary>
/// Resolves a configured path setting: a relative path against the host's content root, a fully qualified one
/// as given. On Windows a root-relative path (a leading backslash) resolves against the content root's drive,
/// and a drive-relative one (<c>C:uploads</c>, relative to that drive's working directory) is refused.
/// </summary>
public static class ContentRootPaths
{
    public static string Resolve(string path, string contentRootPath)
    {
        if (Path.IsPathFullyQualified(path)) return path;
        if (!Path.IsPathRooted(path)) return Path.GetFullPath(path, contentRootPath);

        var root = Path.GetPathRoot(path)!;
        if (root.Length == 1)
            return Path.Combine(Path.GetPathRoot(contentRootPath)!, path.TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        throw new ArgumentException(
            $"The path '{path}' is relative to the working directory of drive '{root}'; use a full path or a path without a drive.");
    }
}
