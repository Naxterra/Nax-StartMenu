using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml.Media;

namespace NaxStartMenu.Views;

/// <summary>One app, shared by the list row and any tiles, so a loaded icon or new name shows everywhere at once.</summary>
public sealed class AppItem(string id, string name) : INotifyPropertyChanged
{
    public string Id { get; } = id;

    public string Name
    {
        get => field;
        set => Set(ref field, value);
    } = name;

    public ImageSource? Icon
    {
        get => field;
        set => Set(ref field, value);
    }

    /// <summary>Pinned, but no longer in the Applications folder (uninstalled or renamed).</summary>
    public bool IsMissing
    {
        get => field;
        set
        {
            if (Set(ref field, value)) OnPropertyChanged(nameof(TileOpacity));
        }
    }

    public double TileOpacity => IsMissing ? 0.45 : 1.0;

    public bool IconRequested { get; set; }

    public event PropertyChangedEventHandler? PropertyChanged;

    private bool Set<T>(ref T storage, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(storage, value)) return false;
        storage = value;
        OnPropertyChanged(name);
        return true;
    }

    private void OnPropertyChanged(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    /// <summary>A readable fallback name for an id: "{GUID}\Kodi\kodi.exe" gives "kodi", an AUMID its first part.</summary>
    public static string NameFromId(string id)
    {
        string tail = id.Contains('\\') ? id[(id.LastIndexOf('\\') + 1)..] : id;
        if (tail.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) tail = tail[..^4];
        int bang = tail.IndexOf('!');
        if (bang > 0) tail = tail[..bang];
        int underscore = tail.IndexOf('_');
        if (underscore > 0) tail = tail[..underscore];
        return tail;
    }
}

/// <summary>A letter header row ("#", "A", ...) in the app list.</summary>
public sealed class HeaderItem(string letter)
{
    public string Letter { get; } = letter;
}
