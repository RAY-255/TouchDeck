using System.Globalization;
using TrackDeck.Configuration;
using TrackDeck.Input;
using TrackDeck.Interop;
using TrackDeck.UI;

namespace TrackDeck.Core;

public sealed class ModeController
{
    private readonly ProfileService _profileService;
    private readonly GestureEngine _gestureEngine;
    private readonly CursorLockService _cursorLockService;
    private readonly OverlayForm _overlayForm;
    private readonly ITouchInputProvider _inputProvider;
    private readonly IAppLogger _logger;
    private readonly NotificationService _notifications;

    private AppConfig _config = new();

    public ModeController(
        ProfileService profileService,
        GestureEngine gestureEngine,
        CursorLockService cursorLockService,
        OverlayForm overlayForm,
        ITouchInputProvider inputProvider,
        IAppLogger logger,
        NotificationService notifications)
    {
        _profileService = profileService;
        _gestureEngine = gestureEngine;
        _cursorLockService = cursorLockService;
        _overlayForm = overlayForm;
        _inputProvider = inputProvider;
        _logger = logger;
        _notifications = notifications;

        _inputProvider.FrameReceived += (_, frame) =>
        {
            var isDeckActive = IsDeckActiveForDevice(frame.SourceDevicePath);
            _logger.Event("mode", "deck-state-for-device-resolved", new
            {
                selectedDevice = _config.Device.SelectedDevicePath,
                sourceDevice = frame.SourceDevicePath,
                globalDeck = DeckModeEnabled,
                persistent = _config.Behavior.PersistentDeckForSelectedDevice,
                isDeckActive
            }, level: "DEBUG");

            if (isDeckActive)
            {
                if (_config.Behavior.CursorIsolationMode == CursorIsolationMode.SelectedDeviceOnly)
                {
                    _cursorLockService.FreezeTransient(90);
                    _logger.Event("cursor", "isolation-state", new
                    {
                        state = "active",
                        mode = _config.Behavior.CursorIsolationMode.ToString(),
                        sourceDevice = frame.SourceDevicePath
                    }, level: "DEBUG");
                }

                _gestureEngine.ProcessFrame(frame);
            }
            else
            {
                _logger.Event("mode", "frame-skipped", new
                {
                    reasonCode = _config.Behavior.PersistentDeckForSelectedDevice ? "DEVICE_NOT_SELECTED" : "DECK_MODE_OFF",
                    frame.ContactCount,
                    frame.IsTouchDown,
                    frame.IsTouchUp,
                    sourceDevice = frame.SourceDevicePath
                }, level: "DEBUG");
            }
        };

        _profileService.ProfileChanged += (_, _) =>
        {
            if (_config.Behavior.OverlayEnabled)
            {
                _overlayForm.UpdateLayout(_config.Grid.Rows, _config.Grid.Cols, _profileService.ActiveProfile, _config.Behavior.Highlight);
            }
        };

        _gestureEngine.ZoneInteraction += (_, interaction) =>
        {
            _logger.Event("interaction", "zone-stage", new
            {
                selectedDevice = _config.Device.SelectedDevicePath,
                interaction.SourceDevicePath,
                stage = interaction.Stage.ToString().ToLowerInvariant(),
                interaction.ZoneId,
                fingerId = interaction.ContactId,
                interaction.TraceId
            }, level: "DEBUG");
            _overlayForm.ShowInteraction(interaction);
            ZoneInteraction?.Invoke(this, interaction);
        };
    }

    public event EventHandler? DeckModeChanged;
    public event EventHandler<ZoneInteractionEventArgs>? ZoneInteraction;

    public bool DeckModeEnabled { get; private set; }

    public AppConfig CurrentConfig => _config;

    public bool IsPersistentDeckForSelectedDevice => _config.Behavior.PersistentDeckForSelectedDevice;

    public bool IsOverlayVisible => _overlayForm.Visible;

