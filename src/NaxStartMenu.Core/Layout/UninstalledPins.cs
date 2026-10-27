namespace NaxStartMenu.Core.Layout;

/// <summary>
/// Decides when a pinned app counts as uninstalled, so its tile can be removed. An app also disappears from the
/// Applications folder for a moment while the Store updates it, so a tile only goes after its app was missing in at least
/// <see cref="RequiredReads"/> separate catalog reads in a row that span the grace period; one read that finds it again
/// starts over. A read in which more than half of the pinned apps are missing looks incomplete (for example while apps
/// are still registering after sign-in or a Windows update): it removes nothing and resets every count, so it can never
/// start a clock that a later read finishes. Only app pins count for that share, never pinned files or links, and the
/// check needs at least <see cref="MinimumAppPinsForCheck"/> app pins, so a small layout can still be cleaned up.
/// </summary>
public sealed class UninstalledPins(TimeSpan gracePeriod)
{
    public const int RequiredReads = 3;
    public const int MinimumAppPinsForCheck = 4;

    private readonly Dictionary<string, (DateTime First, int Reads)> _missing = new(StringComparer.OrdinalIgnoreCase);

    // Only an app that was seen installed and then disappeared while the menu ran is removed automatically. An app that
    // was missing from the start (still registering after a Windows update, or an imported pin that never matched) is
    // left to the explicit command, where the user sees the count before removing anything.
    private readonly HashSet<string> _seenPresent = new(StringComparer.OrdinalIgnoreCase);

    // Tiles the user brought back with the undo command are never removed automatically again in this session.
    private readonly HashSet<string> _kept = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Keeps these pins from automatic removal for as long as this tracker lives.</summary>
    public void Keep(IEnumerable<string> ids) => _kept.UnionWith(ids);

    /// <summary>Records one complete catalog read and returns the pinned apps whose tiles should be removed now.</summary>
    /// <param name="pinned">The app ids of all pinned tiles.</param>
    /// <param name="present">The ids of every entry in the Applications folder, including those the list hides.</param>
    /// <param name="isOtherPin">True for a pin that is not an app, such as an existing file or folder or a website.</param>
    public List<string> Update(IEnumerable<string> pinned, IReadOnlySet<string> present, Func<string, bool> isOtherPin, DateTime now)
    {
        var pins = new HashSet<string>(pinned, StringComparer.OrdinalIgnoreCase);
        List<string> missing = MissingApps(pins, present, isOtherPin);
        if (LooksIncomplete(missing.Count, pins, present, isOtherPin))
        {
            _missing.Clear();
            return [];
        }
        _seenPresent.UnionWith(pins.Where(present.Contains));
        missing = missing.Where(id => _seenPresent.Contains(id) && !_kept.Contains(id)).ToList();
        foreach (string id in _missing.Keys.Except(missing, StringComparer.OrdinalIgnoreCase).ToList()) _missing.Remove(id);
        var gone = new List<string>();
        foreach (string id in missing)
        {
            (DateTime first, int reads) = _missing.TryGetValue(id, out var seen) ? (seen.First, seen.Reads + 1) : (now, 1);
            _missing[id] = (first, reads);
            if (reads >= RequiredReads && now - first >= gracePeriod) gone.Add(id);
        }
        return gone;
    }

    /// <summary>
    /// The pinned apps the "remove tiles of uninstalled apps" command may offer: those missing from the Applications
    /// folder, but none at all when the read looks incomplete, so one click can never clear most of the layout.
    /// </summary>
    public static List<string> RemovableNow(IEnumerable<string> pinned, IReadOnlySet<string> present, Func<string, bool> isOtherPin)
    {
        var pins = new HashSet<string>(pinned, StringComparer.OrdinalIgnoreCase);
        List<string> missing = MissingApps(pins, present, isOtherPin);
        return LooksIncomplete(missing.Count, pins, present, isOtherPin) ? [] : missing;
    }

    /// <summary>
    /// More than half of the pinned apps missing at once means the app list is still being built. Pins that are in the
    /// list or are apps count; pinned files and links do not, so they cannot hide a mostly empty read.
    /// </summary>
    private static bool LooksIncomplete(int missing, HashSet<string> pins, IReadOnlySet<string> present, Func<string, bool> isOtherPin)
    {
        int appPins = pins.Count(id => present.Contains(id) || !isOtherPin(id));
        return appPins >= MinimumAppPinsForCheck && missing * 2 > appPins;
    }

    /// <summary>The pinned apps that are not in the Applications folder, leaving out pins that are not apps.</summary>
    public static List<string> MissingApps(IEnumerable<string> pinned, IReadOnlySet<string> present, Func<string, bool> isOtherPin) =>
        pinned.Distinct(StringComparer.OrdinalIgnoreCase).Where(id => !present.Contains(id) && !isOtherPin(id)).ToList();
}
