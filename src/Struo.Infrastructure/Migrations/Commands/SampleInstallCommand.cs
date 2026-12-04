using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Struo.Application.Metadata;
using Struo.Infrastructure.Migrations.Schema;

namespace Struo.Infrastructure.Migrations.Commands;

/// <summary>
/// Copies a sample from the repository's template directory into the host project as ordinary source files.
/// It reads entity metadata and the file system only and never touches the database.
/// </summary>
internal static partial class SampleInstallCommand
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

    [GeneratedRegex("""^public\s+(?:sealed\s+)?(?:class|record|struct|enum)\s+(\w+)""", RegexOptions.Multiline)]
    private static partial Regex DeclarationPattern();

    private sealed record Planned(string Path, string Content);

    private sealed record Failed(int Code, string Message);

    /// <summary>
    /// Installs the sample named by <paramref name="args"/> (default <c>blog</c>) under
    /// <paramref name="hostDirectory"/>, with <paramref name="rootNamespace"/> as the namespace root.
    /// </summary>
    public static async Task<int> RunAsync(
        IReadOnlyList<string> args, IServiceProvider services, TextWriter stdout, TextWriter stderr,
        TimeProvider clock, string hostDirectory, string rootNamespace)
    {
        var (planned, failure) = Plan(args, services, clock, hostDirectory, rootNamespace);
        if (failure is not null)
        {
            await stderr.WriteLineAsync(failure.Message);
            if (failure.Code == MigrationCli.Usage) await stderr.WriteLineAsync(UsageText);
            return failure.Code;
        }

        var written = new List<string>();
        foreach (var file in planned!)
        {
            var error = await WriteNewFileAsync(file, written);
            if (error is null) continue;
            foreach (var path in written) TryDelete(path);
            await stderr.WriteLineAsync($"{Name} failed: {error}");
            return MigrationCli.Failure;
        }

        foreach (var path in written) await stdout.WriteLineAsync($"Created {path}");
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

        var templates = FindTemplatesDirectory(hostDirectory);
        if (templates is null)
            return (null, new Failed(MigrationCli.Failure,
                $"{Name} failed: no '{TemplatesPath}' directory above '{hostDirectory}'; the command runs from a source checkout."));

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

        // A collection is named after its entity type (case-insensitively), so the declared type names
        // stand for the sample's collection names too.
        var declared = templateFiles.SelectMany(f => DeclarationPattern().Matches(File.ReadAllText(f)))
            .Select(m => m.Groups[1].Value).Distinct().ToList();

        var metadata = services.GetRequiredService<IMetadataProvider>();
        clashes.AddRange(declared.Where(name => metadata.GetCollection(name) is not null)
            .Select(name => $"collection '{name}'"));

        var typeNames = services.GetRequiredService<IEntityTypeCollector>().CollectForInitTables()
            .Select(t => t.Name).ToHashSet(StringComparer.Ordinal);
        clashes.AddRange(declared.Where(typeNames.Contains).Select(name => $"type '{name}'"));

        return clashes;
    }

    /// <summary>The nearest <c>templates/samples</c> directory at or above <paramref name="start"/>, or null.</summary>
    internal static string? FindTemplatesDirectory(string start)
    {
        for (var dir = new DirectoryInfo(Path.GetFullPath(start)); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "templates", "samples");
            if (Directory.Exists(candidate)) return candidate;
        }
        return null;
    }

    /// <summary>Creates the file without overwriting; returns the one-line failure message, or null on success.</summary>
    private static async Task<string?> WriteNewFileAsync(Planned file, List<string> written)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file.Path)!);
            await using var stream = new FileStream(file.Path, FileMode.CreateNew, FileAccess.Write);
            written.Add(file.Path);
            await stream.WriteAsync(new UTF8Encoding(false).GetBytes(file.Content));
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"could not write {file.Path}: {ex.Message}";
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* nothing more can be done */ }
    }
}
