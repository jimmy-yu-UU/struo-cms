using System.Text;
using Struo.Infrastructure.Migrations.Schema;

namespace Struo.Infrastructure.Migrations.Commands;

/// <summary>
/// Copies a sample from the repository's template directory into the host project as ordinary source files.
/// It reads entity metadata and the file system only and never touches the database.
/// </summary>
internal static class SampleInstallCommand
{
    internal const string Name = "sample:install";
    internal const string UsageText = "Usage: sample:install [<name>]";
    internal const string DefaultSample = "blog";

    private const string TemplatesPath = "templates/samples";
    private const string TemplateSuffix = ".template";
    private const string MigrationsFolder = "Migrations";
    private const string MigrationName = "CreateBlogSchema";
    private const string NamespacePlaceholder = "{{RootNamespace}}";
    private const string VersionPlaceholder = "{{MigrationVersion}}";

    private sealed record Planned(string Path, string Content);

    private sealed record Failed(int Code, string Message);

    /// <summary>Lets tests act at the file-system steps of an install.</summary>
    internal sealed record Seams(Action<string>? BeforeWrite = null, Action<string>? DeleteFile = null);

    /// <summary>What an install created, so a failed one can undo exactly that.</summary>
    private sealed record Created(List<string> Files, List<string> Directories);

    /// <summary>The host project an install writes into: its directory and the namespace root of its sources.</summary>
    public sealed record Target(string HostDirectory, string RootNamespace);

    /// <summary>
    /// Installs the sample named by <paramref name="args"/> (default <c>blog</c>) into <paramref name="target"/>.
    /// </summary>
    public static async Task<int> RunAsync(
        IReadOnlyList<string> args, IServiceProvider services, TextWriter stdout, TextWriter stderr,
        TimeProvider clock, Target target, Seams? seams = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        var (planned, failure) = Plan(args, services, clock, target.HostDirectory, target.RootNamespace);
        if (failure is not null)
        {
            await stderr.WriteLineAsync(failure.Message);
            if (failure.Code == MigrationCli.Usage) await stderr.WriteLineAsync(UsageText);
            return failure.Code;
        }

        var created = new Created([], []);
        foreach (var file in planned!)
        {
            seams?.BeforeWrite?.Invoke(file.Path);
            var error = await WriteNewFileAsync(file, created);
            if (error is null) continue;
            await stderr.WriteLineAsync($"{Name} failed: {error}");
            foreach (var left in Rollback(created, seams?.DeleteFile ?? (Action<string>)File.Delete))
                await stderr.WriteLineAsync($"could not remove {left}");
            return MigrationCli.Failure;
        }

        foreach (var path in created.Files) await stdout.WriteLineAsync($"Created {path}");
        await stdout.WriteLineAsync("Next step: ./struo migrate");
        return MigrationCli.Success;
    }

    private static (IReadOnlyList<Planned>? Files, Failed? Error) Plan(
        IReadOnlyList<string> args, IServiceProvider services, TimeProvider clock, string hostDirectory, string rootNamespace)
    {
        if (args.Count > 1) return (null, new Failed(MigrationCli.Usage, $"Unexpected argument '{args[1]}'."));
        if (args.Count == 1 && args[0].StartsWith('-')) return (null, new Failed(MigrationCli.Usage, $"Unknown option '{args[0]}'."));
        if (!MigrationGenerator.IsValidNamespace(rootNamespace))
            return (null, new Failed(MigrationCli.Failure, $"{Name} failed: '{rootNamespace}' is not a valid namespace for the host project."));
        if (!Directory.Exists(hostDirectory) || Directory.EnumerateFiles(hostDirectory, "*.csproj").FirstOrDefault() is null)
            return (null, new Failed(MigrationCli.Failure,
                $"{Name} failed: '{hostDirectory}' holds no project file; the command runs from a source tree."));

        var templates = FindTemplatesDirectory(hostDirectory);
        if (templates is null)
            return (null, new Failed(MigrationCli.Failure,
                $"{Name} failed: no '{TemplatesPath}' directory at or above '{hostDirectory}' up to the repository or solution root."));

        var available = Directory.GetDirectories(templates).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToList();
        var sample = args.Count == 1 ? args[0] : DefaultSample;
        if (!available.Contains(sample))
            return (null, new Failed(MigrationCli.Usage,
                $"Unknown sample '{sample}'. Available: {string.Join(", ", available)}."));

        var directory = Path.Combine(templates, sample);
        var files = Directory.EnumerateFiles(directory, "*" + TemplateSuffix, SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal).ToList();
        if (files.Count == 0)
            return (null, new Failed(MigrationCli.Failure, $"{Name} failed: '{directory}' holds no template files."));

        var version = MakeMigrationCommand.NextFreeVersion(
            Path.Combine(hostDirectory, MigrationsFolder), clock.GetUtcNow().UtcDateTime);
        var planned = files.Select(f => PlanFile(directory, f, hostDirectory, rootNamespace, version)).ToList();

        var clashes = Collisions(planned, files, services, hostDirectory);
        return clashes.Count > 0
            ? (null, new Failed(MigrationCli.Usage, $"Nothing was written; in the way: {string.Join("; ", clashes)}."))
            : (planned, null);
    }

