using System.Text;

namespace TrackDeck;

public sealed class FileLogger : IAppLogger
{
    private readonly string _filePath;
    private readonly object _sync = new();

    public FileLogger(string filePath)
    {
        _filePath = filePath;
        Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
    }

    public void Info(string message) => Write("INFO", message);

    public void Warn(string message) => Write("WARN", message);

    public void Error(string message, Exception? exception = null)
    {
        var details = exception is null ? message : $"{message}{Environment.NewLine}{exception}";
        Write("ERROR", details);
    }

    private void Write(string level, string message)
    {
        var line = $"{DateTimeOffset.Now:O} [{level}] {message}{Environment.NewLine}";
        lock (_sync)
        {
            File.AppendAllText(_filePath, line, Encoding.UTF8);
        }
    }
}
