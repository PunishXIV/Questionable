namespace Questionable.Utils;

internal sealed class RecentLog(Func<string, string>? category = null) : ILoggerProvider
{
    private const int Capacity = 40;
    private const int LineCapacity = 5000;

    private readonly List<Entry> _entries = [];
    private readonly Queue<string> _lines = new();

    public ILogger CreateLogger(string categoryName) => new Logger(this, category?.Invoke(categoryName) ?? categoryName);

    public void Dispose()
    {
    }

    internal IReadOnlyList<Entry> GetEntries()
    {
        lock (_entries)
            return [.. _entries];
    }

    // dalamud.log stops growing at 100 MB.
    internal IReadOnlyList<string> GetLines()
    {
        lock (_lines)
            return [.. _lines];
    }

    internal void Add(LogLevel level, string message, DateTime time)
    {
        lock (_entries)
        {
            int count = 1;
            int same = _entries.FindIndex(x => x.Level == level && string.Equals(x.Message, message, StringComparison.Ordinal));
            if (same >= 0)
            {
                count += _entries[same].Count;
                _entries.RemoveAt(same);
            }

            if (_entries.Count == Capacity)
            {
                LogLevel lowest = _entries.Min(x => x.Level);
                _entries.RemoveAt(_entries.FindIndex(x => x.Level == lowest));
            }

            _entries.Add(new(time, level, message, count));
        }
    }

    private void AddLine(string line)
    {
        lock (_lines)
        {
            if (_lines.Count == LineCapacity)
                _lines.Dequeue();
            _lines.Enqueue(line);
        }
    }

    internal readonly record struct Entry(DateTime Time, LogLevel Level, string Message, int Count = 1);

    private sealed class Logger(RecentLog log, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel is >= LogLevel.Debug and < LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
                return;

            string message = formatter(state, exception);
            log.AddLine(string.Create(CultureInfo.InvariantCulture,
                $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz} [{Short(logLevel)}] [Questionable] {category}: {message}{(exception != null ? "\n" + exception : "")}"));

            if (logLevel < LogLevel.Information)
                return;

            if (exception != null)
                message += $" | {exception.GetType().Name}: {exception.Message}";
            log.Add(logLevel, message, DateTime.UtcNow);
        }

        private static string Short(LogLevel level) => level switch
        {
            LogLevel.Debug => "DBG",
            LogLevel.Information => "INF",
            LogLevel.Warning => "WRN",
            LogLevel.Error => "ERR",
            _ => "FTL",
        };
    }
}
