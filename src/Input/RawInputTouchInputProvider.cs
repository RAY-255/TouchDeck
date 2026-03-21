using System.Runtime.InteropServices;
using TrackDeck.Configuration;
using TrackDeck.Core;
using System.Windows.Forms;

namespace TrackDeck.Input;

public sealed class RawInputTouchInputProvider : ITouchInputProvider
{
    // WM messages
    private const int WmInput = 0x00FF;
    private const int WmInputDeviceChange = 0x00FE;

    // GetRawInputData command
    private const uint RidInput = 0x10000003;

    // GetRawInputDeviceInfo command
    private const uint RidiDeviceName = 0x20000007;
    private const uint RidiDeviceInfo = 0x2000000B;

    // Device types
    private const int RimTypeMouse = 0;
    private const int RimTypeHid = 2;

    // HID usage pages / usages
    private const ushort HidUsagePageDigitizer = 0x0D;
    private const ushort HidUsageTouchPad = 0x05;
    private const ushort HidUsageTouchScreen = 0x04;

    // Registration flags
    private const uint RidevInputSink = 0x00000100;
    private const uint RidevDevNotify = 0x00002000;

    /// <summary>
    /// RIDEV_NOLEGACY: prevents the device from generating legacy HID / mouse messages.
    /// With this flag the trackpad reports arrive ONLY as WM_INPUT — the system cursor
    /// is never moved by the device.
    /// </summary>
    private const uint RidevNoLegacy = 0x00000030;

    private readonly IAppLogger _logger;
    private readonly RawInputWindow _window;

    private AppConfig _config = new();
    private bool _running;

    // Touch state
    private bool _touchActive;
    private double _lastX = 0.5;
    private double _lastY = 0.5;
    private int _lastContactCount;

