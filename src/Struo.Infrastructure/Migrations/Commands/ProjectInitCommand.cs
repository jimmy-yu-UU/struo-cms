using System.Text;
using System.Text.RegularExpressions;

namespace Struo.Infrastructure.Migrations.Commands;

/// <summary>
/// Sets the project's identity in <c>struo.project.props</c> and renames the solution file to match. It
/// edits files only and never touches the database. Every step is planned before the first one runs, and
/// a step that fails undoes the ones already applied.
/// </summary>
internal static partial class ProjectInitCommand
{
    internal const string Name = "project:init";
    internal const string UsageText = "Usage: project:init <Name>";
    internal const string PropsFileName = "struo.project.props";
    /// <summary>The user-secrets store id the template ships in <c>struo.project.props</c>; a project that still has it gets its own.</summary>
    internal const string TemplateStoreId = "146a8519-b264-4411-8481-b400175e4944";

    private const string NameElement = "StruoProjectName";
    private const string IdElement = "StruoUserSecretsId";
    private const int MatchTimeoutMilliseconds = 1000;
    private const string SolutionPattern = "*.slnx";

    [GeneratedRegex(@"\A[A-Za-z0-9](?:[A-Za-z0-9._-]{0,62}[A-Za-z0-9])?\z", RegexOptions.CultureInvariant, MatchTimeoutMilliseconds)]
    private static partial Regex ValidName();

    [GeneratedRegex("(?<=<StruoProjectName>)[^<]*(?=</StruoProjectName>)", RegexOptions.CultureInvariant, MatchTimeoutMilliseconds)]
    private static partial Regex NameValue();

    [GeneratedRegex("(?<=<StruoUserSecretsId>)[^<]*(?=</StruoUserSecretsId>)", RegexOptions.CultureInvariant, MatchTimeoutMilliseconds)]
    private static partial Regex IdValue();

    /// <summary>
    /// Lets tests fix the generated id, act before each step (<c>solution</c>, <c>name</c>, <c>secrets-id</c>)
    /// and replace the props file write and the file move.
    /// </summary>
    internal sealed record Seams(
        Func<Guid>? NewGuid = null, Action<string>? BeforeStep = null,
        Action<string, byte[]>? WriteFile = null, Action<string, string>? Move = null);

    private sealed record Failed(int Code, string Message);

    private sealed record Props(string Path, byte[] Original, bool Bom, string Text);

    private sealed record Plan(
        string Root, Props PropsFile, string? SolutionFrom, string? SolutionTo,
        string ProjectName, bool NameChanges, string? NewId);

    /// <summary>Applies the name in <paramref name="args"/> to the project that contains <paramref name="hostDirectory"/>.</summary>
    public static async Task<int> RunAsync(
        IReadOnlyList<string> args, TextWriter stdout, TextWriter stderr, string hostDirectory, Seams? seams = null)
    {
        var move = seams?.Move ?? File.Move;
        var write = seams?.WriteFile ?? File.WriteAllBytes;
        var (plan, failure) = MakePlan(args, hostDirectory, seams?.NewGuid ?? Guid.NewGuid);
        if (failure is not null)
        {
            await stderr.WriteLineAsync(failure.Message);
            if (failure.Code == MigrationCli.Usage) await stderr.WriteLineAsync(UsageText);
            return failure.Code;
        }

        var undo = new Stack<Action>();
        try
        {
            Apply(plan!, undo, seams?.BeforeStep, move, write);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await stderr.WriteLineAsync($"{Name} failed: {ex.Message}");
            foreach (var left in Undo(undo)) await stderr.WriteLineAsync($"could not restore {left}");
            return MigrationCli.Failure;
        }

        await Report(plan!, stdout, hostDirectory);
        return MigrationCli.Success;
    }

