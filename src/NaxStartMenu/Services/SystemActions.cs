using System.Diagnostics;
using Microsoft.Win32;

namespace NaxStartMenu.Services;

internal static class SystemActions
{
    /// <summary>Windows 11 centers the taskbar unless TaskbarAl is 0.</summary>
    public static bool IsTaskbarCentered()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
        return key?.GetValue("TaskbarAl") is not int value || value != 0;
    }

    public static void Lock() => NativeMethods.LockWorkStation();

    public static void SignOut() => NativeMethods.ExitWindowsEx(0 /* EWX_LOGOFF */, 0);

    public static void Sleep() => NativeMethods.SetSuspendState(false, false, false);

    // shutdown.exe holds the privilege handling; /hybrid keeps Fast Startup like the Windows Start menu does.
    public static void ShutDown() => RunShutdown("/s /hybrid /t 0");

    public static void Restart() => RunShutdown("/r /t 0");

    private static void RunShutdown(string arguments)
    {
        // A full path: the elevated menu must never pick up a shutdown.exe from its own or the current folder.
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), arguments) { CreateNoWindow = true, UseShellExecute = false });
    }
}
