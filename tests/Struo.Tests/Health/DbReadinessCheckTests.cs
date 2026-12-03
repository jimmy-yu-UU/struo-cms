using System.ComponentModel.DataAnnotations;
using System.Diagnostics;
using AwesomeAssertions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Struo.Application.Configuration;
using Struo.Infrastructure.Health;
using Struo.Infrastructure.Localization;
using Struo.Infrastructure.Persistence;
using Struo.Tests.Fixtures;
using Struo.Tests.Support;
using Xunit;

namespace Struo.Tests.Health;

public class DbReadinessCheckTests
{
    [Fact]
    public async Task Reports_healthy_when_database_reachable()
    {
        using var db = TestBackend.CreateUnitDatabase();
        var client = SqlSugarClientFactory.Create(
            db.Options(),
            new TestCurrentUserAccessor(Guid.Empty));
        client.CodeFirst.InitTables<Language>();

        var check = new DbReadinessCheck(client, Options.Create(new DatabaseOptions()));
        var result = await check.CheckHealthAsync(new HealthCheckContext());

        result.Status.Should().Be(HealthStatus.Healthy);
    }

    [Fact]
    public async Task Reports_unhealthy_when_the_languages_table_cannot_be_read()
    {
        using var db = TestBackend.CreateUnitDatabase();
        var client = SqlSugarClientFactory.Create(
            db.Options(),
            new TestCurrentUserAccessor(Guid.Empty));
        client.CodeFirst.InitTables<FxArticle>();

        var check = new DbReadinessCheck(client, Options.Create(new DatabaseOptions()));
        var result = await check.CheckHealthAsync(new HealthCheckContext());

        result.Status.Should().Be(HealthStatus.Unhealthy);
        result.Exception.Should().NotBeNull("the probe reads a table, so a missing table surfaces as a query failure");
    }

