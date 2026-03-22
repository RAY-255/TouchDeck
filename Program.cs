using System.Text.Json;
using System.Text.Json.Serialization;
using System.Diagnostics;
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
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        var openControlPanelOnStart = args.Any(arg =>
            string.Equals(arg, "--open-control-panel", StringComparison.OrdinalIgnoreCase));

        var appDirectory = AppContext.BaseDirectory;
        var bootstrapConfig = BootstrapConfig(appDirectory);
        var logPath = ResolveLogPath(appDirectory, bootstrapConfig.Behavior.LogFilePath);
        var logger = new FileLogger(logPath, bootstrapConfig.Behavior.DebugEnabled);
        var configService = new ConfigService(appDirectory, logger);
        var config = configService.LoadOrCreateDefault();
        logger.SetDebugEnabled(config.Behavior.DebugEnabled);

        using var notificationService = new NotificationService();
        using var cursorLockService = new CursorLockService(logger);
        using var hotkeyService = new GlobalHotkeyService();
        using var overlayForm = new OverlayForm();
        using var inputProvider = new AdaptiveTouchInputProvider(
            new RawInputTouchInputProvider(logger),
            new SimulatedTouchInputProvider(logger),
            logger);
        var profileService = new ProfileService(config, logger);
        var actionEngine = new ActionEngine(profileService, logger, notificationService);
        var gestureEngine = new GestureEngine(profileService, actionEngine, logger);
        var modeController = new ModeController(
            profileService,
            gestureEngine,
            cursorLockService,
            overlayForm,
            inputProvider,
            logger,
            notificationService);
        ControlPanelForm? controlPanel = null;

        void ApplyConfig(AppConfig nextConfig)
        {
            profileService.ApplyConfig(nextConfig);
            modeController.ApplyConfig(nextConfig);
            logger.SetDebugEnabled(nextConfig.Behavior.DebugEnabled);
            if (!string.IsNullOrWhiteSpace(nextConfig.Behavior.LogFilePath) &&
                !Path.GetFullPath(ResolveLogPath(appDirectory, nextConfig.Behavior.LogFilePath))
                    .Equals(Path.GetFullPath(logPath), StringComparison.OrdinalIgnoreCase))
            {
                logger.Warn("Config.behavior.logFilePath changed. Restart required to apply new path.");
            }

            try
            {
                hotkeyService.Register(nextConfig.Behavior.ModeToggleHotkey);
            }
            catch (Exception ex)
            {
                logger.Event("hotkey", "register-failed", new
                {
                    reasonCode = "HOTKEY_REGISTER_FAILED",
                    nextConfig.Behavior.ModeToggleHotkey,
                    error = ex.Message
                }, level: "WARN");
                notificationService.ShowError(
                    "TrackDeck",
                    $"Hotkey '{nextConfig.Behavior.ModeToggleHotkey}' is unavailable. App continues without global toggle.");
            }

            logger.Event("config", "applied", new
            {
                nextConfig.Behavior.InputProviderMode,
                nextConfig.Behavior.DebugEnabled,
                nextConfig.Behavior.LogRawInput,
                nextConfig.Device.SelectedDevicePath
            });
        }

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            logger.Error("Unhandled exception", args.ExceptionObject as Exception);
        };

        ApplyConfig(config);
        hotkeyService.HotkeyPressed += (_, _) => modeController.ToggleDeckMode();
        logger.Event("startup", "session-start", new
        {
            logger.SessionId,
            provider = inputProvider.ProviderName,
            logPath,
            config.Behavior.InputProviderMode,
            config.Behavior.DebugEnabled,
            config.Behavior.LogRawInput
        });

        void PanicShutdown()
        {
            try
            {
                var killedTracked = actionEngine.PanicTerminateTrackedProcesses();
                var currentPid = Process.GetCurrentProcess().Id;
                var killedSiblings = 0;
                foreach (var process in Process.GetProcessesByName("TrackDeck"))
                {
                    try
                    {
                        if (process.Id == currentPid || process.HasExited)
                        {
                            continue;
                        }

                        process.Kill(entireProcessTree: true);
                        killedSiblings++;
                    }
                    catch (Exception ex)
                    {
                        logger.Event("panic", "sibling-kill-failed", new
                        {
                            pid = process.Id,
                            reasonCode = "PROCESS_KILL_FAILED",
                            error = ex.Message
                        }, level: "WARN");
                    }
                    finally
                    {
                        process.Dispose();
                    }
                }

                logger.Event("panic", "panic-shutdown-requested", new
                {
                    killedTracked,
                    killedSiblings
                }, level: "WARN");
            }
            catch (Exception ex)
            {
                logger.Error("Panic shutdown failed.", ex);
            }

            Application.Exit();
            Environment.Exit(0);
        }

        var context = new TrayApplicationContext(
            configService,
            profileService,
            modeController,
            logger,
            notificationService,
            PanicShutdown);

        context.ReloadRequested += (_, _) =>
        {
            try
            {
                var reloaded = configService.Load();
                ApplyConfig(reloaded);
                notificationService.ShowInfo("TrackDeck", "Config reloaded.");
                logger.Event("config", "reloaded");
            }
            catch (Exception ex)
            {
                logger.Error("Failed to reload config", ex);
                notificationService.ShowError("TrackDeck", $"Config reload failed: {ex.Message}");
            }
        };

        void OpenControlPanel()
        {
            if (controlPanel is null || controlPanel.IsDisposed)
            {
                controlPanel = new ControlPanelForm(
                    configService,
                    modeController,
                    profileService,
                    inputProvider,
                    logger,
                    logPath,
                    PanicShutdown,
                    nextConfig =>
                    {
                        ApplyConfig(nextConfig);
                    });
            }

            controlPanel.Show();
            controlPanel.BringToFront();
        }

        context.OpenControlPanelRequested += (_, _) => OpenControlPanel();

        if (openControlPanelOnStart)
        {
            OpenControlPanel();
        }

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
        Converters =
        {
            new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)
        }
    };
}
