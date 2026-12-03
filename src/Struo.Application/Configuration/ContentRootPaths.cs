namespace Struo.Application.Configuration;

/// <summary>Resolves a configured path setting: a relative path against the host's content root, an absolute one as given.</summary>
public static class ContentRootPaths
{
    public static string Resolve(string path, string contentRootPath) =>
        Path.IsPathRooted(path) ? path : Path.GetFullPath(path, contentRootPath);
}
