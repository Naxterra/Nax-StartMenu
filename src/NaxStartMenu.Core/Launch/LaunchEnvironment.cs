namespace NaxStartMenu.Core.Launch;

/// <summary>The machine's own folders, taken from Windows (not from environment variables) by the launcher.</summary>
public sealed record SystemFolders(
    string Windows, string ProgramFiles, string ProgramFilesX86, string CommonProgramFiles, string CommonProgramFilesX86,
    string ProgramData, string Public);

/// <summary>
/// The environment the elevated menu starts with. The sign-in task passes on the user's own environment variables, which
/// any normal-rights program can set in HKCU\Environment, and many of them steer what an elevated process loads: the
/// .NET runtime's settings (a profiler, startup hooks, another runtime through DOTNET_ROOT), SystemRoot and windir (COM
/// builds the paths of system DLLs from them), ProgramFiles, PATH and others. The native launcher therefore builds the
/// menu's environment from an allow-list: the Windows folders come from Windows itself, a few per-user values that do
/// not decide which code is loaded are kept, and everything else is dropped. The menu cannot do this itself, because by
/// then the runtime has already read its settings.
/// </summary>
public static class LaunchEnvironment
{
    // Per-user values that name the user and the user's own folders but do not decide which code a process loads.
    private static readonly string[] s_keptUserValues =
    [
        "USERNAME", "USERDOMAIN", "USERDOMAIN_ROAMINGPROFILE", "USERPROFILE", "APPDATA", "LOCALAPPDATA", "HOMEDRIVE",
        "HOMEPATH", "LOGONSERVER", "COMPUTERNAME", "SESSIONNAME", "TEMP", "TMP",
    ];

    /// <summary>Replaces <paramref name="environment"/> with the allowed values (see the class remarks).</summary>
    /// <param name="helperMode">True for Setup's helper steps: then a missing runtime shows no dialog that would block it.</param>
    public static void Clean(IDictionary<string, string?> environment, SystemFolders folders, bool helperMode = false)
    {
        var kept = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (string name in s_keptUserValues)
        {
            string? key = environment.Keys.FirstOrDefault(key => key.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (key is not null && environment[key] is { Length: > 0 } value) kept[name] = value;
        }
        environment.Clear();
        foreach ((string name, string? value) in kept) environment[name] = value;

        string system = Path.Combine(folders.Windows, "System32");
        environment["SystemRoot"] = folders.Windows;
        environment["windir"] = folders.Windows;
        environment["SystemDrive"] = Path.GetPathRoot(folders.Windows)!.TrimEnd(Path.DirectorySeparatorChar);
        environment["ProgramFiles"] = folders.ProgramFiles;
        environment["ProgramW6432"] = folders.ProgramFiles;
        environment["ProgramFiles(x86)"] = folders.ProgramFilesX86;
        environment["CommonProgramFiles"] = folders.CommonProgramFiles;
        environment["CommonProgramW6432"] = folders.CommonProgramFiles;
        environment["CommonProgramFiles(x86)"] = folders.CommonProgramFilesX86;
        environment["ProgramData"] = folders.ProgramData;
        environment["ALLUSERSPROFILE"] = folders.ProgramData;
        environment["PUBLIC"] = folders.Public;
        environment["ComSpec"] = Path.Combine(system, "cmd.exe");
        environment["PATHEXT"] = ".COM;.EXE;.BAT;.CMD;.VBS;.VBE;.JS;.JSE;.WSF;.WSH;.MSC";
        environment["OS"] = "Windows_NT";
        environment["Path"] = string.Join(';', system, folders.Windows, Path.Combine(system, "Wbem"), Path.Combine(system, "WindowsPowerShell", "v1.0"));
        if (helperMode) environment["DOTNET_DISABLE_GUI_ERRORS"] = "1";
    }
}
