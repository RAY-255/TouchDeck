using TrackDeck.Configuration;
using TrackDeck.Core.Actions;

namespace TrackDeck.Core;

public sealed class GestureEngine
{
    private readonly ProfileService _profileService;
    private readonly ActionEngine _actionEngine;
    private readonly IAppLogger _logger;

    private TouchFrame? _pendingFrame;

    public GestureEngine(ProfileService profileService, ActionEngine actionEngine, IAppLogger logger)
    {
        _profileService = profileService;
        _actionEngine = actionEngine;
        _logger = logger;
    }

    public void Reset() => _pendingFrame = null;

    public void ProcessFrame(TouchFrame frame)
    {
        var behavior = _profileService.Config.Behavior;

        if (frame.ContactCount != 1 || frame.Contacts.Count == 0)
        {
            if (frame.ContactCount > 1)
            {
                _logger.Info($"Ignoring frame with {frame.ContactCount} contacts.");
            }

            if (frame.IsTouchUp)
            {
                _pendingFrame = null;
            }

            return;
        }

        if (behavior.TouchTriggerMode == TouchTriggerMode.TouchDown && frame.IsTouchDown)
        {
            Trigger(frame.Contacts[0], "touch-down");
            _pendingFrame = frame;
            return;
        }

        if (frame.IsTouchDown)
        {
            _pendingFrame = frame;
            return;
        }

        if (frame.IsTouchUp && _pendingFrame is { } pending)
        {
            var elapsed = (frame.Timestamp - pending.Timestamp).TotalMilliseconds;
            var start = pending.Contacts[0];
            var end = frame.Contacts[0];
            var delta = Math.Sqrt(Math.Pow(end.X - start.X, 2) + Math.Pow(end.Y - start.Y, 2));

            if (elapsed <= behavior.TapMaxMs && delta <= behavior.MoveTolerance)
            {
                Trigger(start, "tap");
            }
            else
            {
                _logger.Info($"Ignoring non-tap gesture. elapsedMs={elapsed:F0}, delta={delta:F4}");
            }

            _pendingFrame = null;
        }
    }

    public int ResolveZoneId(double x, double y)
    {
        var grid = _profileService.Config.Grid;
        var col = Math.Clamp((int)(x * grid.Cols), 0, grid.Cols - 1);
        var row = Math.Clamp((int)(y * grid.Rows), 0, grid.Rows - 1);
        return row * grid.Cols + col;
    }

    private void Trigger(TouchPointData point, string reason)
    {
        var zoneId = ResolveZoneId(point.X, point.Y);
        _logger.Info($"Triggered zone {zoneId} by {reason} at ({point.X:F3}, {point.Y:F3})");
        _actionEngine.ExecuteZone(zoneId);
    }
}