    private static (Plan? Plan, Failed? Error) MakePlan(IReadOnlyList<string> args, string hostDirectory, Func<Guid> newGuid)
    {
        if (args.Count == 0) return (null, new Failed(MigrationCli.Usage, "Missing project name."));
        if (args.FirstOrDefault(a => a.StartsWith('-')) is { } option)
            return (null, new Failed(MigrationCli.Usage, $"Unknown option '{option}'."));
        if (args.Count > 1) return (null, new Failed(MigrationCli.Usage, $"Unexpected argument '{args[1]}'."));
        var name = args[0];
        if (!ValidName().IsMatch(name))
            return (null, new Failed(MigrationCli.Usage,
                $"Invalid project name '{name}': use 1 to 64 ASCII letters, digits, '.', '_' or '-', starting and ending with a letter or digit."));

        try
        {
            return PlanFiles(name, hostDirectory, newGuid);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (null, new Failed(MigrationCli.Failure, $"{Name} failed: {ex.Message}"));
        }
    }

    private static (Plan? Plan, Failed? Error) PlanFiles(string name, string hostDirectory, Func<Guid> newGuid)
    {
        var root = FindRoot(hostDirectory);
        if (root is null)
            return (null, new Failed(MigrationCli.Failure,
                $"{Name} failed: no '{PropsFileName}' at or above '{hostDirectory}'; the command runs from a source tree."));

        var solutions = Directory.EnumerateFiles(root, SolutionPattern).Select(Path.GetFileName).Cast<string>()
            .Order(StringComparer.Ordinal).ToList();
        if (solutions.Count != 1)
            return (null, new Failed(MigrationCli.Failure, solutions.Count == 0
                ? $"{Name} failed: '{root}' holds no {SolutionPattern} file; it must hold exactly one."
                : $"{Name} failed: '{root}' holds {solutions.Count} {SolutionPattern} files ({string.Join(", ", solutions)}); it must hold exactly one."));

        var props = ReadProps(Path.Combine(root, PropsFileName));
        var oldName = ElementValue(props.Text, NameElement, out var nameError);
        var oldId = ElementValue(props.Text, IdElement, out var idError);
        if (nameError is not null || idError is not null)
            return (null, new Failed(MigrationCli.Failure, $"{Name} failed: {nameError ?? idError}"));

        var solutionTo = name + ".slnx";
        var renames = solutions[0] != solutionTo;
        var needsNewId = string.Equals(oldId!.Trim(), TemplateStoreId, StringComparison.OrdinalIgnoreCase);
        return (new Plan(
            root, props, renames ? solutions[0] : null, renames ? solutionTo : null,
            name, oldName!.Trim() != name, needsNewId ? newGuid().ToString("D") : null), null);
    }

