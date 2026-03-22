using TrackDeck.Core;
using TrackDeck.Configuration;

namespace TrackDeck.Input;

public interface ITouchInputProvider : IDisposable
{
    string ProviderName { get; }

    event EventHandler<TouchFrame>? FrameReceived;

    void ApplyConfig(AppConfig config);

    void Start();

    void Stop();

    IReadOnlyList<TouchInputDeviceInfo> GetDevices();
}
