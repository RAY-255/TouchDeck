using TrackDeck.Configuration;
using TrackDeck.Core;
using TrackDeck.Input;

namespace TrackDeck.UI;

/// <summary>
/// Standalone Control Panel window with three tabs:
///   Devices  — pick and pin a specific trackpad
///   Profiles — visual grid zone editor, add/rename/remove profiles
///   Behavior — all gesture and display settings
/// </summary>
public sealed class ControlPanelForm : Form
{
    // ── Theme ─────────────────────────────────────────────────────────────────
    private static readonly Color BgColor      = Color.FromArgb(26, 26, 32);
    private static readonly Color CardColor     = Color.FromArgb(36, 36, 46);
    private static readonly Color AccentColor   = Color.FromArgb(0, 180, 140);
    private static readonly Color TextColor     = Color.FromArgb(228, 228, 235);
    private static readonly Color MutedColor    = Color.FromArgb(118, 118, 136);
    private static readonly Color BorderColor   = Color.FromArgb(56, 56, 72);
    private static readonly Color InputBg       = Color.FromArgb(20, 20, 28);
    private static readonly Color ZoneEmpty     = Color.FromArgb(46, 46, 60);
    private static readonly Color ZoneFilled    = Color.FromArgb(18, 72, 60);
    private static readonly Color ZoneFilledFg  = Color.FromArgb(140, 240, 210);
    private static readonly Color DangerColor   = Color.FromArgb(180, 40, 40);

    // ── Dependencies ─────────────────────────────────────────────────────────
    private readonly ConfigService _configService;
    private readonly ProfileService _profileService;
    private readonly Action _reloadConfig;

    // ── Editing state ─────────────────────────────────────────────────────────
    private AppConfig _config;
    private List<ProfileConfig> _editProfiles;
    private int _selProfile;
    private int? _editVid;
    private int? _editPid;

    // ── Device tab refs ───────────────────────────────────────────────────────
    private ListView _deviceList = null!;

    // ── Profiles tab refs ─────────────────────────────────────────────────────
    private ListBox _profileListBox = null!;
    private TableLayoutPanel _gridTable = null!;

    // ── Behavior tab refs ─────────────────────────────────────────────────────
    private NumericUpDown _tapMaxMs = null!;
    private NumericUpDown _swipeMaxMs = null!;
    private NumericUpDown _gridRows = null!;
    private NumericUpDown _gridCols = null!;
    private TrackBar _moveTol = null!;
    private Label _moveTolLbl = null!;
    private TrackBar _swipeDist = null!;
    private Label _swipeDistLbl = null!;
    private TextBox _cycleHotkey = null!;
    private CheckBox _swipeCheck = null!;
    private CheckBox _overlayCheck = null!;
    private RadioButton _tapRadio = null!;
    private RadioButton _touchDownRadio = null!;
    private ComboBox _providerCombo = null!;

    // ─────────────────────────────────────────────────────────────────────────
    public ControlPanelForm(ConfigService configService, ProfileService profileService, Action reloadConfig)
    {
        _configService = configService;
        _profileService = profileService;
        _reloadConfig   = reloadConfig;

        _config = configService.Load();
        _editProfiles = _config.Profiles.Select(DeepClone).ToList();
        _editVid = _config.Device.VendorId;
        _editPid = _config.Device.ProductId;

        InitForm();
    }

