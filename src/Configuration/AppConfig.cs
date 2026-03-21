namespace TrackDeck.Configuration;

public sealed class AppConfig
{
    public DeviceConfig Device { get; init; } = new();

    public GridConfig Grid { get; init; } = new();

    public BehaviorConfig Behavior { get; init; } = new();

    public List<ProfileConfig> Profiles { get; init; } = [];
}

public sealed class DeviceConfig
{
    public int? VendorId { get; init; }

    public int? ProductId { get; init; }
}

public sealed class GridConfig
{
    public int Rows { get; init; } = 4;

    public int Cols { get; init; } = 4;
}

public sealed class BehaviorConfig
{
    public int TapMaxMs { get; init; } = 180;

    public double MoveTolerance { get; init; } = 0.04;

    /// <summary>Global hotkey to cycle to the next profile. Set null to disable.</summary>
    public string? ProfileCycleHotkey { get; init; } = "Ctrl+Tab";

    public bool OverlayEnabled { get; init; } = true;

    public TouchTriggerMode TouchTriggerMode { get; init; } = TouchTriggerMode.Tap;

    /// <summary>Enable 2-finger horizontal swipe to cycle profiles.</summary>
    public bool SwipeToSwitchProfile { get; init; } = true;

    /// <summary>Minimum normalised X-axis travel (0..1) for a swipe to be recognised.</summary>
    public double SwipeMinDistance { get; init; } = 0.25;

    /// <summary>Maximum duration in ms for a swipe gesture.</summary>
    public int SwipeMaxMs { get; init; } = 700;

    public bool DebugEnabled { get; init; } = true;

    public bool LogRawInput { get; init; } = true;

    public InputProviderMode InputProviderMode { get; init; } = InputProviderMode.Raw;

    public string? LogFilePath { get; init; }
}

public sealed class ProfileConfig
{
    public string Name { get; init; } = string.Empty;

    public List<ZoneActionConfig> Zones { get; init; } = [];
}

public sealed class ZoneActionConfig
{
    public int ZoneId { get; init; }

    public string Label { get; init; } = string.Empty;

    public ActionType ActionType { get; init; }

    public string Payload { get; init; } = string.Empty;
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