    public void ApplyConfig(AppConfig config)
    {
        _config = config;
        _inputProvider.ApplyConfig(config);
        _overlayForm.UpdateLayout(_config.Grid.Rows, _config.Grid.Cols, _profileService.ActiveProfile, _config.Behavior.Highlight);
        _logger.Event("mode", "config-applied", new
        {
            _config.Behavior.CursorLockMode,
            _config.Behavior.CursorIsolationMode,
            _config.Behavior.InputProviderMode,
            _config.Behavior.OverlayEnabled,
            _config.Behavior.PersistentDeckForSelectedDevice
        });

        if (_config.Behavior.PersistentDeckForSelectedDevice)
        {
            _logger.Event("mode", "persistent-deck-enabled", new
            {
                selectedDevice = _config.Device.SelectedDevicePath,
                _config.Device.VendorId,
                _config.Device.ProductId
            });
            EnsurePersistentDeckRunning();
        }
        else if (DeckModeEnabled)
        {
            ApplyCursorIsolation();
        }

        DeckModeChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ToggleDeckMode()
    {
        if (_config.Behavior.PersistentDeckForSelectedDevice)
        {
            _logger.Event("mode", "toggle-ignored-for-selected-device", new
            {
                reasonCode = "PERSISTENT_DECK_FOR_SELECTED_DEVICE",
                selectedDevice = _config.Device.SelectedDevicePath
            });
            ToggleOverlayVisibility();
            return;
        }

        if (DeckModeEnabled)
        {
            DisableDeckMode();
        }
        else
        {
            EnableDeckMode();
        }
    }

    public void EnableDeckMode()
    {
        if (_config.Behavior.PersistentDeckForSelectedDevice)
        {
            EnsurePersistentDeckRunning();
            if (_config.Behavior.OverlayEnabled)
            {
                _overlayForm.ShowOverlay();
            }

            DeckModeChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (DeckModeEnabled)
        {
            return;
        }

        DeckModeEnabled = true;
        _gestureEngine.Reset();
        ApplyCursorIsolation();
        _inputProvider.Start();

        if (_config.Behavior.OverlayEnabled)
        {
            _overlayForm.ShowOverlay();
        }

        _logger.Event("mode", "deck-enabled", new
        {
            _config.Behavior.CursorLockMode,
            _config.Behavior.CursorIsolationMode,
            provider = _inputProvider.ProviderName,
            profile = _profileService.ActiveProfile.Name
        });
        _notifications.ShowInfo("TrackDeck", $"Deck mode enabled ({_profileService.ActiveProfile.Name}).");
        DeckModeChanged?.Invoke(this, EventArgs.Empty);
    }

    public void DisableDeckMode()
    {
        if (_config.Behavior.PersistentDeckForSelectedDevice)
        {
            _logger.Event("mode", "disable-ignored", new
            {
                reasonCode = "PERSISTENT_DECK_FOR_SELECTED_DEVICE",
                selectedDevice = _config.Device.SelectedDevicePath
            }, level: "DEBUG");
            _overlayForm.HideOverlay();
            DeckModeChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (!DeckModeEnabled)
        {
            return;
        }

        DeckModeEnabled = false;
        _gestureEngine.Reset();
        _inputProvider.Stop();
        _cursorLockService.Release();
        _overlayForm.HideOverlay();
        _logger.Event("mode", "deck-disabled", new
        {
            provider = _inputProvider.ProviderName,
            profile = _profileService.ActiveProfile.Name
        });
        _notifications.ShowInfo("TrackDeck", "Deck mode disabled.");
        DeckModeChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Shutdown()
    {
        _gestureEngine.Reset();
        if (DeckModeEnabled)
        {
            _inputProvider.Stop();
        }

        DeckModeEnabled = false;
        _cursorLockService.Release();
        _overlayForm.HideOverlay();
        _logger.Event("mode", "shutdown");
        DeckModeChanged?.Invoke(this, EventArgs.Empty);
    }

    public bool IsDeckActiveForDevice(string sourceDevicePath)
    {
        if (_config.Behavior.PersistentDeckForSelectedDevice)
        {
            return IsSelectedDevice(sourceDevicePath);
        }

        return DeckModeEnabled;
    }

    private void ApplyCursorIsolation()
    {
        if (_config.Behavior.CursorIsolationMode == CursorIsolationMode.SelectedDeviceOnly)
        {
            _cursorLockService.Release();
            _logger.Event("cursor", "isolation-state", new
            {
                state = "armed",
                mode = _config.Behavior.CursorIsolationMode.ToString()
            }, level: "DEBUG");
            return;
        }

        _cursorLockService.Apply(_config.Behavior.CursorLockMode);
        _logger.Event("cursor", "isolation-state", new
        {
            state = "active",
            mode = _config.Behavior.CursorIsolationMode.ToString(),
            _config.Behavior.CursorLockMode
        }, level: "DEBUG");
    }

    private bool IsSelectedDevice(string sourceDevicePath)
    {
        var selected = _config.Device.SelectedDevicePath;
        if (string.IsNullOrWhiteSpace(selected))
        {
            return true;
        }

        if (string.Equals(selected, sourceDevicePath, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var selectedInstance = ExtractDeviceInstanceKey(selected);
        var sourceInstance = ExtractDeviceInstanceKey(sourceDevicePath);
        if (!string.IsNullOrWhiteSpace(selectedInstance) &&
            !string.IsNullOrWhiteSpace(sourceInstance) &&
            string.Equals(selectedInstance, sourceInstance, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var selectedVid = ParseHexComponent(selected, "VID_");
        var selectedPid = ParseHexComponent(selected, "PID_");
        var sourceVid = ParseHexComponent(sourceDevicePath, "VID_");
        var sourcePid = ParseHexComponent(sourceDevicePath, "PID_");
        if (selectedVid.HasValue && selectedPid.HasValue && sourceVid.HasValue && sourcePid.HasValue)
        {
            return selectedVid.Value == sourceVid.Value && selectedPid.Value == sourcePid.Value;
        }

        return false;
    }

    private static string? ExtractDeviceInstanceKey(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var normalized = path.Trim();
        var guidStart = normalized.IndexOf("#{", StringComparison.OrdinalIgnoreCase);
        if (guidStart >= 0)
        {
            normalized = normalized.Substring(0, guidStart);
        }

        var hashIndex = normalized.LastIndexOf('#');
        if (hashIndex > 0)
        {
            normalized = normalized.Substring(0, hashIndex);
        }

        return System.Text.RegularExpressions.Regex.Replace(
            normalized,
            @"&Col[0-9A-F]{2}",
            string.Empty,
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }

    private static int? ParseHexComponent(string text, string marker)
    {
        var index = text.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (index < 0 || text.Length < index + marker.Length + 4)
        {
            return null;
        }

        var hex = text.Substring(index + marker.Length, 4);
        if (!int.TryParse(hex, NumberStyles.HexNumber, null, out var value))
        {
            return null;
        }

        return value;
    }

    private void EnsurePersistentDeckRunning()
    {
        if (!DeckModeEnabled)
        {
            DeckModeEnabled = true;
            _gestureEngine.Reset();
            _inputProvider.Start();
            ApplyCursorIsolation();
            _logger.Event("mode", "deck-enabled", new
            {
                reason = "persistent-selected-device",
                provider = _inputProvider.ProviderName,
                profile = _profileService.ActiveProfile.Name,
                selectedDevice = _config.Device.SelectedDevicePath
            });
            _notifications.ShowInfo("TrackDeck", $"Selected trackpad is always in Deck mode ({_profileService.ActiveProfile.Name}).");
        }
        else
        {
            ApplyCursorIsolation();
        }

        if (_config.Behavior.OverlayEnabled)
        {
            _overlayForm.ShowOverlay();
        }
    }

    private void ToggleOverlayVisibility()
    {
        if (!_config.Behavior.OverlayEnabled)
        {
            return;
        }

        if (_overlayForm.Visible)
        {
            _overlayForm.HideOverlay();
            _logger.Event("mode", "overlay-toggled", new { visible = false }, level: "DEBUG");
        }
        else
        {
            _overlayForm.ShowOverlay();
            _logger.Event("mode", "overlay-toggled", new { visible = true }, level: "DEBUG");
        }

        DeckModeChanged?.Invoke(this, EventArgs.Empty);
    }
}
