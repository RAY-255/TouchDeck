using System.Diagnostics;
using TrackDeck.Configuration;
using TrackDeck.Interop;
using TrackDeck.UI;

namespace TrackDeck.Core.Actions;

public sealed class ActionEngine
{
    private readonly ProfileService _profileService;
    private readonly IAppLogger _logger;
    private readonly NotificationService _notifications;
    private readonly OverlayForm _overlayForm;

    public ActionEngine(
        ProfileService profileService,
        IAppLogger logger,
        NotificationService notifications,
        OverlayForm overlayForm)
    {
        _profileService = profileService;
        _logger = logger;
        _notifications = notifications;
        _overlayForm = overlayForm;
    }

    public void ExecuteZone(int zoneId)
    {
        // Visual feedback — flash the zone before executing the action.
        _overlayForm.FlashZone(zoneId);

        var zone = _profileService.GetZoneAction(zoneId);
        if (zone is null)
        {
            _logger.Event("action", "zone-skip", new
            {
                reasonCode = "NO_ZONE_ACTION",
                zoneId,
                profile = _profileService.ActiveProfile.Name
            }, level: "WARN");
            return;
        }

        _logger.Event("action", "zone-execute-attempt", new
        {
            zoneId,
            zone.ActionType,
            zone.Label,
            zone.Payload
        });

        try
        {
            Execute(zone);
            _logger.Event("action", "zone-execute-success", new
            {
                zoneId,
                zone.ActionType,
                zone.Label
            });
        }
        catch (Exception ex)
        {
            _logger.Event("action", "zone-execute-failed", new
            {
                zoneId,
                zone.ActionType,
                zone.Label,
                reasonCode = "ACTION_EXCEPTION",
                error = ex.Message
            }, level: "ERROR");
            _logger.Error($"Failed to execute zone {zoneId}.", ex);
            _notifications.ShowError("TrackDeck", $"Zone {zoneId} failed: {ex.Message}");
        }
    }

    public void Execute(ZoneActionConfig action)
    {
        switch (action.ActionType)
        {
            case ActionType.Execute:
                ExecuteProcess(action.Payload);
                break;
            case ActionType.Hotkey:
                HotkeySender.Send(action.Payload);
                break;
            case ActionType.Text:
                TextSender.Send(action.Payload);
                break;
            case ActionType.ProfileSwitch:
                if (!_profileService.TrySwitchProfile(action.Payload))
                {
                    throw new InvalidOperationException($"Unknown profile '{action.Payload}'.");
                }

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(action.ActionType), action.ActionType,
                    "Unsupported action type.");
        }

        _logger.Event("action", "action-executed", new
        {
            action.ActionType,
            action.Label,
            action.Payload
        }, level: "DEBUG");
    }

    private static void ExecuteProcess(string payload)
    {
        if (string.IsNullOrWhiteSpace(payload))
        {
            throw new InvalidOperationException("Execute payload cannot be empty.");
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = payload,
            UseShellExecute = true
        });
    }
}
