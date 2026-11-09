using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Win32.SafeHandles;
using NaxStartMenu.Core.Apps;
using NaxStartMenu.Core.Layout;
using NaxStartMenu.Services;

namespace NaxStartMenu;

public static class Program
{
    private const string SingleInstanceMutexName = @"Local\Naxterra.NaxStartMenu.SingleInstance";
    internal const string ShowEventName = @"Local\Naxterra.NaxStartMenu.Show";
    internal const string ExitEventName = @"Local\Naxterra.NaxStartMenu.Exit";
    internal const string ReadyEventName = @"Local\Naxterra.NaxStartMenu.Ready";
    internal const string ShowArgument = "--show";
    internal const string ExitArgument = "--exit";
    /// <summary>Runs this copy directly, even if it is the installed one and not elevated (for testing).</summary>
    private const string NoElevateArgument = "--no-elevate";
    /// <summary>Run by the uninstaller: removes the data folders (see <see cref="SecureDataFolder.RemoveData"/>).</summary>
    private const string RemoveDataArgument = "--remove-data";
    /// <summary>With <see cref="RemoveDataArgument"/>: keeps the layouts in %ProgramData% for a later installation.</summary>
    private const string KeepLayoutsArgument = "--keep-layouts";

    // Only the signed-in user may wait for and signal the events (SYNCHRONIZE | EVENT_MODIFY_STATE), and the medium
    // integrity label lets the user's normal (unelevated) processes signal the elevated instance, e.g.
    // "Nax-StartMenu.exe --exit" from a shortcut. Other accounts, also from other sessions, get no access at all.
    private const int EventWaitAndSignal = 0x100002;

    private static string EventSecurity()
    {
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        return $"D:(A;;0x1F0003;;;SY)(A;;0x1F0003;;;BA)(A;;0x{EventWaitAndSignal:X};;;{identity.User!.Value})S:(ML;;NW;;;ME)";
    }

    private static Mutex? s_singleInstance;

    /// <summary>A debug-only UI instance with temporary data and no global hooks or installed-instance IPC.</summary>
    internal static bool IsUiTest { get; private set; }

#if DEBUG
    internal static string? UiSizeCheckOutput { get; private set; }
    internal static string? UiFolderCheckOutput { get; private set; }
#endif

    [STAThread]
    private static int Main(string[] args)
    {
#if DEBUG
        int sizeCheck = Array.IndexOf(args, "--ui-test-size-check");
        if (sizeCheck >= 0)
        {
            if (sizeCheck + 1 >= args.Length) return 2;
            UiSizeCheckOutput = Path.GetFullPath(args[sizeCheck + 1]);
        }
        int folderCheck = Array.IndexOf(args, "--ui-test-folder-check");
        if (folderCheck >= 0)
        {
            if (folderCheck + 1 >= args.Length) return 2;
            UiFolderCheckOutput = Path.GetFullPath(args[folderCheck + 1]);
        }
        IsUiTest = args.Contains("--ui-test") || UiSizeCheckOutput is not null || UiFolderCheckOutput is not null;
        if (IsUiTest)
        {
            if (AppLauncher.IsElevated) return 5;
            LayoutStore.UseDataDirectory(Path.Combine(Path.GetTempPath(), "NaxStartMenu-ui-" + Guid.NewGuid().ToString("N")));
            int fixture = Array.IndexOf(args, "--ui-test-layout");
            if (fixture >= 0)
            {
                if (fixture + 1 >= args.Length) return 2;
                Directory.CreateDirectory(LayoutStore.DataDirectory);
                File.Copy(args[fixture + 1], Path.Combine(LayoutStore.DataDirectory, "layout.json"));
            }
        }
#endif
        // Run before the data folder is prepared, so removing it never creates it first. It writes nothing, also no log.
        if (args.Contains(RemoveDataArgument))
        {
            if (!AppLauncher.IsElevated) return 5;
            return SecureDataFolder.RemoveData(includeShared: !args.Contains(KeepLayoutsArgument)) ? 0 : 1;
        }

        // First of all: an elevated process must know its protected data folder before it writes anything.
        DataFolderSetup.Prepare();

        // Helper modes, run elevated by the installer.
        if (args.Contains(StartupTask.RegisterArgument))
        {
            if (!AppLauncher.IsElevated) return 5;
            return StartupTask.Register();
        }
        if (args.Contains(StartupTask.UnregisterArgument))
        {
            if (!AppLauncher.IsElevated) return 5;
            return StartupTask.Unregister();
        }

        if (!IsUiTest && !TryAcquireSingleInstance())
        {
            // Already running: "--exit" stops it, anything else opens the menu there.
            return SignalWhenReady(args.Contains(ExitArgument) ? ExitEventName : ShowEventName) ? 0 : 1;
        }
        if (args.Contains(ExitArgument)) return 0;

        // A shortcut or Explorer started the installed copy without rights: hand over to the elevated task instead.
        if (!IsUiTest && !AppLauncher.IsElevated && !args.Contains(NoElevateArgument) && IsInstalledCopy() && StartupTask.IsRegistered())
        {
            ReleaseSingleInstance();
            using EventWaitHandle ready = CreateSharedEvent(ReadyEventName, manualReset: true);
            if (StartupTask.Run())
            {
                if (!ready.WaitOne(TimeSpan.FromSeconds(15)))
                {
                    Log.Write("The elevated menu did not become ready within fifteen seconds.");
                    return 1;
                }
                return !args.Contains(ShowArgument) || Signal(ShowEventName) ? 0 : 1;
            }
            if (!TryAcquireSingleInstance()) return 0;
        }

        try
        {
            WinRT.ComWrappersSupport.InitializeComWrappers();
            Application.Start(_ =>
            {
                var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
                SynchronizationContext.SetSynchronizationContext(context);
                new App(showOnStart: IsUiTest || args.Contains(ShowArgument));
            });
            return 0;
        }
        catch (Exception ex)
        {
            Log.Write("Fatal: " + ex);
            return 1;
        }
        finally
        {
            ReleaseSingleInstance();
        }
    }

