using System.Runtime.InteropServices;
using NaxStartMenu.Core.Native;

namespace NaxStartMenu.Core.Apps;

/// <summary>A shortcut in one of the Start Menu "Programs" folders.</summary>
/// <param name="Name">The localized name, as the Applications folder shows it.</param>
/// <param name="FolderKey">The first folder below Programs ("Git" for Programs\Git\Git Bash.lnk), or "" at the top level.</param>
/// <param name="FolderName">The localized name of that folder.</param>
public sealed record StartMenuShortcut(string Name, string? Target, string FolderKey, string FolderName);

/// <summary>
/// Installers put a program's helpers (command prompts, settings, updaters) next to it in a Start Menu folder. Like the
/// Windows "All apps" list, the app list shows such a folder as one entry, so the list holds the installed programs and
/// not every shortcut they brought along. A folder with a single app stays a plain app entry.
/// </summary>
public static class StartMenuFolders
{
    private static readonly HashSet<string> s_extensions = new(StringComparer.OrdinalIgnoreCase) { ".lnk", ".url", ".appref-ms" };

    // Shell lookups cost several milliseconds each, so their results are kept per path until the file changes.
    private static readonly Dictionary<string, (DateTime Written, string? Value)> s_targets = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, (DateTime Written, string Value)> s_folderNames = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Reads the shortcuts of the all-users and the current user's Programs folder. Call from an STA thread.</summary>
    public static List<StartMenuShortcut> Scan()
    {
        var found = new List<(string Path, string Name, string Key, string FolderName)>();
        var startup = new[] { Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), Environment.GetFolderPath(Environment.SpecialFolder.Startup) }
            .Where(path => path.Length > 0)
            .Select(path => path.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar)
            .ToArray();
        var localizedNames = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        foreach (Environment.SpecialFolder rootFolder in new[] { Environment.SpecialFolder.CommonPrograms, Environment.SpecialFolder.Programs })
        {
            string root = Environment.GetFolderPath(rootFolder);
            if (root.Length == 0 || !Directory.Exists(root)) continue;
            foreach (string file in ShortcutFiles(root))
            {
                if (startup.Any(folder => file.StartsWith(folder, StringComparison.OrdinalIgnoreCase))) continue;
                string relative = Path.GetRelativePath(root, file);
                int separator = relative.IndexOf(Path.DirectorySeparatorChar);
                string key = separator < 0 ? "" : relative[..separator];
                string directory = Path.GetDirectoryName(file)!;
                if (!localizedNames.TryGetValue(directory, out Dictionary<string, string>? names)) localizedNames[directory] = names = ReadLocalizedNames(directory);
                string name = names.GetValueOrDefault(Path.GetFileName(file)) ?? Path.GetFileNameWithoutExtension(file);
                found.Add((file, name, key, key.Length > 0 ? FolderName(Path.Combine(root, key)) : ""));
            }
        }

