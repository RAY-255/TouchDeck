using TrackDeck.Configuration;
using TrackDeck.Input;
using TrackDeck.Interop;
using TrackDeck.UI;

namespace TrackDeck.Core;

/// <summary>
/// Orchestrates the always-on deck: starts the input provider at launch,
/// routes touch frames through the gesture engine, and keeps the overlay in sync.
/// The trackpad never affects the system cursor — that is enforced at the Raw Input
/// registration level (RIDEV_NOLEGACY) rather than here.
/// </summary>
public sealed class ModeController
{
    private readonly ProfileService _profileService;
    private readonly GestureEngine _gestureEngine;
    private readonly OverlayForm _overlayForm;
    private readonly ITouchInputProvider _inputProvider;
    private readonly IAppLogger _logger;
    private readonly NotificationService _notifications;

    private AppConfig _config = new();
    private bool _started;

    public ModeController(
        ProfileService profileService,
        GestureEngine gestureEngine,
        OverlayForm overlayForm,
        ITouchInputProvider inputProvider,
        IAppLogger logger,
        NotificationService notifications)
    {
        _profileService = profileService;
        _gestureEngine = gestureEngine;
        _overlayForm = overlayForm;
        _inputProvider = inputProvider;
        _logger = logger;
        _notifications = notifications;

        _inputProvider.FrameReceived += (_, frame) => _gestureEngine.ProcessFrame(frame);

        _profileService.ProfileChanged += (_, _) =>
        {
            if (_config.Behavior.OverlayEnabled)
            {
                _overlayForm.UpdateLayout(_config.Grid.Rows, _config.Grid.Cols, _profileService.ActiveProfile);
            }
        };
    }

    public void ApplyConfig(AppConfig config)
    {
        _config = config;
        _inputProvider.ApplyConfig(config);
        _overlayForm.UpdateLayout(_config.Grid.Rows, _config.Grid.Cols, _profileService.ActiveProfile);

        _logger.Event("mode", "config-applied", new
        {
            _config.Behavior.InputProviderMode,
            _config.Behavior.OverlayEnabled,
            _config.Behavior.SwipeToSwitchProfile
        });

        // Re-show overlay if it should be visible and deck is already running.
        if (_started && _config.Behavior.OverlayEnabled)
        {
            _overlayForm.ShowOverlay();
        }
        else if (_started && !_config.Behavior.OverlayEnabled)
        {
            _overlayForm.HideOverlay();
        }
    }

    /// <summary>
    /// Starts the input provider and shows the overlay. Called once at app launch.
    /// </summary>
    public void Start()
    {
        if (_started)
        {
            return;
        }

        _gestureEngine.Reset();

        try
        {
            _inputProvider.Start();
        }
        catch (Exception ex)
        {
            _logger.Error("Input provider failed to start.", ex);
            _notifications.ShowError("TrackDeck", $"Trackpad not found: {ex.Message}");
            // Continue without input — overlay still shows, user sees the grid.
        }

        if (_config.Behavior.OverlayEnabled)
        {
            _overlayForm.ShowOverlay();
        }

        _started = true;
        _logger.Event("mode", "started", new
        {
            provider = _inputProvider.ProviderName,
            profile = _profileService.ActiveProfile.Name
        });
        _notifications.ShowInfo("TrackDeck", $"TrackDeck active — {_profileService.ActiveProfile.Name}");
    }

    /// <summary>
    /// Stops the input provider and hides the overlay. Called on exit.
    /// </summary>
    public void Stop()
    {
        if (!_started)
        {
            return;
        }

        _started = false;
        _gestureEngine.Reset();
        _inputProvider.Stop();
        _overlayForm.HideOverlay();
        _logger.Event("mode", "stopped", new { provider = _inputProvider.ProviderName });
    }
}
