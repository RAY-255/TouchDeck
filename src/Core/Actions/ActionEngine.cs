using System.Diagnostics;
using TrackDeck.Configuration;
using TrackDeck.Interop;

namespace TrackDeck.Core.Actions;

public sealed class ActionEngine
{
    private readonly ProfileService _profileService;
    private readonly IAppLogger _logger;
    private readonly NotificationService _notifications;

    public ActionEngine(ProfileService profileService, IAppLogger logger, NotificationService notifications)
    {
        _profileService = profileService;
        _logger = logger;
        _notifications = notifications;
    }

    public void ExecuteZone(int zoneId)
    {
        var zone = _profileService.GetZoneAction(zoneId);
        if (zone is null)
        {
            _logger.Warn($"No action configured for zone {zoneId}.");
            return;
        }

        try
        {
            Execute(zone);
        }
        catch (Exception ex)
        {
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
                throw new ArgumentOutOfRangeException(nameof(action.ActionType), action.ActionType, "Unsupported action type.");
        }

        _logger.Info($"Executed {action.ActionType} action '{action.Label}'");
    }

    private static void ExecuteProcess(string payload)
    {
        if (string.IsNullOrWhiteSpace(payload))
        {
            throw new InvalidOperationException("Execute payload cannot be empty.");
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = payload,
            UseShellExecute = true
        };

        Process.Start(startInfo);
    }
}
