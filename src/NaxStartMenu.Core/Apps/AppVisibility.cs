using System.Text.RegularExpressions;

namespace NaxStartMenu.Core.Apps;

/// <summary>Separates application launchers from documents, uninstallers, websites and Windows management tools.</summary>
internal static class AppVisibility
{
    private static readonly HashSet<string> s_extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".com", ".cmd", ".bat", ".ps1",
    };

    private static readonly HashSet<string> s_managementTools = new(StringComparer.OrdinalIgnoreCase)
    {
        "appverif.exe", "cleanmgr.exe", "control.exe", "dfrgui.exe", "iscsicpl.exe", "MdSched.exe",
        "msconfig.exe", "msinfo32.exe", "odbcad32.exe", "RecoveryDrive.exe", "regedit.exe",
    };

    public static bool IsApplication(string id, string name, string? target)
    {
        if (Regex.IsMatch(name, @"^(uninstall|deinstallieren|désinstaller)\b|\b(entfernen|deinstallieren)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return false;
        if (id.Contains('!')) return true;
        if (id == "Microsoft.Windows.Explorer") return true;
        target = string.IsNullOrWhiteSpace(target) ? id : target;
        target = Environment.ExpandEnvironmentVariables(target).Trim('"');
        if (Uri.TryCreate(target, UriKind.Absolute, out Uri? uri) && !uri.IsFile)
            return uri.Scheme is "steam" or "battlenet" or "goggalaxy" or "com.epicgames.launcher";

        string file = Path.GetFileName(target);
        if (!s_extensions.Contains(Path.GetExtension(file))) return false;
        if (Regex.IsMatch(file, @"^(unins\d*|uninstall|uninst|msiexec)\.exe$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return false;
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (target.StartsWith(windows, StringComparison.OrdinalIgnoreCase) && s_managementTools.Contains(file)) return false;
        return true;
    }
}