    private static Planned PlanFile(string directory, string file, string hostDirectory, string rootNamespace, long version)
    {
        var relative = Path.GetRelativePath(directory, file)[..^TemplateSuffix.Length];
        if (Path.GetFileNameWithoutExtension(relative) == MigrationName)
            relative = Path.Combine(Path.GetDirectoryName(relative)!, $"{version}_{Path.GetFileName(relative)}");

        var content = File.ReadAllText(file)
            .Replace(NamespacePlaceholder, rootNamespace, StringComparison.Ordinal)
            .Replace(VersionPlaceholder, version.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .ReplaceLineEndings("\n");
        return new Planned(Path.Combine(hostDirectory, relative), content);
    }

    private static List<string> Collisions(
        List<Planned> planned, List<string> templateFiles, IServiceProvider services, string hostDirectory)
    {
        var clashes = new List<string>();
        clashes.AddRange(planned.Where(p => File.Exists(p.Path)).Select(p => $"file {p.Path}"));

        var migrations = Path.Combine(hostDirectory, MigrationsFolder);
        if (Directory.Exists(migrations))
            clashes.AddRange(Directory.EnumerateFiles(migrations, $"*_{MigrationName}.cs")
                .Where(f => planned.All(p => p.Path != f)).Select(f => $"file {f}"));

        clashes.AddRange(SampleInstallCollisions.Find(SampleInstallCollisions.Read(templateFiles), MigrationName, services));
        return clashes;
    }

    /// <summary>
    /// The <c>templates/samples</c> directory at or above <paramref name="start"/>, or null. The walk ends
    /// at the first directory that holds <c>.git</c> (file or directory), a <c>*.slnx</c> or a <c>*.sln</c>:
    /// that directory is the last one examined, so a <c>templates/samples</c> outside the solution is never reached.
    /// </summary>
    internal static string? FindTemplatesDirectory(string start)
    {
        for (var dir = new DirectoryInfo(Path.GetFullPath(start)); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "templates", "samples");
            if (Directory.Exists(candidate)) return candidate;
            if (IsSolutionRoot(dir)) return null;
        }
        return null;
    }

    private static bool IsSolutionRoot(DirectoryInfo dir) =>
        Directory.Exists(Path.Combine(dir.FullName, ".git")) || File.Exists(Path.Combine(dir.FullName, ".git"))
        || dir.EnumerateFiles("*.slnx").Any() || dir.EnumerateFiles("*.sln").Any();

    /// <summary>Creates the file without overwriting; returns the one-line failure message, or null on success.</summary>
    private static async Task<string?> WriteNewFileAsync(Planned file, Created created)
    {
        try
        {
            created.Directories.AddRange(CreateDirectory(Path.GetDirectoryName(file.Path)!));
            await using var stream = new FileStream(file.Path, FileMode.CreateNew, FileAccess.Write);
            created.Files.Add(file.Path);
            await stream.WriteAsync(new UTF8Encoding(false).GetBytes(file.Content));
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"could not write {file.Path}: {ex.Message}";
        }
    }

    /// <summary>Creates the directory and returns the ones that did not exist, outermost first.</summary>
    private static List<string> CreateDirectory(string directory)
    {
        var missing = new List<string>();
        for (var dir = directory; !string.IsNullOrEmpty(dir) && !Directory.Exists(dir); dir = Path.GetDirectoryName(dir))
            missing.Insert(0, dir);
        Directory.CreateDirectory(directory);
        return missing;
    }

    /// <summary>
    /// Deletes the created files, then the created directories that are empty, innermost first. Returns the
    /// files that could not be deleted.
    /// </summary>
    private static List<string> Rollback(Created created, Action<string> deleteFile)
    {
        var left = new List<string>();
        foreach (var path in created.Files)
        {
            try { deleteFile(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { left.Add(path); }
        }

        foreach (var directory in Enumerable.Reverse(created.Directories))
        {
            try
            {
                if (!Directory.EnumerateFileSystemEntries(directory).Any()) Directory.Delete(directory);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* a directory that stays is harmless */ }
        }
        return left;
    }
}