    // ── Form setup ────────────────────────────────────────────────────────────
    private void InitForm()
    {
        Text = "TrackDeck — Control Panel";
        Size = new Size(920, 640);
        MinimumSize = new Size(820, 560);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = BgColor;
        ForeColor = TextColor;
        Font = new Font("Segoe UI", 9f);

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1, BackColor = BgColor
        };
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));

        // ── Tabs ──────────────────────────────────────────────────────────────
        var tabs = new TabControl { Dock = DockStyle.Fill, Padding = new Point(14, 6) };
        ApplyTabStyle(tabs);

        var tDevices  = new TabPage("  Devices  ")  { BackColor = CardColor };
        var tProfiles = new TabPage("  Profiles  ") { BackColor = CardColor };
        var tBehavior = new TabPage("  Behavior  ") { BackColor = CardColor };

        BuildDevicesTab(tDevices);
        BuildProfilesTab(tProfiles);
        BuildBehaviorTab(tBehavior);

        tabs.TabPages.AddRange([tDevices, tProfiles, tBehavior]);
        root.Controls.Add(tabs, 0, 0);

        // ── Bottom bar ────────────────────────────────────────────────────────
        var bar = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(20, 20, 26),
            Padding = new Padding(14, 10, 14, 10)
        };

        var saveBtn = Btn("Save & Apply", AccentColor, Color.Black, 126, bold: true);
        saveBtn.Click += OnSaveApply;

        var closeBtn = Btn("Close", ZoneEmpty, TextColor, 88);
        closeBtn.DialogResult = DialogResult.Cancel;
        closeBtn.Click += (_, _) => Close();

        bar.Controls.AddRange([saveBtn, closeBtn]);

        void LayoutBar()
        {
            saveBtn.Location  = new Point(bar.ClientSize.Width - saveBtn.Width - closeBtn.Width - 10 - bar.Padding.Right, 10);
            closeBtn.Location = new Point(bar.ClientSize.Width - closeBtn.Width - bar.Padding.Right, 10);
        }
        LayoutBar();
        bar.Resize += (_, _) => LayoutBar();

        root.Controls.Add(bar, 0, 1);
        Controls.Add(root);
    }

    // =========================================================================
    // TAB: DEVICES
    // =========================================================================
    private void BuildDevicesTab(TabPage tab)
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1,
            BackColor = CardColor, Padding = new Padding(14)
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));

        layout.Controls.Add(SectionLabel("Select the trackpad to use as your TrackDeck device:"), 0, 0);

        _deviceList = new ListView
        {
            Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true,
            GridLines = false, BackColor = InputBg, ForeColor = TextColor,
            BorderStyle = BorderStyle.None, Font = new Font("Segoe UI", 9f),
            HeaderStyle = ColumnHeaderStyle.Nonclickable
        };
        _deviceList.Columns.Add("Device",   300);
        _deviceList.Columns.Add("VID",       68);
        _deviceList.Columns.Add("PID",       68);
        _deviceList.Columns.Add("Type",     110);
        _deviceList.Columns.Add("Status",   100);
        layout.Controls.Add(_deviceList, 0, 1);

        var btnRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft,
            BackColor = CardColor, Padding = new Padding(0, 6, 0, 0), WrapContents = false
        };
        var useBtn     = Btn("Use Selected",  AccentColor,  Color.Black, 116);
        var autoBtn    = Btn("Auto-Detect",   ZoneEmpty,    TextColor,   100);
        var refreshBtn = Btn("Refresh",       ZoneEmpty,    TextColor,    84);

        useBtn.Click     += OnUseDevice;
        autoBtn.Click    += (_, _) => { _editVid = null; _editPid = null; RefreshDeviceList(); };
        refreshBtn.Click += (_, _) => RefreshDeviceList();

        btnRow.Controls.AddRange([useBtn, autoBtn, refreshBtn]);
        layout.Controls.Add(btnRow, 0, 2);

        tab.Controls.Add(layout);
        RefreshDeviceList();
    }

    private void RefreshDeviceList()
    {
        _deviceList.Items.Clear();
        foreach (var d in DeviceEnumerator.EnumerateHidDevices())
        {
            var vid      = d.VendorId.HasValue  ? $"0x{d.VendorId:X4}"  : "—";
            var pid      = d.ProductId.HasValue ? $"0x{d.ProductId:X4}" : "—";
            var typeStr  = d.IsTouchpad ? "Touchpad" : $"HID {d.UsagePage:X2}/{d.Usage:X2}";
            var isPinned = _editVid.HasValue && _editPid.HasValue &&
                           d.VendorId == _editVid && d.ProductId == _editPid;
            var status   = isPinned ? "★ Selected" : (d.IsTouchpad ? "Available" : "");

            var item = new ListViewItem(DeviceEnumerator.FriendlyName(d));
            item.SubItems.Add(vid);
            item.SubItems.Add(pid);
            item.SubItems.Add(typeStr);
            item.SubItems.Add(status);
            item.Tag = d;

            if (isPinned)        { item.BackColor = Color.FromArgb(14, 64, 52); item.ForeColor = AccentColor; }
            else if (d.IsTouchpad) item.ForeColor = TextColor;
            else                   item.ForeColor = MutedColor;

            _deviceList.Items.Add(item);
        }
    }

    private void OnUseDevice(object? sender, EventArgs e)
    {
        if (_deviceList.SelectedItems.Count == 0)
        {
            MessageBox.Show("Select a device first.", "TrackDeck", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var d = (HidDeviceInfo)_deviceList.SelectedItems[0].Tag!;
        if (!d.IsTouchpad)
        {
            var ok = MessageBox.Show("This device doesn't appear to be a touchpad. Use it anyway?",
                "TrackDeck", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (ok != DialogResult.Yes) return;
        }
        _editVid = d.VendorId;
        _editPid = d.ProductId;
        RefreshDeviceList();
    }

    // =========================================================================
    // TAB: PROFILES
    // =========================================================================
    private void BuildProfilesTab(TabPage tab)
    {
        var split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Panel1MinSize = 155, Panel2MinSize = 380,
            BackColor = CardColor, BorderStyle = BorderStyle.None
        };
        // SplitterDistance must be set after the control has a real width.
        split.HandleCreated += (_, _) =>
        {
            if (split.Width > split.Panel1MinSize + split.Panel2MinSize)
                split.SplitterDistance = 200;
        };

        // ── Left: profile list ─────────────────────────────────────────────
        var left = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1,
            BackColor = CardColor, Padding = new Padding(12, 12, 6, 12)
        };
        left.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        left.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));

        left.Controls.Add(SectionLabel("Profiles:"), 0, 0);

        _profileListBox = new ListBox
        {
            Dock = DockStyle.Fill, BackColor = InputBg, ForeColor = TextColor,
            BorderStyle = BorderStyle.None, Font = new Font("Segoe UI", 10f),
            IntegralHeight = false
        };
        _profileListBox.SelectedIndexChanged += (_, _) => { _selProfile = _profileListBox.SelectedIndex; RebuildGrid(); };
        left.Controls.Add(_profileListBox, 0, 1);

        var profileBtns = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight,
            BackColor = CardColor, Padding = new Padding(0, 6, 0, 0), WrapContents = false
        };
        var addP    = Btn("+",      AccentColor,                 Color.Black, 36);  addP.Font    = new Font("Segoe UI", 12f, FontStyle.Bold);
        var removeP = Btn("−",      DangerColor,                 TextColor,   36);  removeP.Font = new Font("Segoe UI", 12f, FontStyle.Bold);
        var renameP = Btn("Rename", Color.FromArgb(55, 55, 72),  TextColor,   76);

        addP.Click    += OnAddProfile;
        removeP.Click += OnRemoveProfile;
        renameP.Click += OnRenameProfile;

        profileBtns.Controls.AddRange([addP, removeP, renameP]);
        left.Controls.Add(profileBtns, 0, 2);
        split.Panel1.Controls.Add(left);

        // ── Right: zone grid ───────────────────────────────────────────────
        var right = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1,
            BackColor = CardColor, Padding = new Padding(6, 12, 12, 12)
        };
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        right.Controls.Add(SectionLabel("Zones — click any cell to edit:"), 0, 0);

        _gridTable = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, BackColor = CardColor,
            Padding = new Padding(4), CellBorderStyle = TableLayoutPanelCellBorderStyle.None
        };
        right.Controls.Add(_gridTable, 0, 1);
        split.Panel2.Controls.Add(right);

        tab.Controls.Add(split);

        RefreshProfileList();
    }

    private void RefreshProfileList()
    {
        _profileListBox.Items.Clear();
        foreach (var p in _editProfiles)
        {
            var label = p.Name;
            if (p.Name.Equals(_profileService.ActiveProfile.Name, StringComparison.OrdinalIgnoreCase))
                label += "  ●";
            _profileListBox.Items.Add(label);
        }
        if (_editProfiles.Count > 0)
        {
            _selProfile = Math.Clamp(_selProfile, 0, _editProfiles.Count - 1);
            _profileListBox.SelectedIndex = _selProfile;
        }
        RebuildGrid();
    }

    private void RebuildGrid()
    {
        _gridTable.Controls.Clear();
        _gridTable.RowStyles.Clear();
        _gridTable.ColumnStyles.Clear();

        if (_selProfile < 0 || _selProfile >= _editProfiles.Count) return;

        var profile = _editProfiles[_selProfile];
        var rows = _config.Grid.Rows;
        var cols = _config.Grid.Cols;

        _gridTable.RowCount = rows;
        _gridTable.ColumnCount = cols;

        for (var r = 0; r < rows; r++)
            _gridTable.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / rows));
        for (var c = 0; c < cols; c++)
            _gridTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / cols));

        for (var r = 0; r < rows; r++)
        {
            for (var c = 0; c < cols; c++)
            {
                var zoneId = r * cols + c;
                var zone   = profile.Zones.FirstOrDefault(z => z.ZoneId == zoneId);

                var btn = new Button
                {
                    Dock = DockStyle.Fill,
                    Text = zone != null
                        ? $"{zone.Label}\n▸ {zone.ActionType}"
                        : $"Zone {zoneId}",
                    FlatStyle  = FlatStyle.Flat,
                    BackColor  = zone != null ? ZoneFilled : ZoneEmpty,
                    ForeColor  = zone != null ? ZoneFilledFg : MutedColor,
                    Font       = new Font("Segoe UI", 8.5f),
                    Cursor     = Cursors.Hand,
                    Margin     = new Padding(3),
                    Tag        = zoneId
                };
                btn.FlatAppearance.BorderColor = zone != null ? AccentColor : BorderColor;
                btn.FlatAppearance.BorderSize  = 1;
                btn.Click += OnZoneClick;

                _gridTable.Controls.Add(btn, c, r);
            }
        }
    }

    private void OnZoneClick(object? sender, EventArgs e)
    {
        var zoneId  = (int)((Button)sender!).Tag!;
        var profile = _editProfiles[_selProfile];
        var existing = profile.Zones.FirstOrDefault(z => z.ZoneId == zoneId);
        var names    = _editProfiles.Select(p => p.Name).ToList();

        using var dlg = new ZoneEditorDialog(zoneId, existing, names);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        var zones = profile.Zones.Where(z => z.ZoneId != zoneId).ToList();
        if (!dlg.Cleared)
        {
            zones.Add(new ZoneActionConfig
            {
                ZoneId     = zoneId,
                Label      = dlg.ZoneLabel,
                ActionType = dlg.ActionType,
                Payload    = dlg.Payload
            });
        }

        _editProfiles[_selProfile] = new ProfileConfig { Name = profile.Name, Zones = zones };
        RebuildGrid();
    }

    private void OnAddProfile(object? sender, EventArgs e)
    {
        using var dlg = new InputDialog("Add Profile", "Profile name:");
        if (dlg.ShowDialog(this) != DialogResult.OK || string.IsNullOrWhiteSpace(dlg.Value)) return;

        var name = dlg.Value.Trim();
        if (_editProfiles.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            MessageBox.Show("A profile with that name already exists.", "TrackDeck", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        _editProfiles.Add(new ProfileConfig { Name = name, Zones = [] });
        _selProfile = _editProfiles.Count - 1;
        RefreshProfileList();
    }

    private void OnRemoveProfile(object? sender, EventArgs e)
    {
        if (_editProfiles.Count <= 1)
        {
            MessageBox.Show("At least one profile is required.", "TrackDeck", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        var name = _editProfiles[_selProfile].Name;
        if (MessageBox.Show($"Remove profile \"{name}\"?", "TrackDeck",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;

        _editProfiles.RemoveAt(_selProfile);
        _selProfile = Math.Clamp(_selProfile, 0, _editProfiles.Count - 1);
        RefreshProfileList();
    }

    private void OnRenameProfile(object? sender, EventArgs e)
    {
        if (_selProfile < 0) return;
        var current = _editProfiles[_selProfile];
        using var dlg = new InputDialog("Rename Profile", "New name:", current.Name);
        if (dlg.ShowDialog(this) != DialogResult.OK || string.IsNullOrWhiteSpace(dlg.Value)) return;

        var newName = dlg.Value.Trim();
        for (var i = 0; i < _editProfiles.Count; i++)
        {
            if (i != _selProfile && _editProfiles[i].Name.Equals(newName, StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show("A profile with that name already exists.", "TrackDeck", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
        }
        _editProfiles[_selProfile] = new ProfileConfig { Name = newName, Zones = current.Zones.ToList() };
        RefreshProfileList();
    }

    // =========================================================================
    // TAB: BEHAVIOR
    // =========================================================================
    private void BuildBehaviorTab(TabPage tab)
    {
        var scroll = new Panel
        {
            Dock = DockStyle.Fill, AutoScroll = true,
            BackColor = CardColor, Padding = new Padding(18, 14, 18, 14)
        };

        int y = 14;

        // ── Grid ──────────────────────────────────────────────────────────────
        y = Heading(scroll, "Grid", y);
        _gridRows = Spinner(scroll, "Rows:", 1, 10, _config.Grid.Rows, ref y);
        _gridCols = Spinner(scroll, "Columns:", 1, 10, _config.Grid.Cols, ref y);
        y += 10;

        // ── Touch ──────────────────────────────────────────────────────────────
        y = Heading(scroll, "Touch Gesture", y);
        _tapMaxMs = Spinner(scroll, "Tap threshold (ms):", 30, 1000, _config.Behavior.TapMaxMs, ref y);

        _moveTolLbl = ValLabel(scroll);
        _moveTol    = Slider(scroll, "Move tolerance:", 1, 100, (int)(_config.Behavior.MoveTolerance * 100),
                        v => _moveTolLbl.Text = $"{v / 100.0:F2}", _moveTolLbl, ref y,
                        "Lower = more sensitive (small movement counts as tap)");
        y += 10;

        // ── Profile switching ─────────────────────────────────────────────────
        y = Heading(scroll, "Profile Switching", y);
        _cycleHotkey = TextRow(scroll, "Cycle hotkey:", _config.Behavior.ProfileCycleHotkey ?? "", ref y,
            "e.g.  Ctrl+Tab  |  Alt+F1  |  leave blank to disable");
        _swipeCheck  = CheckRow(scroll, "Swipe 2 fingers left/right to switch profile",
                           _config.Behavior.SwipeToSwitchProfile, ref y);

        _swipeDistLbl = ValLabel(scroll);
        _swipeDist    = Slider(scroll, "Min swipe distance:", 5, 100, (int)(_config.Behavior.SwipeMinDistance * 100),
                          v => _swipeDistLbl.Text = $"{v / 100.0:F2}", _swipeDistLbl, ref y);
        _swipeMaxMs   = Spinner(scroll, "Max swipe duration (ms):", 100, 2000, _config.Behavior.SwipeMaxMs, ref y);
        y += 10;

        // ── Display ───────────────────────────────────────────────────────────
        y = Heading(scroll, "Display", y);
        _overlayCheck = CheckRow(scroll, "Show transparent overlay grid on screen",
                           _config.Behavior.OverlayEnabled, ref y);
        y += 10;

        // ── Trigger mode ──────────────────────────────────────────────────────
        y = Heading(scroll, "Trigger Mode", y);
        _tapRadio = RadioRow(scroll, "Tap  —  trigger action on finger release (recommended)",
            _config.Behavior.TouchTriggerMode == TouchTriggerMode.Tap, ref y);
        _touchDownRadio = RadioRow(scroll, "Touch Down  —  trigger action immediately on finger contact",
            _config.Behavior.TouchTriggerMode == TouchTriggerMode.TouchDown, ref y);
        y += 10;

        // ── Input provider ────────────────────────────────────────────────────
        y = Heading(scroll, "Input Provider", y);
        _providerCombo = ComboRow(scroll, "Provider:", ["raw", "simulated", "auto"],
            _config.Behavior.InputProviderMode.ToString().ToLowerInvariant(), ref y,
            "raw = HID only  |  simulated = keyboard simulation  |  auto = raw with fallback");

        tab.Controls.Add(scroll);
    }

    // ── Behavior tab widget helpers ──────────────────────────────────────────

    private static int Heading(Panel parent, string title, int y)
    {
        var lbl = new Label
        {
            Text = title.ToUpperInvariant(), ForeColor = AccentColor, BackColor = Color.Transparent,
            AutoSize = false, Width = 500, Height = 22, Location = new Point(0, y),
            Font = new Font("Segoe UI", 7.5f, FontStyle.Bold), TextAlign = ContentAlignment.BottomLeft
        };
        parent.Controls.Add(lbl);
        return y + 24;
    }

    private static Label RowLabel(Panel parent, string text, int y) =>
        new()
        {
            Text = text, ForeColor = MutedColor, BackColor = Color.Transparent,
            AutoSize = false, Width = 200, Height = 28, Location = new Point(0, y + 3),
            TextAlign = ContentAlignment.MiddleLeft
        };

    private static Label ValLabel(Panel parent)
    {
        var l = new Label
        {
            Text = "", ForeColor = TextColor, BackColor = Color.Transparent,
            AutoSize = false, Width = 64, Height = 28, TextAlign = ContentAlignment.MiddleLeft
        };
        parent.Controls.Add(l);
        return l;
    }

    private static Label ValLabel(Panel parent, string initial)
    {
        var l = ValLabel(parent);
        l.Text = initial;
        return l;
    }

    private static NumericUpDown Spinner(Panel parent, string label, int min, int max, int val, ref int y)
    {
        var lbl = RowLabel(parent, label, y);
        var s = new NumericUpDown
        {
            Minimum = min, Maximum = max, Value = val,
            BackColor = InputBg, ForeColor = TextColor, BorderStyle = BorderStyle.FixedSingle,
            Width = 88, Location = new Point(208, y + 3), Height = 26
        };
        parent.Controls.AddRange([lbl, s]);
        y += 34;
        return s;
    }

    private static TrackBar Slider(Panel parent, string label, int min, int max, int val,
        Action<int> onChange, Label valLbl, ref int y, string? hint = null)
    {
        var lbl = RowLabel(parent, label, y);
        var tb = new TrackBar
        {
            Minimum = min, Maximum = max, Value = Math.Clamp(val, min, max),
            TickFrequency = Math.Max(1, (max - min) / 10),
            Width = 200, Height = 30, Location = new Point(208, y - 2),
            BackColor = CardColor
        };
        tb.ValueChanged += (_, _) => onChange(tb.Value);
        onChange(tb.Value);
        valLbl.Location = new Point(414, y + 3);

        if (hint != null)
        {
            var h = new Label
            {
                Text = hint, ForeColor = Color.FromArgb(80, 80, 96),
                BackColor = Color.Transparent, AutoSize = false,
                Width = 500, Height = 18, Location = new Point(0, y + 32),
                Font = new Font("Segoe UI", 7.5f)
            };
            parent.Controls.Add(h);
            y += 18;
        }

        parent.Controls.AddRange([lbl, tb]);
        y += 34;
        return tb;
    }

    private static TextBox TextRow(Panel parent, string label, string val, ref int y, string? hint = null)
    {
        var lbl = RowLabel(parent, label, y);
        var tb = new TextBox
        {
            Text = val, BackColor = InputBg, ForeColor = TextColor,
            BorderStyle = BorderStyle.FixedSingle,
            Width = 200, Location = new Point(208, y + 3)
        };
        parent.Controls.AddRange([lbl, tb]);
        y += 34;

        if (hint != null)
        {
            var h = new Label
            {
                Text = hint, ForeColor = Color.FromArgb(80, 80, 96),
                BackColor = Color.Transparent, AutoSize = false,
                Width = 500, Height = 18, Location = new Point(0, y - 8),
                Font = new Font("Segoe UI", 7.5f)
            };
            parent.Controls.Add(h);
            y += 16;
        }

        return tb;
    }

    private static CheckBox CheckRow(Panel parent, string label, bool val, ref int y)
    {
        var cb = new CheckBox
        {
            Text = label, Checked = val, ForeColor = TextColor,
            BackColor = Color.Transparent, AutoSize = true,
            Location = new Point(0, y + 4), Cursor = Cursors.Hand
        };
        parent.Controls.Add(cb);
        y += 34;
        return cb;
    }

    private static RadioButton RadioRow(Panel parent, string label, bool val, ref int y)
    {
        var rb = new RadioButton
        {
            Text = label, Checked = val, ForeColor = TextColor,
            BackColor = Color.Transparent, AutoSize = true,
            Location = new Point(0, y + 4), Cursor = Cursors.Hand
        };
        parent.Controls.Add(rb);
        y += 32;
        return rb;
    }

    private static ComboBox ComboRow(Panel parent, string label, string[] items, string selected, ref int y,
        string? hint = null)
    {
        var lbl = RowLabel(parent, label, y);
        var cb = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = InputBg, ForeColor = TextColor, FlatStyle = FlatStyle.Flat,
            Width = 160, Location = new Point(208, y + 3)
        };
        foreach (var i in items) cb.Items.Add(i);
        cb.SelectedItem = selected;
        if (cb.SelectedIndex < 0 && cb.Items.Count > 0) cb.SelectedIndex = 0;
        parent.Controls.AddRange([lbl, cb]);
        y += 34;

        if (hint != null)
        {
            var h = new Label
            {
                Text = hint, ForeColor = Color.FromArgb(80, 80, 96),
                BackColor = Color.Transparent, AutoSize = false,
                Width = 500, Height = 18, Location = new Point(0, y - 8),
                Font = new Font("Segoe UI", 7.5f)
            };
            parent.Controls.Add(h);
            y += 16;
        }

        return cb;
    }

    // =========================================================================
    // SAVE
    // =========================================================================
    private void OnSaveApply(object? sender, EventArgs e)
    {
        try
        {
            var cfg = BuildConfig();
            _configService.Validate(cfg);
            _configService.Save(cfg);
            _config = cfg;
            _reloadConfig();
            RefreshDeviceList();
            RefreshProfileList();
            MessageBox.Show("Configuration saved and applied.", "TrackDeck",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Save failed: {ex.Message}", "TrackDeck",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private AppConfig BuildConfig()
    {
        var providerMode = (_providerCombo.SelectedItem?.ToString() ?? "raw") switch
        {
            "simulated" => InputProviderMode.Simulated,
            "auto"      => InputProviderMode.Auto,
            _           => InputProviderMode.Raw
        };

        return new AppConfig
        {
            Device = new DeviceConfig { VendorId = _editVid, ProductId = _editPid },
            Grid   = new GridConfig   { Rows = (int)_gridRows.Value, Cols = (int)_gridCols.Value },
            Behavior = new BehaviorConfig
            {
                TapMaxMs             = (int)_tapMaxMs.Value,
                MoveTolerance        = _moveTol.Value / 100.0,
                ProfileCycleHotkey   = string.IsNullOrWhiteSpace(_cycleHotkey.Text) ? null : _cycleHotkey.Text.Trim(),
                SwipeToSwitchProfile = _swipeCheck.Checked,
                SwipeMinDistance     = _swipeDist.Value / 100.0,
                SwipeMaxMs           = (int)_swipeMaxMs.Value,
                OverlayEnabled       = _overlayCheck.Checked,
                TouchTriggerMode     = _tapRadio.Checked ? TouchTriggerMode.Tap : TouchTriggerMode.TouchDown,
                InputProviderMode    = providerMode,
                DebugEnabled         = _config.Behavior.DebugEnabled,
                LogRawInput          = _config.Behavior.LogRawInput,
                LogFilePath          = _config.Behavior.LogFilePath
            },
            Profiles = _editProfiles.ToList()
        };
    }

    // =========================================================================
    // HELPERS
    // =========================================================================
    private static Button Btn(string text, Color bg, Color fg, int w = 110, int h = 32, bool bold = false) =>
        new()
        {
            Text = text, BackColor = bg, ForeColor = fg,
            FlatStyle = FlatStyle.Flat,
            Size = new Size(w, h), Cursor = Cursors.Hand,
            Margin = new Padding(0, 0, 6, 0),
            Font = bold ? new Font("Segoe UI", 9f, FontStyle.Bold) : new Font("Segoe UI", 9f)
        };

    private static Label SectionLabel(string text) =>
        new()
        {
            Text = text, ForeColor = TextColor, BackColor = Color.Transparent,
            Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold)
        };

    private static void ApplyTabStyle(TabControl tabs)
    {
        tabs.DrawMode = TabDrawMode.OwnerDrawFixed;
        tabs.DrawItem += (s, e) =>
        {
            var t = (TabControl)s!;
            var pg = t.TabPages[e.Index];
            var sel = e.Index == t.SelectedIndex;
            using var bg = new SolidBrush(sel ? CardColor : Color.FromArgb(30, 30, 40));
            e.Graphics.FillRectangle(bg, e.Bounds);
            using var fg = new SolidBrush(sel ? AccentColor : MutedColor);
            e.Graphics.DrawString(pg.Text.Trim(), t.Font, fg, e.Bounds,
                new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center });
        };
    }

    private static ProfileConfig DeepClone(ProfileConfig p) =>
        new()
        {
            Name  = p.Name,
            Zones = p.Zones.Select(z => new ZoneActionConfig
            {
                ZoneId = z.ZoneId, Label = z.Label, ActionType = z.ActionType, Payload = z.Payload
            }).ToList()
        };
}
