using System.Text.Json;
using System.Text.Json.Serialization;

namespace TrackDeck.Configuration;

public sealed class ConfigService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Converters =
        {
            new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)
        }
    };

    private readonly string _configPath;
    private readonly IAppLogger _logger;

    public ConfigService(string baseDirectory, IAppLogger logger)
    {
        _configPath = Path.Combine(baseDirectory, "appsettings.json");
        _logger = logger;
    }

    public string ConfigPath => _configPath;

    public AppConfig LoadOrCreateDefault()
    {
        if (File.Exists(_configPath))
        {
            return Load();
        }

        var samplePath = Path.Combine(Path.GetDirectoryName(_configPath)!, "appsettings.sample.json");
        if (File.Exists(samplePath))
        {
            File.Copy(samplePath, _configPath, overwrite: false);
        }
        else
        {
            var config = new AppConfig();
            File.WriteAllText(_configPath, JsonSerializer.Serialize(config, JsonOptions));
        }

        return Load();
    }

    public void Save(AppConfig config)
    {
        var json = JsonSerializer.Serialize(config, JsonOptions);
        File.WriteAllText(_configPath, json);
        _logger.Info($"Saved config to {_configPath}");
    }

    public AppConfig Load()
    {
        var json = File.ReadAllText(_configPath);
        var config = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions)
            ?? throw new InvalidOperationException("Config file is empty or invalid.");

        Validate(config);
        _logger.Info($"Loaded config from {_configPath}");
        return config;
    }

    public void Validate(AppConfig config)
    {
        if (config.Grid.Rows <= 0 || config.Grid.Cols <= 0)
        {
            throw new InvalidOperationException("Grid rows and cols must be positive.");
        }

        if (config.Behavior.TapMaxMs <= 0)
        {
            throw new InvalidOperationException("Behavior.tapMaxMs must be positive.");
        }

        if (config.Behavior.MoveTolerance < 0 || config.Behavior.MoveTolerance > 1)
        {
            throw new InvalidOperationException("Behavior.moveTolerance must be between 0 and 1.");
        }

        if (!string.IsNullOrWhiteSpace(config.Behavior.LogFilePath) &&
            config.Behavior.LogFilePath.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
        {
            throw new InvalidOperationException("Behavior.logFilePath contains invalid characters.");
        }

        if (config.Profiles.Count == 0)
        {
            throw new InvalidOperationException("At least one profile is required.");
        }

        foreach (var profile in config.Profiles)
        {
            if (string.IsNullOrWhiteSpace(profile.Name))
            {
                throw new InvalidOperationException("Profile name cannot be empty.");
            }

            var duplicates = profile.Zones
                .GroupBy(zone => zone.ZoneId)
                .Where(group => group.Count() > 1)
                .Select(group => group.Key)
                .ToArray();

            if (duplicates.Length > 0)
            {
                throw new InvalidOperationException(
                    $"Profile '{profile.Name}' has duplicate zone ids: {string.Join(", ", duplicates)}");
            }
        }
    }
}
