using System.Collections.Concurrent;
using Serilog.Core;
using Serilog.Events;

namespace Struo.Tests.Support;

/// <summary>Serilog sink that keeps every event, for tests that read what the host logged.</summary>
public sealed class CapturingLogSink(Action<LogEvent>? onEmit = null) : ILogEventSink
{
    private readonly ConcurrentQueue<LogEvent> _events = new();

    public void Emit(LogEvent logEvent)
    {
        _events.Enqueue(logEvent);
        onEmit?.Invoke(logEvent);
    }

    public IReadOnlyList<LogEvent> Events => [.. _events];

    /// <summary>
    /// The request-log event carrying <paramref name="traceId"/>, waiting briefly because the request
    /// logger writes after the response has been handed to the client.
    /// </summary>
    public async Task<LogEvent?> WaitForRequestLogAsync(string traceId)
    {
        for (var i = 0; i < 100; i++)
        {
            var hit = Events.FirstOrDefault(e =>
                e.MessageTemplate.Text.Contains("responded", StringComparison.Ordinal)
                && e.TraceId?.ToHexString() == traceId);
            if (hit is not null) return hit;
            await Task.Delay(50);
        }
        return null;
    }

    /// <summary>
    /// The request summary of a request to <paramref name="path"/>, for a request that carries no trace id to
    /// look it up by; null when none is written in time.
    /// </summary>
    public async Task<LogEvent?> WaitForRequestLogOnPathAsync(string path)
    {
        var quoted = $"\"{path}\"";
        for (var i = 0; i < 100; i++)
        {
            var hit = Events.FirstOrDefault(e =>
                e.MessageTemplate.Text.Contains("responded", StringComparison.Ordinal)
                && e.Properties.TryGetValue("RequestPath", out var value) && value.ToString() == quoted);
            if (hit is not null) return hit;
            await Task.Delay(50);
        }
        return null;
    }
}
