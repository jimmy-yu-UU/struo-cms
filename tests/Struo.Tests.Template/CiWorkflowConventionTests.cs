// tests/Struo.Tests.Template/CiWorkflowConventionTests.cs
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Template;

/// <summary>
/// Guards every file under <c>.github/workflows/</c>: every job bounds its run time, no step installs a
/// tool or action at an unpinned version, and no <c>run:</c> script interpolates a <c>${{ }}</c> expression
/// (a value reaches a script through <c>env:</c>). Tools come from <c>.config/dotnet-tools.json</c>
/// (restored with <c>dotnet tool restore</c>) and from the frontend lockfile, so a new upstream release
/// never reaches CI unreviewed. The Docker job's Trivy gate is checked on <c>ci.yml</c>, where that job lives.
/// </summary>
public sealed partial class CiWorkflowConventionTests
{
    [GeneratedRegex(@"^  ([A-Za-z0-9_-]+):\s*$")]
    private static partial Regex JobHeader();

    [GeneratedRegex(@"^    timeout-minutes:\s*\d+\s*$")]
    private static partial Regex JobTimeout();

    // A job that calls a reusable workflow carries `uses:` at job level, and GitHub rejects timeout-minutes there.
    [GeneratedRegex(@"^    uses:\s*\S+")]
    private static partial Regex JobLevelUses();

    [GeneratedRegex(@"dotnet\s+tool\s+install\s+(--global|-g)\b|\bpnpm\s+dlx\b")]
    private static partial Regex UnpinnedToolInstall();

    [GeneratedRegex(@"^\s*-?\s*uses:\s*(\S+)")]
    private static partial Regex UsesLine();

    [GeneratedRegex(@"@[0-9a-f]{40}$")]
    private static partial Regex FullShaPin();

    private static bool IsLocalOrDocker(string reference) =>
        reference.StartsWith("./", StringComparison.Ordinal) || reference.StartsWith("docker://", StringComparison.Ordinal);

    [GeneratedRegex(@"^(\s*)(?:-\s+)?run:\s*(.*?)\s*$")]
    private static partial Regex RunLine();

    private static string WorkflowDirectory() => Path.Combine(RepoRoot.Find(), ".github", "workflows");

    private static string[] WorkflowFileNames() =>
        [.. Directory.GetFiles(WorkflowDirectory(), "*.y*ml").Select(p => Path.GetFileName(p)).Order(StringComparer.Ordinal)];

    public static TheoryData<string> WorkflowFiles() => [.. WorkflowFileNames()];

    private static string[] WorkflowLines(string file = "ci.yml") =>
        File.ReadAllLines(Path.Combine(WorkflowDirectory(), file));

    // The lines of every `run:` script: the inline value, or the block scalar that follows `run: |` / `run: >-`.
    private static IEnumerable<(string text, int number)> RunScriptLines(string[] lines)
    {
        for (var i = 0; i < lines.Length; i++)
        {
            var match = RunLine().Match(lines[i]);
            if (!match.Success) continue;
            var keyIndent = lines[i].Length - lines[i].TrimStart().Length + (lines[i].TrimStart().StartsWith('-') ? 2 : 0);
            var inline = match.Groups[2].Value;
            if (inline.Length > 0 && inline[0] != '|' && inline[0] != '>')
            {
                yield return (lines[i], i + 1);
                continue;
            }

            for (var j = i + 1; j < lines.Length; j++)
            {
                var indent = lines[j].Length - lines[j].TrimStart().Length;
                if (lines[j].Trim().Length > 0 && indent <= keyIndent) break;
                yield return (lines[j], j + 1);
            }
        }
    }

    // Every line of a run script that holds an expression, comment lines included: GitHub expands
    // ${{ }} before the shell sees the script, so a value holding a newline escapes a shell comment.
    private static List<string> InterpolatedRunLines(string file, string[] lines) =>
        [.. RunScriptLines(lines)
            .Where(x => x.text.Contains("${{", StringComparison.Ordinal))
            .Select(x => $"{file}:{x.number}: {x.text.Trim()}")];

