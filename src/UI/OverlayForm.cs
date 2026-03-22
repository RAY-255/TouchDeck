using TrackDeck.Configuration;
using TrackDeck.Core;

namespace TrackDeck.UI;

public sealed class OverlayForm : Form
{
    private readonly DeckGridControl _grid;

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
        _grid = new DeckGridControl
        {
            Dock = DockStyle.Fill
        };
        Controls.Add(_grid);
    }

    public void UpdateLayout(int rows, int cols, ProfileConfig profile, HighlightConfig highlight)
    {
        _grid.UpdateLayout(rows, cols, profile, highlight);
    }

    public void ShowInteraction(ZoneInteractionEventArgs interaction)
    {
        _grid.ShowInteraction(interaction);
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

    protected override void OnPaint(PaintEventArgs e) => base.OnPaint(e);
}
