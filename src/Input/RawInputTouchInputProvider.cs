using System.Runtime.InteropServices;
using TrackDeck.Configuration;
using TrackDeck.Core;
using System.Windows.Forms;

namespace TrackDeck.Input;

public sealed class RawInputTouchInputProvider : ITouchInputProvider
{
    private const int WmInput = 0x00FF;
    private const int WmInputDeviceChange = 0x00FE;
    private const uint RidInput = 0x10000003;
    private const uint RidiDeviceName = 0x20000007;
    private const uint RidiDeviceInfo = 0x2000000b;
    private const int RimTypeMouse = 0;
    private const int RimTypeHid = 2;
    private const ushort HidUsagePageDigitizer = 0x0D;
    private const ushort HidUsageTouchPad = 0x05;
    private const ushort HidUsageTouchScreen = 0x04;
    private const ushort GenericUsagePage = 0x01;
    private const ushort GenericUsageMouse = 0x02;
    private const uint RidevInputSink = 0x00000100;
    private const uint RidevDevNotify = 0x00002000;
    private const ushort RiMouseLeftButtonDown = 0x0001;
    private const ushort RiMouseLeftButtonUp = 0x0002;
    private const ushort MouseMoveAbsolute = 0x0001;
    private const uint RidevPageOnly = 0x00000020;
    private const double RelativeMouseScale = 0.0025;

    private readonly IAppLogger _logger;
    private readonly RawInputWindow _window;
    private readonly Dictionary<IntPtr, string> _devicePathByHandle = [];
    private readonly List<TouchInputDeviceInfo> _knownDevices = [];
    private AppConfig _config = new();
    private bool _running;
    private bool _touchActive;
    private double _lastX = 0.5;
    private double _lastY = 0.5;
    private bool _mouseAwaitingUp;
    private double _mouseDownX;
    private double _mouseDownY;
    private string _currentTraceId = string.Empty;
    private bool _selectedPathAvailable;
    private string? _selectedFallbackVidPid;
    private string? _selectedDeviceInstanceKey;
    private string? _runtimeSelectedPath;
    private double _virtualTrackpadX = 0.5;
    private double _virtualTrackpadY = 0.5;

    public RawInputTouchInputProvider(IAppLogger logger)
    {
        _logger = logger;
        _window = new RawInputWindow(this);
    }

    public string ProviderName => "raw";

    public event EventHandler<TouchFrame>? FrameReceived;

    public void ApplyConfig(AppConfig config)
    {
        _config = config;
        _selectedFallbackVidPid = ExtractVidPidKey(config.Device.SelectedDevicePath);
        _selectedDeviceInstanceKey = ExtractDeviceInstanceKey(config.Device.SelectedDevicePath);
        _runtimeSelectedPath = null;
        if (_running)
        {
            _ = EnumerateAndMatchDevices();
        }

        _logger.Event("input.raw", "config-applied", new
        {
            config.Device.VendorId,
            config.Device.ProductId,
            config.Device.SelectedDevicePath,
            config.Behavior.LogRawInput
        });
    }

    public void Start()
    {
        if (_running)
        {
            return;
        }

        _window.EnsureHandleCreated();
        RegisterRawDevices(_window.Handle);
        var matched = EnumerateAndMatchDevices();
        if (!matched)
        {
            _logger.Event("input.raw", "started-without-active-selected-device", new
            {
                reasonCode = "DEVICE_NOT_ACTIVE",
                selectedDevice = _config.Device.SelectedDevicePath,
                _config.Device.VendorId,
                _config.Device.ProductId
            }, level: "WARN");
        }

        _running = true;
        _logger.Event("input.raw", "started", new
        {
            hwnd = _window.Handle.ToInt64()
        });
    }

    public void Stop()
    {
        if (!_running)
        {
            return;
        }

        _running = false;
        _touchActive = false;
        _logger.Event("input.raw", "stopped");
    }

    public void Dispose()
    {
        Stop();
        _window.Destroy();
    }

