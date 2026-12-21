using System.Collections.Concurrent;
using Serilog.Core;
using Serilog.Events;

namespace IntegrationTests.Observability;

public sealed class InMemoryLogSink : ILogEventSink
{
    private readonly ConcurrentQueue<LogEvent> _events = new();

    public void Emit(LogEvent logEvent) => _events.Enqueue(logEvent);

    public IReadOnlyList<LogEvent> Snapshot() => [.. _events];

    public IReadOnlyList<LogEvent> ForRequest(string requestId) =>
        _events
            .Where(e => GetScalarString(e, "RequestId") == requestId)
            .ToList();

    public void Clear()
    {
        while (_events.TryDequeue(out _))
        {
            // 清空佇列
        }
    }

    public static string? GetScalarString(LogEvent logEvent, string propertyName)
    {
        if (!logEvent.Properties.TryGetValue(propertyName, out LogEventPropertyValue? value))
        {
            return null;
        }

        return value is ScalarValue { Value: var scalar }
            ? scalar?.ToString()
            : value.ToString();
    }
}
