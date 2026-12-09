using System.Globalization;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SqlSugar;
using Struo.Application.Metadata;
using Struo.Domain.Metadata;
using Struo.Infrastructure.Migrations.Schema;

namespace Struo.Infrastructure.Migrations.Commands;

/// <summary>
/// Writes a migration source file; it reads entity metadata only and never touches the database. For a
/// collection entity with a translation sidecar, the file creates the sidecar's table too. Junction tables are
/// never added; the command names each one so it gets its own run.
/// </summary>
internal static class MakeMigrationCommand
{
    internal const string UsageText = "Usage: make:migration <Name> [--entity <Type>] --output <dir> [--namespace <Ns>]";

    private static readonly string[] Options = ["--entity", "--output", "--namespace"];

    private sealed record Parsed(string Name, string? Entity, string Output, string? Namespace);

    private sealed record Failed(string Message);

    public static async Task<int> RunAsync(
        IReadOnlyList<string> args, IServiceProvider services,
        TextWriter stdout, TextWriter stderr, TimeProvider clock, string? invocationDirectory = null)
    {
        var (parsed, error) = Parse(args);
        if (parsed is null) return await UsageError(stderr, error!.Message);

        parsed = parsed with { Output = ResolveOutput(parsed.Output, invocationDirectory) };
        if (File.Exists(parsed.Output))
            return await UsageError(stderr, $"Output '{Path.GetFullPath(parsed.Output)}' is a file, not a directory.");

        using var scope = services.CreateScope();
        var sp = scope.ServiceProvider;
        ExpectedTable? table = null;
        ExpectedTable? sidecar = null;
        var companions = EntityCompanions.None;
        if (parsed.Entity is not null)
        {
            var (type, lookupError) = ResolveEntity(sp, parsed.Entity);
            if (type is null) return await UsageError(stderr, lookupError!);
            companions = EntityCompanions.Find(sp, type);
            try
            {
                var db = sp.GetRequiredService<ISqlSugarClient>();
                table = EntitySchemaReader.Read(db, type);
                sidecar = companions.Sidecar is null ? null : EntitySchemaReader.Read(db, companions.Sidecar);
            }
            catch (Exception ex) when (ex is OptionsValidationException or MetadataException)
            {
                await stderr.WriteLineAsync($"make:migration failed: {ex.Message.ReplaceLineEndings(" ")}");
                return MigrationCli.Failure;
            }
        }

        var version = NextFreeVersion(parsed.Output, clock.GetUtcNow().UtcDateTime);
        var spec = new MigrationSpec(parsed.Name, version, parsed.Namespace, table)
        {
            AdditionalTables = sidecar is null ? [] : [sidecar]
        };

        string source;
        try { source = MigrationGenerator.Generate(spec); }
        catch (NotSupportedException ex)
        {
            await stderr.WriteLineAsync(ex.Message);
            return MigrationCli.Failure;
        }

        var path = Path.Combine(parsed.Output, MigrationGenerator.FileName(spec));
        var failure = EnsureDirectory(parsed.Output) ?? await WriteNewFileAsync(path, source);
        if (failure is not null)
        {
            await stderr.WriteLineAsync(failure);
            return MigrationCli.Failure;
        }

        await stdout.WriteLineAsync($"Created {path}");
        foreach (var note in Notes(table, sidecar, companions))
            await stdout.WriteLineAsync(note);
        return MigrationCli.Success;
    }

    /// <summary>The sidecar line when one was included, then one line per junction type whose table needs its own run.</summary>
    private static IEnumerable<string> Notes(ExpectedTable? table, ExpectedTable? sidecar, EntityCompanions companions)
    {
        if (table is not null && sidecar is not null)
            yield return $"Included the translation table '{sidecar.PhysicalName}' alongside '{table.PhysicalName}'; do not generate it again.";
        foreach (var name in companions.Junctions.Select(junction => junction.FullName))
            yield return $"Junction table not in this migration: {name}; run make:migration --entity {name} for it.";
    }

    /// <summary>
    /// The path to write to. A relative <paramref name="output"/> resolves against
    /// <paramref name="invocationDirectory"/> when that is non-empty; otherwise it is returned as given and
    /// the file system resolves it against the process working directory.
    /// </summary>
    internal static string ResolveOutput(string output, string? invocationDirectory) =>
        string.IsNullOrEmpty(invocationDirectory)
            ? output
            : Path.GetFullPath(output, Path.GetFullPath(invocationDirectory));

    private const string VersionFormat = "yyyyMMddHHmm";

