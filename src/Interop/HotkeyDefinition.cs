namespace TrackDeck.Interop;

public sealed record HotkeyDefinition(Keys Key, KeyModifiers Modifiers)
{
    public static HotkeyDefinition Parse(string value)
    {
        var parts = value.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            throw new InvalidOperationException("Hotkey string cannot be empty.");
        }

        var modifiers = KeyModifiers.None;
        Keys key = Keys.None;

        foreach (var part in parts)
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl":
                case "control":
                    modifiers |= KeyModifiers.Control;
                    break;
                case "alt":
                    modifiers |= KeyModifiers.Alt;
                    break;
                case "shift":
                    modifiers |= KeyModifiers.Shift;
                    break;
                case "win":
                case "windows":
                    modifiers |= KeyModifiers.Win;
                    break;
                default:
                    key = Enum.TryParse<Keys>(part, ignoreCase: true, out var parsed)
                        ? parsed
                        : throw new InvalidOperationException($"Unsupported hotkey key '{part}'.");
                    break;
            }
        }

        if (key == Keys.None)
        {
            throw new InvalidOperationException("Hotkey must include a non-modifier key.");
        }

        return new HotkeyDefinition(key, modifiers);
    }
}

[Flags]
public enum KeyModifiers
{
    None = 0,
    Alt = 1,
    Control = 2,
    Shift = 4,
    Win = 8
}
