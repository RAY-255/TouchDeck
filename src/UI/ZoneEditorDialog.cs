using TrackDeck.Configuration;

namespace TrackDeck.UI;

/// <summary>
/// Modal dialog for editing a single grid zone action.
/// Set <see cref="Cleared"/> = true when the user wants to remove the zone's action.
/// </summary>
public sealed class ZoneEditorDialog : Form
{
    private static readonly Color BgColor = Color.FromArgb(30, 30, 38);
    private static readonly Color CardColor = Color.FromArgb(42, 42, 52);
    private static readonly Color AccentColor = Color.FromArgb(0, 180, 140);
    private static readonly Color TextColor = Color.FromArgb(230, 230, 230);
    private static readonly Color MutedColor = Color.FromArgb(130, 130, 145);
    private static readonly Color InputBg = Color.FromArgb(24, 24, 30);

    private readonly TextBox _labelBox;
    private readonly ComboBox _actionTypeCombo;
    private readonly Label _payloadHint;
    private readonly TextBox _payloadBox;
    private readonly ComboBox _profileCombo;
    private readonly Panel _profileRow;
    private readonly Panel _payloadRow;

    public string ZoneLabel { get; private set; } = "";
    public ActionType ActionType { get; private set; }
    public string Payload { get; private set; } = "";
    public bool Cleared { get; private set; }

