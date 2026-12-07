using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Struo.Application.Configuration;
using Struo.Infrastructure.Files;
using Struo.Infrastructure.Identity;
using Struo.Infrastructure.Metadata;

namespace Struo.Infrastructure.Migrations.Commands;

/// <summary>The command-line commands (<c>migrate*</c>, <c>make:migration</c>, <c>sample:install</c>, <c>project:init</c>, <c>files:sweep</c>, <c>auth:unlock</c>). Exit codes: 0 success, 1 failure, 2 usage error, 3 <c>files:sweep --apply</c> refused by its safeguard.</summary>
public static class MigrationCli
{
    public const int Success = 0, Failure = 1, Usage = 2, Refused = 3;
    private const string MigrateCommand = "migrate";
    private const string PreviewCommand = "migrate:preview";
    private static readonly string[] Runnable = [MigrateCommand, "migrate:status", PreviewCommand, "migrate:check", "migrate:baseline", "make:migration", SampleInstallCommand.Name, ProjectInitCommand.Name, FilesSweepCommand.Name, AuthUnlockCommand.Name];

    /// <summary>Lets tests adjust the host options, for example to restrict the scanned namespace.</summary>
    internal static Func<MigrationHostOptions, MigrationHostOptions> OptionsOverride { get; set; } = o => o;

    /// <summary>Lets tests fix the version stamp that <c>make:migration</c> and <c>sample:install</c> derive from the UTC time.</summary>
    internal static TimeProvider Clock { get; set; } = TimeProvider.System;

    /// <summary>
    /// Splits the command line into the command, its own arguments and the host configuration arguments.
    /// A first argument that is non-empty, starts with neither <c>-</c> nor <c>/</c> and has no <c>=</c> names a
    /// command, known or not; any other first argument (<c>--urls</c>, <c>--Key:Sub=v</c>, <c>Key:Sub=v</c>) is
    /// host configuration and no command is run.
    /// </summary>
    public static MigrationCliInvocation Parse(string[] args)
    {
        if (args.Length == 0 || !IsCommandToken(args[0])) return new MigrationCliInvocation(null, [], args);

        List<string> commandArgs = [], hostArgs = [];
        var i = 1;
        while (i < args.Length)
        {
            var arg = args[i++];
            if (!IsConfigKey(arg)) { commandArgs.Add(arg); continue; }
            hostArgs.Add(arg);
            if (!arg.Contains('=') && i < args.Length && !args[i].StartsWith("--", StringComparison.Ordinal))
                hostArgs.Add(args[i++]);
        }
        return new MigrationCliInvocation(args[0], commandArgs, [.. hostArgs]);
    }

    private static bool IsCommandToken(string arg) =>
        arg.Length > 0 && arg[0] is not ('-' or '/') && !arg.Contains('=');

    /// <summary>Whether <paramref name="command"/> is one of the commands <see cref="RunAsync"/> runs.</summary>
    public static bool IsKnownCommand(string? command) => command is not null && Runnable.Contains(command);

    /// <summary>The line printed, with exit code <see cref="Usage"/>, for a command that does not exist.</summary>
    public static string UnknownCommandMessage(string? command) =>
        $"Unknown command '{command}'. Available: {string.Join(", ", Runnable)}.";

    private static readonly string[] HostSwitches = ["--environment", "--contentRoot", "--applicationName", "--urls"];

    // Config keys the host reads: --Key:Sub[=v], /Key:Sub[=v] and bare Key:Sub=v, plus the standard host
    // switches. A key containing a path separator is a path argument, not a config key.
    private static bool IsConfigKey(string arg)
    {
        var key = arg.Split('=', 2)[0];
        if (arg.StartsWith("--", StringComparison.Ordinal))
            return key.Contains(':') || HostSwitches.Contains(key, StringComparer.OrdinalIgnoreCase);

        var slash = key.StartsWith('/');
        var name = slash ? key[1..] : key;
        if (name.Contains('/') || name.Contains('\\') || !name.Contains(':')) return false;
        return slash || arg.Contains('=');
    }

    /// <summary>
    /// Names the directory the command was started from. The root wrappers <c>struo</c> and <c>struo.cmd</c>
    /// set it, so a relative path argument means what the user typed rather than a path under the host project.
    /// </summary>
    public const string InvocationDirectoryVariable = "STRUO_INVOCATION_DIRECTORY";

    public static Task<int> RunAsync(
        MigrationCliInvocation invocation, IServiceProvider services,
        TextWriter stdout, TextWriter stderr, CancellationToken ct) =>
        RunAsync(invocation, services, stdout, stderr, ct, null);

