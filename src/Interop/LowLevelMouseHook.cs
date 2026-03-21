using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TrackDeck.Interop;

public sealed class LowLevelMouseHook : IDisposable
{
    private readonly IAppLogger _logger;
    private readonly HookProc _callback;
    private IntPtr _hookHandle;

    public LowLevelMouseHook(IAppLogger logger)
    {
        _logger = logger;
        _callback = HookCallback;
    }

    public void Enable()
    {
        if (_hookHandle != IntPtr.Zero)
        {
            return;
        }

        using var process = Process.GetCurrentProcess();
        using var module = process.MainModule;
        var moduleHandle = GetModuleHandle(module?.ModuleName);
        _hookHandle = SetWindowsHookEx(14, _callback, moduleHandle, 0);
        _logger.Info("Low-level mouse hook enabled.");
    }

    public void Disable()
    {
        if (_hookHandle == IntPtr.Zero)
        {
            return;
        }

        UnhookWindowsHookEx(_hookHandle);
        _hookHandle = IntPtr.Zero;
        _logger.Info("Low-level mouse hook disabled.");
    }

    private IntPtr HookCallback(int code, IntPtr wParam, IntPtr lParam)
    {
        const int WmMouseMove = 0x0200;

        if (code >= 0 && wParam == (IntPtr)WmMouseMove)
        {
            return 1;
        }

        return CallNextHookEx(_hookHandle, code, wParam, lParam);
    }

    public void Dispose()
    {
        Disable();
    }

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);
}
