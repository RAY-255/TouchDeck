using System.Drawing.Drawing2D;
using TrackDeck.Configuration;

namespace TrackDeck.UI;

public sealed class OverlayForm : Form
{
    private int _rows = 4;
    private int _cols = 4;
    private string _profileName = string.Empty;
    private IReadOnlyDictionary<int, string> _labels = new Dictionary<int, string>();

    // Tap flash state
    private int _flashZoneId = -1;
    private readonly System.Windows.Forms.Timer _flashTimer;

    private static readonly Color AccentColor = Color.FromArgb(0, 180, 140);
    private static readonly Color FlashColor = Color.FromArgb(255, 200, 50);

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

        _flashTimer = new System.Windows.Forms.Timer { Interval = 300 };
        _flashTimer.Tick += (_, _) =>
        {
            _flashZoneId = -1;
            _flashTimer.Stop();
            Invalidate();
        };
    }

    public void UpdateLayout(int rows, int cols, ProfileConfig profile)
    {
        _rows = rows;
        _cols = cols;
        _profileName = profile.Name;
        _labels = profile.Zones.ToDictionary(zone => zone.ZoneId, zone => zone.Label);
        if (IsHandleCreated)
        {
            Invoke(Invalidate);
        }
    }

    /// <summary>Briefly highlights the tapped zone as visual feedback.</summary>
    public void FlashZone(int zoneId)
    {
        if (!IsHandleCreated)
        {
            return;
        }

        Invoke(() =>
        {
            _flashZoneId = zoneId;
            _flashTimer.Stop();
            _flashTimer.Start();
            Invalidate();
        });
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
            // WS_EX_LAYERED | WS_EX_TRANSPARENT — click-through, always-on-top
            cp.ExStyle |= 0x00000080; // WS_EX_LAYERED
            cp.ExStyle |= 0x00000020; // WS_EX_TRANSPARENT
            return cp;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);

        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        using var gridPen = new Pen(Color.FromArgb(220, AccentColor), 2f);
        using var fillBrush = new SolidBrush(Color.FromArgb(48, AccentColor));
        using var flashBrush = new SolidBrush(Color.FromArgb(140, FlashColor));
        using var textBrush = new SolidBrush(Color.White);
        using var dimBrush = new SolidBrush(Color.FromArgb(140, Color.White));
        using var labelFont = new Font("Segoe UI", 18, FontStyle.Bold);
        using var headerFont = new Font("Segoe UI", 11, FontStyle.Regular);

        var cellWidth = Width / (float)_cols;
        var cellHeight = Height / (float)_rows;

        for (var row = 0; row < _rows; row++)
        {
            for (var col = 0; col < _cols; col++)
            {
                var zoneId = row * _cols + col;
                var rect = new RectangleF(col * cellWidth, row * cellHeight, cellWidth, cellHeight);

                // Fill: normal or flash highlight
                g.FillRectangle(zoneId == _flashZoneId ? flashBrush : fillBrush, rect);
                g.DrawRectangle(gridPen, rect.X, rect.Y, rect.Width, rect.Height);

                var label = _labels.TryGetValue(zoneId, out var zoneLabel)
                    ? $"{zoneId}: {zoneLabel}"
                    : zoneId.ToString();

                g.DrawString(label, labelFont, textBrush, rect.X + 16, rect.Y + 16);
            }
        }

        // Profile name banner at bottom-left
        if (!string.IsNullOrEmpty(_profileName))
        {
            var banner = $"⬡ {_profileName}";
            var bannerSize = g.MeasureString(banner, headerFont);
            var bannerRect = new RectangleF(8, Height - bannerSize.Height - 8, bannerSize.Width + 8, bannerSize.Height + 4);
            using var bannerBg = new SolidBrush(Color.FromArgb(100, 0, 0, 0));
            g.FillRectangle(bannerBg, bannerRect);
            g.DrawString(banner, headerFont, dimBrush, bannerRect.X + 4, bannerRect.Y + 2);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _flashTimer.Dispose();
        }

        base.Dispose(disposing);
    }
}
