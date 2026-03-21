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
        var logger = new FileLogger(Path.Combine(appDirectory, "logs", "trackdeck.log"));
        var configService = new ConfigService(appDirectory, logger);
        var config = configService.LoadOrCreateDefault();

        using var notificationService = new NotificationService();
        using var cursorLockService = new CursorLockService(logger);
        using var hotkeyService = new GlobalHotkeyService();
        using var overlayForm = new OverlayForm();
        using var inputProvider = new SimulatedTouchInputProvider(logger);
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

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            logger.Error("Unhandled exception", args.ExceptionObject as Exception);
        };

        modeController.ApplyConfig(config);
        hotkeyService.Register(config.Behavior.ModeToggleHotkey);
        hotkeyService.HotkeyPressed += (_, _) => modeController.ToggleDeckMode();

        var context = new TrayApplicationContext(
            configService,
            profileService,
            modeController,
            logger,
            notificationService);

        context.ReloadRequested += (_, _) =>
        {
            try
            {
                var reloaded = configService.Load();
                profileService.ApplyConfig(reloaded);
                modeController.ApplyConfig(reloaded);
                hotkeyService.Register(reloaded.Behavior.ModeToggleHotkey);
                notificationService.ShowInfo("TrackDeck", "Config reloaded.");
            }
            catch (Exception ex)
            {
                logger.Error("Failed to reload config", ex);
                notificationService.ShowError("TrackDeck", $"Config reload failed: {ex.Message}");
            }
        };

        Application.Run(context);
    }
}
