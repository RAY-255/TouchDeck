using System.Text.Json;
using System.Text.Json.Serialization;
using TrackDeck.Configuration;
using TrackDeck.Core;
using TrackDeck.Input;

namespace TrackDeck.UI;

public sealed class ControlPanelForm : Form
{
    private readonly ConfigService _configService;
    private readonly ModeController _modeController;
    private readonly ProfileService _profileService;
    private readonly ITouchInputProvider _inputProvider;
    private readonly IAppLogger _logger;
    private readonly string _logPath;
    private readonly Action<AppConfig> _applyConfig;
    private readonly Action _panicShutdown;

    private readonly TabControl _tabs;
    private readonly ListView _devicesList;
    private readonly Button _refreshDevicesButton;
    private readonly Label _selectedDeviceLabel;
    private readonly Label _deviceStatusLabel;
    private readonly CheckBox _alwaysDeckCheckbox;
    private readonly Button _panicButton;

    private readonly NumericUpDown _rowsInput;
    private readonly NumericUpDown _colsInput;
    private readonly ComboBox _profileSelector;
    private readonly DataGridView _zonesGrid;
    private readonly Button _saveButton;
    private readonly Button _saveAsButton;
    private readonly Button _reloadButton;
    private readonly Button _openConfigButton;

    private readonly TextBox _moduleFilter;
    private readonly TextBox _eventFilter;
    private readonly TextBox _reasonFilter;
    private readonly ListBox _logsList;
    private readonly Button _exportLogsButton;
    private readonly System.Windows.Forms.Timer _logsTimer;
    private long _logsOffset;

    private readonly DeckGridControl _previewGrid;
    private readonly Label _interactionLabel;

    private AppConfig _workingConfig;
    private readonly object _logSync = new();

    public ControlPanelForm(
        ConfigService configService,
        ModeController modeController,
        ProfileService profileService,
        ITouchInputProvider inputProvider,
        IAppLogger logger,
        string logPath,
        Action panicShutdown,
        Action<AppConfig> applyConfig)
    {
        _configService = configService;
        _modeController = modeController;
        _profileService = profileService;
        _inputProvider = inputProvider;
        _logger = logger;
        _logPath = logPath;
        _panicShutdown = panicShutdown;
        _applyConfig = applyConfig;

        _workingConfig = CloneConfig(_modeController.CurrentConfig);
        Text = "TrackDeck Control Panel";
        Width = 1240;
        Height = 860;
        StartPosition = FormStartPosition.CenterScreen;

        _tabs = new TabControl
        {
            Dock = DockStyle.Fill
        };
        Controls.Add(_tabs);

        var devicesTab = new TabPage("Devices");
        var configTab = new TabPage("Config Editor");
        var logsTab = new TabPage("Logs");
        var visualTab = new TabPage("Deck Visual");
        _tabs.TabPages.Add(devicesTab);
        _tabs.TabPages.Add(configTab);
        _tabs.TabPages.Add(logsTab);
        _tabs.TabPages.Add(visualTab);

        _devicesList = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            ShowItemToolTips = true
        };
        _devicesList.Columns.Add("Device", 620);
        _devicesList.Columns.Add("VID", 80);
        _devicesList.Columns.Add("PID", 80);
        _devicesList.Columns.Add("Type", 80);
        _devicesList.Columns.Add("Handle", 140);
        _devicesList.SelectedIndexChanged += (_, _) => UpdateSelectedDeviceFromList();

        _selectedDeviceLabel = new Label
        {
            Dock = DockStyle.Fill,
            Height = 30,
            TextAlign = ContentAlignment.MiddleLeft
        };
        _deviceStatusLabel = new Label
        {
            Dock = DockStyle.Fill,
            Height = 24,
            TextAlign = ContentAlignment.MiddleLeft
        };
        _alwaysDeckCheckbox = new CheckBox
        {
            Dock = DockStyle.Fill,
            Text = "Always Deck for selected trackpad",
            Height = 28
        };
        _alwaysDeckCheckbox.CheckedChanged += (_, _) =>
        {
            _workingConfig.Behavior.PersistentDeckForSelectedDevice = _alwaysDeckCheckbox.Checked;
            UpdateDeviceStatusLabel();
        };
        _refreshDevicesButton = new Button
        {
            Text = "Refresh Devices",
            Dock = DockStyle.Fill,
            Height = 32
        };
        _refreshDevicesButton.Click += (_, _) => RefreshDevices();
        _panicButton = new Button
        {
            Text = "PANIC STOP",
            Dock = DockStyle.Fill,
            Height = 32,
            BackColor = Color.FromArgb(191, 38, 38),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat
        };
        _panicButton.Click += (_, _) => PanicStop();

