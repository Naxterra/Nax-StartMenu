using NaxStartMenu.Core.Layout;
using NaxStartMenu.Integration;

namespace NaxStartMenu.Core.Apps;

public static class ExternalPinning
{
    /// <summary>Changes just one group and acknowledges the request only after the layout is saved.</summary>
    public static PinReply Apply(StartLayout layout, LayoutStore store, string appId, string? groupId, string? equivalentExecutable = null)
    {
        TileGroup? target = layout.AllGroups.FirstOrDefault(group => group.Id == groupId);
        if (target is null) return new(false, "The selected group no longer exists.");
        string[] before = target.Tiles.ToArray();
        try
        {
            // Repeating a request must neither duplicate nor reorder a tile the user already placed.
            if (!target.Tiles.Any(id => StartLayout.SameApp(id, appId)))
            {
                int equivalent = equivalentExecutable is null ? -1 : StartLayout.IndexOfApp(target.Tiles, equivalentExecutable);
                if (equivalent >= 0) target.Tiles[equivalent] = appId;
                else layout.PlaceTile(appId, target.Id, target.Tiles.Count);
            }
            store.Save(layout);
            return new(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            target.Tiles.Clear();
            target.Tiles.AddRange(before);
            return new(false, ex.Message);
        }
    }
}