    private static List<string> JobsWithoutTimeout(string[] lines)
    {
        var start = Array.FindIndex(lines, l => l.TrimEnd() == "jobs:");
        var jobs = new List<(string name, bool satisfied)>();
        foreach (var line in lines.Skip(start + 1))
        {
            var header = JobHeader().Match(line);
            if (header.Success) jobs.Add((header.Groups[1].Value, false));
            else if (jobs.Count > 0 && (JobTimeout().IsMatch(line) || JobLevelUses().IsMatch(line)))
                jobs[^1] = (jobs[^1].name, true);
        }

        return [.. jobs.Where(j => !j.satisfied).Select(j => j.name)];
    }

    [Fact]
    public void A_commented_line_inside_a_run_block_is_checked_for_expressions()
    {
        string[] yaml =
        [
            "    steps:",
            "      - run: |",
            "          # ${{ github.head_ref }}",
            "          echo ok",
            "      # ${{ github.head_ref }} (a YAML comment outside the script)",
            "      - run: echo \"$X\"",
            "        env:",
            "          X: ${{ github.head_ref }}",
        ];

        InterpolatedRunLines("sample.yml", yaml).Should().Equal("sample.yml:3: # ${{ github.head_ref }}");
    }

    [Fact]
    public void A_job_calling_a_reusable_workflow_needs_no_timeout_but_a_job_with_steps_does()
    {
        string[] yaml =
        [
            "jobs:",
            "  reuse:",
            "    uses: ./.github/workflows/other.yml",
            "  plain:",
            "    runs-on: ubuntu-latest",
            "    steps:",
            "      - run: echo hi",
            "  bounded:",
            "    runs-on: ubuntu-latest",
            "    timeout-minutes: 5",
        ];

        JobsWithoutTimeout(yaml).Should().Equal("plain");
    }

    [Fact]
    public void Every_workflow_file_is_covered()
    {
        WorkflowFileNames().Should().Contain(["ci.yml", "dependabot-auto-merge.yml"]);
    }

    [Theory]
    [MemberData(nameof(WorkflowFiles))]
    public void No_run_script_interpolates_an_expression(string file)
    {
        InterpolatedRunLines(file, WorkflowLines(file)).Should().BeEmpty(
            "an expression expanded inside a script is shell syntax the event data can write; pass it through env: and read \"$VAR\"");
    }

    [Theory]
    [MemberData(nameof(WorkflowFiles))]
    public void Every_job_sets_timeout_minutes(string file)
    {
        var lines = WorkflowLines(file);
        var start = Array.FindIndex(lines, l => l.TrimEnd() == "jobs:");
        start.Should().BeGreaterThanOrEqualTo(0, $"{file} has a jobs: section");

        JobsWithoutTimeout(lines).Should().BeEmpty(
            "every job needs a job-level timeout-minutes so a hung step cannot hold a runner for six hours");
    }

    [Theory]
    [MemberData(nameof(WorkflowFiles))]
    public void No_step_installs_an_unpinned_tool(string file)
    {
        var offenders = WorkflowLines(file)
            .Select((line, i) => (line, number: i + 1))
            .Where(x => !x.line.TrimStart().StartsWith('#') && UnpinnedToolInstall().IsMatch(x.line))
            .Select(x => $"{file}:{x.number}: {x.line.Trim()}")
            .ToList();

        offenders.Should().BeEmpty(
            "install .NET tools with `dotnet tool restore` from .config/dotnet-tools.json and use a pinned action or a locked dev dependency for anything else");
    }

