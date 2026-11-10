using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml.Media;
using NaxStartMenu.Core.Apps;
using NaxStartMenu.Services;

namespace NaxStartMenu.Views;

/// <summary>One app, shared by the list row and any tiles, so a loaded icon or new name shows everywhere at once.</summary>
public sealed class AppItem(string id, string name) : INotifyPropertyChanged
{
    public string Id { get; } = id;

    public string Name
    {
        get => field;
        set
        {
            if (Set(ref field, value)) OnPropertyChanged(nameof(Description));
        }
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
            if (Set(ref field, value))
            {
                OnPropertyChanged(nameof(TileOpacity));
                OnPropertyChanged(nameof(Description));
            }
        }
    }

    public double TileOpacity => IsMissing ? 0.45 : 1.0;

    public string Description => IsMissing ? $"{Name} ({Loc.MissingApp})" : Name;

    public IconLoadState IconLoad { get; } = new();

    /// <summary>The tile background: a gradient in the icon's color, or the neutral tile brush for gray icons.</summary>
    public Brush? TileBackground
    {
        get => field;
        set => Set(ref field, value);
    }

    /// <summary>The thin tile edge in the icon's color, transparent for neutral tiles.</summary>
    public Brush? TileBorder
    {
        get => field;
        set => Set(ref field, value);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private bool Set<T>(ref T storage, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(storage, value)) return false;
        storage = value;
        OnPropertyChanged(name);
        return true;
    }

    private void OnPropertyChanged(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    /// <summary>The name, which list rows report to screen readers and UI Automation.</summary>
    public override string ToString() => Name;

    /// <summary>A readable fallback name for an id: "{GUID}\Kodi\kodi.exe" gives "kodi", an AUMID its first part.</summary>
    public static string NameFromId(string id)
    {
        string tail = id.Contains('\\') ? id[(id.LastIndexOf('\\') + 1)..] : id;
        if (new[] { ".exe", ".lnk", ".url" }.Any(extension => tail.EndsWith(extension, StringComparison.OrdinalIgnoreCase))) tail = tail[..^4];
        int bang = tail.IndexOf('!');
        if (bang > 0) tail = tail[..bang];
        int underscore = tail.IndexOf('_');
        if (underscore > 0) tail = tail[..underscore];
        return tail;
    }
}

/// <summary>A Start Menu folder in the app list ("Git", "Python"); its apps show below it while it is open.</summary>
public sealed class FolderItem(string name, List<AppItem> apps) : INotifyPropertyChanged
{
    public string Name { get; } = name;

    public List<AppItem> Apps { get; } = apps;

    // The first four apps make up the folder's icon, like in the Windows list.
    public AppItem? App0 => Apps.ElementAtOrDefault(0);
    public AppItem? App1 => Apps.ElementAtOrDefault(1);
    public AppItem? App2 => Apps.ElementAtOrDefault(2);
    public AppItem? App3 => Apps.ElementAtOrDefault(3);

    public bool IsExpanded
    {
        get => field;
        set
        {
            if (field == value) return;
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Chevron)));
        }
    }

    /// <summary>The name, which list rows report to screen readers and UI Automation.</summary>
    public override string ToString() => Name;

    public string Chevron => IsExpanded ? "" : "";

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>A letter header row ("#", "A", ...) in the app list.</summary>
public sealed class HeaderItem(string letter)
{
    public string Letter { get; } = letter;

    public override string ToString() => Letter;
}
