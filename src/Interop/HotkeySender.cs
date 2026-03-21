using System.Runtime.InteropServices;

namespace TrackDeck.Interop;

public static class HotkeySender
{
    public static void Send(string hotkeyText)
    {
        var definition = HotkeyDefinition.Parse(hotkeyText);
        var modifiers = ExpandModifiers(definition.Modifiers).ToArray();

        foreach (var modifier in modifiers)
        {
            SendKey(modifier, keyUp: false);
        }

        SendKey(definition.Key, keyUp: false);
        SendKey(definition.Key, keyUp: true);

        foreach (var modifier in modifiers.Reverse())
        {
            SendKey(modifier, keyUp: true);
        }
    }

    private static IEnumerable<Keys> ExpandModifiers(KeyModifiers modifiers)
    {
        if (modifiers.HasFlag(KeyModifiers.Control))
        {
            yield return Keys.ControlKey;
        }

        if (modifiers.HasFlag(KeyModifiers.Shift))
        {
            yield return Keys.ShiftKey;
        }

        if (modifiers.HasFlag(KeyModifiers.Alt))
        {
            yield return Keys.Menu;
        }

        if (modifiers.HasFlag(KeyModifiers.Win))
        {
            yield return Keys.LWin;
        }
    }

    private static void SendKey(Keys key, bool keyUp)
    {
        var input = new INPUT
        {
            type = 1,
            U = new InputUnion
            {
                ki = new KEYBDINPUT
                {
                    wVk = (ushort)key,
                    dwFlags = keyUp ? 0x0002u : 0
                }
            }
        };

        SendInput(1, [input], Marshal.SizeOf<INPUT>());
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion U;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)]
        public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }
}