    private static bool TryAcquireSingleInstance()
    {
        try
        {
            s_singleInstance = new Mutex(initiallyOwned: false, SingleInstanceMutexName);
        }
        catch (UnauthorizedAccessException)
        {
            return false; // the elevated instance owns it
        }
        try
        {
            if (s_singleInstance.WaitOne(0)) return true;
        }
        catch (AbandonedMutexException)
        {
            return true;
        }
        s_singleInstance.Dispose();
        s_singleInstance = null;
        return false;
    }

    private static void ReleaseSingleInstance()
    {
        if (s_singleInstance is null) return;
        try
        {
            s_singleInstance.ReleaseMutex();
        }
        catch (ApplicationException)
        {
        }
        s_singleInstance.Dispose();
        s_singleInstance = null;
    }

    private static bool IsInstalledCopy()
    {
        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        return Environment.ProcessPath?.StartsWith(programFiles + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) == true;
    }

    private static bool SignalWhenReady(string name)
    {
        if (Signal(name)) return true;
        using EventWaitHandle ready = CreateSharedEvent(ReadyEventName, manualReset: true);
        return ready.WaitOne(TimeSpan.FromSeconds(15)) && Signal(name);
    }

    private static bool Signal(string name)
    {
        if (EventWaitHandle.TryOpenExisting(name, out EventWaitHandle? handle))
        {
            using (handle) return handle.Set();
        }
        return false;
    }

    /// <summary>An auto-reset event that normal processes may signal even when this process is elevated.</summary>
    internal static EventWaitHandle CreateSharedEvent(string name, bool manualReset = false)
    {
        EventResetMode mode = manualReset ? EventResetMode.ManualReset : EventResetMode.AutoReset;
        if (!ConvertStringSecurityDescriptorToSecurityDescriptor(EventSecurity(), 1, out IntPtr descriptor, IntPtr.Zero))
            return new EventWaitHandle(false, mode, name);
        try
        {
            var attributes = new SecurityAttributes { Length = Marshal.SizeOf<SecurityAttributes>(), SecurityDescriptor = descriptor };
            // Asks only for the rights the menu uses, so an event the other instance created can be opened as well.
            IntPtr handle = CreateEventEx(ref attributes, name, manualReset ? CreateEventManualReset : 0, EventWaitAndSignal);
            if (handle == IntPtr.Zero) return new EventWaitHandle(false, mode, name);
            return new EventWaitHandle(false, mode) { SafeWaitHandle = new SafeWaitHandle(handle, ownsHandle: true) };
        }
        finally
        {
            LocalFree(descriptor);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        public int Length;
        public IntPtr SecurityDescriptor;
        public bool InheritHandle;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(string sddl, uint revision, out IntPtr descriptor, IntPtr size);

    private const uint CreateEventManualReset = 0x1;

    [DllImport("kernel32.dll", EntryPoint = "CreateEventExW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateEventEx(ref SecurityAttributes attributes, string name, uint flags, int desiredAccess);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);
}