    [Fact]
    public async Task Reports_unhealthy_by_its_timeout_while_the_probe_is_still_blocked()
    {
        using var release = new ManualResetEventSlim();
        Task<bool>? probeTask = null;
        var check = new DbReadinessCheck(
            null!, Options.Create(new DatabaseOptions { ReadinessTimeoutSeconds = 1 }),
            () => { release.Wait(); return true; },
            task => probeTask = task);

        try
        {
            var watch = Stopwatch.StartNew();
            var result = await check.CheckHealthAsync(new HealthCheckContext());
            watch.Stop();

            probeTask.Should().NotBeNull();
            probeTask!.IsCompleted.Should().BeFalse("the check must answer without waiting for the probe");
            result.Status.Should().Be(HealthStatus.Unhealthy);
            result.Description.Should().Be("Database did not answer within the 1-second timeout.");
            result.Exception.Should().BeNull("a timeout is not a probe failure");
            // A loose guard only: a check that waited for the probe would block until the finally below.
            watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(30));
        }
        finally
        {
            release.Set();
        }
    }

    [Fact]
    public async Task Reports_healthy_when_a_probe_answers_inside_the_timeout()
    {
        var check = new DbReadinessCheck(
            null!, Options.Create(new DatabaseOptions { ReadinessTimeoutSeconds = 1 }), () => true);

        var result = await check.CheckHealthAsync(new HealthCheckContext());

        result.Status.Should().Be(HealthStatus.Healthy);
    }

    private sealed class LateProbeFailure() : Exception("late failure");

    // Polls IsFaulted, which does not observe the exception, then drops the only test-side reference so the
    // faulted task is collectable. Kept out of line so no local keeps the task alive in the caller.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static bool WaitUntilFaultedThenDrop(ref Task<bool>? probeTask)
    {
        probeTask.Should().NotBeNull("the check must hand over the probe task");
        var task = probeTask!;
        var faulted = SpinWait.SpinUntil(() => task.IsFaulted, TimeSpan.FromSeconds(10));
        task = null!;
        probeTask = null;
        return faulted;
    }

    [Fact]
    public async Task A_probe_that_fails_after_the_timeout_raises_no_unobserved_exception()
    {
        var unobserved = new System.Collections.Concurrent.ConcurrentQueue<Exception>();
        void OnUnobserved(object? s, UnobservedTaskExceptionEventArgs e)
        {
            if (e.Exception.Flatten().InnerExceptions.OfType<LateProbeFailure>().Any())
            {
                unobserved.Enqueue(e.Exception);
            }
        }

        TaskScheduler.UnobservedTaskException += OnUnobserved;
        try
        {
            using var release = new ManualResetEventSlim();
            Task<bool>? probeTask = null;
            var check = new DbReadinessCheck(
                null!, Options.Create(new DatabaseOptions { ReadinessTimeoutSeconds = 1 }),
                () =>
                {
                    release.Wait();
                    throw new LateProbeFailure();
                },
                task => probeTask = task);

            var result = await check.CheckHealthAsync(new HealthCheckContext());
            release.Set();
            WaitUntilFaultedThenDrop(ref probeTask).Should().BeTrue("the probe task must be Faulted before the GC");
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            GC.WaitForPendingFinalizers();

            result.Status.Should().Be(HealthStatus.Unhealthy);
            unobserved.Should().BeEmpty();
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= OnUnobserved;
        }
    }

    private static DbReadinessCheck CheckWith(Func<bool> probe, int timeoutSeconds = 30) =>
        new(null!, Options.Create(new DatabaseOptions { ReadinessTimeoutSeconds = timeoutSeconds }), probe);

    [Fact]
    public async Task Concurrent_checks_share_one_in_flight_probe_and_a_later_check_starts_a_new_one()
    {
        var gate = new TaskCompletionSource();
        var started = 0;
        var check = CheckWith(() =>
        {
            Interlocked.Increment(ref started);
            gate.Task.GetAwaiter().GetResult();
            return true;
        });

        var concurrent = Enumerable.Range(0, 8).Select(_ => check.CheckHealthAsync(new HealthCheckContext())).ToArray();
        gate.SetResult();
        var results = await Task.WhenAll(concurrent);

        results.Should().OnlyContain(r => r.Status == HealthStatus.Healthy);
        started.Should().Be(1);

        (await check.CheckHealthAsync(new HealthCheckContext())).Status.Should().Be(HealthStatus.Healthy);
        started.Should().Be(2);
    }

    [Fact]
    public async Task A_failed_probe_is_not_reused_by_the_next_check()
    {
        var started = 0;
        var check = CheckWith(() =>
        {
            if (Interlocked.Increment(ref started) == 1) throw new InvalidOperationException("down");
            return true;
        });

        (await check.CheckHealthAsync(new HealthCheckContext())).Status.Should().Be(HealthStatus.Unhealthy);
        (await check.CheckHealthAsync(new HealthCheckContext())).Status.Should().Be(HealthStatus.Healthy);
        started.Should().Be(2);
    }

    [Fact]
    public async Task Cancelling_one_waiting_check_leaves_the_others_waiting_on_the_shared_probe()
    {
        var gate = new TaskCompletionSource();
        var started = 0;
        var check = CheckWith(() =>
        {
            Interlocked.Increment(ref started);
            gate.Task.GetAwaiter().GetResult();
            return true;
        });
        using var cts = new CancellationTokenSource();

        var cancelled = check.CheckHealthAsync(new HealthCheckContext(), cts.Token);
        var other = check.CheckHealthAsync(new HealthCheckContext());
        await cts.CancelAsync();
        await cancelled.Invoking(t => t).Should().ThrowAsync<OperationCanceledException>();
        other.IsCompleted.Should().BeFalse();

        gate.SetResult();
        (await other).Status.Should().Be(HealthStatus.Healthy);
        started.Should().Be(1);
    }

    [Fact]
    public async Task Each_waiting_check_applies_its_own_timeout_to_the_shared_probe()
    {
        using var release = new ManualResetEventSlim();
        var check = CheckWith(() => { release.Wait(); return true; }, timeoutSeconds: 1);

        var first = check.CheckHealthAsync(new HealthCheckContext());
        var second = check.CheckHealthAsync(new HealthCheckContext());
        var results = await Task.WhenAll(first, second);
        release.Set();

        results.Should().OnlyContain(r =>
            r.Status == HealthStatus.Unhealthy && r.Description == "Database did not answer within the 1-second timeout.");
    }

    // A monotonic clock a test moves by hand; only GetTimestamp is read by the check.
    private sealed class ManualClock : TimeProvider
    {
        private long _ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Interlocked.Read(ref _ticks);
        public void Advance(TimeSpan by) => Interlocked.Add(ref _ticks, by.Ticks);
    }

    private sealed class HangingProbeFailure() : Exception("hung probe failed late");

    [Fact]
    public async Task A_hung_probe_is_joined_inside_the_window_and_replaced_after_it_and_its_late_failure_is_observed()
    {
        var unobserved = new System.Collections.Concurrent.ConcurrentQueue<Exception>();
        void OnUnobserved(object? s, UnobservedTaskExceptionEventArgs e)
        {
            if (e.Exception.Flatten().InnerExceptions.OfType<HangingProbeFailure>().Any()) unobserved.Enqueue(e.Exception);
        }

        TaskScheduler.UnobservedTaskException += OnUnobserved;
        try
        {
            using var release = new ManualResetEventSlim();
            using var hangingStarted = new ManualResetEventSlim();
            var clock = new ManualClock();
            // Armed once: the probe body that finds it set hangs, every later one answers at once.
            var hangNext = 1;
            var tasks = new System.Collections.Concurrent.ConcurrentQueue<Task<bool>>();
            var check = new DbReadinessCheck(
                null!, Options.Create(new DatabaseOptions { ReadinessTimeoutSeconds = 30 }),
                () =>
                {
                    if (Interlocked.Exchange(ref hangNext, 0) != 1) return true;
                    hangingStarted.Set();
                    release.Wait();
                    throw new HangingProbeFailure();
                },
                tasks.Enqueue, clock);
            using var first = new CancellationTokenSource();
            using var second = new CancellationTokenSource();

            var waitingFirst = check.CheckHealthAsync(new HealthCheckContext(), first.Token);
            hangingStarted.Wait(TimeSpan.FromSeconds(10)).Should().BeTrue("the first probe body must be the one that hangs");
            clock.Advance(TimeSpan.FromSeconds(30));
            var waitingSecond = check.CheckHealthAsync(new HealthCheckContext(), second.Token);
            tasks.Should().HaveCount(1, "a caller inside the window joins the running probe");

            clock.Advance(TimeSpan.FromSeconds(30 * DbReadinessCheck.StaleProbeTimeoutMultiple));
            var recovered = await check.CheckHealthAsync(new HealthCheckContext());

            recovered.Status.Should().Be(HealthStatus.Healthy, "a caller past the window starts a fresh probe");
            tasks.Should().HaveCount(2);

            await first.CancelAsync();
            await second.CancelAsync();
            await waitingFirst.Invoking(t => t).Should().ThrowAsync<OperationCanceledException>();
            await waitingSecond.Invoking(t => t).Should().ThrowAsync<OperationCanceledException>();

            var abandoned = tasks.First();
            release.Set();
            SpinWait.SpinUntil(() => abandoned.IsFaulted, TimeSpan.FromSeconds(10)).Should().BeTrue();
            abandoned = null!;
            tasks.Clear();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            GC.WaitForPendingFinalizers();

            unobserved.Should().BeEmpty();
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= OnUnobserved;
        }
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(-1, false)]
    [InlineData(61, false)]
    [InlineData(1, true)]
    [InlineData(3, true)]
    [InlineData(60, true)]
    public void ReadinessTimeoutSeconds_is_validated(int seconds, bool valid)
    {
        var options = new DatabaseOptions { ConnectionString = "x", ReadinessTimeoutSeconds = seconds };

        Validator.TryValidateObject(options, new ValidationContext(options), null, true).Should().Be(valid);
    }

    [Fact]
    public void ReadinessTimeoutSeconds_defaults_to_three()
        => new DatabaseOptions().ReadinessTimeoutSeconds.Should().Be(3);

    [SqliteOnlyFact("unreachable database simulated by a read-only SQLite path in a missing directory")]
    public async Task Reports_unhealthy_when_database_unreachable()
    {
        var client = SqlSugarClientFactory.Create(
            new DatabaseOptions
            {
                DbType = StruoDbType.Sqlite,
                ConnectionString = "Data Source=/nonexistent-dir/struo_missing.db;Mode=ReadOnly"
            },
            new TestCurrentUserAccessor(Guid.Empty));

        var check = new DbReadinessCheck(client, Options.Create(new DatabaseOptions()));
        var result = await check.CheckHealthAsync(new HealthCheckContext());

        result.Status.Should().Be(HealthStatus.Unhealthy);
    }
}