    /// <summary>The dispatcher with seams for <c>project:init</c>, so a test can confine what the command may write.</summary>
    internal static async Task<int> RunAsync(
        MigrationCliInvocation invocation, IServiceProvider services,
        TextWriter stdout, TextWriter stderr, CancellationToken ct, ProjectInitCommand.Seams? projectInitSeams)
    {
        if (invocation.Command is not { } command || !IsKnownCommand(command))
        {
            await stderr.WriteLineAsync(UnknownCommandMessage(invocation.Command));
            return Usage;
        }

        if (command == "make:migration")
            return await MakeMigrationCommand.RunAsync(
                invocation.CommandArgs, services, stdout, stderr, Clock,
                Environment.GetEnvironmentVariable(InvocationDirectoryVariable));

        if (command == SampleInstallCommand.Name)
        {
            // The application name is the host assembly name, which is the root namespace of its sources.
            var environment = services.GetService<IHostEnvironment>();
            return await SampleInstallCommand.RunAsync(
                invocation.CommandArgs, services, stdout, stderr, Clock,
                new SampleInstallCommand.Target(
                    environment?.ContentRootPath ?? Directory.GetCurrentDirectory(),
                    environment?.ApplicationName ?? ""));
        }

        if (command == ProjectInitCommand.Name)
        {
            var environment = services.GetService<IHostEnvironment>();
            return await ProjectInitCommand.RunAsync(
                invocation.CommandArgs, stdout, stderr, environment?.ContentRootPath ?? Directory.GetCurrentDirectory(), projectInitSeams);
        }

        if (command == FilesSweepCommand.Name)
            return await FilesSweepCommand.RunAsync(invocation.CommandArgs, services, stdout, stderr, Clock, ct);

        if (command == AuthUnlockCommand.Name)
            return await AuthUnlockCommand.RunAsync(invocation.CommandArgs, services, stdout, stderr, ct);

        if (invocation.CommandArgs.Count > 0)
        {
            await stderr.WriteLineAsync($"Unexpected argument '{invocation.CommandArgs[0]}' for {command}.");
            return Usage;
        }

        if (command == "migrate:check")
            return await MigrateCheckCommand.RunAsync(services, stdout, stderr);

        try
        {
            return await RunHostCommandAsync(command, services, stdout, stderr, ct);
        }
        catch (Exception ex) when (ex is MigrationFailedException or MigrationLockTimeoutException or MigrationBaselineRefusedException
            or BootstrapPasswordRefusedException or OptionsValidationException)
        {
            await stderr.WriteLineAsync($"{command} failed: {ex.Message}");
            return Failure;
        }
    }

    private static async Task<int> RunHostCommandAsync(
        string command, IServiceProvider services, TextWriter stdout, TextWriter stderr, CancellationToken ct)
    {
        var options = MigrationHostOptions.FromServices(
            services, includeSeed: command is MigrateCommand or PreviewCommand);
        if (command == PreviewCommand)
        {
            // The preview prints the seed INSERT; the password hash must not reach the output.
            options = options with { Seed = options.Seed?.Redacted() };
        }

        var host = new MigrationHost(OptionsOverride(options), services.GetRequiredService<ILoggerFactory>());
        switch (command)
        {
            case MigrateCommand:
                await ApplyAsync(host, stdout, ct);
                return Success;
            case "migrate:status":
                await WriteStatusAsync(host, stdout);
                return Success;
            case PreviewCommand:
                var pending = host.Preview(stdout);
                await stdout.WriteLineAsync($"-- {pending.Count} migration(s) pending");
                return Success;
            case "migrate:baseline":
                await BaselineAsync(host, stdout, ct);
                return Success;
            default:
                await stderr.WriteLineAsync($"Command '{command}' is not implemented.");
                return Usage;
        }
    }

    private static async Task ApplyAsync(MigrationHost host, TextWriter stdout, CancellationToken ct)
    {
        var applied = await host.ApplyAsync(ct);
        if (applied.Count == 0) await stdout.WriteLineAsync("Nothing to migrate.");
        foreach (var m in applied) await stdout.WriteLineAsync($"Applied {m.Version}  {m.Description}");
        if (BootstrapAdminReport.For(host.Seed, applied) is { } report) await stdout.WriteLineAsync(report.Message);
    }

    private static async Task WriteStatusAsync(MigrationHost host, TextWriter stdout)
    {
        var status = host.GetStatus();
        foreach (var m in status)
            await stdout.WriteLineAsync(
                $"{m.Version,-14} {m.State,-9} {(m.AppliedOn?.ToString("u") ?? "-"),-21} {m.Description}" +
                (m.OutOfOrder ? "  (out of order)" : ""));
        await stdout.WriteLineAsync(
            $"{status.Count(m => m.State == MigrationState.Applied)} applied, " +
            $"{status.Count(m => m.State == MigrationState.Pending)} pending, " +
            $"{status.Count(m => m.State == MigrationState.Orphaned)} orphaned");
    }

    private static async Task BaselineAsync(MigrationHost host, TextWriter stdout, CancellationToken ct)
    {
        var recorded = await host.BaselineAsync(ct);
        foreach (var m in recorded) await stdout.WriteLineAsync($"Recorded {m.Version}  {m.Description}");
        await stdout.WriteLineAsync($"{recorded.Count} migration(s) recorded as applied.");
    }
}
