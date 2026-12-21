using Microsoft.Extensions.Logging;

namespace Crawler.Tests;

/// <summary>Records every log line with the scopes that were open when it was written.</summary>
public sealed class LogCapture : ILoggerProvider, ISupportExternalScope
{
    public record Entry(string Category, LogLevel Level, string Message, IReadOnlyList<KeyValuePair<string, object?>> Scope);

    private readonly object _lock = new();
    private readonly List<Entry> _entries = [];
    private IExternalScopeProvider _scopes = new LoggerExternalScopeProvider();

    public IReadOnlyList<Entry> Entries
    {
        get
        {
            lock (_lock)
            {
                return [.. _entries];
            }
        }
    }

    /// <summary>The first line that starts with this event name, for example "JobCreated".</summary>
    public Entry? Find(string eventName) => Entries.FirstOrDefault(entry => entry.Message.StartsWith(eventName));

    public void SetScopeProvider(IExternalScopeProvider scopeProvider) => _scopes = scopeProvider;

    public ILogger CreateLogger(string categoryName) => new CaptureLogger(this, categoryName);

    public void Dispose()
    {
    }

    private sealed class CaptureLogger(LogCapture owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => owner._scopes.Push(state);

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var scope = new List<KeyValuePair<string, object?>>();
            owner._scopes.ForEachScope((item, list) =>
            {
                if (item is IEnumerable<KeyValuePair<string, object?>> pairs)
                {
                    list.AddRange(pairs);
                }
            }, scope);
            lock (owner._lock)
            {
                owner._entries.Add(new Entry(category, logLevel, formatter(state, exception), scope));
            }
        }
    }
}
