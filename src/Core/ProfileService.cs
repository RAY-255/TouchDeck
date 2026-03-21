using TrackDeck.Configuration;

namespace TrackDeck.Core;

public sealed class ProfileService
{
    private readonly IAppLogger _logger;
    private AppConfig _config;
    private ProfileConfig _activeProfile;

    public ProfileService(AppConfig config, IAppLogger logger)
    {
        _config = config;
        _activeProfile = config.Profiles[0];
        _logger = logger;
    }

    public event EventHandler? ProfileChanged;

    public AppConfig Config => _config;

    public ProfileConfig ActiveProfile => _activeProfile;

    public IReadOnlyList<ProfileConfig> Profiles => _config.Profiles;

    public void ApplyConfig(AppConfig config)
    {
        _config = config;
        var matching = _config.Profiles.FirstOrDefault(profile =>
            string.Equals(profile.Name, _activeProfile.Name, StringComparison.OrdinalIgnoreCase));
        _activeProfile = matching ?? _config.Profiles[0];
        _logger.Event("profile", "config-applied", new
        {
            active = _activeProfile.Name,
            total = _config.Profiles.Count
        });
        ProfileChanged?.Invoke(this, EventArgs.Empty);
    }

    public bool TrySwitchProfile(string profileName)
    {
        var profile = _config.Profiles.FirstOrDefault(item =>
            string.Equals(item.Name, profileName, StringComparison.OrdinalIgnoreCase));
        if (profile is null)
        {
            return false;
        }

        _activeProfile = profile;
        _logger.Event("profile", "switched", new { profile = profile.Name });
        ProfileChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>
    /// Cycles through profiles in the given direction (+1 = next, -1 = previous).
    /// Wraps around at both ends.
    /// </summary>
    public void CycleProfile(int direction = 1)
    {
        if (_config.Profiles.Count <= 1)
        {
            return;
        }

        var idx = _config.Profiles.FindIndex(p =>
            string.Equals(p.Name, _activeProfile.Name, StringComparison.OrdinalIgnoreCase));
        if (idx < 0)
        {
            idx = 0;
        }

        var next = ((_config.Profiles.Count + idx + direction) % _config.Profiles.Count);
        var target = _config.Profiles[next];

        _activeProfile = target;
        _logger.Event("profile", "cycled", new
        {
            from = _config.Profiles[idx].Name,
            to = target.Name,
            direction
        });
        ProfileChanged?.Invoke(this, EventArgs.Empty);
    }

    public ZoneActionConfig? GetZoneAction(int zoneId)
    {
        return _activeProfile.Zones.FirstOrDefault(zone => zone.ZoneId == zoneId);
    }
}
