// tests/Struo.Tests.Template/GitCli.cs
using System.ComponentModel;
using System.Diagnostics;

namespace Struo.Tests.Template;

/// <summary>Runs <c>git</c> for the guards that read the index, and says when there is no git or no repository to read.</summary>
internal static class GitCli
{
    /// <summary>False for a <c>git archive</c> copy, which carries no <c>.git</c> file or directory.</summary>
    public static bool HasMetadata(string root) =>
        Directory.Exists(Path.Combine(root, ".git")) || File.Exists(Path.Combine(root, ".git"));

    /// <summary>Runs git; false, with empty output, when the executable is not available.</summary>
    public static bool TryRun(string workingDirectory, out int exitCode, out string output, out string error, params string[] args)
    {
        var info = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var arg in args) info.ArgumentList.Add(arg);

        Process? process;
        try { process = Process.Start(info); }
        catch (Win32Exception) { (exitCode, output, error) = (0, "", ""); return false; }

        using (process)
        {
            var stderr = process!.StandardError.ReadToEndAsync();
            output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            error = stderr.GetAwaiter().GetResult();
            exitCode = process.ExitCode;
            return true;
        }
    }
}
