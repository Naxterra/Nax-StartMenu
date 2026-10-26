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
/// Reads and writes the layout as JSON in %LOCALAPPDATA%\NaxStartMenu.
/// </summary>
/// <remarks>
/// Saving writes a temporary file, flushes it to the disk and then swaps it in with <see cref="File.Replace(string, string, string?)"/>,
/// which keeps the previous version as layout.json.bak. Loading is tolerant: a broken group or tile entry is dropped
/// instead of the whole layout, and a file that cannot be used falls back to the .bak copy. The menu runs elevated in a
/// folder the user can change, so it refuses to write when the folder or its files are links to somewhere else.
/// </remarks>
public sealed class LayoutStore(string path)
{
    private static readonly JsonSerializerOptions s_options = new() { WriteIndented = true };
    private const int ReadAttempts = 5;

    public static string DataDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NaxStartMenu");

    public static LayoutStore Default { get; } = new(Path.Combine(DataDirectory, "layout.json"));

    public string FilePath { get; } = path;

    public string BackupPath => FilePath + ".bak";

    public bool Exists => File.Exists(FilePath);

    public LayoutLoadResult Load()
    {
        if (!File.Exists(FilePath))
        {
            StartLayout? previous = TryLoadBackup();
            if (previous is null) return new LayoutLoadResult(null, LayoutLoadStatus.Missing);
            Save(previous);
            return new LayoutLoadResult(previous, LayoutLoadStatus.RestoredFromBackup);
        }

        string text;
        try
        {
            text = ReadWithRetry(FilePath);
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

        string damaged = PreserveDamagedFile();
        StartLayout? fallback = TryLoadBackup();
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
        string folder = Path.GetDirectoryName(FilePath)!;
        Directory.CreateDirectory(folder);
        EnsureNotRedirected(folder);
        string temp = FilePath + ".tmp";
        foreach (string file in new[] { FilePath, temp, BackupPath }) EnsureNotRedirected(file);
        try
        {
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, layout, s_options);
                stream.Flush(flushToDisk: true);
            }
            if (File.Exists(FilePath)) File.Replace(temp, FilePath, BackupPath, ignoreMetadataErrors: true);
            else File.Move(temp, FilePath);
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
    }

    /// <summary>
    /// Builds a layout from JSON, keeping everything that is usable: columns and groups that are not objects, tile
    /// entries that are not text, blank tiles and duplicates are dropped, missing names become empty and missing or
    /// repeated group ids are replaced. Returns null when there is no columns list at all.
    /// </summary>
    internal static StartLayout? Parse(string text, out bool repaired)
    {
        repaired = false;
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(text);
        }
        catch (JsonException)
        {
            return null;
        }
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
                var group = new TileGroup { Name = TextOf(groupObject["Name"]) ?? "" };
                if (groupObject["Name"] is not JsonValue) repaired = true;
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
                        if (string.IsNullOrWhiteSpace(tile) || group.Tiles.Contains(tile)) repaired = true;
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

    private StartLayout? TryLoadBackup()
    {
        if (!File.Exists(BackupPath)) return null;
        try
        {
            return Parse(ReadWithRetry(BackupPath), out _);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Backup programs and virus scanners hold files open for a moment; retry briefly before giving up.</summary>
    private static string ReadWithRetry(string file)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return File.ReadAllText(file);
            }
            catch (IOException) when (attempt < ReadAttempts)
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
