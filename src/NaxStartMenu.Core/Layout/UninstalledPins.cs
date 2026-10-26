namespace NaxStartMenu.Core.Layout;

/// <summary>
/// Decides when a pinned app counts as uninstalled, so its tile can be removed. An app also disappears from the
/// Applications folder for a moment while the Store updates it, so a tile only goes after its app has been missing for a
/// grace period in every catalog read since. A read in which most pinned apps are missing at once looks incomplete
/// (for example right after sign-in) and removes nothing.
/// </summary>
public sealed class UninstalledPins(TimeSpan gracePeriod)
{
    private readonly Dictionary<string, DateTime> _missingSince = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Records one catalog read and returns the pinned apps whose tiles should be removed now.</summary>
    /// <param name="pinned">The app ids of all pinned tiles.</param>
    /// <param name="present">The ids of every entry in the Applications folder, including those the list hides.</param>
    public List<string> Update(IEnumerable<string> pinned, IReadOnlySet<string> present, DateTime now)
    {
        var pins = new HashSet<string>(pinned, StringComparer.OrdinalIgnoreCase);
        foreach (string id in _missingSince.Keys.ToList())
        {
            if (present.Contains(id) || !pins.Contains(id)) _missingSince.Remove(id); // back, or no longer pinned
        }
        List<string> missing = pins.Where(id => !present.Contains(id)).ToList();
        foreach (string id in missing) _missingSince.TryAdd(id, now);
        if (missing.Count * 2 > pins.Count) return [];
        return missing.Where(id => now - _missingSince[id] >= gracePeriod).ToList();
    }
}
