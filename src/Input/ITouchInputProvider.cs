using TrackDeck.Core;

namespace TrackDeck.Input;

public interface ITouchInputProvider : IDisposable
{
    event EventHandler<TouchFrame>? FrameReceived;

    void Start();

    void Stop();
}
