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

    private readonly IAppLogger _logger;
    private readonly RawInputWindow _window;
    private AppConfig _config = new();
    private bool _running;
    private bool _touchActive;
    private double _lastX = 0.5;
    private double _lastY = 0.5;
    private bool _mouseAwaitingUp;
    private double _mouseDownX;
    private double _mouseDownY;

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
        var matched = EnumerateAndMatchDevices();
        if (!matched)
        {
            throw new InvalidOperationException("RawInput device match failed.");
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
            if (header.dwType == RimTypeHid)
            {
                HandleHidInput(buffer, header);
                return;
            }

            if (header.dwType == RimTypeMouse)
            {
                HandleMouseInput(buffer, header);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private void HandleDeviceChangeMessage(IntPtr wParam, IntPtr lParam)
    {
        _logger.Event("input.raw", "device-change", new
        {
            wParam = wParam.ToInt64(),
            device = lParam.ToInt64()
        }, level: "DEBUG");
    }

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

        EmitTouchFrame(
            source: "raw-hid",
            x: x,
            y: y,
            contactCount: contactCount,
            parser: parser);
    }

    private void HandleMouseInput(IntPtr rawInputBuffer, RAWINPUTHEADER header)
    {
        var mousePtr = rawInputBuffer + Marshal.SizeOf<RAWINPUTHEADER>();
        var rawMouse = Marshal.PtrToStructure<RAWMOUSE>(mousePtr);
        var buttonFlags = rawMouse.usButtonFlags;
        if ((buttonFlags & (RiMouseLeftButtonDown | RiMouseLeftButtonUp)) == 0)
        {
            return;
        }

        var isDown = (buttonFlags & RiMouseLeftButtonDown) != 0;
        var isUp = (buttonFlags & RiMouseLeftButtonUp) != 0;
        var (x, y) = ReadCursorAsNormalized();
        _lastX = x;
        _lastY = y;

        _logger.Event("input.raw", "mouse-button-frame", new
        {
            device = header.hDevice.ToInt64(),
            isDown,
            isUp,
            x,
            y
        }, level: "DEBUG");

        if (isDown)
        {
            _mouseAwaitingUp = true;
            _mouseDownX = x;
            _mouseDownY = y;
            FrameReceived?.Invoke(this, new TouchFrame(
                DateTimeOffset.Now,
                IsTouchDown: true,
                IsTouchUp: false,
                ContactCount: 1,
                Contacts: [new TouchPointData(1, x, y)]));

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
                    x = _mouseDownX,
                    y = _mouseDownY
                }, level: "DEBUG");

                FrameReceived?.Invoke(this, new TouchFrame(
                    DateTimeOffset.Now,
                    IsTouchDown: false,
                    IsTouchUp: true,
                    ContactCount: 1,
                    Contacts: [new TouchPointData(1, _mouseDownX, _mouseDownY)]));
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
                Contacts: [new TouchPointData(1, _lastX, _lastY)]));
        }
    }

    private void EmitTouchFrame(string source, double x, double y, int contactCount, string parser)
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

        FrameReceived?.Invoke(this, new TouchFrame(
            DateTimeOffset.Now,
            IsTouchDown: isDown,
            IsTouchUp: isUp,
            ContactCount: Math.Max(contactCount, isUp ? 1 : 0),
            Contacts: [new TouchPointData(1, x, y)]));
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

    private (double x, double y) ReadCursorAsNormalized()
    {
        var position = Cursor.Position;
        var bounds = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
        var x = Math.Clamp((double)(position.X - bounds.Left) / bounds.Width, 0, 1);
        var y = Math.Clamp((double)(position.Y - bounds.Top) / bounds.Height, 0, 1);
        return (x, y);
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
        var matchedAny = !hasVidPidFilter;
        foreach (var device in deviceList)
        {
            if (device.dwType != RimTypeHid && device.dwType != RimTypeMouse)
            {
                continue;
            }

            var name = GetDeviceName(device.hDevice);
            var vid = ParseHexComponent(name, "VID_");
            var pid = ParseHexComponent(name, "PID_");
            var matched = !hasVidPidFilter ||
                          (vid.HasValue && pid.HasValue && expectedVid == vid && expectedPid == pid);

            _logger.Event("input.raw", "device-enumerated", new
            {
                handle = device.hDevice.ToInt64(),
                type = device.dwType,
                name,
                vid,
                pid,
                matched
            }, level: "DEBUG");

            if (matched)
            {
                matchedAny = true;
            }
        }

        if (!matchedAny)
        {
            _logger.Event("input.raw", "device-match-failed", new
            {
                reasonCode = "DEVICE_NOT_ACTIVE",
                _config.Device.VendorId,
                _config.Device.ProductId
            }, level: "WARN");
        }
        else
        {
            _logger.Event("input.raw", "device-match-ok", new
            {
                _config.Device.VendorId,
                _config.Device.ProductId
            });
        }

        return matchedAny;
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
