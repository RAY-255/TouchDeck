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
    private readonly Action _reloadConfig;
    private readonly ContextMenuStrip _menu;
    private ControlPanelForm? _controlPanel;

    public TrayApplicationContext(
        ConfigService configService,
        ProfileService profileService,
        ModeController modeController,
        IAppLogger logger,
        NotificationService notifications,
        Action reloadConfig)
    {
        _reloadConfig = reloadConfig;
        _configService = configService;
        _profileService = profileService;
        _modeController = modeController;
        _logger = logger;
        _notifications = notifications;

        _menu = new ContextMenuStrip();
        _notifications.AttachMenu(_menu);

        BuildMenu();

        _profileService.ProfileChanged += (_, _) =>
        {
            UpdateProfileChecks();
            UpdateTooltip();
        };
    }

    public event EventHandler? ReloadRequested;

    private void BuildMenu()
    {
        _menu.Items.Clear();

        // ── Status label (non-clickable) ──────────────────────────────────────
        var statusLabel = new ToolStripMenuItem("TrackDeck — always active")
        {
            Enabled = false
        };
        _menu.Items.Add(statusLabel);
        _menu.Items.Add(new ToolStripSeparator());

        // ── Profile navigation ────────────────────────────────────────────────
        var prevItem = new ToolStripMenuItem("← Previous Profile", null,
            (_, _) => _profileService.CycleProfile(-1));
        var nextItem = new ToolStripMenuItem("Next Profile →", null,
            (_, _) => _profileService.CycleProfile(1));
        _menu.Items.Add(prevItem);
        _menu.Items.Add(nextItem);
        _menu.Items.Add(new ToolStripSeparator());

        // ── Profiles submenu (direct switch) ─────────────────────────────────
        var profilesItem = new ToolStripMenuItem("Profiles");
        foreach (var profile in _profileService.Profiles)
        {
            var item = new ToolStripMenuItem(profile.Name, null, (_, _) =>
            {
                _profileService.TrySwitchProfile(profile.Name);
            });
            profilesItem.DropDownItems.Add(item);
        }

        _menu.Items.Add(profilesItem);
        _menu.Items.Add(new ToolStripSeparator());

        // ── Config ────────────────────────────────────────────────────────────
        _menu.Items.Add(new ToolStripMenuItem("Control Panel", null, (_, _) => OpenControlPanel()));
        _menu.Items.Add(new ToolStripMenuItem("Open Config", null, (_, _) => OpenConfig()));
        _menu.Items.Add(new ToolStripMenuItem("Reload Config", null,
            (_, _) => ReloadRequested?.Invoke(this, EventArgs.Empty)));
        _menu.Items.Add(new ToolStripSeparator());

        // ── Exit ──────────────────────────────────────────────────────────────
        _menu.Items.Add(new ToolStripMenuItem("Exit", null, (_, _) => ExitThread()));

        UpdateProfileChecks();
        UpdateTooltip();
    }

    private void UpdateProfileChecks()
    {
        foreach (var topItem in _menu.Items.OfType<ToolStripMenuItem>())
        {
            if (topItem.Text != "Profiles")
            {
                continue;
            }

            foreach (ToolStripMenuItem item in topItem.DropDownItems)
            {
                item.Checked = string.Equals(
                    item.Text,
                    _profileService.ActiveProfile.Name,
                    StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    private void UpdateTooltip()
    {
        _notifications.SetTooltip($"TrackDeck — {_profileService.ActiveProfile.Name}");
    }

    private void OpenControlPanel()
    {
        if (_controlPanel == null || _controlPanel.IsDisposed)
        {
            _controlPanel = new ControlPanelForm(_configService, _profileService, () =>
            {
                ReloadRequested?.Invoke(this, EventArgs.Empty);
            });
        }
        _controlPanel.Show();
        _controlPanel.BringToFront();
        _controlPanel.Activate();
    }

    private void OpenConfig()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = _configService.ConfigPath,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            _logger.Error("Failed to open config.", ex);
            _notifications.ShowError("TrackDeck", $"Unable to open config: {ex.Message}");
        }
    }

    protected override void ExitThreadCore()
    {
        _modeController.Stop();
        _menu.Dispose();
        _notifications.Dispose();
        base.ExitThreadCore();
    }
}
