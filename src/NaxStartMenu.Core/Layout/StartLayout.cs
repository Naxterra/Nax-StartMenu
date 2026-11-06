using System.Globalization;

namespace NaxStartMenu.Core.Layout;

/// <summary>
/// The pinned area: columns of tile groups. A group is an ordered list without gaps, so placing a tile only shifts the
/// tiles after it inside the same group and never touches another group.
/// </summary>
public sealed class StartLayout
{
    public const int DefaultColumnCount = 2;

    public int Version { get; set; } = 1;
    public List<LayoutColumn> Columns { get; set; } = [];

    public static StartLayout CreateEmpty(string firstGroupName)
    {
        var layout = new StartLayout();
        layout.EnsureColumns();
        layout.Columns[0].Groups.Add(new TileGroup { Name = firstGroupName });
        return layout;
    }

    public void EnsureColumns()
    {
        while (Columns.Count < DefaultColumnCount) Columns.Add(new LayoutColumn());
    }

    // Derived from Columns; it must not be saved, or every group would be written to the file twice.
    [System.Text.Json.Serialization.JsonIgnore]
    public IEnumerable<TileGroup> AllGroups => Columns.SelectMany(column => column.Groups);

    public TileGroup? FindGroup(string groupId) => AllGroups.FirstOrDefault(group => group.Id == groupId);

    public bool IsPinned(string appId) => AllGroups.Any(group => IndexOfApp(group.Tiles, appId) >= 0);

