using System.Text.Json;

namespace NaxStartMenu.Core.Layout;

/// <summary>Reads and writes the layout as JSON in %LOCALAPPDATA%\NaxStartMenu.</summary>
public sealed class LayoutStore(string path)
{
    private static readonly JsonSerializerOptions s_options = new() { WriteIndented = true };

    public static string DataDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NaxStartMenu");

    public static LayoutStore Default { get; } = new(Path.Combine(DataDirectory, "layout.json"));

    public string FilePath { get; } = path;

    public bool Exists => File.Exists(FilePath);

    public string? RecoveryBackupPath { get; private set; }

    /// <summary>Preserves damaged files before repairing their collections or returning a fallback.</summary>
    public StartLayout? Load()
    {
        RecoveryBackupPath = null;
        if (!File.Exists(FilePath)) return null;
        try
        {
            StartLayout? layout = JsonSerializer.Deserialize<StartLayout>(File.ReadAllText(FilePath), s_options);
            if (layout?.Columns is null) throw new JsonException("The layout has no columns collection.");
            bool repaired = false;
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (LayoutColumn? column in layout.Columns.ToArray())
            {
                if (column is null)
                {
                    layout.Columns.Remove(column!);
                    repaired = true;
                    continue;
                }
                if (column.Groups is null)
                {
                    column.Groups = [];
                    repaired = true;
                }
                foreach (TileGroup? group in column.Groups.ToArray())
                {
                    if (group is null)
                    {
                        column.Groups.Remove(group!);
                        repaired = true;
                        continue;
                    }
                    if (group.Tiles is null)
                    {
                        group.Tiles = [];
                        repaired = true;
                    }
                    if (string.IsNullOrWhiteSpace(group.Id) || !ids.Add(group.Id))
                    {
                        group.Id = Guid.NewGuid().ToString("N");
                        ids.Add(group.Id);
                        repaired = true;
                    }
                    if (group.Name is null)
                    {
                        group.Name = "";
                        repaired = true;
                    }
                    repaired |= group.Tiles.RemoveAll(string.IsNullOrWhiteSpace) > 0;
                }
            }
            if (repaired) PreserveDamagedFile();
            layout.EnsureColumns();
            if (repaired) Save(layout);
            return layout;
        }
        catch (JsonException)
        {
            PreserveDamagedFile();
            return null;
        }
    }

    private void PreserveDamagedFile()
    {
        string backup = FilePath + ".bad";
        if (File.Exists(backup)) backup += "." + Guid.NewGuid().ToString("N");
        File.Copy(FilePath, backup);
        RecoveryBackupPath = backup;
    }

    /// <summary>Writes to a temporary file first, so a crash mid-write cannot leave a half-written layout.</summary>
    public void Save(StartLayout layout)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        string temp = FilePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(layout, s_options));
        File.Move(temp, FilePath, overwrite: true);
    }
}