    /// <summary>The UTC minute stamp, moved forward minute by minute until no <c>{version}_*.cs</c> file exists in the directory.</summary>
    internal static long NextFreeVersion(string directory, DateTime utcNow)
    {
        var stamp = new DateTime(utcNow.Year, utcNow.Month, utcNow.Day, utcNow.Hour, utcNow.Minute, 0, DateTimeKind.Utc);
        while (true)
        {
            var version = stamp.ToString(VersionFormat, CultureInfo.InvariantCulture);
            if (!Directory.Exists(directory) || !Directory.EnumerateFiles(directory, $"{version}_*.cs").Any())
                return long.Parse(version, CultureInfo.InvariantCulture);
            stamp = stamp.AddMinutes(1);
        }
    }

    /// <summary>Creates the output directory and any missing parents; returns the one-line failure message, or null on success.</summary>
    private static string? EnsureDirectory(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"Could not create {directory}: {ex.Message}";
        }
    }

    /// <summary>Creates the file without overwriting; returns the one-line failure message, or null on success.</summary>
    private static async Task<string?> WriteNewFileAsync(string path, string source)
    {
        FileStream stream;
        try { stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write); }
        catch (IOException) when (File.Exists(path)) { return $"File already exists: {path}"; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"Could not write {path}: {ex.Message}";
        }

        try
        {
            await using (stream) await stream.WriteAsync(new UTF8Encoding(false).GetBytes(source));
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDelete(path);
            return $"Could not write {path}: {ex.Message}";
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* nothing more can be done */ }
    }

    private static async Task<int> UsageError(TextWriter stderr, string message)
    {
        await stderr.WriteLineAsync(message);
        await stderr.WriteLineAsync(UsageText);
        return MigrationCli.Usage;
    }

    private static (Parsed? Parsed, Failed? Error) Parse(IReadOnlyList<string> args)
    {
        string? name = null;
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        var i = 0;
        while (i < args.Count)
        {
            var arg = args[i];
            if (!arg.StartsWith("--", StringComparison.Ordinal))
            {
                if (name is not null) return (null, new Failed($"Unexpected argument '{arg}'."));
                name = arg;
                i++;
                continue;
            }

            var (option, value, consumedNext, optionError) = ReadOption(args, i);
            if (optionError is not null) return (null, optionError);
            if (!values.TryAdd(option, value!)) return (null, new Failed($"Option '{option}' was given more than once."));
            i += consumedNext ? 2 : 1;
        }

        return Validate(name, values);
    }

    private static (string Option, string? Value, bool ConsumedNext, Failed? Error) ReadOption(IReadOnlyList<string> args, int index)
    {
        var parts = args[index].Split('=', 2);
        var option = parts[0];
        if (!Options.Contains(option)) return (option, null, false, new Failed($"Unknown option '{option}'."));
        if (parts.Length == 2 && parts[1].Length > 0) return (option, parts[1], false, null);

        var hasNext = parts.Length == 1 && index + 1 < args.Count
            && !args[index + 1].StartsWith("--", StringComparison.Ordinal);
        return hasNext
            ? (option, args[index + 1], true, null)
            : (option, null, false, new Failed($"Option '{option}' needs a value."));
    }

    private static (Parsed? Parsed, Failed? Error) Validate(string? name, Dictionary<string, string> values)
    {
        if (name is null) return (null, new Failed("Missing migration name."));
        if (!MigrationGenerator.IsValidClassName(name)) return (null, new Failed($"'{name}' is not a valid migration class name."));
        if (!values.TryGetValue("--output", out var output)) return (null, new Failed("Missing required option '--output'."));
        if (string.IsNullOrWhiteSpace(output)) return (null, new Failed("Option '--output' needs a value."));
        values.TryGetValue("--namespace", out var ns);
        if (ns is not null && !MigrationGenerator.IsValidNamespace(ns)) return (null, new Failed($"'{ns}' is not a valid namespace."));
        values.TryGetValue("--entity", out var entity);
        return (new Parsed(name, entity, output, ns), null);
    }

    private static (Type? Type, string? Error) ResolveEntity(IServiceProvider services, string entity)
    {
        var matches = services.GetRequiredService<IEntityTypeCollector>().CollectForInitTables()
            .Where(t => t.Name == entity || t.FullName == entity)
            .Distinct()
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .ToList();
        return matches.Count switch
        {
            0 => (null, $"No entity named '{entity}'."),
            1 => (matches[0], null),
            _ => (null, $"'{entity}' is ambiguous; use one of: {string.Join(", ", matches.Select(t => t.FullName))}.")
        };
    }
}