        // The target is only needed to tell shortcuts with the same name apart, so only those ask the shell for it.
        var duplicates = found.GroupBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return found.Select(entry => new StartMenuShortcut(entry.Name, duplicates.Contains(entry.Name) ? Target(entry.Path) : null, entry.Key, entry.FolderName)).ToList();
    }

    // Installers nest shortcuts two or three folders deep at most; the limits only stop a runaway scan.
    private const int MaxDepth = 4;
    private const int MaxShortcuts = 5000;

    /// <summary>
    /// The shortcut files below <paramref name="root"/>. Links and junctions are not followed: one pointing back at
    /// Programs would make the scan loop, and one pointing at a drive would make the elevated menu walk the whole disk
    /// on every refresh. The depth and the number of shortcuts are capped as well.
    /// </summary>
    internal static IEnumerable<string> ShortcutFiles(string root)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            MaxRecursionDepth = MaxDepth,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint,
        };
        return Directory.EnumerateFiles(root, "*", options).Where(file => s_extensions.Contains(Path.GetExtension(file))).Take(MaxShortcuts);
    }

    /// <summary>
    /// The localized shortcut names from a folder's desktop.ini ("Character Map.lnk=@%SystemRoot%\system32\shell32.dll,-22019"),
    /// which is where the Applications folder takes them from as well.
    /// </summary>
    private static Dictionary<string, string> ReadLocalizedNames(string directory)
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string ini = Path.Combine(directory, "desktop.ini");
        if (!File.Exists(ini)) return names;
        bool inSection = false;
        try
        {
            foreach (string raw in File.ReadLines(ini))
            {
                string line = raw.Trim();
                if (line.StartsWith('['))
                {
                    inSection = line.Equals("[LocalizedFileNames]", StringComparison.OrdinalIgnoreCase);
                    continue;
                }
                int equals = line.IndexOf('=');
                if (!inSection || equals <= 0) continue;
                if (Resolve(line[(equals + 1)..].Trim()) is { Length: > 0 } name) names[line[..equals].Trim()] = name;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Unreadable: the file names are used.
        }
        return names;
    }

    private static string? Resolve(string value)
    {
        if (!value.StartsWith('@')) return value;
        var buffer = new char[512];
        return ShellNative.SHLoadIndirectString(Environment.ExpandEnvironmentVariables(value), buffer, (uint)buffer.Length, IntPtr.Zero) == 0
            ? new string(buffer, 0, Array.IndexOf(buffer, '\0') is var end and >= 0 ? end : buffer.Length)
            : null;
    }

    private static string FolderName(string path)
    {
        DateTime written = Directory.GetLastWriteTimeUtc(path);
        lock (s_folderNames)
        {
            if (s_folderNames.TryGetValue(path, out var cached) && cached.Written == written) return cached.Value;
        }
        string name = DisplayName(path) ?? Path.GetFileName(path);
        lock (s_folderNames) s_folderNames[path] = (written, name);
        return name;
    }

    private static string? Target(string path)
    {
        DateTime written = File.GetLastWriteTimeUtc(path);
        lock (s_targets)
        {
            if (s_targets.TryGetValue(path, out var cached) && cached.Written == written) return cached.Value;
        }
        string? target = LinkTarget(path);
        lock (s_targets) s_targets[path] = (written, target);
        return target;
    }

    /// <summary>
    /// The folder each app belongs in, by app id. An app is matched to its shortcut by name, and by target when several
    /// shortcuts share the name; apps without a clear match, packaged apps and apps alone in their folder get no folder.
    /// </summary>
    public static Dictionary<string, string> Assign(IReadOnlyList<(string Id, string Name, string? Target)> apps, IReadOnlyList<StartMenuShortcut> shortcuts)
    {
        ILookup<string, StartMenuShortcut> byName = shortcuts.ToLookup(shortcut => shortcut.Name, StringComparer.OrdinalIgnoreCase);
        var members = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach ((string id, string name, string? target) in apps)
        {
            if (id.Contains('!')) continue; // packaged apps have no Start Menu shortcut
            List<StartMenuShortcut> candidates = byName[name].ToList();
            if (candidates.Count == 0) continue;
            StartMenuShortcut? match = candidates.FirstOrDefault(candidate => SamePath(candidate.Target, target));
            if (match is null && candidates.All(candidate => string.Equals(candidate.FolderKey, candidates[0].FolderKey, StringComparison.OrdinalIgnoreCase))) match = candidates[0];
            if (match is null || match.FolderKey.Length == 0) continue;
            if (!members.TryGetValue(match.FolderKey, out List<string>? ids)) members[match.FolderKey] = ids = [];
            ids.Add(id);
            names.TryAdd(match.FolderKey, match.FolderName);
        }

        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach ((string key, List<string> ids) in members)
        {
            if (ids.Count < 2) continue;
            foreach (string id in ids) result[id] = names[key];
        }
        return result;
    }

    private static bool SamePath(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
        return string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase);

        static string Normalize(string path)
        {
            path = Environment.ExpandEnvironmentVariables(path).Trim('"');
            try
            {
                return Path.IsPathFullyQualified(path) ? Path.GetFullPath(path) : path;
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return path;
            }
        }
    }

    private static string? DisplayName(string path)
    {
        if (ShellNative.SHCreateItemFromParsingName(path, IntPtr.Zero, ShellNative.IidShellItem, out IShellItem item) != 0) return null;
        try
        {
            return item.GetDisplayName(ShellNative.SigdnNormalDisplay, out IntPtr name) == 0 ? ShellNative.TakeString(name) : null;
        }
        finally
        {
            Marshal.ReleaseComObject(item);
        }
    }

    private static string? LinkTarget(string path)
    {
        if (ShellNative.SHCreateItemFromParsingName(path, IntPtr.Zero, ShellNative.IidShellItem, out IShellItem item) != 0) return null;
        try
        {
            return AppCatalog.GetTarget(item);
        }
        finally
        {
            Marshal.ReleaseComObject(item);
        }
    }
}
