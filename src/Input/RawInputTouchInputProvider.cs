using TrackDeck.Core;

namespace TrackDeck.Input;

public sealed class RawInputTouchInputProvider : ITouchInputProvider
{
    private readonly IAppLogger _logger;
    private EventHandler<TouchFrame>? _frameReceived;

    public RawInputTouchInputProvider(IAppLogger logger)
    {
        _logger = logger;
    }

    public event EventHandler<TouchFrame>? FrameReceived
    {
        add => _frameReceived += value;
        remove => _frameReceived -= value;
    }

    public void Start()
    {
        _logger.Info("RawInputTouchInputProvider start requested. HID integration is not implemented yet.");
    }

    public void Stop()
    {
        _logger.Info("RawInputTouchInputProvider stop requested.");
    }

    public void Dispose()
    {
    }
}
