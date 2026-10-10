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

    /// <summary>Returns null when there is no file. A damaged file is kept as .bad so it is never silently lost.</summary>
    public StartLayout? Load()
    {
        if (!File.Exists(FilePath)) return null;
        try
        {
            StartLayout? layout = JsonSerializer.Deserialize<StartLayout>(File.ReadAllText(FilePath), s_options);
            if (layout is null) return null;
            layout.EnsureColumns();
            foreach (TileGroup group in layout.AllGroups) group.Tiles.RemoveAll(string.IsNullOrWhiteSpace);
            return layout;
        }
        catch (JsonException)
        {
            File.Copy(FilePath, FilePath + ".bad", overwrite: true);
            return null;
        }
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
