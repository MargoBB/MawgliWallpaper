using System.ComponentModel;
using System.Runtime.InteropServices;

namespace MawgliWallpaper.Runtime.Platform.Windows;

internal static class WindowsInterop
{
    internal const int GwlStyle = -16; internal const long WsChild = 0x40000000L; internal const long WsPopup = 0x80000000L;
    internal delegate bool EnumWindowsProc(nint hwnd, nint state);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] internal static extern nint FindWindow(string? className, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] internal static extern nint FindWindowEx(nint parent, nint after, string? className, string? title);
    [DllImport("user32.dll", SetLastError = true)] internal static extern bool EnumWindows(EnumWindowsProc callback, nint state);
    [DllImport("user32.dll", SetLastError = true)] internal static extern nint SendMessageTimeout(nint hwnd, uint message, nint wParam, nint lParam, uint flags, uint timeout, out nint result);
    [DllImport("user32.dll", SetLastError = true)] internal static extern nint SetParent(nint child, nint parent);
    [DllImport("user32.dll", SetLastError = true)] internal static extern nint GetParent(nint child);
    [DllImport("user32.dll", SetLastError = true)] internal static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)] internal static extern nint GetWindowLongPtr(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)] internal static extern nint SetWindowLongPtr(nint hwnd, int index, nint value);
    [DllImport("user32.dll", SetLastError = true)] internal static extern bool GetWindowRect(nint hwnd, out NativeRect rect);
    [DllImport("user32.dll", SetLastError = true)] internal static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);
    [DllImport("kernel32.dll")] internal static extern void SetLastError(uint error);
    internal static void EnsureOwnedWindow(nint hwnd)
    {
        GetWindowThreadProcessId(hwnd, out var owner);
        if (owner != (uint)Environment.ProcessId) throw new InvalidOperationException($"Refusing to modify HWND 0x{hwnd:X}: it is not owned by this Runtime process.");
    }
    internal static InvalidOperationException Win32Failure(string operation)
    {
        var code = Marshal.GetLastWin32Error(); return new($"{operation} failed. Win32Error={code}: {new Win32Exception(code).Message}");
    }
    [StructLayout(LayoutKind.Sequential)] internal struct NativeRect { internal int Left, Top, Right, Bottom; }
}
