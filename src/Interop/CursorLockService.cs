using System.Runtime.InteropServices;
using TrackDeck.Configuration;

namespace TrackDeck.Interop;

public sealed class CursorLockService : IDisposable
{
    private readonly IAppLogger _logger;
    private readonly System.Windows.Forms.Timer _transientTimer;
    private LowLevelMouseHook? _mouseHook;
    private POINT _lastPoint;

    public CursorLockService(IAppLogger logger)
    {
        _logger = logger;
        _transientTimer = new System.Windows.Forms.Timer { Interval = 80 };
        _transientTimer.Tick += (_, _) =>
        {
            _transientTimer.Stop();
            ClipCursor(IntPtr.Zero);
            _logger.Event("cursor", "transient-release", level: "DEBUG");
        };
    }

    public void Apply(CursorLockMode mode)
    {
        switch (mode)
        {
            case CursorLockMode.Off:
                Release();
                break;
            case CursorLockMode.Lock:
                LockCursor();
                break;
            case CursorLockMode.Aggressive:
                LockCursor();
                _mouseHook ??= new LowLevelMouseHook(_logger);
                _mouseHook.Enable();
                break;
        }
    }

    public void Release()
    {
        _transientTimer.Stop();
        ClipCursor(IntPtr.Zero);
        _mouseHook?.Disable();
    }

    public void FreezeTransient(int milliseconds = 80)
    {
        if (milliseconds <= 0)
        {
            return;
        }

        LockCursor();
        _transientTimer.Interval = milliseconds;
        _transientTimer.Stop();
        _transientTimer.Start();
        _logger.Event("cursor", "transient-freeze", new { milliseconds }, level: "DEBUG");
    }

    private void LockCursor()
    {
        GetCursorPos(out _lastPoint);
        var rect = new RECT
        {
            Left = _lastPoint.X - 1,
            Top = _lastPoint.Y - 1,
            Right = _lastPoint.X + 1,
            Bottom = _lastPoint.Y + 1
        };

        ClipCursor(ref rect);
        _logger.Event("cursor", "locked", new
        {
            _lastPoint.X,
            _lastPoint.Y
        }, level: "DEBUG");
    }

    public void Dispose()
    {
        Release();
        _transientTimer.Dispose();
        _mouseHook?.Dispose();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool ClipCursor(ref RECT lpRect);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool ClipCursor(IntPtr lpRect);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }
}