        var devicesTopPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            ColumnCount = 1,
            RowCount = 5,
            Height = 150
        };
        devicesTopPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        devicesTopPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        devicesTopPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        devicesTopPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        devicesTopPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        devicesTopPanel.Controls.Add(_selectedDeviceLabel, 0, 0);
        devicesTopPanel.Controls.Add(_deviceStatusLabel, 0, 1);
        devicesTopPanel.Controls.Add(_alwaysDeckCheckbox, 0, 2);
        devicesTopPanel.Controls.Add(_refreshDevicesButton, 0, 3);
        devicesTopPanel.Controls.Add(_panicButton, 0, 4);

        devicesTab.Controls.Add(_devicesList);
        devicesTab.Controls.Add(devicesTopPanel);

        var configLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3
        };
        configLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 72));
        configLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        configLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        configTab.Controls.Add(configLayout);

        var configTop = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight
        };
        configLayout.Controls.Add(configTop, 0, 0);

        configTop.Controls.Add(new Label { Text = "Rows", AutoSize = true, Padding = new Padding(0, 10, 0, 0) });
        _rowsInput = new NumericUpDown { Minimum = 1, Maximum = 10, Width = 60 };
        configTop.Controls.Add(_rowsInput);
        configTop.Controls.Add(new Label { Text = "Cols", AutoSize = true, Padding = new Padding(8, 10, 0, 0) });
        _colsInput = new NumericUpDown { Minimum = 1, Maximum = 10, Width = 60 };
        configTop.Controls.Add(_colsInput);
        configTop.Controls.Add(new Label { Text = "Profile", AutoSize = true, Padding = new Padding(8, 10, 0, 0) });
        _profileSelector = new ComboBox { Width = 220, DropDownStyle = ComboBoxStyle.DropDownList };
        _profileSelector.SelectedIndexChanged += (_, _) => BindZoneGrid();
        configTop.Controls.Add(_profileSelector);

        _zonesGrid = new DataGridView
        {
            Dock = DockStyle.Fill,
            AllowUserToAddRows = true,
            AllowUserToDeleteRows = true,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill
        };
        _zonesGrid.Columns.Add("ZoneId", "ZoneId");
        _zonesGrid.Columns.Add("Label", "Label");
        var actionTypeColumn = new DataGridViewComboBoxColumn
        {
            Name = "ActionType",
            HeaderText = "ActionType",
            DataSource = Enum.GetNames(typeof(ActionType))
        };
        _zonesGrid.Columns.Add(actionTypeColumn);
        _zonesGrid.Columns.Add("Payload", "Payload");
        configLayout.Controls.Add(_zonesGrid, 0, 1);

        var configButtons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight
        };
        configLayout.Controls.Add(configButtons, 0, 2);
        _saveButton = new Button { Text = "Save", Width = 90 };
        _saveAsButton = new Button { Text = "Save As", Width = 90 };
        _reloadButton = new Button { Text = "Reload", Width = 90 };
        _openConfigButton = new Button { Text = "Open Config File", Width = 130 };
        _saveButton.Click += (_, _) => SaveCurrentConfig();
        _saveAsButton.Click += (_, _) => SaveAsConfig();
        _reloadButton.Click += (_, _) => ReloadConfigFromDisk();
        _openConfigButton.Click += (_, _) => OpenConfigPath();
        configButtons.Controls.Add(_saveButton);
        configButtons.Controls.Add(_saveAsButton);
        configButtons.Controls.Add(_reloadButton);
        configButtons.Controls.Add(_openConfigButton);

        var logsLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3
        };
        logsLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        logsLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        logsLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        logsTab.Controls.Add(logsLayout);

        var filters = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight };
        _moduleFilter = new TextBox { Width = 180, PlaceholderText = "module filter" };
        _eventFilter = new TextBox { Width = 180, PlaceholderText = "event filter" };
        _reasonFilter = new TextBox { Width = 200, PlaceholderText = "reasonCode filter" };
        filters.Controls.Add(_moduleFilter);
        filters.Controls.Add(_eventFilter);
        filters.Controls.Add(_reasonFilter);
        logsLayout.Controls.Add(filters, 0, 0);

        _logsList = new ListBox
        {
            Dock = DockStyle.Fill,
            HorizontalScrollbar = true
        };
        logsLayout.Controls.Add(_logsList, 0, 1);

        var logsButtons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight };
        _exportLogsButton = new Button { Text = "Export Filtered Logs", Width = 170 };
        _exportLogsButton.Click += (_, _) => ExportFilteredLogs();
        logsButtons.Controls.Add(_exportLogsButton);
        logsLayout.Controls.Add(logsButtons, 0, 2);

        var visualLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2
        };
        visualLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        visualLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        visualTab.Controls.Add(visualLayout);

        _interactionLabel = new Label
        {
            Dock = DockStyle.Fill,
            Text = "Last interaction: none",
            TextAlign = ContentAlignment.MiddleLeft
        };
        _previewGrid = new DeckGridControl
        {
            Dock = DockStyle.Fill
        };
        visualLayout.Controls.Add(_interactionLabel, 0, 0);
        visualLayout.Controls.Add(_previewGrid, 0, 1);

        _logsTimer = new System.Windows.Forms.Timer { Interval = 500 };
        _logsTimer.Tick += (_, _) => PollLogs();
        _logsTimer.Start();

        _modeController.ZoneInteraction += HandleZoneInteraction;
        _profileService.ProfileChanged += (_, _) => BeginInvoke((Action)(() =>
        {
            _workingConfig = CloneConfig(_modeController.CurrentConfig);
            BindConfigUi();
        }));

        BindConfigUi();
        RefreshDevices();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _modeController.ZoneInteraction -= HandleZoneInteraction;
            _logsTimer.Dispose();
        }

        base.Dispose(disposing);
    }

    private void RefreshDevices()
    {
        var devices = _inputProvider.GetDevices();
        _devicesList.Items.Clear();
        foreach (var device in devices)
        {
            var item = new ListViewItem(device.DisplayName)
            {
                Tag = device
            };
            item.ToolTipText = device.DevicePath;
            item.SubItems.Add(device.VendorId?.ToString("X4") ?? "-");
            item.SubItems.Add(device.ProductId?.ToString("X4") ?? "-");
            item.SubItems.Add(FormatDeviceType(device));
            item.SubItems.Add(device.DeviceHandle.ToString());
            _devicesList.Items.Add(item);

            if (!string.IsNullOrWhiteSpace(_workingConfig.Device.SelectedDevicePath) &&
                string.Equals(_workingConfig.Device.SelectedDevicePath, device.DevicePath, StringComparison.OrdinalIgnoreCase))
            {
                item.Selected = true;
            }
        }

        _selectedDeviceLabel.Text = $"Selected: {_workingConfig.Device.SelectedDevicePath ?? "<none>"}";
        UpdateDeviceStatusLabel();
    }

    private static string FormatDeviceType(TouchInputDeviceInfo device)
    {
        if (device.DeviceType == 2)
        {
            var usagePage = device.UsagePage.GetValueOrDefault();
            var usage = device.Usage.GetValueOrDefault();
            return (device.UsagePage, device.Usage) switch
            {
                (0x0D, 0x05) => "HID Touchpad",
                (0x0D, 0x04) => "HID Touchscreen",
                _ => $"HID {usagePage:X2}/{usage:X2}"
            };
        }

        if (device.DeviceType == 0)
        {
            return "Mouse";
        }

        return $"Type {device.DeviceType}";
    }

    private void UpdateSelectedDeviceFromList()
    {
        if (_devicesList.SelectedItems.Count == 0)
        {
            return;
        }

        var device = (TouchInputDeviceInfo)_devicesList.SelectedItems[0].Tag!;
        _workingConfig.Device.SelectedDevicePath = device.DevicePath;
        _workingConfig.Device.VendorId = device.VendorId;
        _workingConfig.Device.ProductId = device.ProductId;
        _selectedDeviceLabel.Text = $"Selected: {_workingConfig.Device.SelectedDevicePath}";
        UpdateDeviceStatusLabel();
        ApplyDeviceSelectionImmediately();
    }

    private void BindConfigUi()
    {
        _rowsInput.Value = _workingConfig.Grid.Rows;
        _colsInput.Value = _workingConfig.Grid.Cols;
        _alwaysDeckCheckbox.Checked = _workingConfig.Behavior.PersistentDeckForSelectedDevice;
        _profileSelector.Items.Clear();
        foreach (var profile in _workingConfig.Profiles)
        {
            _profileSelector.Items.Add(profile.Name);
        }

        if (_profileSelector.Items.Count > 0)
        {
            _profileSelector.SelectedIndex = 0;
        }

        _previewGrid.UpdateLayout(
            _workingConfig.Grid.Rows,
            _workingConfig.Grid.Cols,
            _profileService.ActiveProfile,
            _workingConfig.Behavior.Highlight);
        UpdateDeviceStatusLabel();
    }

    private void BindZoneGrid()
    {
        _zonesGrid.Rows.Clear();
        if (_profileSelector.SelectedIndex < 0 || _profileSelector.SelectedIndex >= _workingConfig.Profiles.Count)
        {
            return;
        }

        var profile = _workingConfig.Profiles[_profileSelector.SelectedIndex];
        foreach (var zone in profile.Zones.OrderBy(zone => zone.ZoneId))
        {
            _zonesGrid.Rows.Add(zone.ZoneId, zone.Label, zone.ActionType.ToString(), zone.Payload);
        }
    }

    private void SaveCurrentConfig()
    {
        try
        {
            CaptureConfigFromUi();
            _configService.Save(_workingConfig);
            _applyConfig(CloneConfig(_workingConfig));
            _logger.Event("ui.control-panel", "config-saved", new { _configService.ConfigPath });
            MessageBox.Show(this, "Config saved and applied.", "TrackDeck", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            _logger.Error("Control panel save failed", ex);
            MessageBox.Show(this, ex.Message, "Save error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void SaveAsConfig()
    {
        using var dialog = new SaveFileDialog
        {
            Filter = "JSON files (*.json)|*.json|All files (*.*)|*.*",
            FileName = Path.GetFileName(_configService.ConfigPath)
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        try
        {
            CaptureConfigFromUi();
            _configService.Save(_workingConfig, dialog.FileName);
            _configService.SetConfigPath(dialog.FileName);
            _applyConfig(CloneConfig(_workingConfig));
            MessageBox.Show(this, "Config saved to new file and applied.", "TrackDeck", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            _logger.Error("Control panel save-as failed", ex);
            MessageBox.Show(this, ex.Message, "Save as error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ReloadConfigFromDisk()
    {
        try
        {
            _workingConfig = CloneConfig(_configService.Load());
            _applyConfig(CloneConfig(_workingConfig));
            BindConfigUi();
        }
        catch (Exception ex)
        {
            _logger.Error("Control panel reload failed", ex);
            MessageBox.Show(this, ex.Message, "Reload error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OpenConfigPath()
    {
        using var dialog = new OpenFileDialog
        {
            Filter = "JSON files (*.json)|*.json|All files (*.*)|*.*",
            FileName = Path.GetFileName(_configService.ConfigPath)
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        try
        {
            var loaded = _configService.LoadFromPath(dialog.FileName);
            _workingConfig = CloneConfig(loaded);
            _applyConfig(CloneConfig(loaded));
            BindConfigUi();
            RefreshDevices();
        }
        catch (Exception ex)
        {
            _logger.Error("Control panel open-config failed", ex);
            MessageBox.Show(this, ex.Message, "Open config error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void CaptureConfigFromUi()
    {
        _workingConfig.Grid.Rows = (int)_rowsInput.Value;
        _workingConfig.Grid.Cols = (int)_colsInput.Value;
        _workingConfig.Behavior.PersistentDeckForSelectedDevice = _alwaysDeckCheckbox.Checked;

        if (_profileSelector.SelectedIndex >= 0 && _profileSelector.SelectedIndex < _workingConfig.Profiles.Count)
        {
            var profile = _workingConfig.Profiles[_profileSelector.SelectedIndex];
            var zones = new List<ZoneActionConfig>();
            foreach (DataGridViewRow row in _zonesGrid.Rows)
            {
                if (row.IsNewRow)
                {
                    continue;
                }

                var zoneIdText = row.Cells["ZoneId"].Value?.ToString();
                if (!int.TryParse(zoneIdText, out var zoneId))
                {
                    continue;
                }

                var label = row.Cells["Label"].Value?.ToString() ?? string.Empty;
                var actionText = row.Cells["ActionType"].Value?.ToString() ?? ActionType.Execute.ToString();
                var payload = row.Cells["Payload"].Value?.ToString() ?? string.Empty;
                _ = Enum.TryParse<ActionType>(actionText, true, out var actionType);
                zones.Add(new ZoneActionConfig
                {
                    ZoneId = zoneId,
                    Label = label,
                    ActionType = actionType,
                    Payload = payload
                });
            }

            profile.Zones = zones;
        }
    }

    private void UpdateDeviceStatusLabel()
    {
        var selected = _workingConfig.Device.SelectedDevicePath;
        if (string.IsNullOrWhiteSpace(selected))
        {
            _deviceStatusLabel.Text = "Status: Waiting for selected device";
            return;
        }

        var isActive = _devicesList.Items.Cast<ListViewItem>()
            .Any(item => item.Tag is TouchInputDeviceInfo device &&
                         string.Equals(device.DevicePath, selected, StringComparison.OrdinalIgnoreCase));
        if (isActive)
        {
            var mode = _workingConfig.Behavior.PersistentDeckForSelectedDevice
                ? "Selected Trackpad: Always Deck"
                : "Selected Trackpad: Deck by toggle";
            _deviceStatusLabel.Text = $"Status: Active source. {mode}";
        }
        else
        {
            _deviceStatusLabel.Text = "Status: Waiting for selected device";
        }
    }

    private void ApplyDeviceSelectionImmediately()
    {
        try
        {
            _applyConfig(CloneConfig(_workingConfig));
            _logger.Event("ui.control-panel", "device-selection-applied", new
            {
                _workingConfig.Device.SelectedDevicePath,
                _workingConfig.Device.VendorId,
                _workingConfig.Device.ProductId
            });
        }
        catch (Exception ex)
        {
            _logger.Error("Failed to apply selected device immediately.", ex);
            MessageBox.Show(
                this,
                $"Unable to apply selected device: {ex.Message}",
                "TrackDeck",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }
    }

    private void PollLogs()
    {
        lock (_logSync)
        {
            if (!File.Exists(_logPath))
            {
                return;
            }

            using var stream = new FileStream(_logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (_logsOffset > stream.Length)
            {
                _logsOffset = 0;
            }

            stream.Seek(_logsOffset, SeekOrigin.Begin);
            using var reader = new StreamReader(stream);
            while (!reader.EndOfStream)
            {
                var line = reader.ReadLine();
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                if (!PassesLogFilter(line))
                {
                    continue;
                }

                _logsList.Items.Add(line);
            }

            _logsOffset = stream.Position;
            while (_logsList.Items.Count > 2000)
            {
                _logsList.Items.RemoveAt(0);
            }
        }
    }

    private bool PassesLogFilter(string line)
    {
        var module = _moduleFilter.Text.Trim();
        var evt = _eventFilter.Text.Trim();
        var reason = _reasonFilter.Text.Trim();
        if (!string.IsNullOrWhiteSpace(module) && !line.Contains($"\"module\":\"{module}\"", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(evt) && !line.Contains($"\"event\":\"{evt}\"", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(reason) && !line.Contains(reason, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }

    private void ExportFilteredLogs()
    {
        using var dialog = new SaveFileDialog
        {
            Filter = "JSON lines (*.jsonl)|*.jsonl|Text files (*.txt)|*.txt|All files (*.*)|*.*",
            FileName = $"trackdeck-filtered-{DateTime.Now:yyyyMMdd-HHmmss}.jsonl"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        var lines = _logsList.Items.Cast<object>().Select(item => item.ToString() ?? string.Empty).ToArray();
        File.WriteAllLines(dialog.FileName, lines);
    }

    private void PanicStop()
    {
        var confirm = MessageBox.Show(
            this,
            "TrackDeck will be terminated immediately. Continue?",
            "Panic Stop",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning);
        if (confirm != DialogResult.Yes)
        {
            return;
        }

        _panicShutdown();
    }

    private void HandleZoneInteraction(object? sender, ZoneInteractionEventArgs interaction)
    {
        if (IsDisposed)
        {
            return;
        }

        if (InvokeRequired)
        {
            BeginInvoke((Action)(() => HandleZoneInteraction(sender, interaction)));
            return;
        }

        _interactionLabel.Text =
            $"Last interaction: {interaction.Stage} zone {interaction.ZoneId}, finger {interaction.ContactId}";
        _previewGrid.ShowInteraction(interaction);
    }

    private static AppConfig CloneConfig(AppConfig source)
    {
        var json = JsonSerializer.Serialize(source, JsonOptions);
        return JsonSerializer.Deserialize<AppConfig>(json, JsonOptions) ?? new AppConfig();
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters =
        {
            new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)
        }
    };
}
