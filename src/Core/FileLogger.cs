using System.Text;
using System.Text.Json;

namespace TrackDeck;

public sealed class FileLogger : IAppLogger
{
    private readonly string _filePath;
    private readonly object _sync = new();
    private readonly JsonSerializerOptions _jsonOptions = new()
    {
        WriteIndented = false
    };
    private bool _debugEnabled;

    public FileLogger(string filePath, bool debugEnabled)
    {
        _filePath = filePath;
        _debugEnabled = debugEnabled;
        Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
        SessionId = Guid.NewGuid().ToString("N");
    }

    public string SessionId { get; }

    public bool DebugEnabled => _debugEnabled;

    public void SetDebugEnabled(bool enabled)
    {
        _debugEnabled = enabled;
        Event("logger", "debug-config-updated", new { enabled });
    }

    public void Debug(string message)
    {
        if (_debugEnabled)
        {
            Write("DEBUG", "app", "message", message, payload: null);
        }
    }

    public void Info(string message) => Write("INFO", "app", "message", message, payload: null);

    public void Warn(string message) => Write("WARN", "app", "message", message, payload: null);

    public void Error(string message, Exception? exception = null)
    {
        Write(
            "ERROR",
            "app",
            "message",
            message,
            exception is null ? null : new
            {
                exception.Message,
                exception.StackTrace,
                Type = exception.GetType().FullName
            });
    }

    public void Event(string module, string eventName, object? payload = null, string level = "INFO")
    {
        if (string.Equals(level, "DEBUG", StringComparison.OrdinalIgnoreCase) && !_debugEnabled)
        {
            return;
        }

        Write(level.ToUpperInvariant(), module, eventName, message: null, payload);
    }

    private void Write(string level, string module, string eventName, string? message, object? payload)
    {
        var lineObject = new
        {
            timestamp = DateTimeOffset.Now,
            level,
            module,
            @event = eventName,
            sessionId = SessionId,
            message,
            payload
        };

        var line = JsonSerializer.Serialize(lineObject, _jsonOptions) + Environment.NewLine;
        lock (_sync)
        {
            File.AppendAllText(_filePath, line, Encoding.UTF8);
        }
    }
}
