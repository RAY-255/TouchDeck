# Raw Input plan

This note captures the next implementation slice for real Magic Trackpad support.

## Windows APIs

- `GetRawInputDeviceList`
- `GetRawInputDeviceInfo`
- `RegisterRawInputDevices`
- `GetRawInputData`
- `DefRawInputProc`
- `RegisterHotKey`
- `ClipCursor`
- `SetWindowsHookEx`
- `SendInput`
- `CreateProcess` or `Process.Start`

## Expected pipeline

1. Enumerate HID devices and identify the target trackpad by VID/PID when configured.
2. Register a message sink window for `WM_INPUT`.
3. Read raw HID reports from `RAWINPUTHEADER` / `RAWHID`.
4. Parse the touch contacts into normalized `0..1` coordinates and contact count.
5. Feed parsed frames into `GestureEngine`.
6. Keep cursor isolation in `ModeController` so the device layer remains hardware-focused.

## Notes

- Precision Touchpad report formats vary with the installed driver, so the parsing code should be isolated behind `ITouchInputProvider`.
- Multi-touch toggle gestures, such as a 3-finger hold, should be implemented after single-finger tap detection is stable.
- If source-level mouse differentiation is unreliable, keep `Aggressive` mode opt-in and document the tradeoff clearly.
