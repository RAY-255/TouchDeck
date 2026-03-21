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
            if (DeckModeEnabled)
            {
                _gestureEngine.ProcessFrame(frame);
            }
            else
            {
                _logger.Event("mode", "frame-skipped", new
                {
                    reasonCode = "DECK_MODE_OFF",
                    frame.ContactCount,
                    frame.IsTouchDown,
                    frame.IsTouchUp
                }, level: "DEBUG");
            }
        };

        _profileService.ProfileChanged += (_, _) =>
        {
            if (_config.Behavior.OverlayEnabled)
            {
                _overlayForm.UpdateLayout(_config.Grid.Rows, _config.Grid.Cols, _profileService.ActiveProfile);
            }
        };
    }

    public event EventHandler? DeckModeChanged;

    public bool DeckModeEnabled { get; private set; }

    public void ApplyConfig(AppConfig config)
    {
        _config = config;
        _inputProvider.ApplyConfig(config);
        _overlayForm.UpdateLayout(_config.Grid.Rows, _config.Grid.Cols, _profileService.ActiveProfile);
        _logger.Event("mode", "config-applied", new
        {
            _config.Behavior.CursorLockMode,
            _config.Behavior.InputProviderMode,
            _config.Behavior.OverlayEnabled
        });

        if (DeckModeEnabled)
        {
            _cursorLockService.Apply(_config.Behavior.CursorLockMode);
        }
    }

    public void ToggleDeckMode()
    {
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
        if (DeckModeEnabled)
        {
            return;
        }

        DeckModeEnabled = true;
        _gestureEngine.Reset();
        _cursorLockService.Apply(_config.Behavior.CursorLockMode);
        _inputProvider.Start();

        if (_config.Behavior.OverlayEnabled)
        {
            _overlayForm.ShowOverlay();
        }

        _logger.Event("mode", "deck-enabled", new
        {
            _config.Behavior.CursorLockMode,
            provider = _inputProvider.ProviderName,
            profile = _profileService.ActiveProfile.Name
        });
        _notifications.ShowInfo("TrackDeck", $"Deck mode enabled ({_profileService.ActiveProfile.Name}).");
        DeckModeChanged?.Invoke(this, EventArgs.Empty);
    }

    public void DisableDeckMode()
    {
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
}
