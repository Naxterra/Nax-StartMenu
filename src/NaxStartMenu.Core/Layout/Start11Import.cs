using Microsoft.Win32;

namespace NaxStartMenu.Core.Layout;

/// <summary>
/// Imports the tile groups of Start11's Windows 10 style menu from
/// HKCU\Software\Stardock\Start8\Start8.ini (Groups and GroupContents).
/// </summary>
/// <remarks>
/// A Groups value is "key|name|...". A GroupContents\key value is "appId|-1|1|column|row|...", where appId is the same
/// AppsFolder parsing name this app uses. Medium tiles take two grid units, so columns are 0, 2, 4. Tiles are read in
/// reading order (row, then column); gaps Start11 left behind disappear.
/// </remarks>
public static class Start11Import
{
    private const string RootKey = @"Software\Stardock\Start8\Start8.ini";

    public static bool IsAvailable()
    {
        using RegistryKey? groups = Registry.CurrentUser.OpenSubKey(RootKey + @"\Groups");
        return groups is not null && groups.ValueCount > 0;
    }

    public static StartLayout? FromRegistry()
    {
        using RegistryKey? groupsKey = Registry.CurrentUser.OpenSubKey(RootKey + @"\Groups");
        if (groupsKey is null) return null;
        List<string> groupLines = ReadNumberedValues(groupsKey);

        return Build(groupLines, key =>
        {
            using RegistryKey? contents = Registry.CurrentUser.OpenSubKey(RootKey + @"\GroupContents\" + key);
            return contents is null ? [] : ReadNumberedValues(contents);
        });
    }

    /// <summary>Builds the layout. Groups go into two columns by alternating, in Start11's order.</summary>
    public static StartLayout? Build(IReadOnlyList<string> groupLines, Func<string, IReadOnlyList<string>> contentsOf)
    {
        var layout = new StartLayout();
        layout.EnsureColumns();
        int placed = 0;
        foreach (string line in groupLines)
        {
            string[] fields = line.Split('|');
            if (fields.Length < 2 || fields[0].Length == 0) continue;

            var tiles = new List<(int Row, int Column, string AppId)>();
            foreach (string tileLine in contentsOf(fields[0]))
            {
                string[] tile = tileLine.Split('|');
                if (tile.Length < 5 || string.IsNullOrWhiteSpace(tile[0])) continue;
                int column = int.TryParse(tile[3], out int c) ? c : int.MaxValue;
                int row = int.TryParse(tile[4], out int r) ? r : int.MaxValue;
                tiles.Add((row, column, tile[0]));
            }

            var group = new TileGroup { Name = fields[1] };
            foreach (var tile in tiles.OrderBy(t => t.Row).ThenBy(t => t.Column))
            {
                if (StartLayout.IndexOfApp(group.Tiles, tile.AppId) < 0) group.Tiles.Add(tile.AppId);
            }
            layout.Columns[placed % StartLayout.DefaultColumnCount].Groups.Add(group);
            placed++;
        }
        return placed == 0 ? null : layout;
    }

    /// <summary>Values named "0", "1", ... in numeric order.</summary>
    private static List<string> ReadNumberedValues(RegistryKey key)
    {
        return key.GetValueNames()
            .Select(name => (Ok: int.TryParse(name, out int n), Number: n, Name: name))
            .Where(entry => entry.Ok)
            .OrderBy(entry => entry.Number)
            .Select(entry => key.GetValue(entry.Name) as string)
            .OfType<string>()
            .ToList();
    }
}
