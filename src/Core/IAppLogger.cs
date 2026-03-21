namespace TrackDeck;

public interface IAppLogger
{
    string SessionId { get; }

    bool DebugEnabled { get; }

    void SetDebugEnabled(bool enabled);

    void Debug(string message);

    void Info(string message);

    void Warn(string message);

    void Error(string message, Exception? exception = null);

    void Event(string module, string eventName, object? payload = null, string level = "INFO");
}
