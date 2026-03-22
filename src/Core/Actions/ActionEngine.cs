using System.Diagnostics;
using System.Collections.Concurrent;
using TrackDeck.Configuration;
using TrackDeck.Interop;

namespace TrackDeck.Core.Actions;

public sealed class ActionEngine
{
    private readonly ProfileService _profileService;
    private readonly IAppLogger _logger;
    private readonly NotificationService _notifications;
    private readonly ConcurrentDictionary<int, string> _trackedProcesses = new();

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
            _logger.Event("action", "zone-skip", new
            {
                reasonCode = "NO_ZONE_ACTION",
                actionResult = "skipped",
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
                actionResult = "success",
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
                actionResult = "failed",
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
                throw new ArgumentOutOfRangeException(nameof(action.ActionType), action.ActionType, "Unsupported action type.");
        }

        _logger.Event("action", "action-executed", new
        {
            action.ActionType,
            action.Label,
            action.Payload
        }, level: "DEBUG");
    }

    public int PanicTerminateTrackedProcesses()
    {
        var killed = 0;
        foreach (var tracked in _trackedProcesses.ToArray())
        {
            try
            {
                using var process = Process.GetProcessById(tracked.Key);
                if (process.HasExited)
                {
                    _trackedProcesses.TryRemove(tracked.Key, out _);
                    continue;
                }

                process.Kill(entireProcessTree: true);
                killed++;
                _logger.Event("panic", "tracked-process-killed", new
                {
                    pid = tracked.Key,
                    command = tracked.Value
                }, level: "WARN");
                _trackedProcesses.TryRemove(tracked.Key, out _);
            }
            catch (Exception ex)
            {
                _logger.Event("panic", "tracked-process-kill-failed", new
                {
                    pid = tracked.Key,
                    command = tracked.Value,
                    reasonCode = "PROCESS_KILL_FAILED",
                    error = ex.Message
                }, level: "WARN");
            }
        }

        return killed;
    }

    private void ExecuteProcess(string payload)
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

        var process = Process.Start(startInfo);
        if (process is null)
        {
            return;
        }

        _trackedProcesses[process.Id] = payload;
        process.EnableRaisingEvents = true;
        process.Exited += (_, _) => _trackedProcesses.TryRemove(process.Id, out _);
        _logger.Event("action", "process-tracked", new
        {
            pid = process.Id,
            command = payload
        }, level: "DEBUG");
    }
}
