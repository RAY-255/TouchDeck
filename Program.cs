using System.Text.Json;
using System.Text.Json.Serialization;
using TrackDeck.Configuration;
using TrackDeck.Core;
using TrackDeck.Core.Actions;
using TrackDeck.Input;
using TrackDeck.Interop;
using TrackDeck.UI;

namespace TrackDeck;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();

        var appDirectory = AppContext.BaseDirectory;
        var bootstrapConfig = BootstrapConfig(appDirectory);
        var logPath = ResolveLogPath(appDirectory, bootstrapConfig.Behavior.LogFilePath);
        var logger = new FileLogger(logPath, bootstrapConfig.Behavior.DebugEnabled);
        var configService = new ConfigService(appDirectory, logger);
        var config = configService.LoadOrCreateDefault();
        logger.SetDebugEnabled(config.Behavior.DebugEnabled);

        using var notificationService = new NotificationService();
        using var hotkeyService = new GlobalHotkeyService();
        using var overlayForm = new OverlayForm();
        using var inputProvider = new AdaptiveTouchInputProvider(
            new RawInputTouchInputProvider(logger),
            new SimulatedTouchInputProvider(logger),
            logger);

        var profileService = new ProfileService(config, logger);
        var actionEngine = new ActionEngine(profileService, logger, notificationService, overlayForm);
        var gestureEngine = new GestureEngine(profileService, actionEngine, logger);
        var modeController = new ModeController(
            profileService,
            gestureEngine,
            overlayForm,
            inputProvider,
            logger,
            notificationService);

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            logger.Error("Unhandled exception", args.ExceptionObject as Exception);
        };

        modeController.ApplyConfig(config);

        // Profile cycle hotkey (Ctrl+Tab by default, configurable)
        int? cycleHotkeyId = null;
        if (!string.IsNullOrWhiteSpace(config.Behavior.ProfileCycleHotkey))
        {
            try
            {
                cycleHotkeyId = hotkeyService.Register(
                    config.Behavior.ProfileCycleHotkey,
                    () => profileService.CycleProfile(1));
            }
            catch (Exception ex)
            {
                logger.Warn($"Could not register profile cycle hotkey '{config.Behavior.ProfileCycleHotkey}': {ex.Message}");
                notificationService.ShowError("TrackDeck", $"Hotkey '{config.Behavior.ProfileCycleHotkey}' unavailable.");
            }
        }

        logger.Event("startup", "session-start", new
        {
            logger.SessionId,
            provider = inputProvider.ProviderName,
            logPath,
            config.Behavior.InputProviderMode,
            config.Behavior.DebugEnabled,
            config.Behavior.ProfileCycleHotkey,
            config.Behavior.SwipeToSwitchProfile
        });

        void ReloadConfig()
        {
            try
            {
                var reloaded = configService.Load();
                profileService.ApplyConfig(reloaded);
                modeController.ApplyConfig(reloaded);
                logger.SetDebugEnabled(reloaded.Behavior.DebugEnabled);

                if (!string.IsNullOrWhiteSpace(reloaded.Behavior.LogFilePath) &&
                    !Path.GetFullPath(ResolveLogPath(appDirectory, reloaded.Behavior.LogFilePath))
                        .Equals(Path.GetFullPath(logPath), StringComparison.OrdinalIgnoreCase))
                {
                    logger.Warn("Config.behavior.logFilePath changed. Restart required to apply new path.");
                }

                if (cycleHotkeyId.HasValue)
                {
                    hotkeyService.Unregister(cycleHotkeyId.Value);
                    cycleHotkeyId = null;
                }

                if (!string.IsNullOrWhiteSpace(reloaded.Behavior.ProfileCycleHotkey))
                {
                    try
                    {
                        cycleHotkeyId = hotkeyService.Register(
                            reloaded.Behavior.ProfileCycleHotkey,
                            () => profileService.CycleProfile(1));
                    }
                    catch (Exception ex)
                    {
                        logger.Warn($"Could not register hotkey '{reloaded.Behavior.ProfileCycleHotkey}': {ex.Message}");
                    }
                }

                notificationService.ShowInfo("TrackDeck", "Config reloaded.");
                logger.Event("config", "reloaded", new
                {
                    reloaded.Behavior.InputProviderMode,
                    reloaded.Behavior.DebugEnabled,
                    reloaded.Behavior.ProfileCycleHotkey
                });
            }
            catch (Exception ex)
            {
                logger.Error("Failed to reload config", ex);
                notificationService.ShowError("TrackDeck", $"Config reload failed: {ex.Message}");
            }
        }

        var context = new TrayApplicationContext(
            configService,
            profileService,
            modeController,
            logger,
            notificationService,
            ReloadConfig);

        context.ReloadRequested += (_, _) => ReloadConfig();

        // Start the deck immediately — it runs for the lifetime of the app.
        modeController.Start();

        Application.Run(context);
    }

    private static AppConfig BootstrapConfig(string appDirectory)
    {
        var configPath = Path.Combine(appDirectory, "appsettings.json");
        var samplePath = Path.Combine(appDirectory, "appsettings.sample.json");
        if (!File.Exists(configPath) && File.Exists(samplePath))
        {
            File.Copy(samplePath, configPath, overwrite: false);
        }

        if (!File.Exists(configPath))
        {
            return new AppConfig();
        }

        var json = File.ReadAllText(configPath);
        return JsonSerializer.Deserialize<AppConfig>(json, BootstrapJsonOptions) ?? new AppConfig();
    }

    private static string ResolveLogPath(string appDirectory, string? configuredPath)
    {
        if (string.IsNullOrWhiteSpace(configuredPath))
        {
            return Path.Combine(appDirectory, "logs", "trackdeck.log");
        }

        return Path.IsPathRooted(configuredPath)
            ? configuredPath
            : Path.GetFullPath(Path.Combine(appDirectory, configuredPath));
    }

    private static readonly JsonSerializerOptions BootstrapJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };
}