    [Theory]
    [InlineData("struo-api:ci")]
    [InlineData("struo-admin:ci")]
    public void Docker_job_fails_on_a_fixable_high_or_critical_finding_in_each_image(string image)
    {
        var lines = WorkflowLines();
        var start = Array.FindIndex(lines, l => l.TrimEnd() == "  docker:");
        start.Should().BeGreaterThanOrEqualTo(0, "ci.yml has a docker job");
        var jobLines = lines.Skip(start + 1).TakeWhile(l => !JobHeader().IsMatch(l));

        var steps = new List<List<string>>();
        foreach (var line in jobLines)
        {
            if (line.StartsWith("      - ", StringComparison.Ordinal)) steps.Add([]);
            steps.LastOrDefault()?.Add(line.Trim());
        }

        var gate = steps.Where(s => s.Any(l => l.Contains("aquasecurity/trivy-action@") && l.Contains("uses:")))
            .Where(s => s.Any(l => l == $"image-ref: {image}"))
            .ToList();

        gate.Should().Contain(
            s => s.Contains("exit-code: '1'") && s.Contains("ignore-unfixed: true") && s.Contains("severity: HIGH,CRITICAL"),
            "a gating Trivy scan must fail the job on fixable HIGH/CRITICAL findings, ignoring ones with no upstream fix");
    }

    private static List<string> JobLines(string job)
    {
        var lines = WorkflowLines();
        var start = Array.FindIndex(lines, l => l.TrimEnd() == $"  {job}:");
        start.Should().BeGreaterThanOrEqualTo(0, $"ci.yml has a {job} job");
        return [.. lines.Skip(start + 1).TakeWhile(l => !JobHeader().IsMatch(l)).Select(l => l.Trim()).Where(l => !l.StartsWith('#'))];
    }

    [Fact]
    public void Layout_job_runs_one_engine_per_job_against_the_admin_image_alone()
    {
        // A fork that removed the layout suite may remove its job too.
        if (!Directory.Exists(Path.Combine(RepoRoot.Find(), "frontend", "e2e", "layout"))
            && !WorkflowLines().Any(l => l.TrimEnd() == "  layout:")) return;

        var job = JobLines("layout");

        job.Should().Contain("fail-fast: false", "one engine failing must not hide the result of the others");
        job.Should().Contain("browser: [chromium, firefox, webkit]");
        job.Should().Contain("timeout-minutes: 25");
        job.Should().Contain("run: pnpm exec playwright install --with-deps \"$BROWSER\"", "each job installs only its own engine");
        job.Should().Contain(l => l.Contains("docker build --tag struo-admin:layout"), "the suite runs behind nginx's headers");
        job.Should().NotContain(l => l.Contains("docker compose"), "the suite needs no API and no database");
        job.Should().Contain(l => l.Contains("--project=\"layout-$BROWSER\""));
        job.Should().Contain("name: layout-artifacts-${{ matrix.browser }}", "the reports of the engines must not overwrite each other");
    }

    [Fact]
    public void E2e_job_runs_the_core_project_in_chromium_only()
    {
        var job = JobLines("e2e");

        job.Should().Contain("- run: pnpm exec playwright install --with-deps chromium");
        job.Should().NotContain(l => l.Contains("e2e:layout"), "the layout suite has a job of its own");
    }

    [Fact]
    public void Frontend_job_type_checks_the_playwright_specs()
    {
        JobLines("frontend").Should().Contain("- run: pnpm e2e:typecheck");
    }

    [Theory]
    [MemberData(nameof(WorkflowFiles))]
    public void Every_action_is_pinned_to_a_full_commit_sha(string file)
    {
        var offenders = WorkflowLines(file)
            .Select((line, i) => (match: UsesLine().Match(line), number: i + 1))
            .Where(x => x.match.Success && !IsLocalOrDocker(x.match.Groups[1].Value) && !FullShaPin().IsMatch(x.match.Groups[1].Value))
            .Select(x => $"{file}:{x.number}: {x.match.Groups[1].Value}")
            .ToList();

        offenders.Should().BeEmpty(
            "a tag can be moved after review; Dependabot's github-actions entry updates SHA pins");
    }
}
