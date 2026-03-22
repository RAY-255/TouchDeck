using System.Runtime.InteropServices;

namespace TrackDeck.Input;

/// <summary>Immutable snapshot of a discovered Raw Input HID device.</summary>
public sealed record HidDeviceInfo(
    IntPtr Handle,
    string DeviceName,
    int? VendorId,
    int? ProductId,
    ushort UsagePage,
    ushort Usage,
    bool IsTouchpad);

/// <summary>
/// Enumerates all Raw Input HID devices. Used by ControlPanelForm to let the
/// user pick a specific trackpad, and by RawInputTouchInputProvider for auto-detection.
/// </summary>
public static class DeviceEnumerator
{
    private const int RimTypeHid = 2;
    private const uint RidiDeviceName = 0x20000007;
    private const uint RidiDeviceInfo = 0x2000000B;
    private const ushort HidUsagePageDigitizer = 0x0D;
    private const ushort HidUsageTouchPad = 0x05;
    private const ushort HidUsageTouchScreen = 0x04;

    public static IReadOnlyList<HidDeviceInfo> EnumerateHidDevices()
    {
        uint deviceCount = 0;
        var listSize = (uint)Marshal.SizeOf<RAWINPUTDEVICELIST>();
        _ = GetRawInputDeviceList(null, ref deviceCount, listSize);
        if (deviceCount == 0) return [];

        var deviceList = new RAWINPUTDEVICELIST[deviceCount];
        if (GetRawInputDeviceList(deviceList, ref deviceCount, listSize) == uint.MaxValue) return [];

        var result = new List<HidDeviceInfo>();
        foreach (var d in deviceList)
        {
            if (d.dwType != RimTypeHid) continue;

            var name = GetDeviceName(d.hDevice);
            var vid = ParseHexComponent(name, "VID_");
            var pid = ParseHexComponent(name, "PID_");
            var (usagePage, usage) = GetDeviceUsage(d.hDevice);
            var isTouchpad = usagePage == HidUsagePageDigitizer &&
                             (usage == HidUsageTouchPad || usage == HidUsageTouchScreen);

            result.Add(new HidDeviceInfo(d.hDevice, name, vid, pid, usagePage, usage, isTouchpad));
        }

        return result;
    }

    /// <summary>Returns a human-readable display name derived from the HID device path.</summary>
    public static string FriendlyName(HidDeviceInfo d)
    {
        var upper = d.DeviceName.ToUpperInvariant();

        if (upper.Contains("VID_05AC")) return "Apple Magic Trackpad";
        if (upper.Contains("VID_046D")) return "Logitech Trackpad";
        if (upper.Contains("VID_04F3")) return "ELAN Precision Touchpad";
        if (upper.Contains("VID_06CB")) return "Synaptics Touchpad";
        if (upper.Contains("VID_044E")) return "Alps Touchpad";
        if (upper.Contains("VID_04CA")) return "LiteOn Precision Touchpad";
        if (upper.Contains("VID_2808")) return "Cirque Touchpad";

        if (d.VendorId.HasValue && d.ProductId.HasValue)
            return $"HID Device (VID {d.VendorId:X4} / PID {d.ProductId:X4})";

        return "Unknown HID Device";
    }

    internal static int? ParseHexComponent(string text, string marker)
    {
        var index = text.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (index < 0 || text.Length < index + marker.Length + 4) return null;
        var hex = text.Substring(index + marker.Length, 4);
        return int.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out var value)
            ? value : null;
    }

    private static string GetDeviceName(IntPtr h)
    {
        uint size = 0;
        _ = GetRawInputDeviceInfo(h, RidiDeviceName, IntPtr.Zero, ref size);
        if (size == 0) return "<unknown>";
        var buf = Marshal.AllocHGlobal((int)size * sizeof(char));
        try
        {
            return GetRawInputDeviceInfo(h, RidiDeviceName, buf, ref size) <= 0
                ? "<unknown>"
                : Marshal.PtrToStringUni(buf) ?? "<unknown>";
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    private static (ushort usagePage, ushort usage) GetDeviceUsage(IntPtr h)
    {
        uint size = (uint)Marshal.SizeOf<RID_DEVICE_INFO>();
        var buf = Marshal.AllocHGlobal((int)size);
        try
        {
            Marshal.WriteInt32(buf, (int)size);
            if (GetRawInputDeviceInfo(h, RidiDeviceInfo, buf, ref size) <= 0) return (0, 0);
            var info = Marshal.PtrToStructure<RID_DEVICE_INFO>(buf);
            return info.dwType != RimTypeHid ? ((ushort)0, (ushort)0) : (info.hid.usUsagePage, info.hid.usUsage);
        }
        catch { return (0, 0); }
        finally { Marshal.FreeHGlobal(buf); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTDEVICELIST { public IntPtr hDevice; public uint dwType; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RID_DEVICE_INFO_HID
    {
        public uint dwVendorId; public uint dwProductId; public uint dwVersionNumber;
        public ushort usUsagePage; public ushort usUsage;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RID_DEVICE_INFO
    {
        public uint cbSize; public uint dwType;
        private uint _r0, _r1, _r2, _r3, _r4, _r5, _r6;
        public RID_DEVICE_INFO_HID hid;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetRawInputDeviceList(
        [In, Out] RAWINPUTDEVICELIST[]? pRawInputDeviceList, ref uint puiNumDevices, uint cbSize);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetRawInputDeviceInfo(
        IntPtr hDevice, uint uiCommand, IntPtr pData, ref uint pcbSize);
}
