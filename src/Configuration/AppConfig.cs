namespace TrackDeck.Configuration;

public sealed class AppConfig
{
    public DeviceConfig Device { get; set; } = new();

    public GridConfig Grid { get; set; } = new();

    public BehaviorConfig Behavior { get; set; } = new();

    public List<ProfileConfig> Profiles { get; set; } = [];
}

public sealed class DeviceConfig
{
    public int? VendorId { get; set; }

    public int? ProductId { get; set; }

    public string? SelectedDevicePath { get; set; }
}

public sealed class GridConfig
{
    public int Rows { get; set; } = 4;

    public int Cols { get; set; } = 4;
}

public sealed class BehaviorConfig
{
    public int TapMaxMs { get; set; } = 180;

    public double MoveTolerance { get; set; } = 0.04;

    public string ModeToggleHotkey { get; set; } = "Ctrl+Alt+Space";

    public CursorLockMode CursorLockMode { get; set; } = CursorLockMode.Lock;

    public bool OverlayEnabled { get; set; } = true;

    public TouchTriggerMode TouchTriggerMode { get; set; } = TouchTriggerMode.Tap;

    public bool DebugEnabled { get; set; } = true;

    public bool LogRawInput { get; set; } = true;

    public InputProviderMode InputProviderMode { get; set; } = InputProviderMode.Raw;

    public string? LogFilePath { get; set; }

    public CursorIsolationMode CursorIsolationMode { get; set; } = CursorIsolationMode.SelectedDeviceOnly;

    public bool PersistentDeckForSelectedDevice { get; set; } = true;

    public HighlightConfig Highlight { get; set; } = new();
}

public sealed class HighlightConfig
{
    public string TouchColor { get; set; } = "#FF4D4D";

    public string ClickColor { get; set; } = "#3B82F6";

    public int TouchMs { get; set; } = 250;

    public int ClickMs { get; set; } = 400;

    public bool ShowFingerId { get; set; } = true;
}

public sealed class ProfileConfig
{
    public string Name { get; set; } = string.Empty;

    public List<ZoneActionConfig> Zones { get; set; } = [];
}

public sealed class ZoneActionConfig
{
    public int ZoneId { get; set; }

    public string Label { get; set; } = string.Empty;

    public ActionType ActionType { get; set; }

    public string Payload { get; set; } = string.Empty;
}

public enum CursorLockMode
{
    Off,
    Lock,
    Aggressive
}

public enum TouchTriggerMode
{
    TouchDown,
    Tap
}

public enum ActionType
{
    Execute,
    Hotkey,
    Text,
    ProfileSwitch
}

public enum InputProviderMode
{
    Raw,
    Simulated,
    Auto
}

public enum CursorIsolationMode
{
    SelectedDeviceOnly,
    Aggressive
}
