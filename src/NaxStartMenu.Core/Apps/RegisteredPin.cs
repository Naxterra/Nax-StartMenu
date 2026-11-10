using System.Runtime.InteropServices;

namespace NaxStartMenu.Core.Apps;

public static class RegisteredPin
{
    /// <summary>A plain executable pin this shortcut can replace without conflating shortcuts with launch arguments.</summary>
    public static string? EquivalentExecutable(string shortcutPath)
    {
        if (!Path.GetExtension(shortcutPath).Equals(".lnk", StringComparison.OrdinalIgnoreCase)) return null;
        object? shell = null, shortcut = null;
        try
        {
            shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
            shortcut = ((dynamic)shell).CreateShortcut(shortcutPath);
            string target = ((dynamic)shortcut).TargetPath;
            string arguments = ((dynamic)shortcut).Arguments;
            string working = ((dynamic)shortcut).WorkingDirectory;
            if (arguments.Length != 0 || !Path.IsPathFullyQualified(target) || !Path.GetExtension(target).Equals(".exe", StringComparison.OrdinalIgnoreCase)) return null;
            if (working.Length != 0 && !string.Equals(Path.GetFullPath(working).TrimEnd('\\'), Path.GetDirectoryName(target)?.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return null;
            return target;
        }
        catch (Exception ex) when (ex is COMException or ArgumentException or IOException) { return null; }
        finally
        {
            if (shortcut is not null) Marshal.FinalReleaseComObject(shortcut);
            if (shell is not null) Marshal.FinalReleaseComObject(shell);
        }
    }

    /// <summary>Only shortcuts in this user's Programs folder can be added by the external pin endpoint.</summary>
    public static bool IsValid(string? appId, string? programsFolder = null)
    {
        if (string.IsNullOrWhiteSpace(appId) || !Path.IsPathFullyQualified(appId) || appId.IndexOf('\0') >= 0) return false;
        string extension = Path.GetExtension(appId);
        if (!extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase) && !extension.Equals(".url", StringComparison.OrdinalIgnoreCase)) return false;
        string programs = programsFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        if (string.IsNullOrWhiteSpace(programs)) return false;
        try
        {
            return Path.GetFullPath(appId).StartsWith(Path.GetFullPath(programs).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase) &&
                File.Exists(appId);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException) { return false; }
    }
}
