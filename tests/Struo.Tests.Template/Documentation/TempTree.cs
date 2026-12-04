namespace Struo.Tests.Template.Documentation;

/// <summary>A temporary directory tree for tests; deleted on dispose.</summary>
internal sealed class TempTree : IDisposable
{
    public TempTree() =>
        Root = Directory.CreateTempSubdirectory("struo-docs-guard-").FullName;

    public string Root { get; }

    public string Write(string relativePath, string content = "")
    {
        var full = Path.Combine(Root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        return full;
    }

    public string Dir(string relativePath) =>
        Directory.CreateDirectory(Path.Combine(Root, relativePath)).FullName;

    public void Dispose() => Directory.Delete(Root, recursive: true);
}