    public ZoneEditorDialog(int zoneId, ZoneActionConfig? existing, IReadOnlyList<string> profileNames)
    {
        Text = $"Edit Zone {zoneId}";
        Size = new Size(420, 320);
        MinimumSize = new Size(380, 290);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = BgColor;
        ForeColor = TextColor;
        Font = new Font("Segoe UI", 9f);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            RowCount = 7,
            ColumnCount = 2,
            BackColor = BgColor,
            Padding = new Padding(16)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (var i = 0; i < 7; i++)
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, i == 6 ? 44 : 38));

        // Zone ID (read-only info)
        layout.Controls.Add(MakeLabel("Zone:", MutedColor), 0, 0);
        layout.Controls.Add(MakeLabel($"#{zoneId}", AccentColor, bold: true), 1, 0);

        // Label
        layout.Controls.Add(MakeLabel("Label:", MutedColor), 0, 1);
        _labelBox = new TextBox
        {
            Dock = DockStyle.Fill,
            Text = existing?.Label ?? "",
            BackColor = InputBg,
            ForeColor = TextColor,
            BorderStyle = BorderStyle.FixedSingle
        };
        layout.Controls.Add(_labelBox, 1, 1);

        // Action type
        layout.Controls.Add(MakeLabel("Action:", MutedColor), 0, 2);
        _actionTypeCombo = new ComboBox
        {
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = InputBg,
            ForeColor = TextColor,
            FlatStyle = FlatStyle.Flat
        };
        _actionTypeCombo.Items.AddRange(["Execute", "Hotkey", "Text", "ProfileSwitch"]);
        _actionTypeCombo.SelectedIndex = existing != null ? (int)existing.ActionType : 0;
        _actionTypeCombo.SelectedIndexChanged += OnActionTypeChanged;
        layout.Controls.Add(_actionTypeCombo, 1, 2);

        // Payload (row 3)
        _payloadHint = MakeLabel("Executable:", MutedColor);
        layout.Controls.Add(_payloadHint, 0, 3);
        _payloadBox = new TextBox
        {
            Dock = DockStyle.Fill,
            BackColor = InputBg,
            ForeColor = TextColor,
            BorderStyle = BorderStyle.FixedSingle
        };
        _payloadRow = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent };
        _payloadRow.Controls.Add(_payloadBox);
        _payloadBox.Dock = DockStyle.Fill;
        layout.Controls.Add(_payloadRow, 1, 3);

        // Profile picker (row 4, only shown for ProfileSwitch)
        layout.Controls.Add(new Label(), 0, 4); // placeholder
        _profileCombo = new ComboBox
        {
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = InputBg,
            ForeColor = TextColor,
            FlatStyle = FlatStyle.Flat,
            Visible = false
        };
        foreach (var n in profileNames) _profileCombo.Items.Add(n);
        _profileRow = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent };
        _profileRow.Controls.Add(_profileCombo);
        _profileCombo.Dock = DockStyle.Fill;
        layout.Controls.Add(_profileRow, 1, 4);

        // Row 5: hint label for hotkeys
        var hintLabel = new Label
        {
            Dock = DockStyle.Fill,
            Text = "",
            ForeColor = MutedColor,
            BackColor = Color.Transparent,
            Font = new Font("Segoe UI", 8f),
            Name = "hintLabel"
        };
        layout.SetColumnSpan(hintLabel, 2);
        layout.Controls.Add(hintLabel, 0, 5);

        // Buttons (row 6)
        var btnPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            BackColor = Color.Transparent,
            Padding = new Padding(0, 6, 0, 0)
        };

        var okBtn = MakeButton("OK", AccentColor, Color.Black);
        okBtn.DialogResult = DialogResult.None;
        okBtn.Click += OnOK;

        var cancelBtn = MakeButton("Cancel", Color.FromArgb(55, 55, 68), TextColor);
        cancelBtn.DialogResult = DialogResult.Cancel;

        var clearBtn = MakeButton("Clear Zone", Color.FromArgb(130, 40, 40), TextColor);
        clearBtn.Click += (_, _) => { Cleared = true; DialogResult = DialogResult.OK; Close(); };

        btnPanel.Controls.AddRange([okBtn, cancelBtn, clearBtn]);
        layout.SetColumnSpan(btnPanel, 2);
        layout.Controls.Add(btnPanel, 0, 6);

        Controls.Add(layout);
        AcceptButton = okBtn;
        CancelButton = cancelBtn;

        // Populate from existing zone
        if (existing != null)
        {
            _payloadBox.Text = existing.ActionType != ActionType.ProfileSwitch ? existing.Payload : "";
            if (existing.ActionType == ActionType.ProfileSwitch)
            {
                var idx = profileNames.ToList().IndexOf(existing.Payload);
                if (idx >= 0) _profileCombo.SelectedIndex = idx;
            }
        }

        UpdatePayloadUI((ActionType)_actionTypeCombo.SelectedIndex);
    }

    private void OnActionTypeChanged(object? sender, EventArgs e) =>
        UpdatePayloadUI((ActionType)_actionTypeCombo.SelectedIndex);

    private void UpdatePayloadUI(ActionType type)
    {
        var hint = FindControls<Label>("hintLabel").FirstOrDefault();

        _payloadRow.Visible = type != ActionType.ProfileSwitch;
        _profileRow.Visible = type == ActionType.ProfileSwitch;

        _payloadHint.Text = type switch
        {
            ActionType.Execute => "Executable:",
            ActionType.Hotkey => "Keys:",
            ActionType.Text => "Text:",
            _ => ""
        };

        if (hint != null)
        {
            hint.Text = type switch
            {
                ActionType.Execute => "e.g.  wt.exe  |  notepad.exe  |  C:\\MyApp.exe",
                ActionType.Hotkey => "e.g.  Ctrl+C  |  Alt+F4  |  MediaPlayPause",
                ActionType.Text => "Text will be typed character-by-character",
                ActionType.ProfileSwitch => "Select the target profile below",
                _ => ""
            };
        }
    }

    private void OnOK(object? sender, EventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_labelBox.Text))
        {
            MessageBox.Show("Label cannot be empty.", "Validation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _labelBox.Focus();
            return;
        }

        var type = (ActionType)_actionTypeCombo.SelectedIndex;

        string payload;
        if (type == ActionType.ProfileSwitch)
        {
            if (_profileCombo.SelectedItem == null)
            {
                MessageBox.Show("Please select a profile.", "Validation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            payload = _profileCombo.SelectedItem.ToString()!;
        }
        else
        {
            payload = _payloadBox.Text.Trim();
        }

        ZoneLabel = _labelBox.Text.Trim();
        ActionType = type;
        Payload = payload;
        DialogResult = DialogResult.OK;
        Close();
    }

    private IEnumerable<T> FindControls<T>(string name) where T : Control
    {
        foreach (Control c in Controls)
        {
            if (c is T t && t.Name == name) yield return t;
            foreach (Control sub in c.Controls)
                if (sub is T st && st.Name == name) yield return st;
        }
    }

    private static Label MakeLabel(string text, Color color, bool bold = false) =>
        new()
        {
            Text = text,
            ForeColor = color,
            BackColor = Color.Transparent,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = bold ? new Font("Segoe UI", 9f, FontStyle.Bold) : new Font("Segoe UI", 9f)
        };

    private static Button MakeButton(string text, Color bg, Color fg) =>
        new()
        {
            Text = text,
            BackColor = bg,
            ForeColor = fg,
            FlatStyle = FlatStyle.Flat,
            Size = new Size(90, 30),
            Cursor = Cursors.Hand,
            Margin = new Padding(0, 0, 6, 0)
        };
}