    // Device targeting – set during Start(), used to filter WM_INPUT events
    private IntPtr _targetDeviceHandle = IntPtr.Zero;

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
        _logger.Event("input.raw", "config-applied", new
        {
            config.Device.VendorId,
            config.Device.ProductId,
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

        _targetDeviceHandle = DiscoverTargetDevice();
        if (_targetDeviceHandle == IntPtr.Zero && (_config.Device.VendorId.HasValue || _config.Device.ProductId.HasValue))
        {
            throw new InvalidOperationException(
                $"Trackpad VID={_config.Device.VendorId:X4} PID={_config.Device.ProductId:X4} not found.");
        }

        _running = true;
        _logger.Event("input.raw", "started", new
        {
            hwnd = _window.Handle.ToInt64(),
            targetDevice = _targetDeviceHandle.ToInt64()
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

    // -------------------------------------------------------------------------
    // WM_INPUT processing
    // -------------------------------------------------------------------------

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

            // Filter: only process events from the target device (when one is pinned).
            if (_targetDeviceHandle != IntPtr.Zero && header.hDevice != _targetDeviceHandle)
            {
                return;
            }

            if (header.dwType == RimTypeHid)
            {
                HandleHidInput(buffer, header);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private void HandleDeviceChangeMessage(IntPtr wParam, IntPtr lParam)
    {
        const int GidevArrival = 1;
        _logger.Event("input.raw", "device-change", new
        {
            wParam = wParam.ToInt64(),
            device = lParam.ToInt64()
        }, level: "DEBUG");

        // If our target device was unplugged, re-discover on next arrival.
        if (wParam.ToInt32() == GidevArrival && _targetDeviceHandle == IntPtr.Zero)
        {
            _targetDeviceHandle = DiscoverTargetDevice();
        }
    }

    // -------------------------------------------------------------------------
    // HID report parsing
    // -------------------------------------------------------------------------

    private void HandleHidInput(IntPtr rawInputBuffer, RAWINPUTHEADER header)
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
                totalBytes
            }, level: "DEBUG");
            return;
        }

        EmitTouchFrame("raw-hid", x, y, contactCount, parser);
    }

    // -------------------------------------------------------------------------
    // Frame emission
    // -------------------------------------------------------------------------

    private void EmitTouchFrame(string source, double x, double y, int contactCount, string parser)
    {
        var isDown = contactCount > 0 && !_touchActive;
        var isUp = contactCount == 0 && _touchActive;

        if (contactCount > 0)
        {
            _touchActive = true;
            _lastX = x;
            _lastY = y;
            _lastContactCount = contactCount;
        }

        if (isUp)
        {
            _touchActive = false;
            x = _lastX;
            y = _lastY;
        }

        // Emit contact count preserved at lift time so gesture engine knows if it
        // was a single-finger or multi-finger gesture.
        var emitContactCount = isUp ? _lastContactCount : contactCount;

        // Emit for: first touch, lift, or any multi-contact move frame
        // (multi-contact moves are needed for swipe tracking in GestureEngine).
        var isMultiMove = !isDown && !isUp && contactCount >= 2 && _touchActive;

        if (_config.Behavior.LogRawInput || _config.Behavior.DebugEnabled)
        {
            _logger.Event("input.raw", "touch-frame", new
            {
                source,
                parser,
                isDown,
                isUp,
                isMultiMove,
                contactCount,
                x,
                y
            }, level: "DEBUG");
        }

        if (!isDown && !isUp && !isMultiMove)
        {
            return;
        }

        FrameReceived?.Invoke(this, new TouchFrame(
            DateTimeOffset.Now,
            IsTouchDown: isDown,
            IsTouchUp: isUp,
            ContactCount: emitContactCount,
            Contacts: [new TouchPointData(1, x, y)]));
    }

    // -------------------------------------------------------------------------
    // Generic HID report parser (heuristic)
    // -------------------------------------------------------------------------

    private bool TryParseGenericTouch(byte[] rawData, out double x, out double y,
        out int contactCount, out string parser)
    {
        x = 0;
        y = 0;
        contactCount = 0;
        parser = "none";

        // Heuristic A: optional report-ID byte, then two u16 coords + optional contact byte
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

        // Heuristic B: three u8 bytes: x, y, contact-flag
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

    // -------------------------------------------------------------------------
    // Device discovery
    // -------------------------------------------------------------------------

    /// <summary>
    /// Enumerates all Raw Input devices. Returns the handle of the target device:
    /// – If VID+PID are configured, returns that specific device's handle.
    /// – If no VID+PID, returns the first HID touchpad found (usage page 0x0D).
    /// Logs all touchpad candidates to help the user configure VID/PID.
    /// </summary>
    private IntPtr DiscoverTargetDevice()
    {
        uint deviceCount = 0;
        var listSize = (uint)Marshal.SizeOf<RAWINPUTDEVICELIST>();
        _ = GetRawInputDeviceList(null, ref deviceCount, listSize);
        if (deviceCount == 0)
        {
            _logger.Event("input.raw", "device-list-empty", new { reasonCode = "NO_DEVICES" }, level: "WARN");
            return IntPtr.Zero;
        }

        var deviceList = new RAWINPUTDEVICELIST[deviceCount];
        if (GetRawInputDeviceList(deviceList, ref deviceCount, listSize) == uint.MaxValue)
        {
            _logger.Warn($"GetRawInputDeviceList failed: {Marshal.GetLastWin32Error()}");
            return IntPtr.Zero;
        }

        var hasVidPidFilter = _config.Device.VendorId.HasValue && _config.Device.ProductId.HasValue;
        IntPtr firstTouchpad = IntPtr.Zero;

        foreach (var device in deviceList)
        {
            if (device.dwType != RimTypeHid)
            {
                continue;
            }

            var name = GetDeviceName(device.hDevice);
            var vid = ParseHexComponent(name, "VID_");
            var pid = ParseHexComponent(name, "PID_");

            // Try to read the HID usage page from device info
            var (usagePage, usage) = GetDeviceUsage(device.hDevice);
            var isTouchpad = usagePage == HidUsagePageDigitizer &&
                             (usage == HidUsageTouchPad || usage == HidUsageTouchScreen);

            _logger.Event("input.raw", "device-enumerated", new
            {
                handle = device.hDevice.ToInt64(),
                name,
                vid = vid.HasValue ? $"0x{vid:X4}" : null,
                pid = pid.HasValue ? $"0x{pid:X4}" : null,
                usagePage = $"0x{usagePage:X2}",
                usage = $"0x{usage:X2}",
                isTouchpad
            });

            if (isTouchpad)
            {
                if (hasVidPidFilter)
                {
                    if (vid == _config.Device.VendorId && pid == _config.Device.ProductId)
                    {
                        _logger.Event("input.raw", "device-matched", new
                        {
                            handle = device.hDevice.ToInt64(),
                            name,
                            vid = $"0x{vid:X4}",
                            pid = $"0x{pid:X4}"
                        });
                        return device.hDevice;
                    }
                }
                else if (firstTouchpad == IntPtr.Zero)
                {
                    firstTouchpad = device.hDevice;
                }
            }
        }

        if (!hasVidPidFilter && firstTouchpad != IntPtr.Zero)
        {
            _logger.Event("input.raw", "device-auto-selected", new
            {
                handle = firstTouchpad.ToInt64(),
                hint = "Set device.vendorId + device.productId in appsettings.json for exact matching."
            });
            return firstTouchpad;
        }

        _logger.Event("input.raw", "device-not-found", new
        {
            reasonCode = hasVidPidFilter ? "VID_PID_NOT_FOUND" : "NO_TOUCHPAD_FOUND",
            _config.Device.VendorId,
            _config.Device.ProductId
        }, level: "WARN");

        return IntPtr.Zero;
    }

    // -------------------------------------------------------------------------
    // Raw Input device registration
    // -------------------------------------------------------------------------

    private void RegisterRawDevices(IntPtr hwnd)
    {
        // Register HID touchpad and touchscreen with RIDEV_NOLEGACY so Windows
        // never moves the system cursor from trackpad input — all data arrives
        // exclusively through WM_INPUT.
        var devices = new[]
        {
            new RAWINPUTDEVICE
            {
                usUsagePage = HidUsagePageDigitizer,
                usUsage = HidUsageTouchPad,
                dwFlags = RidevNoLegacy | RidevInputSink | RidevDevNotify,
                hwndTarget = hwnd
            },
            new RAWINPUTDEVICE
            {
                usUsagePage = HidUsagePageDigitizer,
                usUsage = HidUsageTouchScreen,
                dwFlags = RidevNoLegacy | RidevInputSink | RidevDevNotify,
                hwndTarget = hwnd
            }
        };

        if (!RegisterRawInputDevices(devices, (uint)devices.Length, (uint)Marshal.SizeOf<RAWINPUTDEVICE>()))
        {
            throw new InvalidOperationException(
                $"RegisterRawInputDevices failed: {Marshal.GetLastWin32Error()}");
        }
    }

    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------

    private static int? ParseHexComponent(string text, string marker)
    {
        var index = text.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (index < 0 || text.Length < index + marker.Length + 4)
        {
            return null;
        }

        var hex = text.Substring(index + marker.Length, 4);
        return int.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out var value)
            ? value
            : null;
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
            return GetRawInputDeviceInfo(deviceHandle, RidiDeviceName, buffer, ref size) <= 0
                ? "<unknown>"
                : Marshal.PtrToStringUni(buffer) ?? "<unknown>";
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static (ushort usagePage, ushort usage) GetDeviceUsage(IntPtr deviceHandle)
    {
        uint size = (uint)Marshal.SizeOf<RID_DEVICE_INFO>();
        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            // Write cbSize into the first DWORD of the structure as required by the API.
            Marshal.WriteInt32(buffer, (int)size);
            if (GetRawInputDeviceInfo(deviceHandle, RidiDeviceInfo, buffer, ref size) <= 0)
            {
                return (0, 0);
            }

            var info = Marshal.PtrToStructure<RID_DEVICE_INFO>(buffer);
            if (info.dwType != RimTypeHid)
            {
                return (0, 0);
            }

            return (info.hid.usUsagePage, info.hid.usUsage);
        }
        catch
        {
            return (0, 0);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    // -------------------------------------------------------------------------
    // Message-only window
    // -------------------------------------------------------------------------

    private sealed class RawInputWindow : NativeWindow
    {
        private readonly RawInputTouchInputProvider _owner;

        public RawInputWindow(RawInputTouchInputProvider owner) => _owner = owner;

        public void EnsureHandleCreated()
        {
            if (Handle != IntPtr.Zero)
            {
                return;
            }

            CreateHandle(new CreateParams
            {
                Caption = "TrackDeckRawInputSink",
                Parent = (IntPtr)(-3)
            });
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
            switch (m.Msg)
            {
                case WmInput:
                    _owner.HandleInputMessage(m.LParam);
                    break;
                case WmInputDeviceChange:
                    _owner.HandleDeviceChangeMessage(m.WParam, m.LParam);
                    break;
            }

            base.WndProc(ref m);
        }
    }

    // -------------------------------------------------------------------------
    // Win32 structures
    // -------------------------------------------------------------------------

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
    private struct RID_DEVICE_INFO_HID
    {
        public uint dwVendorId;
        public uint dwProductId;
        public uint dwVersionNumber;
        public ushort usUsagePage;
        public ushort usUsage;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RID_DEVICE_INFO
    {
        public uint cbSize;
        public uint dwType;

        // Union: for HID devices we only use the hid field.
        // Pad to the size of the largest union member (RAWMOUSE is 28 bytes on 64-bit).
        private uint _reserved0;
        private uint _reserved1;
        private uint _reserved2;
        private uint _reserved3;
        private uint _reserved4;
        private uint _reserved5;
        private uint _reserved6;

        public RID_DEVICE_INFO_HID hid;
    }

    // -------------------------------------------------------------------------
    // P/Invoke
    // -------------------------------------------------------------------------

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
