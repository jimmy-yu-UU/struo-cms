namespace Struo.Application.Configuration;

/// <summary>
/// Resolves a configured path setting: a relative path against the host's content root, a fully qualified one
/// as given. On Windows a root-relative path (a leading separator) resolves against the content root's drive,
/// and a drive-relative one (<c>C:uploads</c>, relative to that drive's working directory) is refused: check
/// <see cref="IsDriveRelative"/> when the setting is validated.
/// </summary>
public static class ContentRootPaths
{
    /// <summary>True for a path that has a drive but no directory separator after it; always false where such a path is an ordinary name.</summary>
    public static bool IsDriveRelative(string path) =>
        !Path.IsPathFullyQualified(path) && Path.IsPathRooted(path) && Path.GetPathRoot(path)!.Length > 1;

    /// <summary>The failure text for a drive-relative <paramref name="path"/> set under <paramref name="settingKey"/>, naming the key and its env-var form.</summary>
    public static string DriveRelativeMessage(string settingKey, string path) =>
        $"{settingKey} (env {settingKey.Replace(":", "__")}) is '{path}', which is relative to the working directory of its drive; " +
        "use a full path or a path without a drive.";

    public static string Resolve(string path, string contentRootPath)
    {
        if (Path.IsPathFullyQualified(path)) return path;
        if (IsDriveRelative(path))
            throw new ArgumentException(
                $"The path '{path}' is relative to the working directory of its drive; use a full path or a path without a drive.");
        if (!Path.IsPathRooted(path)) return Path.GetFullPath(path, contentRootPath);

        var trimmed = path.TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return Path.GetFullPath(Path.Combine(Path.GetPathRoot(contentRootPath)!, trimmed));
    }
}
