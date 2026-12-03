using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using SqlSugar;
using Struo.Application.Configuration;
using Struo.Infrastructure.Localization;

namespace Struo.Infrastructure.Health;

/// <summary>
/// Reports the database as ready when one typed read of the <c>struo_languages</c> table answers within
/// <see cref="DatabaseOptions.ReadinessTimeoutSeconds"/>. The read is a real round trip, so a pooled
/// connection whose server is gone fails it. The probe is synchronous, so it runs on a pool thread and is
/// raced against the timeout; the command timeout is the same value. Concurrent checks share one running
/// probe, each applying its own timeout and cancellation, until the probe is older than
/// <see cref="StaleProbeTimeoutMultiple"/> timeouts and the next check starts a fresh one. A probe that outlives the timeout finishes in
/// the background and its result is discarded. One instance serves every check, so it is registered as a
/// singleton.
/// </summary>
public sealed class DbReadinessCheck : IHealthCheck
{
    private readonly ISqlSugarClient _db;
    private readonly Func<bool>? _probe;
    private readonly int _timeoutSeconds;
    private readonly Action<Task<bool>>? _onProbeStarted;
    /// <summary>A probe still running after this many readiness timeouts is abandoned: the next check starts
    /// its own instead of joining it.</summary>
    internal const int StaleProbeTimeoutMultiple = 4;

    private readonly TimeProvider _clock;
    private readonly object _gate = new();
    private Task<bool>? _inFlight;
    private long _inFlightStartedAt;

    public DbReadinessCheck(ISqlSugarClient db, IOptions<DatabaseOptions> options)
        : this(db, options, null)
    {
    }

    // onProbeStarted receives the probe task after its fault observer is attached, so a test can watch it.
    internal DbReadinessCheck(
        ISqlSugarClient db, IOptions<DatabaseOptions> options, Func<bool>? probe,
        Action<Task<bool>>? onProbeStarted = null, TimeProvider? clock = null)
    {
        _clock = clock ?? TimeProvider.System;
        _onProbeStarted = onProbeStarted;
        _timeoutSeconds = options.Value.ReadinessTimeoutSeconds;
        _db = db;
        _probe = probe;
    }

    // The copy is made here, not inside the pool-thread lambda: that lambda has no async frame, so
    // SqlSugarScope would park its client on the pool thread for the life of the process. A private
    // copy keeps the singleton out of it; the probe disposes it when it finishes, however late.
    private Func<bool> CreateDatabaseProbe()
    {
        var copy = _db.CopyNew();
        var commandTimeoutSeconds = _timeoutSeconds;
        return () =>
        {
            using (copy)
            {
                copy.Ado.CommandTimeOut = commandTimeoutSeconds;
                _ = copy.Queryable<Language>().Take(1).ToList();
                return true;
            }
        };
    }

    // Callers that arrive while a probe is running wait on that probe instead of starting their own, so a
    // database that hangs costs one pool thread, not one per request. A completed probe, faulted or not,
    // is never handed to a later caller, and a probe older than StaleProbeTimeoutMultiple readiness
    // timeouts is abandoned (its fault observer stays attached) while the next caller starts a fresh
    // one, so a probe stuck in a driver cannot hold readiness down after the database recovers.
    private Task<bool> StartOrJoinProbe()
    {
        lock (_gate)
        {
            if (_inFlight is { IsCompleted: false } && !IsStale(_inFlightStartedAt)) return _inFlight;

            var probeTask = Task.Run(_probe ?? CreateDatabaseProbe(), CancellationToken.None);
            // Reading Exception marks a late failure of an abandoned probe as observed.
            _ = probeTask.ContinueWith(
                static t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            _onProbeStarted?.Invoke(probeTask);
            _inFlight = probeTask;
            _inFlightStartedAt = _clock.GetTimestamp();
            return probeTask;
        }
    }

    private bool IsStale(long startedAt) =>
        _clock.GetElapsedTime(startedAt) >= TimeSpan.FromSeconds((double)_timeoutSeconds * StaleProbeTimeoutMultiple);

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            var probeTask = StartOrJoinProbe();

            using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var delayTask = Task.Delay(TimeSpan.FromSeconds(_timeoutSeconds), delayCts.Token);
            var first = await Task.WhenAny(probeTask, delayTask);
            if (first == probeTask)
            {
                await delayCts.CancelAsync();
                // The database probe returns true or throws; a false result comes only from a test probe.
                return await probeTask
                    ? HealthCheckResult.Healthy()
                    : HealthCheckResult.Unhealthy("Database connection is not valid.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            return HealthCheckResult.Unhealthy(
                $"Database did not answer within the {_timeoutSeconds}-second timeout.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy("Database is unreachable.", ex);
        }
    }
}
