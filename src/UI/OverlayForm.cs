using System.Drawing.Drawing2D;
using TrackDeck.Configuration;

namespace TrackDeck.UI;

public sealed class OverlayForm : Form
{
    private int _rows = 4;
    private int _cols = 4;
    private IReadOnlyDictionary<int, string> _labels = new Dictionary<int, string>();

    public OverlayForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
        TopMost = true;
        ShowInTaskbar = false;
        BackColor = Color.Lime;
        TransparencyKey = Color.Lime;
        Opacity = 0.85;
        DoubleBuffered = true;
    }

    public void UpdateLayout(int rows, int cols, ProfileConfig profile)
    {
        _rows = rows;
        _cols = cols;
        _labels = profile.Zones.ToDictionary(zone => zone.ZoneId, zone => zone.Label);
        Invalidate();
    }

    public void ShowOverlay()
    {
        if (!Visible)
        {
            Show();
        }
    }

    public void HideOverlay()
    {
        if (Visible)
        {
            Hide();
        }
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x00000080;
            cp.ExStyle |= 0x00000020;
            return cp;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);

        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var gridPen = new Pen(Color.FromArgb(220, 0, 180, 140), 2f);
        using var fill = new SolidBrush(Color.FromArgb(48, 0, 180, 140));
        using var textBrush = new SolidBrush(Color.White);
        using var font = new Font("Segoe UI", 18, FontStyle.Bold);

        var cellWidth = Width / (float)_cols;
        var cellHeight = Height / (float)_rows;

        for (var row = 0; row < _rows; row++)
        {
            for (var col = 0; col < _cols; col++)
            {
                var zoneId = row * _cols + col;
                var rect = new RectangleF(col * cellWidth, row * cellHeight, cellWidth, cellHeight);
                g.FillRectangle(fill, rect);
                g.DrawRectangle(gridPen, rect.X, rect.Y, rect.Width, rect.Height);

                var label = _labels.TryGetValue(zoneId, out var zoneLabel)
                    ? $"{zoneId}: {zoneLabel}"
                    : zoneId.ToString();
                g.DrawString(label, font, textBrush, rect.X + 16, rect.Y + 16);
            }
        }
    }
}