    private void HandleInputMessage(IntPtr hRawInput)
    {
        var headerSize = (uint)Marshal.SizeOf<RAWINPUTHEADER>();
        uint dataSize = 0;
        _ = GetRawInputData(hRawInput, RidInput, IntPtr.Zero, ref dataSize, headerSize);
        if (dataSize == 0)
        {
            return;
        }

        var buffer = Marshal.AllocHGlobal((int)dataSize);
        try
        {
            if (GetRawInputData(hRawInput, RidInput, buffer, ref dataSize, headerSize) != dataSize)
            {
                return;
            }

            var header = Marshal.PtrToStructure<RAWINPUTHEADER>(buffer);
            var sourcePath = ResolveDevicePath(header.hDevice);
            if (!TryMatchSelectedDevice(sourcePath, out var reasonCode))
            {
                _logger.Event("input.raw", "frame-skipped", new
                {
                    reasonCode,
                    selected = _config.Device.SelectedDevicePath,
                    sourceDevice = sourcePath,
                    header.dwType
                }, level: "DEBUG");
                return;
            }

            if (header.dwType == RimTypeHid)
            {
                HandleHidInput(buffer, header, sourcePath);
                return;
            }

            if (header.dwType == RimTypeMouse)
            {
                HandleMouseInput(buffer, header, sourcePath);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private void HandleDeviceChangeMessage(IntPtr wParam, IntPtr lParam)
    {
        _ = EnumerateAndMatchDevices();
        _logger.Event("input.raw", "device-change", new
        {
            wParam = wParam.ToInt64(),
            device = lParam.ToInt64()
        }, level: "DEBUG");
    }

    private void HandleHidInput(IntPtr rawInputBuffer, RAWINPUTHEADER header, string sourcePath)
    {
        var hidPtr = rawInputBuffer + Marshal.SizeOf<RAWINPUTHEADER>();
        var hid = Marshal.PtrToStructure<RAWHID>(hidPtr);
        var totalBytes = hid.dwSizeHid * hid.dwCount;
        if (totalBytes <= 0)
        {
            return;
        }

        var rawDataPtr = hidPtr + Marshal.OffsetOf<RAWHID>(nameof(RAWHID.bRawData)).ToInt32();
        var rawData = new byte[totalBytes];
        Marshal.Copy(rawDataPtr, rawData, 0, totalBytes);

        if (_config.Behavior.LogRawInput)
        {
            _logger.Event("input.raw", "hid-report", new
            {
                device = header.hDevice.ToInt64(),
                sourceDevice = sourcePath,
                hid.dwSizeHid,
                hid.dwCount,
                totalBytes,
                bytes = Convert.ToHexString(rawData.AsSpan(0, Math.Min(rawData.Length, 64)))
            }, level: "DEBUG");
        }

        if (!TryParseGenericTouch(rawData, out var x, out var y, out var contactCount, out var parser))
        {
            _logger.Event("input.raw", "hid-report-unparsed", new
            {
                reasonCode = "UNSUPPORTED_HID_REPORT",
                device = header.hDevice.ToInt64(),
                sourceDevice = sourcePath,
                totalBytes
            }, level: "DEBUG");
            return;
        }

        EmitTouchFrame(
            source: "raw-hid",
            x: x,
            y: y,
            contactCount: contactCount,
            parser: parser,
            sourcePath: sourcePath);
    }

    private void HandleMouseInput(IntPtr rawInputBuffer, RAWINPUTHEADER header, string sourcePath)
    {
        var mousePtr = rawInputBuffer + Marshal.SizeOf<RAWINPUTHEADER>();
        var rawMouse = Marshal.PtrToStructure<RAWMOUSE>(mousePtr);
        var buttonFlags = rawMouse.usButtonFlags;
        var isDown = (buttonFlags & RiMouseLeftButtonDown) != 0;
        var isUp = (buttonFlags & RiMouseLeftButtonUp) != 0;
        var hasMove = rawMouse.lLastX != 0 || rawMouse.lLastY != 0;
        if (!isDown && !isUp && !hasMove)
        {
            return;
        }

        var (x, y, positionSource) = ResolveTrackpadPosition(rawMouse, hasMove);
        _lastX = x;
        _lastY = y;

        _logger.Event("input.raw", "mouse-button-frame", new
        {
            device = header.hDevice.ToInt64(),
            sourceDevice = sourcePath,
            isDown,
            isUp,
            hasMove,
            rawMouse.usFlags,
            rawMouse.lLastX,
            rawMouse.lLastY,
            positionSource,
            x,
            y
        }, level: "DEBUG");

        if (!isDown && !isUp)
        {
            if (hasMove)
            {
                EmitHoverFrame(sourcePath, x, y);
            }
            else if (_mouseAwaitingUp)
            {
                EmitHoverFrame(sourcePath, x, y);
            }

            return;
        }

        if (isDown)
        {
            _mouseAwaitingUp = true;
            _mouseDownX = x;
            _mouseDownY = y;
            _currentTraceId = Guid.NewGuid().ToString("N");
            FrameReceived?.Invoke(this, new TouchFrame(
                DateTimeOffset.Now,
                IsTouchDown: true,
                IsTouchUp: false,
                ContactCount: 1,
                Contacts: [new TouchPointData(1, x, y)],
                SourceDevicePath: sourcePath,
                TraceId: _currentTraceId));

            _ = Task.Run(async () =>
            {
                await Task.Delay(60).ConfigureAwait(false);
                if (!_running || !_mouseAwaitingUp)
                {
                    return;
                }

                _mouseAwaitingUp = false;
                _logger.Event("input.raw", "mouse-button-frame", new
                {
                    device = header.hDevice.ToInt64(),
                    isDown = false,
                    isUp = true,
                    synthetic = true,
                    reasonCode = "SYNTHETIC_TOUCH_UP",
                    sourceDevice = sourcePath,
                    x = _mouseDownX,
                    y = _mouseDownY,
                    positionSource = "synthetic"
                }, level: "DEBUG");

                FrameReceived?.Invoke(this, new TouchFrame(
                    DateTimeOffset.Now,
                    IsTouchDown: false,
                    IsTouchUp: true,
                    ContactCount: 1,
                    Contacts: [new TouchPointData(1, _mouseDownX, _mouseDownY)],
                    SourceDevicePath: sourcePath,
                    TraceId: _currentTraceId));
                _currentTraceId = string.Empty;
            });
        }

        if (isUp && _mouseAwaitingUp)
        {
            _mouseAwaitingUp = false;
            FrameReceived?.Invoke(this, new TouchFrame(
                DateTimeOffset.Now,
                IsTouchDown: false,
                IsTouchUp: true,
                ContactCount: 1,
                Contacts: [new TouchPointData(1, _lastX, _lastY)],
                SourceDevicePath: sourcePath,
                TraceId: _currentTraceId));
            _currentTraceId = string.Empty;
        }
    }

    private void EmitHoverFrame(string sourcePath, double x, double y)
    {
        FrameReceived?.Invoke(this, new TouchFrame(
            DateTimeOffset.Now,
            IsTouchDown: false,
            IsTouchUp: false,
            ContactCount: 1,
            Contacts: [new TouchPointData(1, x, y)],
            SourceDevicePath: sourcePath,
            TraceId: _currentTraceId));
    }

    private void EmitTouchFrame(string source, double x, double y, int contactCount, string parser, string sourcePath)
    {
        var isDown = contactCount > 0 && !_touchActive;
        var isUp = contactCount == 0 && _touchActive;
        if (contactCount > 0)
        {
            _touchActive = true;
            _lastX = x;
            _lastY = y;
        }

        if (isUp)
        {
            _touchActive = false;
            x = _lastX;
            y = _lastY;
        }

        _logger.Event("input.raw", "touch-frame", new
        {
            source,
            parser,
            isDown,
            isUp,
            contactCount,
            x,
            y
        }, level: "DEBUG");

        if (!isDown && !isUp)
        {
            return;
        }

        if (isDown)
        {
            _currentTraceId = Guid.NewGuid().ToString("N");
        }

        FrameReceived?.Invoke(this, new TouchFrame(
            DateTimeOffset.Now,
            IsTouchDown: isDown,
            IsTouchUp: isUp,
            ContactCount: Math.Max(contactCount, isUp ? 1 : 0),
            Contacts: [new TouchPointData(1, x, y)],
            SourceDevicePath: sourcePath,
            TraceId: string.IsNullOrWhiteSpace(_currentTraceId) ? Guid.NewGuid().ToString("N") : _currentTraceId));

        if (isUp)
        {
            _currentTraceId = string.Empty;
        }
    }

    private bool TryParseGenericTouch(byte[] rawData, out double x, out double y, out int contactCount, out string parser)
    {
        x = 0;
        y = 0;
        contactCount = 0;
        parser = "none";

        if (rawData.Length >= 6)
        {
            var offset = rawData[0] <= 0x0F ? 1 : 0;
            if (offset + 3 < rawData.Length)
            {
                var rx = BitConverter.ToUInt16(rawData, offset);
                var ry = BitConverter.ToUInt16(rawData, offset + 2);
                x = rx / 65535d;
                y = ry / 65535d;
                contactCount = rawData.Length > offset + 4 ? rawData[offset + 4] : 1;
                parser = "heuristic-u16";
                return true;
            }
        }

        if (rawData.Length >= 4)
        {
            x = rawData[0] / 255d;
            y = rawData[1] / 255d;
            contactCount = rawData[2] > 0 ? 1 : 0;
            parser = "heuristic-u8";
            return true;
        }

        return false;
    }

    private (double x, double y, string source) ResolveTrackpadPosition(RAWMOUSE rawMouse, bool hasMove)
    {
        if ((rawMouse.usFlags & MouseMoveAbsolute) != 0)
        {
            var x = Math.Clamp(rawMouse.lLastX / 65535d, 0, 1);
            var y = Math.Clamp(rawMouse.lLastY / 65535d, 0, 1);
            _virtualTrackpadX = x;
            _virtualTrackpadY = y;
            return (x, y, "absolute");
        }

        if (hasMove)
        {
            _virtualTrackpadX = Math.Clamp(_virtualTrackpadX + (rawMouse.lLastX * RelativeMouseScale), 0, 1);
            _virtualTrackpadY = Math.Clamp(_virtualTrackpadY + (rawMouse.lLastY * RelativeMouseScale), 0, 1);
            return (_virtualTrackpadX, _virtualTrackpadY, "relative-virtualized");
        }

        return (_virtualTrackpadX, _virtualTrackpadY, "virtual-hold");
    }

    private void RegisterRawDevices(IntPtr hwnd)
    {
        var devices = new[]
        {
            new RAWINPUTDEVICE
            {
                usUsagePage = HidUsagePageDigitizer,
                usUsage = HidUsageTouchPad,
                dwFlags = RidevInputSink | RidevDevNotify,
                hwndTarget = hwnd
            },
            new RAWINPUTDEVICE
            {
                usUsagePage = HidUsagePageDigitizer,
                usUsage = HidUsageTouchScreen,
                dwFlags = RidevInputSink | RidevDevNotify,
                hwndTarget = hwnd
            },
            new RAWINPUTDEVICE
            {
                usUsagePage = HidUsagePageDigitizer,
                usUsage = 0,
                dwFlags = RidevInputSink | RidevDevNotify | RidevPageOnly,
                hwndTarget = hwnd
            },
            new RAWINPUTDEVICE
            {
                usUsagePage = GenericUsagePage,
                usUsage = GenericUsageMouse,
                dwFlags = RidevInputSink | RidevDevNotify,
                hwndTarget = hwnd
            }
        };

        if (!RegisterRawInputDevices(devices, (uint)devices.Length, (uint)Marshal.SizeOf<RAWINPUTDEVICE>()))
        {
            throw new InvalidOperationException($"RegisterRawInputDevices failed: {Marshal.GetLastWin32Error()}");
        }
    }

    private bool EnumerateAndMatchDevices()
    {
        uint deviceCount = 0;
        var listSize = (uint)Marshal.SizeOf<RAWINPUTDEVICELIST>();
        _ = GetRawInputDeviceList(null, ref deviceCount, listSize);
        if (deviceCount == 0)
        {
            _logger.Event("input.raw", "device-list-empty", new { reasonCode = "DEVICE_NOT_ACTIVE" }, level: "WARN");
            return false;
        }

        var deviceList = new RAWINPUTDEVICELIST[deviceCount];
        if (GetRawInputDeviceList(deviceList, ref deviceCount, listSize) == uint.MaxValue)
        {
            throw new InvalidOperationException($"GetRawInputDeviceList failed: {Marshal.GetLastWin32Error()}");
        }

        var hasVidPidFilter = _config.Device.VendorId.HasValue && _config.Device.ProductId.HasValue;
        var expectedVid = _config.Device.VendorId;
        var expectedPid = _config.Device.ProductId;
        var selectedPath = _config.Device.SelectedDevicePath;
        var selectedExplicit = !string.IsNullOrWhiteSpace(selectedPath);
        var selectedVidPid = ExtractVidPidKey(selectedPath);
        var matchedAny = !hasVidPidFilter && !selectedExplicit;
        _selectedPathAvailable = false;
        _selectedFallbackVidPid = selectedVidPid;
        _selectedDeviceInstanceKey = ExtractDeviceInstanceKey(selectedPath);
        _runtimeSelectedPath = null;
        _knownDevices.Clear();
        _devicePathByHandle.Clear();
        var temp = new List<(RAWINPUTDEVICELIST device, string name, int? vid, int? pid, RID_DEVICE_INFO info)>();
        foreach (var device in deviceList)
        {
            if (device.dwType != RimTypeHid && device.dwType != RimTypeMouse)
            {
                continue;
            }

            var name = GetDeviceName(device.hDevice);
            var vid = ParseHexComponent(name, "VID_");
            var pid = ParseHexComponent(name, "PID_");
            var info = GetDeviceInfo(device.hDevice);
            temp.Add((device, name, vid, pid, info));
        }

        foreach (var item in temp)
        {
            var device = item.device;
            var name = item.name;
            var vid = item.vid;
            var pid = item.pid;
            var info = item.info;
            var matched = !hasVidPidFilter ||
                          (vid.HasValue && pid.HasValue && expectedVid == vid && expectedPid == pid);
            var exactSelected = selectedExplicit &&
                                string.Equals(name, selectedPath, StringComparison.OrdinalIgnoreCase);
            if (exactSelected)
            {
                _selectedPathAvailable = true;
            }

            var fallbackMatch = !exactSelected &&
                                selectedVidPid is not null &&
                                ExtractVidPidKey(name) is { } sourceVidPid &&
                                string.Equals(sourceVidPid, selectedVidPid, StringComparison.OrdinalIgnoreCase);
            var instanceMatch = !exactSelected &&
                                _selectedDeviceInstanceKey is not null &&
                                ExtractDeviceInstanceKey(name) is { } sourceInstanceKey &&
                                string.Equals(sourceInstanceKey, _selectedDeviceInstanceKey, StringComparison.OrdinalIgnoreCase);
            var friendlyName = BuildFriendlyName(name, device.dwType, info, vid, pid);
            ushort? usagePage = null;
            ushort? usage = null;
            if (device.dwType == RimTypeHid)
            {
                usagePage = info.hid.usUsagePage;
                usage = info.hid.usUsage;
            }

            _knownDevices.Add(new TouchInputDeviceInfo(
                friendlyName,
                name,
                device.hDevice.ToInt64(),
                (int)device.dwType,
                usagePage,
                usage,
                vid,
                pid));
            _devicePathByHandle[device.hDevice] = name;

            _logger.Event("input.raw", "device-enumerated", new
            {
                handle = device.hDevice.ToInt64(),
                type = device.dwType,
                name,
                friendlyName,
                usagePage,
                usage,
                vid,
                pid,
                matched,
                exactSelected,
                instanceMatch,
                fallbackMatch
            }, level: "DEBUG");

            if (exactSelected || instanceMatch || fallbackMatch || matched)
            {
                matchedAny = true;
            }
        }

        if (!matchedAny)
        {
            if (!selectedExplicit && TryAutoSelectTrackpad(temp, out var autoSelected))
            {
                _runtimeSelectedPath = autoSelected;
                _selectedFallbackVidPid = ExtractVidPidKey(_runtimeSelectedPath);
                _selectedDeviceInstanceKey = ExtractDeviceInstanceKey(_runtimeSelectedPath);
                matchedAny = true;
                _logger.Event("input.raw", "device-auto-selected", new
                {
                    selectedDevice = _runtimeSelectedPath,
                    fallbackVidPid = _selectedFallbackVidPid
                }, level: "WARN");
            }
        }

        if (!matchedAny)
        {
            _logger.Event("input.raw", "device-match-failed", new
            {
                reasonCode = "DEVICE_NOT_ACTIVE",
                selectedDevice = _config.Device.SelectedDevicePath,
                _config.Device.VendorId,
                _config.Device.ProductId
            }, level: "WARN");
        }
        else
        {
            _logger.Event("input.raw", "device-match-ok", new
            {
                selectedDevice = _config.Device.SelectedDevicePath,
                _selectedPathAvailable,
                fallbackVidPid = _selectedFallbackVidPid,
                _config.Device.VendorId,
                _config.Device.ProductId
            });
        }

        return matchedAny;
    }

    public IReadOnlyList<TouchInputDeviceInfo> GetDevices()
    {
        if (_knownDevices.Count == 0)
        {
            _ = EnumerateAndMatchDevices();
        }

        return _knownDevices.ToArray();
    }

    private bool TryMatchSelectedDevice(string sourcePath, out string reasonCode)
    {
        var selected = _config.Device.SelectedDevicePath;
        if (string.IsNullOrWhiteSpace(selected))
        {
            selected = _runtimeSelectedPath;
        }

        if (string.IsNullOrWhiteSpace(selected))
        {
            reasonCode = "NONE";
            return true;
        }

        if (string.Equals(sourcePath, selected, StringComparison.OrdinalIgnoreCase))
        {
            reasonCode = "NONE";
            return true;
        }

        var selectedInstanceKey = _selectedDeviceInstanceKey ?? ExtractDeviceInstanceKey(selected);
        var sourceInstanceKey = ExtractDeviceInstanceKey(sourcePath);
        if (selectedInstanceKey is not null &&
            sourceInstanceKey is not null &&
            string.Equals(selectedInstanceKey, sourceInstanceKey, StringComparison.OrdinalIgnoreCase))
        {
            reasonCode = "NONE";
            return true;
        }

        var selectedKey = _selectedFallbackVidPid ?? ExtractVidPidKey(selected);
        var sourceKey = ExtractVidPidKey(sourcePath);
        if (!_selectedPathAvailable && selectedKey is not null && sourceKey is not null)
        {
            var matchedByVidPid = string.Equals(selectedKey, sourceKey, StringComparison.OrdinalIgnoreCase);
            if (matchedByVidPid)
            {
                reasonCode = "NONE";
                return true;
            }
        }

        if (selectedKey is null || sourceKey is null)
        {
            reasonCode = "DEVICE_NOT_ACTIVE";
            return false;
        }

        reasonCode = "DEVICE_MISMATCH";
        return false;
    }

    private static bool TryAutoSelectTrackpad(
        List<(RAWINPUTDEVICELIST device, string name, int? vid, int? pid, RID_DEVICE_INFO info)> candidates,
        out string selectedPath)
    {
        var preferred = candidates
            .OrderByDescending(item => item.vid == 0x05AC && item.pid == 0x0265)
            .ThenByDescending(item => item.device.dwType == RimTypeHid &&
                                      item.info.hid.usUsagePage == HidUsagePageDigitizer &&
                                      item.info.hid.usUsage == HidUsageTouchPad)
            .ThenByDescending(item => item.name.Contains("TOUCHPAD", StringComparison.OrdinalIgnoreCase) ||
                                      item.name.Contains("TRACKPAD", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(item => item.device.dwType == RimTypeMouse && item.vid == 0x05AC)
            .FirstOrDefault();

        if (string.IsNullOrWhiteSpace(preferred.name))
        {
            selectedPath = string.Empty;
            return false;
        }

        selectedPath = preferred.name;
        return true;
    }

    private string ResolveDevicePath(IntPtr handle)
    {
        if (_devicePathByHandle.TryGetValue(handle, out var path))
        {
            return path;
        }

        var resolved = GetDeviceName(handle);
        _devicePathByHandle[handle] = resolved;
        return resolved;
    }

    private static int? ParseHexComponent(string text, string marker)
    {
        var index = text.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (index < 0 || text.Length < index + marker.Length + 4)
        {
            return null;
        }

        var hex = text.Substring(index + marker.Length, 4);
        if (!int.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out var value))
        {
            return null;
        }

        return value;
    }

    private static string? ExtractVidPidKey(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var vid = ParseHexComponent(path, "VID_");
        var pid = ParseHexComponent(path, "PID_");
        if (!vid.HasValue || !pid.HasValue)
        {
            return null;
        }

        return $"{vid.Value:X4}:{pid.Value:X4}";
    }

    private static string? ExtractDeviceInstanceKey(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var normalized = path.Trim();
        var guidStart = normalized.IndexOf("#{", StringComparison.OrdinalIgnoreCase);
        if (guidStart >= 0)
        {
            normalized = normalized.Substring(0, guidStart);
        }

        var hashIndex = normalized.LastIndexOf('#');
        if (hashIndex > 0)
        {
            normalized = normalized.Substring(0, hashIndex);
        }

        normalized = System.Text.RegularExpressions.Regex.Replace(
            normalized,
            @"&Col[0-9A-F]{2}",
            string.Empty,
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        return normalized;
    }

    private static string GetDeviceName(IntPtr deviceHandle)
    {
        uint size = 0;
        _ = GetRawInputDeviceInfo(deviceHandle, RidiDeviceName, IntPtr.Zero, ref size);
        if (size == 0)
        {
            return "<unknown>";
        }

        var buffer = Marshal.AllocHGlobal((int)size * sizeof(char));
        try
        {
            if (GetRawInputDeviceInfo(deviceHandle, RidiDeviceName, buffer, ref size) <= 0)
            {
                return "<unknown>";
            }

            return Marshal.PtrToStringUni(buffer) ?? "<unknown>";
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static string BuildFriendlyName(string path, uint deviceType, RID_DEVICE_INFO info, int? vid, int? pid)
    {
        var vendor = vid switch
        {
            0x05AC => "Apple",
            0x1532 => "Razer",
            0x1038 => "SteelSeries",
            0x048D => "Holtek",
            _ => "Unknown"
        };

        var usageText = GetUsageLabel(deviceType, info);
        var product = (vid, pid, usageText) switch
        {
            (0x05AC, 0x0265, _) => "Magic Trackpad",
            (_, _, "Mouse input") => "Mouse",
            (_, _, "Touchscreen") => "Touchscreen",
            (_, _, "Touchpad") => "Touchpad",
            _ => "Input Device"
        };

        return $"{vendor} {product} ({usageText})";
    }

    private static string GetUsageLabel(uint deviceType, RID_DEVICE_INFO info)
    {
        if (deviceType == RimTypeMouse)
        {
            return "Mouse input";
        }

        if (deviceType == RimTypeHid)
        {
            return (info.hid.usUsagePage, info.hid.usUsage) switch
            {
                (HidUsagePageDigitizer, HidUsageTouchPad) => "Touchpad",
                (HidUsagePageDigitizer, HidUsageTouchScreen) => "Touchscreen",
                _ => $"HID {info.hid.usUsagePage:X2}/{info.hid.usUsage:X2}"
            };
        }

        return $"Type {deviceType}";
    }

    private static RID_DEVICE_INFO GetDeviceInfo(IntPtr deviceHandle)
    {
        var info = new RID_DEVICE_INFO
        {
            cbSize = (uint)Marshal.SizeOf<RID_DEVICE_INFO>()
        };
        var size = info.cbSize;
        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            Marshal.StructureToPtr(info, buffer, false);
            var result = GetRawInputDeviceInfo(deviceHandle, RidiDeviceInfo, buffer, ref size);
            if (result == uint.MaxValue)
            {
                return info;
            }

            return Marshal.PtrToStructure<RID_DEVICE_INFO>(buffer);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private sealed class RawInputWindow : NativeWindow
    {
        private readonly RawInputTouchInputProvider _owner;

        public RawInputWindow(RawInputTouchInputProvider owner)
        {
            _owner = owner;
        }

        public void EnsureHandleCreated()
        {
            if (Handle != IntPtr.Zero)
            {
                return;
            }

            var createParams = new CreateParams
            {
                Caption = "TrackDeckRawInputSink",
                Parent = (IntPtr)(-3)
            };
            CreateHandle(createParams);
        }

        public void Destroy()
        {
            if (Handle != IntPtr.Zero)
            {
                DestroyHandle();
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WmInput)
            {
                _owner.HandleInputMessage(m.LParam);
            }
            else if (m.Msg == WmInputDeviceChange)
            {
                _owner.HandleDeviceChangeMessage(m.WParam, m.LParam);
            }

            base.WndProc(ref m);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTDEVICE
    {
        public ushort usUsagePage;
        public ushort usUsage;
        public uint dwFlags;
        public IntPtr hwndTarget;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTDEVICELIST
    {
        public IntPtr hDevice;
        public uint dwType;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTHEADER
    {
        public int dwType;
        public int dwSize;
        public IntPtr hDevice;
        public IntPtr wParam;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWHID
    {
        public int dwSizeHid;
        public int dwCount;
        public byte bRawData;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWMOUSE
    {
        public ushort usFlags;
        public uint ulButtons;
        public uint ulRawButtons;
        public int lLastX;
        public int lLastY;
        public uint ulExtraInformation;

        public ushort usButtonFlags => (ushort)(ulButtons & 0xFFFF);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RID_DEVICE_INFO
    {
        public uint cbSize;
        public uint dwType;
        public RID_DEVICE_INFO_UNION union;
        public RID_DEVICE_INFO_HID hid => union.hid;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct RID_DEVICE_INFO_UNION
    {
        [FieldOffset(0)]
        public RID_DEVICE_INFO_MOUSE mouse;

        [FieldOffset(0)]
        public RID_DEVICE_INFO_HID hid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RID_DEVICE_INFO_MOUSE
    {
        public uint dwId;
        public uint dwNumberOfButtons;
        public uint dwSampleRate;
        public bool fHasHorizontalWheel;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RID_DEVICE_INFO_HID
    {
        public uint dwVendorId;
        public uint dwProductId;
        public uint dwVersionNumber;
        public ushort usUsagePage;
        public ushort usUsage;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterRawInputDevices(
        [In] RAWINPUTDEVICE[] pRawInputDevices,
        uint uiNumDevices,
        uint cbSize);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetRawInputData(
        IntPtr hRawInput,
        uint uiCommand,
        IntPtr pData,
        ref uint pcbSize,
        uint cbSizeHeader);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetRawInputDeviceList(
        [In, Out] RAWINPUTDEVICELIST[]? pRawInputDeviceList,
        ref uint puiNumDevices,
        uint cbSize);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetRawInputDeviceInfo(
        IntPtr hDevice,
        uint uiCommand,
        IntPtr pData,
        ref uint pcbSize);
}
