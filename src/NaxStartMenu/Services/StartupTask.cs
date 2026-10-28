using System.Runtime.InteropServices;
using System.Security;
using System.Security.Principal;
using Microsoft.Win32;
using NaxStartMenu.Core.Input;
using NaxStartMenu.Core.Layout;

namespace NaxStartMenu.Services;

/// <summary>
/// The scheduled task that starts the menu with administrator rights at sign-in, without a UAC prompt (Start11 uses a
/// service for the same purpose). Creating or removing it needs administrator rights once; the installer does that.
/// </summary>
/// <remarks>
/// Elevation matters because Windows does not call the low-level hooks of a normal process while an elevated window has
/// the focus. The task only ever points at the copy in Program Files, which normal processes cannot replace. The task is
/// read and written through the Task Scheduler COM interface: the definition goes to the service as text, never through
/// a file in the user's writable temp folder that another program could swap before it is read, and there is no console
/// output to decode.
/// </remarks>
internal static class StartupTask
{
    public const string TaskName = "Nax-StartMenu";
    public const string RegisterArgument = "--register-task";
    public const string UnregisterArgument = "--unregister-task";
    private const string LegacyRunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const int TaskCreateOrUpdate = 6;
    private const int TaskLogonInteractiveToken = 3;

    public static bool IsRegistered() => TryReadXml(out _);

    public static bool IsAutostartEnabled() => TryReadXml(out string xml) && StartupTaskDefinition.StartsAtLogon(xml);

    /// <summary>Turns the logon trigger on or off. Needs administrator rights.</summary>
    public static bool SetAutostart(bool enabled)
    {
        if (TryReadXml(out string xml)) return RegisterXml(StartupTaskDefinition.SetStartsAtLogon(xml, enabled)) == 0;
        return Register(enabled) == 0;
    }

    /// <summary>Starts the task (the elevated copy) from a normal process. Returns false when that is not possible.</summary>
    public static bool Run()
    {
        try
        {
            return WithScheduler(folder =>
            {
                dynamic task = folder.GetTask(TaskName);
                task.Run(null);
                return true;
            });
        }
        catch (Exception ex) when (IsSchedulerError(ex))
        {
            if (!IsNotFound(ex)) Log.Write($"Starting the scheduled task failed: {ex.Message}");
            return false;
        }
    }

    /// <summary>The launcher's file name; the task always runs it, never the menu directly (see LaunchEnvironment).</summary>
    public const string LauncherFileName = "Nax-StartMenu-Launcher.exe";

    /// <summary>Error code when the program folder is not one that only administrators can change.</summary>
    public const int UnprotectedFolder = 8;

    /// <summary>Error code when Setup runs under another account than the one signed in to the session.</summary>
    public const int WrongAccount = 7;

