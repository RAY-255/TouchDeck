using System.Drawing.Drawing2D;
using TrackDeck.Configuration;
using TrackDeck.Core;

namespace TrackDeck.UI;

public sealed class DeckGridControl : Control
{
    private readonly Dictionary<int, HighlightState> _highlights = [];
    private readonly System.Windows.Forms.Timer _timer;
    private readonly object _sync = new();

    private int _rows = 4;
    private int _cols = 4;
    private IReadOnlyDictionary<int, string> _labels = new Dictionary<int, string>();
    private HighlightConfig _highlightConfig = new();

    public DeckGridControl()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        _timer = new System.Windows.Forms.Timer { Interval = 33 };
        _timer.Tick += (_, _) =>
        {
            var now = DateTimeOffset.Now;
            var changed = false;
            lock (_sync)
            {
                var expired = _highlights
                    .Where(item => item.Value.Until <= now)
                    .Select(item => item.Key)
                    .ToArray();
                foreach (var key in expired)
                {
                    _highlights.Remove(key);
                    changed = true;
                }
            }

            if (changed)
            {
                Invalidate();
            }
        };
        _timer.Start();
    }

    public void UpdateLayout(int rows, int cols, ProfileConfig profile, HighlightConfig highlightConfig)
    {
        _rows = Math.Max(1, rows);
        _cols = Math.Max(1, cols);
        _labels = profile.Zones.ToDictionary(zone => zone.ZoneId, zone => zone.Label);
        _highlightConfig = highlightConfig;
        Invalidate();
    }

    public void ShowInteraction(ZoneInteractionEventArgs interaction)
    {
        var colorText = interaction.Stage == ZoneInteractionStage.Touch
            ? _highlightConfig.TouchColor
            : _highlightConfig.ClickColor;
        var color = ParseColor(colorText, interaction.Stage == ZoneInteractionStage.Touch
            ? Color.Red
            : Color.DodgerBlue);
        var durationMs = interaction.Stage == ZoneInteractionStage.Touch
            ? _highlightConfig.TouchMs
            : _highlightConfig.ClickMs;

        lock (_sync)
        {
            _highlights[interaction.ZoneId] = new HighlightState
            {
                Color = color,
                FingerId = interaction.ContactId,
                Until = DateTimeOffset.Now.AddMilliseconds(Math.Max(50, durationMs))
            };
        }

        Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
        }

        base.Dispose(disposing);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.FromArgb(12, 15, 26));

        using var gridPen = new Pen(Color.FromArgb(180, 45, 180, 140), 1.6f);
        using var defaultFill = new SolidBrush(Color.FromArgb(35, 0, 180, 140));
        using var textBrush = new SolidBrush(Color.White);
        using var smallTextBrush = new SolidBrush(Color.FromArgb(220, 230, 240));
        using var font = new Font("Segoe UI", 11, FontStyle.Bold);
        using var smallFont = new Font("Segoe UI", 8, FontStyle.Regular);

        var cellWidth = Width / (float)_cols;
        var cellHeight = Height / (float)_rows;
        var now = DateTimeOffset.Now;

        for (var row = 0; row < _rows; row++)
        {
            for (var col = 0; col < _cols; col++)
            {
                var zoneId = row * _cols + col;
                var rect = new RectangleF(col * cellWidth, row * cellHeight, cellWidth, cellHeight);
                Brush fillBrush = defaultFill;
                HighlightState? highlight = null;
                lock (_sync)
                {
                    if (_highlights.TryGetValue(zoneId, out var state) && state.Until > now)
                    {
                        highlight = state;
                    }
                }

                if (highlight is not null)
                {
                    fillBrush = new SolidBrush(Color.FromArgb(110, highlight.Color));
                }

                g.FillRectangle(fillBrush, rect);
                if (!ReferenceEquals(fillBrush, defaultFill))
                {
                    fillBrush.Dispose();
                }

                g.DrawRectangle(gridPen, rect.X, rect.Y, rect.Width, rect.Height);
                var label = _labels.TryGetValue(zoneId, out var zoneLabel)
                    ? $"{zoneId}: {zoneLabel}"
                    : zoneId.ToString();
                g.DrawString(label, font, textBrush, rect.X + 8, rect.Y + 8);

                if (highlight is not null && _highlightConfig.ShowFingerId)
                {
                    g.DrawString($"finger {highlight.FingerId}", smallFont, smallTextBrush, rect.X + 8, rect.Y + 28);
                }
            }
        }
    }

    private static Color ParseColor(string value, Color fallback)
    {
        try
        {
            return ColorTranslator.FromHtml(value);
        }
        catch
        {
            return fallback;
        }
    }

    private sealed class HighlightState
    {
        public required Color Color { get; init; }

        public required int FingerId { get; init; }

        public required DateTimeOffset Until { get; init; }
    }
}