    /// <summary>App ids are compared without case, as Windows compares them, everywhere in the layout.</summary>
    public static bool SameApp(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    public static int IndexOfApp(List<string> tiles, string appId) => tiles.FindIndex(tile => SameApp(tile, appId));

    /// <summary>
    /// Returns the tile replaced by a drag preview: the dragged tile itself in its own group, or the app's existing tile
    /// in a group it is dragged into (from the list or from another group), which the drop replaces.
    /// </summary>
    public static int PreviewSourceIndex(TileGroup group, string appId, TileSource? source)
    {
        if (source is { } from && from.GroupId == group.Id) return from.Index;
        return IndexOfApp(group.Tiles, appId);
    }

    /// <summary>Places a tile in the displayed cell after removing the tile that its placeholder replaces.</summary>
    public void PlaceTileAtCell(string appId, string targetGroupId, int cellIndex, TileSource? source = null)
    {
        TileGroup target = FindGroup(targetGroupId) ?? throw new ArgumentException("Unknown group.", nameof(targetGroupId));
        int existing = PreviewSourceIndex(target, appId, source);
        int count = target.Tiles.Count - (existing >= 0 ? 1 : 0);
        int index = Math.Clamp(cellIndex, 0, count);
        if (existing >= 0 && existing <= index) index++;
        PlaceTile(appId, targetGroupId, index, source);
    }

    /// <summary>
    /// Places <paramref name="appId"/> at <paramref name="targetIndex"/> in the target group. When the tile comes from a
    /// group (a move), it is taken out there first. When it comes from the app list and is already in the target group,
    /// the existing tile moves instead of a duplicate being added.
    /// </summary>
    public void PlaceTile(string appId, string targetGroupId, int targetIndex, TileSource? source = null)
    {
        TileGroup target = FindGroup(targetGroupId) ?? throw new ArgumentException("Unknown group.", nameof(targetGroupId));

        if (source is { } from)
        {
            TileGroup origin = FindGroup(from.GroupId) ?? throw new ArgumentException("Unknown source group.", nameof(source));
            if (from.Index < 0 || from.Index >= origin.Tiles.Count || !SameApp(origin.Tiles[from.Index], appId))
                throw new ArgumentException("The source does not hold this tile.", nameof(source));
            origin.Tiles.RemoveAt(from.Index);
            if (ReferenceEquals(origin, target) && from.Index < targetIndex) targetIndex--;
        }
        // A group holds each app once: a tile dropped into a group that already shows the app replaces that tile.
        if (source is not { } moved || moved.GroupId != target.Id)
        {
            int existing = IndexOfApp(target.Tiles, appId);
            if (existing >= 0)
            {
                target.Tiles.RemoveAt(existing);
                if (existing < targetIndex) targetIndex--;
            }
        }

        target.Tiles.Insert(Math.Clamp(targetIndex, 0, target.Tiles.Count), appId);
    }

    public void RemoveTile(string groupId, int index)
    {
        TileGroup group = FindGroup(groupId) ?? throw new ArgumentException("Unknown group.", nameof(groupId));
        if (index >= 0 && index < group.Tiles.Count) group.Tiles.RemoveAt(index);
    }

    /// <summary>Unpins this app from a group even if its position changed while its context menu was open.</summary>
    public void RemoveTile(string groupId, string appId)
    {
        FindGroup(groupId)?.Tiles.RemoveAll(tile => SameApp(tile, appId));
    }

    /// <summary>Removes every tile of the app, from all groups.</summary>
    public void Unpin(string appId)
    {
        foreach (TileGroup group in AllGroups) group.Tiles.RemoveAll(tile => SameApp(tile, appId));
    }

    public TileGroup AddGroup(int columnIndex, int groupIndex, string name)
    {
        EnsureColumns();
        columnIndex = Math.Clamp(columnIndex, 0, Columns.Count - 1);
        List<TileGroup> groups = Columns[columnIndex].Groups;
        var group = new TileGroup { Name = name };
        groups.Insert(Math.Clamp(groupIndex, 0, groups.Count), group);
        return group;
    }

    public void RemoveGroup(string groupId)
    {
        foreach (LayoutColumn column in Columns) column.Groups.RemoveAll(group => group.Id == groupId);
    }

    public void RenameGroup(string groupId, string name)
    {
        TileGroup group = FindGroup(groupId) ?? throw new ArgumentException("Unknown group.", nameof(groupId));
        group.Name = name;
    }

    /// <summary>Moves a group to <paramref name="groupIndex"/> in a column (index counted before the move).</summary>
    public void MoveGroup(string groupId, int columnIndex, int groupIndex)
    {
        EnsureColumns();
        columnIndex = Math.Clamp(columnIndex, 0, Columns.Count - 1);
        for (int c = 0; c < Columns.Count; c++)
        {
            List<TileGroup> groups = Columns[c].Groups;
            int index = groups.FindIndex(group => group.Id == groupId);
            if (index < 0) continue;
            TileGroup group = groups[index];
            groups.RemoveAt(index);
            if (c == columnIndex && index < groupIndex) groupIndex--;
            List<TileGroup> target = Columns[columnIndex].Groups;
            target.Insert(Math.Clamp(groupIndex, 0, target.Count), group);
            return;
        }
        throw new ArgumentException("Unknown group.", nameof(groupId));
    }

    /// <summary>Sorts a group's tiles by display name, using the culture's rules (German: Ä next to A).</summary>
    public void SortGroup(string groupId, Func<string, string> displayName, CultureInfo culture)
    {
        TileGroup group = FindGroup(groupId) ?? throw new ArgumentException("Unknown group.", nameof(groupId));
        StringComparer comparer = StringComparer.Create(culture, CompareOptions.IgnoreCase);
        List<string> sorted = group.Tiles.OrderBy(displayName, comparer).ThenBy(tile => tile, StringComparer.Ordinal).ToList();
        group.Tiles.Clear();
        group.Tiles.AddRange(sorted);
    }
}

public sealed class LayoutColumn
{
    public List<TileGroup> Groups { get; set; } = [];
}

public sealed class TileGroup
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public List<string> Tiles { get; set; } = [];
}

/// <summary>Where a dragged tile came from.</summary>
public readonly record struct TileSource(string GroupId, int Index);
