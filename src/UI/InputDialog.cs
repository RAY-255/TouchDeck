namespace TrackDeck.UI;

/// <summary>Minimal single-line text-input dialog (WinForms has no built-in InputBox).</summary>
public sealed class InputDialog : Form
{
    private static readonly Color BgColor = Color.FromArgb(30, 30, 38);
    private static readonly Color AccentColor = Color.FromArgb(0, 180, 140);
    private static readonly Color TextColor = Color.FromArgb(230, 230, 230);
    private static readonly Color InputBg = Color.FromArgb(24, 24, 30);

    private readonly TextBox _input;

    public string Value => _input.Text;

    public InputDialog(string title, string prompt, string initial = "")
    {
        Text = title;
        Size = new Size(360, 150);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = BgColor;
        ForeColor = TextColor;
        Font = new Font("Segoe UI", 9f);

        var promptLabel = new Label
        {
            Text = prompt,
            AutoSize = false,
            Location = new Point(16, 16),
            Size = new Size(320, 24),
            ForeColor = TextColor,
            BackColor = Color.Transparent
        };

        _input = new TextBox
        {
            Text = initial,
            Location = new Point(16, 44),
            Size = new Size(320, 26),
            BackColor = InputBg,
            ForeColor = TextColor,
            BorderStyle = BorderStyle.FixedSingle
        };
        _input.SelectAll();

        var okBtn = new Button
        {
            Text = "OK",
            DialogResult = DialogResult.OK,
            Location = new Point(152, 82),
            Size = new Size(80, 28),
            BackColor = AccentColor,
            ForeColor = Color.Black,
            FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand
        };
        okBtn.FlatAppearance.BorderSize = 0;

        var cancelBtn = new Button
        {
            Text = "Cancel",
            DialogResult = DialogResult.Cancel,
            Location = new Point(240, 82),
            Size = new Size(80, 28),
            BackColor = Color.FromArgb(55, 55, 68),
            ForeColor = TextColor,
            FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand
        };

        Controls.AddRange([promptLabel, _input, okBtn, cancelBtn]);
        AcceptButton = okBtn;
        CancelButton = cancelBtn;
    }
}
