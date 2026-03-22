using TrackDeck.Configuration;
using TrackDeck.Core;
using TrackDeck.Interop;

namespace TrackDeck.UI;

public sealed class TrayApplicationContext : ApplicationContext
{
    private readonly ConfigService _configService;
    private readonly ProfileService _profileService;
    private readonly ModeController _modeController;
    private readonly IAppLogger _logger;
    private readonly NotificationService _notifications;
    private readonly Action _panicShutdown;
    private readonly ContextMenuStrip _menu;
    private ToolStripMenuItem? _toggleItem;
    private ToolStripMenuItem? _profilesItem;

    public TrayApplicationContext(
        ConfigService configService,
        ProfileService profileService,
        ModeController modeController,
        IAppLogger logger,
        NotificationService notifications,
        Action panicShutdown)
    {
        _configService = configService;
        _profileService = profileService;
        _modeController = modeController;
        _logger = logger;
        _notifications = notifications;
        _panicShutdown = panicShutdown;

        _menu = new ContextMenuStrip();
        _notifications.AttachMenu(_menu);

        BuildMenu();
        UpdateState();

        _modeController.DeckModeChanged += (_, _) => UpdateState();
        _profileService.ProfileChanged += (_, _) => BuildMenu();
    }

    public event EventHandler? ReloadRequested;
    public event EventHandler? OpenControlPanelRequested;

    private void BuildMenu()
    {
        _menu.Items.Clear();

        _toggleItem = new ToolStripMenuItem("Toggle Deck Mode", null, (_, _) => _modeController.ToggleDeckMode());
        _profilesItem = new ToolStripMenuItem("Profiles");

        foreach (var profile in _profileService.Profiles)
        {
            var item = new ToolStripMenuItem(profile.Name, null, (_, _) =>
            {
                _profileService.TrySwitchProfile(profile.Name);
                UpdateState();
            });

            _profilesItem.DropDownItems.Add(item);
        }

        var openConfig = new ToolStripMenuItem("Open Config", null, (_, _) => OpenConfig());
        var openControlPanel = new ToolStripMenuItem("Open Control Panel", null, (_, _) => OpenControlPanelRequested?.Invoke(this, EventArgs.Empty));
        var reloadConfig = new ToolStripMenuItem("Reload Config", null, (_, _) => ReloadRequested?.Invoke(this, EventArgs.Empty));
        var panicItem = new ToolStripMenuItem("Panic Stop", null, (_, _) => _panicShutdown());
        var exitItem = new ToolStripMenuItem("Exit", null, (_, _) => ExitThread());

        _menu.Items.Add(_toggleItem);
        _menu.Items.Add(_profilesItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(openControlPanel);
        _menu.Items.Add(openConfig);
        _menu.Items.Add(reloadConfig);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(panicItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(exitItem);

        UpdateState();
    }

    private void UpdateState()
    {
        if (_toggleItem is not null)
        {
            var persistent = _modeController.IsPersistentDeckForSelectedDevice;
            _toggleItem.Text = persistent ? "Toggle Overlay" : "Toggle Deck Mode";
            _toggleItem.Checked = persistent ? _modeController.IsOverlayVisible : _modeController.DeckModeEnabled;
        }

        if (_profilesItem is not null)
        {
            foreach (ToolStripMenuItem item in _profilesItem.DropDownItems)
            {
                item.Checked = string.Equals(item.Text, _profileService.ActiveProfile.Name, StringComparison.OrdinalIgnoreCase);
            }
        }

        var modeText = _modeController.IsPersistentDeckForSelectedDevice
            ? "Deck (Selected Trackpad)"
            : (_modeController.DeckModeEnabled ? "Deck" : "Normal");
        _notifications.SetTooltip($"TrackDeck: {modeText} / {_profileService.ActiveProfile.Name}");
    }

    private void OpenConfig()
    {
        try
        {
            var startInfo = new System.Diagnostics.ProcessStartInfo
            {
                FileName = _configService.ConfigPath,
                UseShellExecute = true
            };

            System.Diagnostics.Process.Start(startInfo);
        }
        catch (Exception ex)
        {
            _logger.Error("Failed to open config.", ex);
            _notifications.ShowError("TrackDeck", $"Unable to open config: {ex.Message}");
        }
    }

    protected override void ExitThreadCore()
    {
        _modeController.Shutdown();
        _menu.Dispose();
        _notifications.Dispose();
        base.ExitThreadCore();
    }
}
