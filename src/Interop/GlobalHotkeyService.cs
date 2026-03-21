using System.Runtime.InteropServices;

namespace TrackDeck.Interop;

public sealed class GlobalHotkeyService : NativeWindow, IDisposable
{
    private const int WmHotkey = 0x0312;
    private const int HotkeyId = 0x4010;

    public event EventHandler? HotkeyPressed;

    public GlobalHotkeyService()
    {
        CreateHandle(new CreateParams());
    }

    public void Register(string hotkeyText)
    {
        UnregisterHotKey(Handle, HotkeyId);

        var hotkey = HotkeyDefinition.Parse(hotkeyText);
        if (!RegisterHotKey(Handle, HotkeyId, (uint)hotkey.Modifiers, (uint)hotkey.Key))
        {
            throw new InvalidOperationException($"Failed to register hotkey '{hotkeyText}'.");
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmHotkey && m.WParam == (IntPtr)HotkeyId)
        {
            HotkeyPressed?.Invoke(this, EventArgs.Empty);
        }

        base.WndProc(ref m);
    }

    public void Dispose()
    {
        UnregisterHotKey(Handle, HotkeyId);
        DestroyHandle();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
