using TrackDeck.Configuration;
using TrackDeck.Core.Actions;

namespace TrackDeck.Core;

public sealed class GestureEngine
{
    private readonly ProfileService _profileService;
    private readonly ActionEngine _actionEngine;
    private readonly IAppLogger _logger;

    // Single-finger tap state
    private TouchFrame? _pendingFrame;

    // Multi-finger swipe state
    private bool _inSwipe;
    private TouchPointData _swipeStart;
    private TouchPointData _swipeLast;
    private DateTimeOffset _swipeStartTime;

    public GestureEngine(ProfileService profileService, ActionEngine actionEngine, IAppLogger logger)
    {
        _profileService = profileService;
        _actionEngine = actionEngine;
        _logger = logger;
    }

    public void Reset()
    {
        _pendingFrame = null;
        _inSwipe = false;
    }

    public void ProcessFrame(TouchFrame frame)
    {
        var behavior = _profileService.Config.Behavior;

        _logger.Event("gesture", "frame-received", new
        {
            frame.IsTouchDown,
            frame.IsTouchUp,
            frame.ContactCount,
            contacts = frame.Contacts.Select(c => new { c.ContactId, c.X, c.Y }).ToArray()
        }, level: "DEBUG");

        // ── Multi-finger swipe path ────────────────────────────────────────────
        if (frame.ContactCount >= 2 || (_inSwipe && frame.IsTouchUp))
        {
            HandleSwipeFrame(frame, behavior);
            return;
        }

        // Transition out of swipe without a lift (dropped to 1 finger)
        if (_inSwipe)
        {
            _inSwipe = false;
            _pendingFrame = null;
            _logger.Event("gesture", "swipe-cancelled", new
            {
                reasonCode = "DROPPED_TO_SINGLE"
            }, level: "DEBUG");
            return;
        }

        // ── Single-finger tap path ─────────────────────────────────────────────
        HandleTapFrame(frame, behavior);
    }

    // ──────────────────────────────────────────────────────────────────────────
    // Swipe detection
    // ──────────────────────────────────────────────────────────────────────────

    private void HandleSwipeFrame(TouchFrame frame, BehaviorConfig behavior)
    {
        if (!_inSwipe && !frame.IsTouchUp)
        {
            // Start of multi-finger gesture
            _inSwipe = true;
            _pendingFrame = null; // cancel any pending tap
            _swipeStart = frame.Contacts.Count > 0 ? frame.Contacts[0] : default;
            _swipeLast = _swipeStart;
            _swipeStartTime = frame.Timestamp;

            _logger.Event("gesture", "swipe-started", new
            {
                frame.ContactCount,
                _swipeStart.X,
                _swipeStart.Y
            }, level: "DEBUG");
            return;
        }

        if (frame.IsTouchUp)
        {
            if (_inSwipe && behavior.SwipeToSwitchProfile)
            {
                var dx = _swipeLast.X - _swipeStart.X;
                var dy = _swipeLast.Y - _swipeStart.Y;
                var elapsed = (frame.Timestamp - _swipeStartTime).TotalMilliseconds;

                var isHorizontal = Math.Abs(dx) >= behavior.SwipeMinDistance
                                   && Math.Abs(dy) < Math.Abs(dx) * 0.75;
                var inTime = elapsed <= behavior.SwipeMaxMs;

                if (isHorizontal && inTime)
                {
                    var direction = dx > 0 ? 1 : -1;
                    _logger.Event("gesture", "swipe-accepted", new
                    {
                        dx,
                        dy,
                        elapsedMs = elapsed,
                        direction = dx > 0 ? "right→next" : "left→prev"
                    });
                    _profileService.CycleProfile(direction);
                }
                else
                {
                    _logger.Event("gesture", "swipe-rejected", new
                    {
                        reasonCode = !isHorizontal ? "NOT_HORIZONTAL" : "TOO_SLOW",
                        dx,
                        dy,
                        elapsedMs = elapsed,
                        behavior.SwipeMinDistance,
                        behavior.SwipeMaxMs
                    }, level: "DEBUG");
                }
            }

            _inSwipe = false;
            return;
        }

        // Move frame — update last known position
        if (frame.Contacts.Count > 0)
        {
            _swipeLast = frame.Contacts[0];
        }
    }

    // ──────────────────────────────────────────────────────────────────────────
    // Tap detection
    // ──────────────────────────────────────────────────────────────────────────

    private void HandleTapFrame(TouchFrame frame, BehaviorConfig behavior)
    {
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
            _logger.Event("gesture", "pending-captured", new
            {
                frame.Timestamp,
                x = frame.Contacts[0].X,
                y = frame.Contacts[0].Y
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

    // ──────────────────────────────────────────────────────────────────────────
    // Zone resolution + action dispatch
    // ──────────────────────────────────────────────────────────────────────────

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
}
