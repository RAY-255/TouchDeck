using TrackDeck.Core;

namespace TrackDeck.Input;

public sealed class SimulatedTouchInputProvider : ITouchInputProvider
{
    private readonly System.Windows.Forms.Timer _timer;
    private readonly IAppLogger _logger;
    private bool _running;
    private bool _armed;

    public SimulatedTouchInputProvider(IAppLogger logger)
    {
        _logger = logger;
        _timer = new System.Windows.Forms.Timer { Interval = 50 };
        _timer.Tick += (_, _) => PumpSimulation();
    }

    public event EventHandler<TouchFrame>? FrameReceived;

    public void Start()
    {
        _running = true;
        _timer.Start();
    }

    public void Stop()
    {
        _running = false;
        _armed = false;
        _timer.Stop();
    }

    private void PumpSimulation()
    {
        if (!_running)
        {
            return;
        }

        var shiftPressed = (Control.ModifierKeys & Keys.Shift) == Keys.Shift;
        if (!shiftPressed)
        {
            _armed = false;
            return;
        }

        if (_armed)
        {
            return;
        }

        _armed = true;
        var position = Cursor.Position;
        var bounds = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
        var x = Math.Clamp((double)(position.X - bounds.Left) / bounds.Width, 0, 1);
        var y = Math.Clamp((double)(position.Y - bounds.Top) / bounds.Height, 0, 1);
        var now = DateTimeOffset.Now;

        _logger.Info($"Simulated touch at ({x:F3}, {y:F3})");
        FrameReceived?.Invoke(this, new TouchFrame(
            now,
            IsTouchDown: true,
            IsTouchUp: false,
            ContactCount: 1,
            Contacts: [new TouchPointData(1, x, y)]));

        FrameReceived?.Invoke(this, new TouchFrame(
            now.AddMilliseconds(40),
            IsTouchDown: false,
            IsTouchUp: true,
            ContactCount: 1,
            Contacts: [new TouchPointData(1, x, y)]));
    }

    public void Dispose()
    {
        _timer.Dispose();
    }
}
