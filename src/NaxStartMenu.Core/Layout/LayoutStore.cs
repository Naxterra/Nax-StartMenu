using System.Text.Json;
using System.Text.Json.Nodes;

namespace NaxStartMenu.Core.Layout;

/// <summary>What <see cref="LayoutStore.Load"/> found.</summary>
public enum LayoutLoadStatus
{
    /// <summary>There is no layout yet.</summary>
    Missing,

    /// <summary>The layout was read as it is.</summary>
    Loaded,

    /// <summary>Broken parts were dropped or fixed; the original file was kept as a backup.</summary>
    Repaired,

    /// <summary>The layout was unusable or missing and the previous version (layout.json.bak) was restored.</summary>
    RestoredFromBackup,

    /// <summary>Nothing could be recovered; the original file was kept as a backup.</summary>
    Damaged,

    /// <summary>The file exists but could not be read (locked or no access). It must not be overwritten.</summary>
    Unreadable,
}

/// <param name="Layout">The layout, or null for <see cref="LayoutLoadStatus.Missing"/>, <see cref="LayoutLoadStatus.Damaged"/> and <see cref="LayoutLoadStatus.Unreadable"/>.</param>
/// <param name="BackupPath">Where a damaged original was preserved, if anything was preserved.</param>
public sealed record LayoutLoadResult(StartLayout? Layout, LayoutLoadStatus Status, string? BackupPath = null, string? Error = null);

/// <summary>
/// Reads and writes the layout as JSON in the data folder: <see cref="SecureDataFolder"/> for the elevated menu,
/// %LOCALAPPDATA%\NaxStartMenu for an unelevated copy.
/// </summary>
/// <remarks>
/// Saving writes a temporary file, flushes it to the disk and then swaps it in with <see cref="File.Replace(string, string, string?)"/>,
/// which keeps the previous version as layout.json.bak. Loading is tolerant: a broken group or tile entry is dropped
/// instead of the whole layout, and a file that cannot be used falls back to the .bak copy. The protection against links
/// comes from the elevated menu's folder, which normal-rights programs cannot change; the link checks here are only a
/// second line of defence for the unelevated folder.
/// </remarks>
public sealed class LayoutStore(string path)
{
    private static readonly JsonSerializerOptions s_options = new() { WriteIndented = true };
    private const int ReadAttempts = 5;

    /// <summary>The unelevated data folder, and the old location of the elevated menu's data before 0.1.1.</summary>
    public static string LocalDataDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NaxStartMenu");

    /// <summary>Where the layout and the log live; the elevated menu switches this to its secured folder at start.</summary>
    public static string DataDirectory { get; private set; } = LocalDataDirectory;

    /// <summary>Set when the elevated menu has no safe folder: nothing is read or written, the menu works in memory.</summary>
    public static bool StorageDisabled { get; private set; }

    public static LayoutStore Default => new(Path.Combine(DataDirectory, "layout.json"));

    /// <summary>True once the data folder is one that only administrators can change.</summary>
    public static bool DataDirectorySecured { get; private set; }

    public static void UseDataDirectory(string folder, bool secured = false)
    {
        DataDirectory = folder;
        DataDirectorySecured = secured;
    }

    public static void DisableStorage() => StorageDisabled = true;

    public string FilePath { get; } = path;

    public string BackupPath => FilePath + ".bak";

    public bool Exists => File.Exists(FilePath);

    /// <param name="quick">Read once without waiting for a locked file (used when the menu opens on the UI thread).</param>
    public LayoutLoadResult Load(bool quick = false)
    {
        if (StorageDisabled) return new LayoutLoadResult(null, LayoutLoadStatus.Unreadable, Error: "The data folder is not safe to use.");
        int attempts = quick ? 1 : ReadAttempts;
        if (!File.Exists(FilePath))
        {
            if (!TryLoadBackup(attempts, out StartLayout? previous, out string? backupError))
                return new LayoutLoadResult(null, LayoutLoadStatus.Unreadable, Error: backupError);
            if (previous is null) return new LayoutLoadResult(null, LayoutLoadStatus.Missing);
            Save(previous);
            return new LayoutLoadResult(previous, LayoutLoadStatus.RestoredFromBackup);
        }

        string text;
        try
        {
            text = ReadWithRetry(FilePath, attempts);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new LayoutLoadResult(null, LayoutLoadStatus.Unreadable, Error: ex.Message);
        }

        StartLayout? layout = Parse(text, out bool repaired);
        if (layout is not null)
        {
            if (!repaired) return new LayoutLoadResult(layout, LayoutLoadStatus.Loaded);
            string backup = PreserveDamagedFile();
            Save(layout);
            return new LayoutLoadResult(layout, LayoutLoadStatus.Repaired, backup);
        }

        // A backup that exists but cannot be read right now is not missing: report unreadable so nothing saves over it.
        // This is checked before the damaged file is copied, so retries while the backup stays locked write nothing.
        if (!TryLoadBackup(attempts, out StartLayout? fallback, out string? fallbackError))
            return new LayoutLoadResult(null, LayoutLoadStatus.Unreadable, Error: fallbackError);
        string damaged = PreserveDamagedFile();
        if (fallback is not null)
        {
            Save(fallback);
            return new LayoutLoadResult(fallback, LayoutLoadStatus.RestoredFromBackup, damaged);
        }
        return new LayoutLoadResult(null, LayoutLoadStatus.Damaged, damaged);
    }

