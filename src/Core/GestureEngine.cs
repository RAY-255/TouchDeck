using TrackDeck.Configuration;
using TrackDeck.Core.Actions;

namespace TrackDeck.Core;

public sealed class GestureEngine
{
    private readonly ProfileService _profileService;
    private readonly ActionEngine _actionEngine;
    private readonly IAppLogger _logger;

    private TouchFrame? _pendingFrame;

    public event EventHandler<ZoneInteractionEventArgs>? ZoneInteraction;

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
        _logger.Event("gesture", "frame-received", new
        {
            frame.IsTouchDown,
            frame.IsTouchUp,
            frame.ContactCount,
            frame.SourceDevicePath,
            frame.TraceId,
            contacts = frame.Contacts.Select(c => new { c.ContactId, c.X, c.Y }).ToArray()
        }, level: "DEBUG");

        if (frame.ContactCount != 1 || frame.Contacts.Count == 0)
        {
            if (frame.ContactCount > 1)
            {
                _logger.Event("gesture", "frame-rejected", new
                {
                    reasonCode = "MULTI_CONTACT",
                    frame.ContactCount
                }, level: "DEBUG");
            }

            if (frame.IsTouchUp)
            {
                _pendingFrame = null;
                _logger.Event("gesture", "pending-cleared", new { reasonCode = "TOUCH_UP_WITH_INVALID_CONTACTS" }, level: "DEBUG");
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
            if (_pendingFrame is not null && behavior.TouchTriggerMode == TouchTriggerMode.Tap)
            {
                _logger.Event("gesture", "tap-rejected", new
                {
                    reasonCode = "NO_TOUCH_UP",
                    previousDownAt = _pendingFrame.Value.Timestamp
                }, level: "DEBUG");
            }

            _pendingFrame = frame;
            PublishTouchSelection(frame.Contacts[0], frame);
            _logger.Event("gesture", "pending-captured", new
            {
                frame.Timestamp,
                x = frame.Contacts[0].X,
                y = frame.Contacts[0].Y
            }, level: "DEBUG");
            return;
        }

        if (!frame.IsTouchUp && _pendingFrame is not null)
        {
            PublishTouchSelection(frame.Contacts[0], frame);
            _logger.Event("gesture", "hover-updated", new
            {
                frame.Timestamp,
                x = frame.Contacts[0].X,
                y = frame.Contacts[0].Y,
                frame.TraceId
            }, level: "DEBUG");
            return;
        }

        if (!frame.IsTouchDown && !frame.IsTouchUp)
        {
            PublishTouchSelection(frame.Contacts[0], frame);
            _logger.Event("gesture", "hover-preview", new
            {
                frame.Timestamp,
                x = frame.Contacts[0].X,
                y = frame.Contacts[0].Y,
                frame.TraceId
            }, level: "DEBUG");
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
                _logger.Event("gesture", "tap-accepted", new
                {
                    elapsedMs = elapsed,
                    delta,
                    behavior.TapMaxMs,
                    behavior.MoveTolerance
                }, level: "DEBUG");
                Trigger(start, "tap");
                PublishClickSelection(start, frame);
            }
            else
            {
                _logger.Event("gesture", "tap-rejected", new
                {
                    reasonCode = elapsed > behavior.TapMaxMs ? "TAP_TOO_SLOW" : "MOVE_OVER_TOLERANCE",
                    elapsedMs = elapsed,
                    delta,
                    behavior.TapMaxMs,
                    behavior.MoveTolerance
                }, level: "DEBUG");
            }

            _pendingFrame = null;
        }
        else if (frame.IsTouchUp)
        {
            _logger.Event("gesture", "tap-rejected", new
            {
                reasonCode = "NO_TOUCH_DOWN",
                frame.Timestamp
            }, level: "DEBUG");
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
        var grid = _profileService.Config.Grid;
        var col = Math.Clamp((int)(point.X * grid.Cols), 0, grid.Cols - 1);
        var row = Math.Clamp((int)(point.Y * grid.Rows), 0, grid.Rows - 1);
        var zoneId = row * grid.Cols + col;
        _logger.Event("gesture", "zone-resolved", new
        {
            reason,
            point.X,
            point.Y,
            row,
            col,
            zoneId,
            grid.Rows,
            grid.Cols
        });
        _actionEngine.ExecuteZone(zoneId);
    }

    private void PublishTouchSelection(TouchPointData point, TouchFrame frame)
    {
        var zoneId = ResolveZoneId(point.X, point.Y);
        ZoneInteraction?.Invoke(this, new ZoneInteractionEventArgs
        {
            ZoneId = zoneId,
            ContactId = point.ContactId,
            Stage = ZoneInteractionStage.Touch,
            X = point.X,
            Y = point.Y,
            TraceId = frame.TraceId,
            SourceDevicePath = frame.SourceDevicePath
        });
    }

    private void PublishClickSelection(TouchPointData point, TouchFrame frame)
    {
        var zoneId = ResolveZoneId(point.X, point.Y);
        ZoneInteraction?.Invoke(this, new ZoneInteractionEventArgs
        {
            ZoneId = zoneId,
            ContactId = point.ContactId,
            Stage = ZoneInteractionStage.Click,
            X = point.X,
            Y = point.Y,
            TraceId = frame.TraceId,
            SourceDevicePath = frame.SourceDevicePath
        });
    }
}
