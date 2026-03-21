using System.Runtime.InteropServices;

namespace TrackDeck.Interop;

/// <summary>
/// Registers multiple global hotkeys and dispatches them to individual callbacks.
/// Each registration returns an int ID that can be used to unregister later.
/// </summary>
public sealed class GlobalHotkeyService : NativeWindow, IDisposable
{
    private const int WmHotkey = 0x0312;
    private const int BaseId = 0x4010;

    private readonly Dictionary<int, Action> _handlers = new();
    private int _nextId = BaseId;

    public GlobalHotkeyService() => CreateHandle(new CreateParams());

    /// <summary>
    /// Registers a hotkey string such as "Ctrl+Tab" and returns its registration ID.
    /// Throws <see cref="InvalidOperationException"/> if the hotkey is already taken by
    /// another application.
    /// </summary>
    public int Register(string hotkeyText, Action onPressed)
    {
        var id = _nextId++;
        var hotkey = HotkeyDefinition.Parse(hotkeyText);
        if (!RegisterHotKey(Handle, id, (uint)hotkey.Modifiers, (uint)hotkey.Key))
        {
            throw new InvalidOperationException(
                $"Failed to register hotkey '{hotkeyText}' (Win32 error {Marshal.GetLastWin32Error()}). " +
                "Another application may already own this combination.");
        }

        _handlers[id] = onPressed;
        return id;
    }

    /// <summary>
    /// Unregisters a previously registered hotkey by its ID.
    /// </summary>
    public void Unregister(int id)
    {
        if (_handlers.Remove(id))
        {
            UnregisterHotKey(Handle, id);
        }
    }

    /// <summary>
    /// Replaces an existing registration with a new hotkey string.
    /// If <paramref name="id"/> is not registered, a new entry is created.
    /// </summary>
    public int Update(int id, string hotkeyText, Action onPressed)
    {
        Unregister(id);
        return Register(hotkeyText, onPressed);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmHotkey &&
            _handlers.TryGetValue(m.WParam.ToInt32(), out var action))
        {
            action();
        }

        base.WndProc(ref m);
    }

    public void Dispose()
    {
        foreach (var id in _handlers.Keys.ToList())
        {
            UnregisterHotKey(Handle, id);
        }

        _handlers.Clear();
        DestroyHandle();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
