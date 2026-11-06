namespace NaxStartMenu.Core.Input;

/// <summary>Search-result navigation, using the selection before the list handles the key.</summary>
public static class SearchResultNavigation
{
    /// <summary>The preceding result, or -1 to return keyboard focus to the search box.</summary>
    public static int PreviousIndex(int selectedIndex, int resultCount) =>
        selectedIndex > 0 && selectedIndex < resultCount ? selectedIndex - 1 : -1;
}