    /// <summary>
    /// Registers the task for the launcher next to this exe. Needs administrator rights. Returns 0 on success, otherwise
    /// the error code. The task runs with administrator rights at every sign-in, so it is only created for a copy in
    /// Program Files whose folder only administrators can change, and only for the account signed in to this session
    /// (an administrator entering a password for a standard user would otherwise get the task instead of that user).
    /// </summary>
    public static int Register(bool? autostart = null)
    {
        string? launcher = Environment.ProcessPath is { } exe ? Path.Combine(Path.GetDirectoryName(exe)!, LauncherFileName) : null;
        string programFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Nax-StartMenu");
        if (launcher is null || !string.Equals(Path.GetDirectoryName(Path.GetFullPath(launcher)), programFolder, StringComparison.OrdinalIgnoreCase)
            || !File.Exists(launcher) || !SecureDataFolder.IsTrusted(programFolder))
        {
            Log.Write("The start with Windows can only be set up for a copy in a protected Program Files folder.");
            return UnprotectedFolder;
        }
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        if (SessionUserName() is { } sessionUser && !string.Equals(sessionUser, identity.Name, StringComparison.OrdinalIgnoreCase))
        {
            Log.Write($"The task was not registered: Setup runs as {identity.Name}, but {sessionUser} is signed in to this session.");
            return WrongAccount;
        }
        // Keep the user's choice. Only a task that does not exist yet starts at sign-in; any other read error stops
        // the registration, so a passing Task Scheduler hiccup cannot turn a disabled autostart back on.
        bool startAtLogon;
        if (autostart is { } chosen)
        {
            startAtLogon = chosen;
        }
        else
        {
            switch (ReadXml(out string previous, out int readError))
            {
                case ReadResult.Found:
                    startAtLogon = StartupTaskDefinition.StartsAtLogon(previous);
                    break;
                case ReadResult.NotFound:
                    startAtLogon = true;
                    break;
                default:
                    return readError;
            }
        }
        string exePath = launcher;
        string xml = $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.4" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo>
                <Author>Naxterra</Author>
                <Description>Starts Nax-StartMenu with administrator rights at sign-in, so the Windows key also works while an elevated window has the focus. Apps started from the menu still run with normal rights.</Description>
              </RegistrationInfo>
              <Triggers>
                <LogonTrigger>
                  <Enabled>{(startAtLogon ? "true" : "false")}</Enabled>
                  <UserId>{SecurityElement.Escape(identity.Name)}</UserId>
                </LogonTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author">
                  <UserId>{identity.User!.Value}</UserId>
                  <LogonType>InteractiveToken</LogonType>
                  <RunLevel>HighestAvailable</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <AllowHardTerminate>true</AllowHardTerminate>
                <StartWhenAvailable>false</StartWhenAvailable>
                <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
                <IdleSettings>
                  <StopOnIdleEnd>false</StopOnIdleEnd>
                  <RestartOnIdle>false</RestartOnIdle>
                </IdleSettings>
                <AllowStartOnDemand>true</AllowStartOnDemand>
                <Enabled>true</Enabled>
                <Hidden>false</Hidden>
                <RunOnlyIfIdle>false</RunOnlyIfIdle>
                <RestartOnFailure>
                  <Interval>PT1M</Interval>
                  <Count>3</Count>
                </RestartOnFailure>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>4</Priority>
              </Settings>
              <Actions Context="Author">
                <Exec>
                  <Command>"{SecurityElement.Escape(exePath)}"</Command>
                </Exec>
              </Actions>
            </Task>
            """;
        int code = RegisterXml(xml);
        if (code == 0) RemoveLegacyRunEntry();
        return code;
    }

    /// <summary>Needs administrator rights. Returns 0 when the task is gone afterwards, also when it never existed.</summary>
    public static int Unregister()
    {
        try
        {
            WithScheduler(folder => folder.GetTask(TaskName));
        }
        catch (Exception ex) when (IsSchedulerError(ex) && IsNotFound(ex))
        {
            return 0; // already gone
        }
        catch (Exception ex) when (IsSchedulerError(ex))
        {
            // Access denied or no Task Scheduler service: the task may still exist, so this is not a success.
            Log.Write($"Checking the scheduled task before removing it failed: {ex.Message}");
            return ex.HResult == 0 ? -1 : ex.HResult;
        }
        return Change(folder => folder.DeleteTask(TaskName, 0));
    }

    /// <summary>An older build could autostart unelevated through the Run key; the task replaces that.</summary>
    public static void RemoveLegacyRunEntry()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(LegacyRunKey, writable: true);
        key?.DeleteValue(TaskName, throwOnMissingValue: false);
    }

    internal static bool IsInstalledPath(string? path)
    {
        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        return path is not null && Path.GetFullPath(path).StartsWith(programFiles + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private enum ReadResult { Found, NotFound, Failed }

    private static bool TryReadXml(out string xml) => ReadXml(out xml, out _) == ReadResult.Found;

    private static ReadResult ReadXml(out string xml, out int error)
    {
        try
        {
            xml = WithScheduler(folder => (string)folder.GetTask(TaskName).Xml);
            error = 0;
            return ReadResult.Found;
        }
        catch (Exception ex) when (IsSchedulerError(ex))
        {
            xml = "";
            error = ex.HResult == 0 ? -1 : ex.HResult;
            if (IsNotFound(ex)) return ReadResult.NotFound;
            Log.Write($"Reading the scheduled task failed: {ex.Message} (0x{ex.HResult:X8})");
            return ReadResult.Failed;
        }
    }

    /// <summary>"DOMAIN\user" of the account signed in to this process's session, or null when Windows does not say.</summary>
    private static string? SessionUserName()
    {
        string? Query(int infoClass)
        {
            if (!WTSQuerySessionInformationW(IntPtr.Zero, CurrentSession, infoClass, out IntPtr buffer, out _)) return null;
            try
            {
                return Marshal.PtrToStringUni(buffer);
            }
            finally
            {
                WTSFreeMemory(buffer);
            }
        }
        string? user = Query(WtsUserName), domain = Query(WtsDomainName);
        return string.IsNullOrEmpty(user) ? null : string.IsNullOrEmpty(domain) ? user : $@"{domain}\{user}";
    }

    private const int CurrentSession = -1;
    private const int WtsUserName = 5;
    private const int WtsDomainName = 7;

    [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool WTSQuerySessionInformationW(IntPtr server, int sessionId, int infoClass, out IntPtr buffer, out int bytes);

    [DllImport("wtsapi32.dll")]
    private static extern void WTSFreeMemory(IntPtr memory);

    private static int RegisterXml(string xml)
    {
        // The principal (user and highest rights) comes from the definition itself.
        return Change(folder => folder.RegisterTask(TaskName, xml, TaskCreateOrUpdate, null, null, TaskLogonInteractiveToken, null));
    }

    /// <summary>Runs a change and returns 0, or logs the failure and returns its error code.</summary>
    private static int Change(Action<dynamic> change)
    {
        try
        {
            WithScheduler(folder =>
            {
                change(folder);
                return 0;
            });
            return 0;
        }
        catch (Exception ex) when (ex is COMException or IOException)
        {
            Log.Write($"The scheduled task could not be changed: {ex.Message} (0x{ex.HResult:X8})");
            return ex.HResult == 0 ? -1 : ex.HResult;
        }
        catch (UnauthorizedAccessException ex)
        {
            Log.Write($"The scheduled task could not be changed: {ex.Message}");
            return 5;
        }
    }

    /// <summary>Connects to the Task Scheduler service and runs <paramref name="action"/> on the root task folder.</summary>
    private static T WithScheduler<T>(Func<dynamic, T> action)
    {
        Type type = Type.GetTypeFromProgID("Schedule.Service", throwOnError: true)!;
        dynamic service = Activator.CreateInstance(type)!;
        try
        {
            service.Connect();
            return action(service.GetFolder(@""));
        }
        finally
        {
            Marshal.FinalReleaseComObject(service);
        }
    }

    /// <summary>
    /// The errors a Task Scheduler call can end with. Through the dynamic COM binder, "not found" (a missing task, for
    /// example on a fresh install) arrives as FileNotFoundException or DirectoryNotFoundException, not as COMException.
    /// </summary>
    private static bool IsSchedulerError(Exception ex) => ex is COMException or UnauthorizedAccessException or IOException;

    private static bool IsNotFound(Exception ex) => ex.HResult is unchecked((int)0x80070002) or unchecked((int)0x80070003);

}