    /// <summary>
    /// The directory at or above <paramref name="start"/> that holds the props file, or null. The walk ends
    /// at the first directory that holds <c>.git</c> (file or directory), which is the last one examined.
    /// </summary>
    private static string? FindRoot(string start)
    {
        for (var dir = new DirectoryInfo(Path.GetFullPath(start)); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, PropsFileName))) return dir.FullName;
            var git = Path.Combine(dir.FullName, ".git");
            if (Directory.Exists(git) || File.Exists(git)) return null;
        }
        return null;
    }

    private static Props ReadProps(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var bom = bytes is [0xEF, 0xBB, 0xBF, ..];
        return new Props(path, bytes, bom, new UTF8Encoding(false).GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0)));
    }

    private static Regex Element(string element) => element == NameElement ? NameValue() : IdValue();

    private static string? ElementValue(string text, string element, out string? error)
    {
        var matches = Element(element).Matches(text);
        error = matches.Count == 1 ? null : $"'{PropsFileName}' must hold exactly one <{element}> element, found {matches.Count}.";
        return matches.Count == 1 ? matches[0].Value : null;
    }

    private static void Apply(
        Plan plan, Stack<Action> undo, Action<string>? beforeStep, Action<string, string> move, Action<string, byte[]> write)
    {
        var current = plan.PropsFile.Text;

        if (plan.SolutionFrom is not null)
        {
            beforeStep?.Invoke("solution");
            var (original, renamed) = (Path.Combine(plan.Root, plan.SolutionFrom), Path.Combine(plan.Root, plan.SolutionTo!));
            MoveFile(original, renamed, move);
            undo.Push(() => MoveFile(renamed, original, move));
        }

        if (plan.NameChanges)
        {
            beforeStep?.Invoke("name");
            current = Element(NameElement).Replace(current, plan.ProjectName, 1);
            WriteProps(plan.PropsFile, current, undo, write);
        }

        if (plan.NewId is not null)
        {
            beforeStep?.Invoke("secrets-id");
            current = Element(IdElement).Replace(current, plan.NewId, 1);
            WriteProps(plan.PropsFile, current, undo, write);
        }
    }

    /// <summary>Registers the restore before the write, so a write that fails after truncating the file is undone too.</summary>
    private static void WriteProps(Props props, string text, Stack<Action> undo, Action<string, byte[]> write)
    {
        var before = File.ReadAllBytes(props.Path);
        undo.Push(() => File.WriteAllBytes(props.Path, before));
        var body = new UTF8Encoding(false).GetBytes(text);
        write(props.Path, props.Bom ? [.. new byte[] { 0xEF, 0xBB, 0xBF }, .. body] : body);
    }

    /// <summary>
    /// Moves a file. A rename that only changes the case goes through a temporary name so a case-insensitive
    /// file system accepts it; when the second move fails the file goes back to its first name.
    /// </summary>
    private static void MoveFile(string source, string destination, Action<string, string> move)
    {
        if (!string.Equals(Path.GetFileName(source), Path.GetFileName(destination), StringComparison.OrdinalIgnoreCase))
        {
            move(source, destination);
            return;
        }

        var temporary = Path.Combine(Path.GetDirectoryName(source)!, $".{Guid.NewGuid():N}.tmp");
        move(source, temporary);
        try
        {
            move(temporary, destination);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try
            {
                move(temporary, source);
            }
            catch (Exception back) when (back is IOException or UnauthorizedAccessException)
            {
                throw new IOException($"{ex.Message} The file remains at {temporary}.", ex);
            }
            throw;
        }
    }

    /// <summary>Runs the undo actions, last applied first; returns a description of each one that failed.</summary>
    private static List<string> Undo(Stack<Action> undo)
    {
        var left = new List<string>();
        while (undo.TryPop(out var action))
        {
            try { action(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { left.Add(ex.Message); }
        }
        return left;
    }

    private static async Task Report(Plan plan, TextWriter stdout, string hostDirectory)
    {
        if (plan is { SolutionFrom: null, NameChanges: false, NewId: null })
        {
            await stdout.WriteLineAsync($"Nothing to change: the project is already named '{plan.ProjectName}' and has its own user-secrets id.");
            return;
        }

        if (plan.SolutionFrom is not null)
            await stdout.WriteLineAsync($"Renamed {plan.SolutionFrom} to {plan.SolutionTo}");
        if (plan.NameChanges) await stdout.WriteLineAsync($"Set the project name to {plan.ProjectName}");
        if (plan.NewId is not null) await stdout.WriteLineAsync($"Set a new user-secrets id {plan.NewId}");

        if (plan.NewId is not null)
            await stdout.WriteLineAsync(
                $"Note: the user secrets of this project are empty; set them again (dotnet user-secrets set <key> <value> --project {hostDirectory}).");
        if (plan.NameChanges || plan.NewId is not null)
            await stdout.WriteLineAsync(
                "Note: the project name and the user-secrets id are compiled into the assemblies; they take effect at the next build, " +
                "so a published build or a run with --no-build keeps the earlier values.");
        if (plan.NameChanges)
            await stdout.WriteLineAsync(
                "Note: Branding:Name and DataProtection:ApplicationName default to the project name. A deployment " +
                "that already has signed-in users signs them out once unless DataProtection__ApplicationName is set to the earlier value.");
    }
}
