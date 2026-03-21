# TrackDeck

TrackDeck is an MVP scaffold for turning an Apple Magic Trackpad into a Stream Deck-like command surface on Windows. The current repository focuses on the application shell: config-driven profiles, deck mode toggling, tray UI, cursor lock, overlay, action execution, and an input abstraction that is ready for Raw Input / HID integration.

## Status

- Implemented:
  - tray icon with mode toggle, profile switch, config open/reload, exit
  - JSON config loading and validation
  - profile-based zone mapping
  - execute, hotkey, text, and profile switch actions
  - cursor lock modes: `off`, `lock`, `aggressive`
  - transparent overlay grid for deck mode
  - input pipeline abstractions and a simulated input provider for local testing
- Stubbed for the next milestone:
  - Raw Input / HID device discovery
  - Precision Touchpad report parsing
  - multi-touch gesture detection from real hardware

## Project layout

- `Program.cs` bootstraps the hidden WinForms application.
- `src/Configuration` loads and validates JSON config.
- `src/Core` contains profiles, actions, mode management, and touch gesture logic.
- `src/Input` contains the provider abstraction and Raw Input placeholder.
- `src/UI` contains tray and overlay forms.
- `src/Interop` contains Win32 interop for hotkeys, cursor lock, notifications, and input synthesis.

## Config

1. Copy `appsettings.sample.json` to `appsettings.json`.
2. Adjust the grid, hotkey, cursor lock mode, and profiles.
3. Use the tray menu to reload the config at runtime.

## Known limitations

- The current `RawInputTouchInputProvider` is an integration stub. Real Magic Trackpad support still depends on parsing the specific HID reports exposed by the installed Windows driver.
- `Aggressive` cursor blocking suppresses pointer motion globally while deck mode is enabled. This is intentionally behind a config flag because it may affect real mice if source differentiation is not available.
- `dotnet` is not installed in the current environment, so this scaffold could not be built or run here yet.
