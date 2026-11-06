using System.Globalization;
using System.Text;

namespace NaxStartMenu.Core.Apps;

/// <summary>Alphabetical order, letter headers and search ranking for the app list.</summary>
public static class AppSorting
{
    public const string OtherHeader = "#";

    public static List<AppEntry> Sort(IEnumerable<AppEntry> apps, CultureInfo culture) =>
        SortByName(apps, app => app.Name, culture).ThenBy(app => app.Id, StringComparer.Ordinal).ToList();

    /// <summary>The list order for anything with a name, such as apps and folders mixed in one list.</summary>
    public static IOrderedEnumerable<T> SortByName<T>(IEnumerable<T> items, Func<T, string> name, CultureInfo culture)
    {
        StringComparer comparer = StringComparer.Create(culture, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace);
        // "#" entries (digits, symbols) come first, like in the Windows list; then A to Z.
        return items
            .OrderBy(item => HeaderOf(name(item)) == OtherHeader ? 0 : 1)
            .ThenBy(name, comparer);
    }

    /// <summary>The letter header for a name: its first letter without accents (Ä under A), or "#".</summary>
    public static string HeaderOf(string name)
    {
        foreach (char c in name)
        {
            if (char.IsWhiteSpace(c)) continue;
            if (!char.IsLetter(c)) return OtherHeader;
            string baseLetter = c.ToString().Normalize(NormalizationForm.FormD)[..1].ToUpperInvariant();
            return baseLetter[0] is >= 'A' and <= 'Z' ? baseLetter : OtherHeader;
        }
        return OtherHeader;
    }

    /// <summary>
    /// Apps matching every word of the query, best first: name starts with the query, then a word starts with it,
    /// then it appears anywhere. Ties stay alphabetical (the input is expected sorted).
    /// </summary>
    public static List<AppEntry> Search(IReadOnlyList<AppEntry> sortedApps, string query)
    {
        string[] words = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0) return [.. sortedApps];
        CompareInfo compare = CultureInfo.InvariantCulture.CompareInfo;
        const CompareOptions options = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        string full = string.Join(' ', words);

        var ranked = new List<(int Rank, int Order, AppEntry App)>();
        for (int i = 0; i < sortedApps.Count; i++)
        {
            AppEntry app = sortedApps[i];
            if (!words.All(word => compare.IndexOf(app.Name, word, options) >= 0)) continue;
            int rank;
            if (compare.IsPrefix(app.Name, full, options)) rank = 0;
            else if (app.Name.Split([' ', '-', '.', '(', '_'], StringSplitOptions.RemoveEmptyEntries).Any(part => compare.IsPrefix(part, words[0], options))) rank = 1;
            else rank = 2;
            ranked.Add((rank, i, app));
        }
        return ranked.OrderBy(entry => entry.Rank).ThenBy(entry => entry.Order).Select(entry => entry.App).ToList();
    }
}
