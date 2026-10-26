using System.Diagnostics;
using System.Security;
using System.Security.Principal;
using Microsoft.Win32;
using NaxStartMenu.Core.Input;

namespace NaxStartMenu.Services;

/// <summary>
/// The scheduled task that starts the menu with administrator rights at sign-in, without a UAC prompt (Start11 uses a
/// service for the same purpose). Creating or removing it needs administrator rights once; the installer does that.
/// </summary>
/// <remarks>
/// Elevation matters because Windows does not call the low-level hooks of a normal process while an elevated window has
/// the focus. The task only ever points at the copy in Program Files, which normal processes cannot replace.
/// </remarks>
internal static class StartupTask
{
    public const string TaskName = "Nax-StartMenu";
    public const string RegisterArgument = "--register-task";
    public const string UnregisterArgument = "--unregister-task";
    private const string LegacyRunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static bool IsRegistered() => RunSchtasks($"/query /tn \"{TaskName}\"") == 0;

    public static bool IsAutostartEnabled() => TryReadXml(out string xml) && StartupTaskDefinition.StartsAtLogon(xml);

    public static bool SetAutostart(bool enabled)
    {
        if (!TryReadXml(out string xml)) return Register(Environment.ProcessPath!, enabled) == 0;
        return RegisterXml(StartupTaskDefinition.SetStartsAtLogon(xml, enabled)) == 0;
    }

    /// <summary>Starts the task (the elevated copy) from a normal process. Returns false when that is not possible.</summary>
    public static bool Run() => RunSchtasks($"/run /tn \"{TaskName}\"") == 0;

    /// <summary>Needs administrator rights.</summary>
    public static int Register(string exePath, bool? autostart = null)
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        bool startAtLogon = autostart ?? (!TryReadXml(out string previous) || StartupTaskDefinition.StartsAtLogon(previous));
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

    private static bool TryReadXml(out string xml) => RunSchtasks($"/query /tn \"{TaskName}\" /xml", out xml) == 0;

    private static int RegisterXml(string xml)
    {
        string file = Path.Combine(Path.GetTempPath(), $"Nax-StartMenu-task-{Guid.NewGuid():N}.xml");
        File.WriteAllText(file, xml, System.Text.Encoding.Unicode);
        try
        {
            return RunSchtasks($"/create /tn \"{TaskName}\" /xml \"{file}\" /f");
        }
        finally
        {
            File.Delete(file);
        }
    }

    /// <summary>Needs administrator rights.</summary>
    public static int Unregister() => RunSchtasks($"/delete /tn \"{TaskName}\" /f");

    /// <summary>An older build could autostart unelevated through the Run key; the task replaces that.</summary>
    public static void RemoveLegacyRunEntry()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(LegacyRunKey, writable: true);
        key?.DeleteValue(TaskName, throwOnMissingValue: false);
    }

    private static int RunSchtasks(string arguments)
        => RunSchtasks(arguments, out _);

    private static int RunSchtasks(string arguments, out string output)
    {
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), arguments)
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using Process process = Process.Start(info)!;
        Task<string> error = process.StandardError.ReadToEndAsync();
        output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        string errorText = error.GetAwaiter().GetResult();
        if (process.ExitCode != 0 && !arguments.StartsWith("/query", StringComparison.Ordinal))
            Log.Write($"schtasks {arguments} failed ({process.ExitCode}): {errorText.Trim()} {output.Trim()}");
        return process.ExitCode;
    }
}