    /// <summary>Writes durably: temporary file, flush to disk, then an atomic swap that keeps the previous version as .bak.</summary>
    public void Save(StartLayout layout)
    {
        if (StorageDisabled) throw new IOException("The data folder is not safe to use, so the layout is not saved.");
        string folder = Path.GetDirectoryName(FilePath)!;
        Directory.CreateDirectory(folder);
        EnsureNotRedirected(folder);
        string temp = FilePath + ".tmp";
        foreach (string file in new[] { FilePath, temp, BackupPath }) EnsureNotRedirected(file);
        bool written = false, replacing = false;
        try
        {
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, layout, s_options);
                stream.Flush(flushToDisk: true);
            }
            written = true;
            if (File.Exists(FilePath))
            {
                replacing = true;
                File.Replace(temp, FilePath, BackupPath, ignoreMetadataErrors: true);
            }
            else
            {
                File.Move(temp, FilePath);
            }
        }
        catch
        {
            // ReplaceFile can fail after it has already renamed layout.json to .bak (ERROR_UNABLE_TO_MOVE_REPLACEMENT_2).
            // The complete temporary file then holds the newest layout, so it is moved into place instead of being
            // deleted. In every other case (not completely written, or a first save that failed) it is deleted.
            if (written && replacing && !File.Exists(FilePath) && File.Exists(temp))
            {
                try
                {
                    File.Move(temp, FilePath);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Left as layout.json.tmp; the next save replaces it.
                }
            }
            else
            {
                TryDelete(temp);
            }
            throw;
        }
    }

    /// <summary>
    /// Builds a layout from JSON, keeping everything that is usable: columns and groups that are not objects, tile
    /// entries that are not text, blank tiles and duplicates are dropped, missing names become empty and missing or
    /// repeated group ids are replaced. Returns null when there is no columns list at all.
    /// </summary>
    public static StartLayout? Parse(string text, out bool repaired)
    {
        repaired = false;
        try
        {
            return ParseNodes(text, ref repaired);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException or FormatException)
        {
            // JsonObject builds its properties lazily, so odd input (for example a repeated property name) can fail
            // only while the tree is walked. Any such file counts as damaged, never as a reason to stop the menu.
            repaired = false;
            return null;
        }
    }

    private static StartLayout? ParseNodes(string text, ref bool repaired)
    {
        JsonNode? root = JsonNode.Parse(text);
        if (root is not JsonObject rootObject || rootObject["Columns"] is not JsonArray columns) return null;

        var layout = new StartLayout();
        if (rootObject["Version"] is JsonValue version && version.TryGetValue(out int number)) layout.Version = number;
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonNode? columnNode in columns)
        {
            if (columnNode is not JsonObject columnObject)
            {
                repaired = true;
                continue;
            }
            var column = new LayoutColumn();
            if (columnObject["Groups"] is not JsonArray groups)
            {
                repaired = true;
                layout.Columns.Add(column);
                continue;
            }
            foreach (JsonNode? groupNode in groups)
            {
                if (groupNode is not JsonObject groupObject)
                {
                    repaired = true;
                    continue;
                }
                string? name = TextOf(groupObject["Name"]);
                var group = new TileGroup { Name = name ?? "" };
                if (name is null) repaired = true;
                string? id = TextOf(groupObject["Id"]);
                if (string.IsNullOrWhiteSpace(id) || !ids.Add(id))
                {
                    repaired = true;
                    id = Guid.NewGuid().ToString("N");
                    ids.Add(id);
                }
                group.Id = id;
                if (groupObject["Tiles"] is JsonArray tiles)
                {
                    foreach (JsonNode? tileNode in tiles)
                    {
                        string? tile = TextOf(tileNode);
                        if (string.IsNullOrWhiteSpace(tile) || StartLayout.IndexOfApp(group.Tiles, tile) >= 0) repaired = true;
                        else group.Tiles.Add(tile);
                    }
                }
                else
                {
                    repaired = true;
                }
                column.Groups.Add(group);
            }
            layout.Columns.Add(column);
        }
        layout.EnsureColumns();
        return layout;
    }

    /// <summary>True when the path itself is a junction or symbolic link (it may not exist yet).</summary>
    public static bool IsRedirected(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists || Directory.Exists(path) ? (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0 : false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void EnsureNotRedirected(string path)
    {
        if (IsRedirected(path)) throw new IOException($"{path} is a link to another location; the elevated menu does not write through links.");
    }

    private static string? TextOf(JsonNode? node) => node is JsonValue value && value.TryGetValue(out string? text) ? text : null;

    /// <summary>
    /// Reads layout.json.bak. Returns false when it exists but cannot be read; true with a null layout when it is missing
    /// or unusable.
    /// </summary>
    private bool TryLoadBackup(int attempts, out StartLayout? layout, out string? error)
    {
        layout = null;
        error = null;
        if (!File.Exists(BackupPath)) return true;
        try
        {
            layout = Parse(ReadWithRetry(BackupPath, attempts), out _);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>Backup programs and virus scanners hold files open for a moment; retry briefly before giving up.</summary>
    private static string ReadWithRetry(string file, int attempts)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return File.ReadAllText(file);
            }
            catch (IOException) when (attempt < attempts)
            {
                Thread.Sleep(200 * attempt);
            }
        }
    }

    /// <summary>Copies the damaged original next to it under a name that never overwrites an older backup.</summary>
    private string PreserveDamagedFile()
    {
        string backup = FilePath + ".bad";
        if (File.Exists(backup)) backup += "." + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..8];
        EnsureNotRedirected(backup);
        File.Copy(FilePath, backup);
        return backup;
    }

    private static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
