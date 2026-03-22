using TrackDeck.Core;
using TrackDeck.Configuration;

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

    public string ProviderName => "simulated";

    public event EventHandler<TouchFrame>? FrameReceived;

    public void ApplyConfig(AppConfig config)
    {
        _logger.Event("input.simulated", "config-applied", new
        {
            mode = config.Behavior.InputProviderMode.ToString(),
            config.Behavior.DebugEnabled
        });
    }

    public void Start()
    {
        _running = true;
        _timer.Start();
        _logger.Event("input.simulated", "started");
    }

    public void Stop()
    {
        _running = false;
        _armed = false;
        _timer.Stop();
        _logger.Event("input.simulated", "stopped");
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

        _logger.Event("input.simulated", "touch-generated", new
        {
            x,
            y
        }, level: "DEBUG");
        FrameReceived?.Invoke(this, new TouchFrame(
            now,
            IsTouchDown: true,
            IsTouchUp: false,
            ContactCount: 1,
            Contacts: [new TouchPointData(1, x, y)],
            SourceDevicePath: "simulated://keyboard-shift",
            TraceId: Guid.NewGuid().ToString("N")));

        FrameReceived?.Invoke(this, new TouchFrame(
            now.AddMilliseconds(40),
            IsTouchDown: false,
            IsTouchUp: true,
            ContactCount: 1,
            Contacts: [new TouchPointData(1, x, y)],
            SourceDevicePath: "simulated://keyboard-shift",
            TraceId: Guid.NewGuid().ToString("N")));
    }

    public void Dispose()
    {
        _timer.Dispose();
        _logger.Event("input.simulated", "disposed");
    }

    public IReadOnlyList<TouchInputDeviceInfo> GetDevices()
    {
        return [];
    }
}
