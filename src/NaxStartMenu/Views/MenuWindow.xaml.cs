using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using NaxStartMenu.Core.Apps;
using NaxStartMenu.Core.Input;
using NaxStartMenu.Core.Layout;
using NaxStartMenu.Integration;
using NaxStartMenu.Services;
using Windows.Graphics;
using Windows.System;
using DispatcherQueuePriority = Microsoft.UI.Dispatching.DispatcherQueuePriority;
using WinRT.Interop;
using static NaxStartMenu.Services.NativeMethods;

namespace NaxStartMenu.Views;

/// <summary>
/// The Start menu. Created once at startup and only hidden and shown afterwards, so opening it is a window move plus a
/// show, with no loading and no animation.
/// </summary>
public sealed partial class MenuWindow : Window
{
    private const double MenuHeightDip = 740;
    private const double ListWidthDip = 48 + 300;
    private const double GroupsChromeDip = 8 + 20 + 14; // margins plus room for the scrollbar
    private const int IconBasePixels = 48;
    private static readonly TimeSpan s_catalogMaxAge = TimeSpan.FromSeconds(30);

    private readonly IntPtr _hwnd;
    private readonly ShellWorker _shell = new();
    // Icons have their own shell thread: one icon that hangs (a pin on a dead share, a broken shell extension) must not
    // stop the app list from being read again.
    private readonly ShellWorker _icons = new();
    private readonly LayoutStore _store = LayoutStore.Default;
    private readonly Dictionary<string, AppItem> _items = new(StringComparer.OrdinalIgnoreCase);
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;
    private readonly int _iconPixels;

    private StartLayout _layout;
    private bool _layoutUnavailable;
    private bool _unsavedTemporaryChanges;
    private string? _saveError;
    private readonly UninstalledPins _uninstalledPins = new(CleanupGracePeriod());
    private HashSet<string> _checkedPins = [];
    private HashSet<string> _otherPins = [];

    /// <summary>Ten minutes; a debug build takes a shorter wait from NAXSTART_CLEANUP_GRACE_SECONDS for UI tests.</summary>
    private static TimeSpan CleanupGracePeriod()
    {
#if DEBUG
        if (int.TryParse(Environment.GetEnvironmentVariable("NAXSTART_CLEANUP_GRACE_SECONDS"), out int seconds) && seconds > 0) return TimeSpan.FromSeconds(seconds);
#endif
        return TimeSpan.FromMinutes(10);
    }
    private List<AppEntry> _sortedApps = [];
    private List<AppEntry> _catalogSnapshot = [];
    private ObservableCollection<object> _allRows = [];
    private readonly HashSet<AppItem> _folderChildren = [];
    private DateTime _catalogLoadedAt = DateTime.MinValue;
    private bool _catalogLoading;
    private bool _visible;
    private TriggerEvent? _lastTrigger;
    private long _lastHiddenAt;

    public MenuWindow()
    {
        InitializeComponent();
        _hwnd = WindowNative.GetWindowHandle(this);
        _iconPixels = (int)Math.Round(IconBasePixels * GetDpiForWindow(_hwnd) / 96.0);
        ConfigureWindow();

        _layout = LoadLayout();
        UpdateGlow();
        SearchBox.PlaceholderText = Loc.SearchPlaceholder;
        NoResultsText.Text = Loc.NoResults;
        BuildRail();
        WireInput();
        RenderGroups();

        RefreshCatalog();
        RefreshAutostart();
        Prewarm();
    }

    /// <summary>Raised when the user picks "Exit" in the menu.</summary>
    public event Action? ExitRequested;

    /// <summary>The menu's screen rectangle while open, null when hidden.</summary>
    internal event Action<Rect?>? BoundsChanged;

    private void ConfigureWindow()
    {
        var presenter = OverlappedPresenter.Create();
        presenter.IsResizable = false;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;
        presenter.IsAlwaysOnTop = true;
        presenter.SetBorderAndTitleBar(true, false);
        AppWindow.SetPresenter(presenter);
#if DEBUG
        bool automationWindow = Program.IsUiTest || Environment.GetEnvironmentVariable("NAXSTART_UI_TEST") == "1";
#else
        const bool automationWindow = false;
#endif
        AppWindow.IsShownInSwitchers = automationWindow;
        AppWindow.Closing += (_, e) =>
        {
            e.Cancel = true; // Alt+F4 only hides the menu
            HideMenu();
        };

        nint exStyle = GetWindowLongPtr(_hwnd, GwlExStyle);
        SetWindowLongPtr(_hwnd, GwlExStyle, automationWindow ? (exStyle | WsExAppWindow) & ~WsExToolWindow : (exStyle | WsExToolWindow) & ~WsExAppWindow);
        int on = 1;
        DwmSetWindowAttribute(_hwnd, DwmwaTransitionsForceDisabled, ref on, sizeof(int));
        int round = DwmwcpRound;
        DwmSetWindowAttribute(_hwnd, DwmwaWindowCornerPreference, ref round, sizeof(int));

        SystemBackdrop = new DesktopAcrylicBackdrop();
        Activated += OnActivated;
        // Group colors, the header color and the neutral tiles have a light and a dark version.
        Root.ActualThemeChanged += (_, _) =>
        {
            UpdateGlow();
            if (_drag is null && _pending is null && _renaming is null) RenderGroups();
        };
    }

    /// <summary>Shows the window once off-screen without activating it, so XAML has rendered before the first real open.</summary>
    private void Prewarm()
    {
        AppWindow.MoveAndResize(new RectInt32(-32000, -32000, 1000, 700));
        AppWindow.Show(false);
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (!_visible) AppWindow.Hide();
        });
    }

    // ---------------------------------------------------------------- show / hide

    internal void Toggle(TriggerEvent trigger)
    {
        // Trust the real window over the flag: if something hid or minimized the window behind the menu's back, a key
        // press must open it, not "hide" an already hidden menu.
        if (_visible && (!IsWindowVisible(_hwnd) || IsIconic(_hwnd)))
        {
            Log.Write($"Toggle via {trigger.Source}: the menu counted as open but its window was hidden; opening it");
            _visible = false;
            BoundsChanged?.Invoke(null);
        }
        if (_visible)
        {
            HideMenu();
            return;
        }
        // The Win key that hid the menu via deactivation must not reopen it right away.
        if (trigger.Source != TriggerSource.StartButton && Stopwatch.GetElapsedTime(_lastHiddenAt) < TimeSpan.FromMilliseconds(150)) return;
        ShowMenu(trigger);
    }

    private void ShowMenu(TriggerEvent trigger)
    {
        RetireReloadNotice();
        ReloadAfterError();
        RetryUnavailableLayout();
        UpdateStorageNotice();
        UpdateGlow();
        PositionFor(trigger);
        _lastTrigger = trigger;
        _visible = true;
        if (_reloadedAfterError) _reloadNoticeShown = true;
        AppWindow.Show(true);
        bool focused = ForceForeground();
        SearchBox.Focus(FocusState.Programmatic);
        if (GetWindowRect(_hwnd, out Rect bounds)) BoundsChanged?.Invoke(bounds);
        if (!focused) Log.Write($"Open via {trigger.Source}: could not take the foreground");

        TimeSpan toShown = Stopwatch.GetElapsedTime(trigger.Timestamp);
        EventHandler<object>? firstFrame = null;
        firstFrame = (_, _) =>
        {
            CompositionTarget.Rendering -= firstFrame;
            Log.Write($"Open via {trigger.Source}: shown after {toShown.TotalMilliseconds:F1} ms, first frame after {Stopwatch.GetElapsedTime(trigger.Timestamp).TotalMilliseconds:F1} ms");
        };
        CompositionTarget.Rendering += firstFrame;

        if (DateTime.UtcNow - _catalogLoadedAt > s_catalogMaxAge) RefreshCatalog();
        RequestIcons();
    }

    private void HideMenu()
    {
        if (!_visible) return;
        _visible = false;
        _lastHiddenAt = Stopwatch.GetTimestamp();
        BoundsChanged?.Invoke(null);
        CommitRename();
        CancelDrag();
        AppWindow.Hide();
        SearchBox.Text = "";
        CloseFolders();
        if (_allRows.Count > 0) AppList.ScrollIntoView(_allRows[0]);
        GroupScroll.ChangeView(0, 0, null, disableAnimation: true);
    }

    private void OnActivated(object sender, WindowActivatedEventArgs args)
    {
        if (!Program.IsUiTest && args.WindowActivationState == WindowActivationState.Deactivated && _visible) HideMenu();
    }

    /// <summary>A click outside the menu (seen by the mouse hook) closes it, even if Windows never gave it the focus.</summary>
    internal void OnOutsideClick(Point point)
    {
        if (!_visible) return;
        // Context menus are separate popup windows of this process and may reach past the menu's edge.
        IntPtr hit = WindowFromPoint(point);
        if (hit != IntPtr.Zero && GetWindowThreadProcessId(hit, out uint processId) != 0 && processId == Environment.ProcessId)
        {
            var className = new System.Text.StringBuilder(256);
            GetClassName(hit, className, className.Capacity);
            GetWindowRect(hit, out Rect r);
            Log.Write($"Outside click at {point.X},{point.Y} kept open: own window {hit} '{className}' {r.Left},{r.Top},{r.Right},{r.Bottom}, menu {_hwnd}");
            return;
        }
        HideMenu();
    }

    /// <summary>
    /// Windows only lets a process take the foreground if it produced the last input. The hook swallowed that input, so
    /// an empty mouse event is sent first (PowerToys Run does the same). There is no Alt-tap fallback, because a failed one
    /// leaves the previous app in its menu-bar mode, and no thread input is attached, so a hung foreground app cannot block
    /// this window. If Windows still refuses, the menu shows without focus and an outside click still closes it.
    /// </summary>
    private bool ForceForeground()
    {
        int size = System.Runtime.InteropServices.Marshal.SizeOf<Input>();
        SendInput(1, [new Input { Type = InputMouse }], size);
        SetForegroundWindow(_hwnd);
        return GetForegroundWindow() == _hwnd;
    }

    private void PositionFor(TriggerEvent trigger)
    {
        IntPtr taskbar = FindWindow("Shell_TrayWnd", null);
        IntPtr monitor = trigger.Point is { } point
            ? MonitorFromPoint(point, MonitorDefaultToNearest)
            : MonitorFromWindow(taskbar, MonitorDefaultToPrimary);
        var info = new MonitorInfo { Size = System.Runtime.InteropServices.Marshal.SizeOf<MonitorInfo>() };
        GetMonitorInfo(monitor, ref info);
        double scale = GetDpiForMonitor(monitor, 0, out uint dpi, out _) == 0 ? dpi / 96.0 : 1.0;

        Rect work = info.Work;
        int margin = (int)Math.Round(12 * scale);
        // MoveAndResize takes the outer window size. Its border still consumes client space with the title bar hidden.
        // Measure that border instead of AdjustWindowRectExForDpi, which would also reserve the hidden caption.
        int frameWidth = 0, frameHeight = 0;
        if (GetWindowRect(_hwnd, out Rect outer) && GetClientRect(_hwnd, out Rect client))
        {
            uint currentDpi = GetDpiForWindow(_hwnd);
            double frameScale = currentDpi > 0 ? scale * 96 / currentDpi : 1;
            frameWidth = (int)Math.Ceiling(Math.Max(0, outer.Width - client.Width) * frameScale);
            frameHeight = (int)Math.Ceiling(Math.Max(0, outer.Height - client.Height) * frameScale);
        }
        (int width, int height) = MenuWindowSizing.FitClientArea(MenuWidthDip(), Math.Max(MenuHeightDip, GroupsHeightDip()),
            scale, frameWidth, frameHeight, work.Width - 2 * margin, work.Height - 2 * margin);

        int x = SystemActions.IsTaskbarCentered() ? work.Left + (work.Width - width) / 2 : work.Left + margin;
        bool taskbarAtTop = work.Top > info.Monitor.Top;
        int y = taskbarAtTop ? work.Top + margin : work.Bottom - height - margin;
        AppWindow.MoveAndResize(new RectInt32(x, y, width, height));
        if (_visible && GetWindowRect(_hwnd, out Rect bounds)) BoundsChanged?.Invoke(bounds);
    }

    /// <summary>Height the tallest group column needs, so the pinned area normally fits without scrolling.</summary>
    private double GroupsHeightDip()
    {
        const double header = 30 + 6, groupSpacing = 18, margins = 10 + 12 + 4;
        double tallest = 0;
        foreach (LayoutColumn column in _layout.Columns)
        {
            double height = 0;
            foreach (TileGroup group in column.Groups)
            {
                int rows = Math.Max(1, (group.Tiles.Count + TilesPerRow - 1) / TilesPerRow);
                height += header + rows * TileSize + (rows - 1) * TileGap;
            }
            height += Math.Max(0, column.Groups.Count - 1) * groupSpacing;
            tallest = Math.Max(tallest, height);
        }
        return tallest + margins;
    }

    private double MenuWidthDip()
    {
        int columns = Math.Max(1, _layout.Columns.Count);
        return ListWidthDip + GroupsChromeDip + columns * GroupWidth + (columns - 1) * ColumnsHost.ColumnSpacing;
    }

    internal void Shutdown()
    {
        _visible = false;
        _shell.Dispose();
        _icons.Dispose();
        Activated -= OnActivated;
        Close();
    }

    internal Task<PinReply> HandleExternalPin(PinRequest request, CancellationToken cancellationToken, string? equivalentExecutable)
    {
        var result = new TaskCompletionSource<PinReply>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!DispatcherQueue.TryEnqueue(() =>
        {
            if (cancellationToken.IsCancellationRequested) { result.TrySetCanceled(cancellationToken); return; }
            try
            {
                if (request.Operation == "groups")
                {
                    result.SetResult(new(true, Groups: _layout.AllGroups.Select(group => new PinGroup(group.Id, group.Name)).ToList()));
                    return;
                }
                if (_layoutUnavailable || _recoveringFromError || LayoutStore.StorageDisabled)
                {
                    result.SetResult(new(false, "The saved layout is unavailable. Reopen Nax-StartMenu and try again."));
                    return;
                }
                TileGroup? target = _layout.AllGroups.FirstOrDefault(group => group.Id == request.GroupId);
                if (target is null || request.AppId is null)
                {
                    result.SetResult(new(false, "The selected group no longer exists."));
                    return;
                }
                PinReply reply = ExternalPinning.Apply(_layout, _store, request.AppId, target.Id, equivalentExecutable);
                _saveError = reply.Error;
                UpdateStorageNotice();
                if (!reply.Success) { result.SetResult(reply); return; }
                RenderGroups();
                RequestIcon(GetItem(request.AppId), urgent: true);
                RefreshCatalog();
                result.SetResult(new(true));
            }
            catch (Exception ex) { result.TrySetResult(new(false, ex.Message)); }
        })) result.SetResult(new(false, "Nax-StartMenu is shutting down."));
        return result.Task;
    }

    // ---------------------------------------------------------------- layout persistence

    /// <summary>
    /// Loads the layout. When the file exists but cannot be read (locked by a backup or sync program), the menu runs with
    /// a temporary layout, never saves over the real file, and tries again each time it opens.
    /// </summary>
    private StartLayout LoadLayout(bool quick = false)
    {
        LayoutLoadResult result;
        try
        {
            result = _store.Load(quick);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            result = new LayoutLoadResult(null, LayoutLoadStatus.Unreadable, Error: ex.Message);
        }
        if (result.BackupPath is { } backup) Log.Write($"The damaged layout was preserved at {backup}.");
        _layoutUnavailable = result.Status == LayoutLoadStatus.Unreadable;
        if (_layoutUnavailable)
        {
            Log.Write($"The layout could not be read ({result.Error}). Changes are not saved until it can be read again.");
            return StartLayout.CreateEmpty(Loc.NewGroup);
        }
        if (result.Layout is { } layout)
        {
            Log.Write($"Loaded layout ({result.Status}): " + Describe(layout));
            return layout;
        }
        layout = Start11Import.FromRegistry() ?? StartLayout.CreateEmpty(Loc.NewGroup);
        Log.Write($"Created layout with {layout.AllGroups.Count()} groups (Start11 import: {Start11Import.IsAvailable()}, previous file: {result.Status})");
        _layout = layout;
        SaveLayout();
        return layout;
    }

    /// <summary>
    /// Retries a layout that could not be read at start; called when the menu opens. It reads once without waiting, so
    /// the menu never stalls while the file stays locked.
    /// </summary>
    private void RetryUnavailableLayout()
    {
        if (!_layoutUnavailable || LayoutStore.StorageDisabled) return;
        StartLayout layout = LoadLayout(quick: true);
        if (_layoutUnavailable) return;
        if (_unsavedTemporaryChanges) Log.Write("Changes made while the layout could not be read were discarded; the saved layout is shown again.");
        _unsavedTemporaryChanges = false;
        _layout = layout;
        RenderGroups();
    }

    /// <summary>
    /// Shows every notice that applies: at most one storage problem, the reload after an error (once, while the menu is
    /// open) and anything the data folder setup has to say.
    /// </summary>
    private void UpdateStorageNotice()
    {
        try
        {
            string? problem =
                LayoutStore.StorageDisabled ? Loc.StorageDisabledNotice + (DataFolderSetup.Problem is { } reason ? $" ({reason})" : "")
                : _layoutUnavailable ? Loc.LayoutLockedNotice
                : _saveError is { } error ? $"{Loc.SaveFailedNotice} ({error})"
                : null;
            string?[] notices =
            [
                problem,
                _recoveringFromError ? Loc.ChangesPausedAfterErrorNotice : _reloadedAfterError ? Loc.RecoveredFromErrorNotice : null,
                DataFolderSetup.Notice,
            ];
            string text = string.Join(Environment.NewLine, notices.Where(notice => notice is not null));
            StorageNotice.Text = text;
            StorageNotice.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            if (_reloadedAfterError && _visible) _reloadNoticeShown = true;
        }
        catch (Exception ex)
        {
            Log.Write("Showing the storage notice failed: " + ex.Message);
        }
    }

    /// <summary>
    /// Called after an error that the app caught and went on from. A layout change may have stopped halfway, so it is
    /// not saved: any drag is cancelled, the saved layout is loaded again, and the menu says so, so a change never
    /// disappears unnoticed. The reload happens at once, but at most once in ten seconds: an error that comes back on
    /// every render would otherwise reload and render without end, so a repeat waits for the next open of the menu.
    /// </summary>
    internal void RecoverFromError()
    {
        _recoveringFromError = true;
        try
        {
            CancelDrag();
        }
        catch (Exception ex)
        {
            Log.Write("Cancelling the drag after an error failed: " + ex.Message);
        }
        if (Stopwatch.GetElapsedTime(_lastAutomaticReload) < TimeSpan.FromSeconds(10))
        {
            // The reload waits for the next open; until then changes are not saved, and the menu says so right away.
            DispatcherQueue.TryEnqueue(UpdateStorageNotice);
            return;
        }
        _lastAutomaticReload = Stopwatch.GetTimestamp();
        DispatcherQueue.TryEnqueue(ReloadAfterError);
    }

    private bool _recoveringFromError;
    private bool _reloadedAfterError;
    private bool _reloadNoticeShown;
    private long _lastAutomaticReload = -Stopwatch.Frequency * 60;

    private void ReloadAfterError()
    {
        if (!_recoveringFromError) return;
        _recoveringFromError = false;
        _reloadedAfterError = true;
        _reloadNoticeShown = false;
        _renaming = null;
        try
        {
            _layout = LoadLayout(quick: true);
            Log.Write("Reloaded the saved layout after an error.");
            RenderGroups();
        }
        catch (Exception ex)
        {
            Log.Write("Reloading the layout after an error failed: " + ex.Message);
        }
        UpdateStorageNotice();
    }

    /// <summary>The reload notice is shown at one open of the menu; afterwards it goes away.</summary>
    private void RetireReloadNotice()
    {
        if (!_reloadNoticeShown) return;
        _reloadedAfterError = false;
        _reloadNoticeShown = false;
    }

    private void SaveLayout()
    {
        if (_recoveringFromError)
        {
            Log.Write("A layout change after an error was not saved; the saved layout is loaded again at the next open.");
            return;
        }
        if (_layoutUnavailable)
        {
            _unsavedTemporaryChanges = true; // never overwrite a layout that could not be read
            return;
        }
        try
        {
            _store.Save(_layout);
            _saveError = null;
            Log.Write("Saved layout: " + Describe(_layout));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _saveError = ex.Message;
            Log.Write("Saving the layout failed: " + ex.Message);
        }
        UpdateStorageNotice();
    }

    /// <summary>
    /// Keeps a dated copy before a change that replaces or removes a lot (import, removing a group or tiles of uninstalled
    /// apps). The five newest copies of each kind are kept, and the oldest one too, so the state from before the first such
    /// change survives any number of later ones. Returns false when no copy could be made of an existing layout.
    /// </summary>
    private bool BackUpLayout(string reason)
    {
        if (_layoutUnavailable || LayoutStore.StorageDisabled) return false;
        try
        {
            string copy = Path.Combine(LayoutStore.DataDirectory, $"layout.before-{reason}-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}.json");
            if (LayoutStore.IsRedirected(LayoutStore.DataDirectory) || LayoutStore.IsRedirected(copy)) return false;
            if (!_store.Exists) return true; // nothing saved yet, so nothing can be lost
            File.Copy(_store.FilePath, copy, overwrite: false);
            List<string> copies = Directory.GetFiles(LayoutStore.DataDirectory, $"layout.before-{reason}-*.json").Order().ToList();
            foreach (string old in copies.Skip(1).Reverse().Skip(5)) File.Delete(old);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"Backing up the layout before {reason} failed: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Keeps a dated copy before a change that replaces or removes a lot, and returns false when the change must not go
    /// ahead because the saved layout exists but could not be copied. While nothing is saved at all (the layout could not
    /// be read, or there is no protected folder), the change only affects the temporary layout and may go ahead.
    /// </summary>
    private bool BackUpBeforeBigChange(string reason)
    {
        if (_layoutUnavailable || LayoutStore.StorageDisabled || BackUpLayout(reason)) return true;
        Log.Write($"The {reason} was cancelled, because no backup of the layout could be made.");
        return false;
    }

    /// <summary>"Office(3), Medien(6) | Internet(5)": enough to trace lost or moved groups in the log.</summary>
    private static string Describe(StartLayout layout) =>
        string.Join(" | ", layout.Columns.Select(column => string.Join(", ", column.Groups.Select(group => $"{group.Name}({group.Tiles.Count})"))));

    // ---------------------------------------------------------------- app catalog and icons

    private void RefreshCatalog()
    {
        if (_catalogLoading) return;
        _catalogLoading = true;
        string[] pins = _layout.AllGroups.SelectMany(group => group.Tiles).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        _shell.Post(() =>
        {
            List<AppEntry> apps;
            var otherPins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                apps = AppCatalog.Enumerate(includeHidden: true);
                // Classified here, off the UI thread: a pinned path can lead to a slow or unreachable server through a
                // link, and checking it must never freeze the menu.
                var present = new HashSet<string>(apps.Select(app => app.Id), StringComparer.OrdinalIgnoreCase);
                foreach (string pin in pins.Where(pin => !present.Contains(pin) && AppLauncher.IsOtherPin(pin))) otherPins.Add(pin);
            }
            catch (Exception ex)
            {
                Log.Write("Reading the app list failed: " + ex);
                apps = [];
            }
            DispatcherQueue.TryEnqueue(() => ApplyCatalog(apps, pins, otherPins));
        }, urgent: true);
    }

    private void ApplyCatalog(List<AppEntry> apps, string[] checkedPins, HashSet<string> otherPins)
    {
        _catalogLoading = false;
        if (apps.Count == 0) return;
        _catalogLoadedAt = DateTime.UtcNow;
        _checkedPins = new HashSet<string>(checkedPins, StringComparer.OrdinalIgnoreCase);
        _otherPins = otherPins;
        List<AppEntry> sorted = AppSorting.Sort(apps, _culture);
        bool changed = !sorted.SequenceEqual(_catalogSnapshot);
        _catalogSnapshot = sorted;
        _sortedApps = sorted.Where(app => app.ShowInAppList).ToList();

        // A newly imported pin can refer to a hidden shell entry in an otherwise unchanged catalog.
        foreach (string id in _layout.AllGroups.SelectMany(group => group.Tiles)) GetItem(id);

        var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (AppEntry app in sorted)
        {
            present.Add(app.Id);
            if (!app.ShowInAppList && !_items.ContainsKey(app.Id)) continue;
            AppItem item = GetItem(app.Id);
            item.Name = app.Name;
            item.IsMissing = false;
        }
        foreach (AppItem item in _items.Values)
        {
            item.IsMissing = !present.Contains(item.Id) && !IsOtherPin(item.Id);
        }

        RemoveUninstalledPins(sorted);
        RequestIcons(); // Retry failed icons even when the catalog itself did not change.
        if (!changed) return;
        Log.Write($"The app list contains {_sortedApps.Count} applications. {sorted.Count - _sortedApps.Count} other shell entries are hidden.");

        // Apps in a Start Menu folder of their program show under one folder row, sorted in with the other apps.
        var topRows = new List<(string Name, object Row)>();
        topRows.AddRange(_sortedApps.Where(app => app.Folder is null).Select(app => (app.Name, (object)_items[app.Id])));
        topRows.AddRange(_sortedApps.Where(app => app.Folder is not null)
            .GroupBy(app => app.Folder!, StringComparer.CurrentCultureIgnoreCase)
            .Select(folder => (folder.Key, (object)new FolderItem(folder.Key, folder.Select(app => _items[app.Id]).ToList()))));
        _allRows = [];
        _folderChildren.Clear();
        string? header = null;
        foreach ((string name, object row) in AppSorting.SortByName(topRows, entry => entry.Name, _culture))
        {
            string letter = AppSorting.HeaderOf(name);
            if (letter != header)
            {
                header = letter;
                _allRows.Add(new HeaderItem(letter));
            }
            _allRows.Add(row);
        }
        ApplySearch();
        if (_drag is null && _pending is null && _renaming is null) RenderGroups(); // keep elements involved in a press, drag or rename
    }

    private void RequestIcons()
    {
        foreach (string id in _layout.AllGroups.SelectMany(group => group.Tiles).Distinct(StringComparer.OrdinalIgnoreCase))
            RequestIcon(GetItem(id), urgent: true);
        foreach (AppEntry app in _sortedApps) RequestIcon(GetItem(app.Id), urgent: false);
    }

    /// <summary>
    /// Removes the tiles of apps that have been uninstalled (see <see cref="UninstalledPins"/>). Nothing is removed while
    /// the layout could not be read, a tile is being dragged or renamed, or no backup of the layout could be made.
    /// </summary>
    private void RemoveUninstalledPins(List<AppEntry> catalog)
    {
        var present = new HashSet<string>(catalog.Select(app => app.Id), StringComparer.OrdinalIgnoreCase);
        List<string> gone = _uninstalledPins.Update(_layout.AllGroups.SelectMany(group => group.Tiles), present, IsOtherPin, DateTime.UtcNow);
        if (gone.Count > 0) RemovePins(gone, "Removed the tiles of uninstalled apps");
    }

    /// <summary>The pinned apps that are no longer installed, for the "remove tiles of uninstalled apps" command.</summary>
    private List<string> MissingPins()
    {
        if (_catalogSnapshot.Count == 0) return []; // the app list has not been read yet
        var present = new HashSet<string>(_catalogSnapshot.Select(app => app.Id), StringComparer.OrdinalIgnoreCase);
        return UninstalledPins.RemovableNow(_layout.AllGroups.SelectMany(group => group.Tiles), present, IsOtherPin);
    }

    /// <summary>
    /// The result of <see cref="AppLauncher.IsOtherPin"/> from the last catalog read, worked out on the shell thread. A pin
    /// added since that read has not been checked yet and counts as another pin, so it is kept.
    /// </summary>
    private bool IsOtherPin(string id) => !_checkedPins.Contains(id) || _otherPins.Contains(id);

    private void RemovePins(List<string> ids, string logText)
    {
        if (_layoutUnavailable || _drag is not null || _pending is not null || _renaming is not null) return;
        if (!BackUpLayout("cleanup"))
        {
            Log.Write($"{logText} was skipped, because no backup of the layout could be made: {string.Join(", ", ids)}");
            return;
        }
        // Remember where each removed tile was, so the undo can put back exactly these tiles and nothing else.
        var places = new List<(string GroupId, int Index, string AppId)>();
        foreach (TileGroup group in _layout.AllGroups)
        {
            for (int i = 0; i < group.Tiles.Count; i++)
            {
                if (ids.Any(id => StartLayout.SameApp(id, group.Tiles[i]))) places.Add((group.Id, i, group.Tiles[i]));
            }
        }
        _beforeCleanup = places;
        foreach (string id in ids) _layout.Unpin(id);
        Log.Write($"{logText}: {string.Join(", ", ids)}");
        SaveLayout();
        RenderGroups();
    }

    /// <summary>Where the tiles of the last removal of uninstalled apps in this session were, for the undo command.</summary>
    private List<(string GroupId, int Index, string AppId)>? _beforeCleanup;

    /// <summary>
    /// Puts the tiles of the last cleanup back where they were, in groups that still exist, and changes nothing else, so
    /// everything the user did since stays. They are not removed automatically again in this session.
    /// </summary>
    private void UndoCleanup()
    {
        if (_beforeCleanup is not { } places || _layoutUnavailable || _drag is not null || _renaming is not null) return;
        _beforeCleanup = null;
        _uninstalledPins.Keep(places.Select(place => place.AppId));
        foreach ((string groupId, int index, string appId) in places.OrderBy(place => place.Index))
        {
            if (_layout.FindGroup(groupId) is not { } group || StartLayout.IndexOfApp(group.Tiles, appId) >= 0) continue;
            group.Tiles.Insert(Math.Min(index, group.Tiles.Count), appId);
        }
        Log.Write("Restored the tiles removed by the last cleanup: " + string.Join(", ", places.Select(place => place.AppId)));
        SaveLayout();
        RenderGroups();
    }

    private AppItem GetItem(string id)
    {
        if (!_items.TryGetValue(id, out AppItem? item))
        {
            AppEntry? entry = _catalogSnapshot.FirstOrDefault(app => StartLayout.SameApp(app.Id, id));
            item = new AppItem(id, entry?.Name ?? AppItem.NameFromId(id))
            {
                IsMissing = _catalogSnapshot.Count > 0 && entry is null && !IsOtherPin(id),
            };
            _items[id] = item;
        }
        return item;
    }

    private void RequestIcon(AppItem item, bool urgent)
    {
        if (!item.IconLoad.TryBegin(DateTime.UtcNow)) return;
        string id = item.Id;
        _icons.Post(() =>
        {
            IconPixels? pixels = null;
            TileColor? color = null;
            try
            {
                pixels = AppCatalog.GetIcon(id, _iconPixels);
                if (pixels is not null) color = IconColors.Dominant(pixels);
            }
            catch (Exception ex)
            {
                Log.Write($"Loading the icon for {id} failed: {ex.Message}");
            }
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
            {
                bool loaded = false;
                try
                {
                    if (pixels is null) return;
                    item.Icon = ToBitmap(pixels);
                    if (color is { } c) SetTileColor(item, c);
                    loaded = true;
                }
                catch (Exception ex)
                {
                    Log.Write($"Displaying the icon for {id} failed: {ex.Message}");
                }
                finally
                {
                    item.IconLoad.Complete(loaded, DateTime.UtcNow);
                }
            });
        }, urgent);
    }

    /// <summary>Tints a tile in its icon's color: a diagonal gradient with a faint edge, in the manner of Fluent cards.</summary>
    private static void SetTileColor(AppItem item, TileColor color)
    {
        Windows.UI.Color With(byte alpha) => Windows.UI.Color.FromArgb(alpha, color.R, color.G, color.B);
        var gradient = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(1, 1) };
        gradient.GradientStops.Add(new GradientStop { Color = With(0x80), Offset = 0 });
        gradient.GradientStops.Add(new GradientStop { Color = With(0x38), Offset = 1 });
        item.TileBackground = gradient;
        item.TileBorder = new SolidColorBrush(With(0x59));
    }

    private static WriteableBitmap ToBitmap(IconPixels pixels)
    {
        var bitmap = new WriteableBitmap(pixels.Width, pixels.Height);
        using (Stream stream = bitmap.PixelBuffer.AsStream()) stream.Write(pixels.Bgra);
        bitmap.Invalidate();
        return bitmap;
    }

    // ---------------------------------------------------------------- app list and search

    private void WireInput()
    {
        SearchBox.TextChanged += (_, _) => ApplySearch();
        SearchBox.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(OnSearchKeyDown), handledEventsToo: true);
        AppList.ItemClick += (_, e) =>
        {
            if (_suppressTap) return;
            if (e.ClickedItem is AppItem item) Launch(item, asAdministrator: IsCtrlShiftDown());
            else if (e.ClickedItem is FolderItem folder) ToggleFolder(folder);
        };
        AppList.ContainerContentChanging += (_, e) =>
        {
            bool header = e.Item is HeaderItem;
            e.ItemContainer.IsHitTestVisible = !header;
            e.ItemContainer.IsTabStop = !header;
            e.ItemContainer.IsEnabled = !header;
            // Apps of an open folder are indented under it; search results are not.
            bool inFolder = e.Item is AppItem app && _folderChildren.Contains(app) && ReferenceEquals(AppList.ItemsSource, _allRows);
            e.ItemContainer.Padding = new Thickness(inFolder ? 34 : 10, 0, 10, 0);
        };
        // Handle Up before ListView changes selection: a bubbling handler sees index 0 when Up moved from
        // the second result to the first and would incorrectly send focus straight back to the query.
        AppList.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Up || SearchBox.Text.Trim().Length == 0) return;
            int previous = SearchResultNavigation.PreviousIndex(AppList.SelectedIndex, AppList.Items.Count);
            if (previous < 0)
            {
                SearchBox.Focus(FocusState.Keyboard);
            }
            else
            {
                AppList.SelectedIndex = previous;
                AppList.ScrollIntoView(AppList.SelectedItem);
                if (AppList.ContainerFromIndex(previous) is ListViewItem container) container.Focus(FocusState.Keyboard);
            }
            e.Handled = true;
        };
        AppList.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler((_, e) =>
        {
            if (e.Handled || e.Key != VirtualKey.Enter) return;
            if (AppList.SelectedItem is AppItem item) Launch(item, asAdministrator: IsCtrlShiftDown());
            else if (AppList.SelectedItem is FolderItem folder) ToggleFolder(folder);
            else return;
            e.Handled = true;
        }), handledEventsToo: true);
        AppList.RightTapped += OnAppListRightTapped;
        WireDragInput();
        Root.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(OnRootKeyDown), handledEventsToo: true);
        GroupScroll.RightTapped += OnGroupAreaRightTapped;
    }

    private void ToggleFolder(FolderItem folder)
    {
        int index = _allRows.IndexOf(folder);
        if (index < 0) return;
        folder.IsExpanded = !folder.IsExpanded;
        if (folder.IsExpanded)
        {
            for (int i = 0; i < folder.Apps.Count; i++)
            {
                _folderChildren.Add(folder.Apps[i]);
                _allRows.Insert(index + 1 + i, folder.Apps[i]);
            }
            // The folder was clicked in the viewport. Keep that anchor instead of starting a virtualized scroll
            // to its last child while WinUI is still processing the insertions and the click.
        }
        else
        {
            foreach (AppItem app in folder.Apps)
            {
                _folderChildren.Remove(app);
                _allRows.RemoveAt(index + 1);
            }
        }
    }

    /// <summary>Closes every open folder, so the list starts tidy the next time the menu opens.</summary>
    private void CloseFolders()
    {
        foreach (FolderItem folder in _allRows.OfType<FolderItem>().Where(folder => folder.IsExpanded).ToList()) ToggleFolder(folder);
    }

    private void ApplySearch()
    {
        string query = SearchBox.Text.Trim();
        if (query.Length == 0)
        {
            AppList.ItemsSource = _allRows;
            NoResultsText.Visibility = Visibility.Collapsed;
            return;
        }
        List<object> results = AppSorting.Search(_sortedApps, query).Select(app => (object)_items[app.Id]).ToList();
        AppList.ItemsSource = results;
        NoResultsText.Visibility = results.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (results.Count > 0) AppList.SelectedIndex = 0;
    }

    private void OnSearchKeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Enter:
                AppItem? target = AppList.SelectedItem as AppItem
                    ?? (SearchBox.Text.Trim().Length > 0 ? AppList.Items.OfType<AppItem>().FirstOrDefault() : null);
                if (target is not null) Launch(target, asAdministrator: IsCtrlShiftDown());
                e.Handled = true;
                break;
            case VirtualKey.Down:
                int first = AppList.Items.ToList().FindIndex(row => row is AppItem or FolderItem);
                if (first >= 0)
                {
                    int selected = AppList.SelectedIndex;
                    AppList.SelectedIndex = selected >= 0 && selected < AppList.Items.Count && AppList.Items[selected] is AppItem or FolderItem
                        ? selected : first;
                    AppList.ScrollIntoView(AppList.SelectedItem);
                    if (AppList.ContainerFromIndex(AppList.SelectedIndex) is ListViewItem container) container.Focus(FocusState.Keyboard);
                    else AppList.Focus(FocusState.Keyboard);
                }
                e.Handled = true;
                break;
        }
    }

    private void OnRootKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.F && IsKeyDown(VirtualKey.Control) && _renaming is null && _drag is null)
        {
            SearchBox.Focus(FocusState.Keyboard);
            SearchBox.SelectAll();
            e.Handled = true;
            return;
        }
        if (e.Handled || e.Key != VirtualKey.Escape || _renaming is not null) return;
        if (_drag is not null)
        {
            CancelDrag();
            e.Handled = true;
            return;
        }
        if (SearchBox.Text.Length > 0)
        {
            SearchBox.Text = "";
            SearchBox.Focus(FocusState.Programmatic);
        }
        else
        {
            HideMenu();
        }
        e.Handled = true;
    }

    // Use the state belonging to this queued UI event, rather than physical state that may already include a release.
    private static bool IsKeyDown(VirtualKey key) =>
        (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key) & Windows.UI.Core.CoreVirtualKeyStates.Down) != 0;

    private static bool IsCtrlShiftDown() => IsKeyDown(VirtualKey.Control) && IsKeyDown(VirtualKey.Shift);

    private void OnAppListRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is not AppItem item) return;
        MenuFlyout flyout = CreateAppFlyout(item, tileGroup: null);
        flyout.ShowAt((FrameworkElement)e.OriginalSource, new FlyoutShowOptions { Position = e.GetPosition((UIElement)e.OriginalSource) });
        e.Handled = true;
    }

    private MenuFlyout CreateAppFlyout(AppItem item, TileGroup? tileGroup)
    {
        var flyout = new MenuFlyout();
        flyout.Items.Add(MenuItem(Loc.Open, "", () => Launch(item, asAdministrator: false)));
        bool desktopApp = AppLauncher.IsDesktopAppId(item.Id); // no disk access on the UI thread
        if (desktopApp)
        {
            flyout.Items.Add(MenuItem(Loc.RunAsAdministrator, "", () => Launch(item, asAdministrator: true)));
            flyout.Items.Add(MenuItem(Loc.OpenFileLocation, "", () =>
            {
                HideMenu();
                AppLauncher.OpenFileLocation(item.Id, ex => Log.Write($"Open file location failed: {ex.Message}"));
            }));
        }
        flyout.Items.Add(new MenuFlyoutSeparator());

        if (tileGroup is not null)
        {
            flyout.Items.Add(MenuItem(Loc.Unpin, "", () =>
            {
                int index = StartLayout.IndexOfApp(tileGroup.Tiles, item.Id);
                _layout.RemoveTile(tileGroup.Id, item.Id);
                SaveLayout();
                RenderGroups();
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (_visible) FocusTile(tileGroup.Id, item.Id, index);
                });
            }));
        }
        else
        {
            var pinTo = new MenuFlyoutSubItem { Text = Loc.PinTo, Icon = new FontIcon { Glyph = "" } };
            foreach (TileGroup group in _layout.AllGroups)
            {
                TileGroup target = group;
                pinTo.Items.Add(MenuItem(string.IsNullOrWhiteSpace(group.Name) ? "…" : group.Name, null, () =>
                {
                    _layout.PlaceTile(item.Id, target.Id, target.Tiles.Count);
                    SaveLayout();
                    RenderGroups();
                }));
            }
            pinTo.Items.Add(new MenuFlyoutSeparator());
            pinTo.Items.Add(MenuItem(Loc.NewGroup, "", () =>
            {
                TileGroup created = _layout.AddGroup(ShortestColumn(), int.MaxValue, Loc.NewGroup);
                created.Tiles.Add(item.Id);
                SaveLayout();
                RenderGroups();
                StartRename(created.Id);
            }));
            flyout.Items.Add(pinTo);
            if (_layout.IsPinned(item.Id))
            {
                flyout.Items.Add(MenuItem(Loc.Unpin, "", () =>
                {
                    _layout.Unpin(item.Id);
                    SaveLayout();
                    RenderGroups();
                }));
            }
        }
        return flyout;
    }

    private static MenuFlyoutItem MenuItem(string text, string? glyph, Action action)
    {
        var menuItem = new MenuFlyoutItem { Text = text };
        if (glyph is not null) menuItem.Icon = new FontIcon { Glyph = glyph };
        menuItem.Click += (_, _) => action();
        return menuItem;
    }

    private void Launch(AppItem item, bool asAdministrator)
    {
        // Let the new process take the foreground even though this window hides in the same moment.
        AllowSetForegroundWindow(AsfwAny);
        AppLauncher.LaunchAsync(item.Id, asAdministrator, ex => Log.Write($"Launch of {item.Id} failed: {ex.Message}"));
        HideMenu();
    }

    // ---------------------------------------------------------------- left rail

    private void BuildRail()
    {
        Rail.Children.Add(RailButton(Loc.Account, "", 0xFFC4A7FF, () => Open("ms-settings:yourinfo")));
        Rail.Children.Add(RailButton(Loc.Documents, "", 0xFFA78BFA, () => Open("shell:Personal")));
        Rail.Children.Add(RailButton(Loc.Downloads, "", 0xFFF0A3FF, () => Open("shell:Downloads")));
        Rail.Children.Add(RailButton(Loc.Music, "", 0xFFFF8FB8, () => Open("shell:My Music")));
        Rail.Children.Add(RailButton(Loc.Pictures, "", 0xFFE879F9, () => Open("shell:My Pictures")));
        Rail.Children.Add(RailButton(Loc.Videos, "", 0xFFC084FC, () => Open("shell:My Video")));
        Rail.Children.Add(RailButton(Loc.Explorer, "", 0xFFD8B4FE, () => Open("explorer.exe")));
        Rail.Children.Add(RailButton(Loc.Settings, "", 0xFFB9A7D6, () => Open("ms-settings:")));

        Button power = RailButton(Loc.Power, "", 0xFFFB7185, null);
        var flyout = new MenuFlyout { Placement = FlyoutPlacementMode.RightEdgeAlignedBottom };
        flyout.Items.Add(MenuItem(Loc.Lock, "", () => { HideMenu(); SystemActions.Lock(); }));
        flyout.Items.Add(MenuItem(Loc.SignOut, "", () => { HideMenu(); SystemActions.SignOut(); }));
        flyout.Items.Add(new MenuFlyoutSeparator());
        flyout.Items.Add(MenuItem(Loc.Sleep, "", () => { HideMenu(); SystemActions.Sleep(); }));
        flyout.Items.Add(MenuItem(Loc.ShutDown, "", () => { HideMenu(); SystemActions.ShutDown(); }));
        flyout.Items.Add(MenuItem(Loc.Restart, "", () => { HideMenu(); SystemActions.Restart(); }));
        power.Flyout = flyout;
        Rail.Children.Add(power);

        void Open(string target)
        {
            HideMenu();
            AppLauncher.OpenShellTarget(target, onError: ex => Log.Write($"Opening {target} failed: {ex.Message}"));
        }
    }

    /// <param name="color">The icon color as 0xAARRGGBB; each place has its own, so the rail reads at a glance.</param>
    private static Button RailButton(string name, string glyph, uint color, Action? action)
    {
        var button = new Button
        {
            Width = 40,
            Height = 40,
            Padding = new Thickness(0),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(8),
            Content = new FontIcon
            {
                Glyph = glyph,
                FontSize = 16,
                Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb((byte)(color >> 24), (byte)(color >> 16), (byte)(color >> 8), (byte)color)),
            },
        };
        ToolTipService.SetToolTip(button, name);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, name);
        if (action is not null) button.Click += (_, _) => action();
        return button;
    }

    // ---------------------------------------------------------------- accent glow

    // The menu's own purple palette; it does not follow the Windows accent color (App.xaml sets the accent to it as well).
    private static readonly Windows.UI.Color s_glowStart = Windows.UI.Color.FromArgb(255, 0x8B, 0x3D, 0xFF);
    private static readonly Windows.UI.Color s_glowEnd = Windows.UI.Color.FromArgb(255, 0xD9, 0x46, 0xEF);

    // Group titles cycle through these shades of violet, orchid and pink, one per group, in a dark and a light version.
    private static readonly (uint Dark, uint Light)[] s_groupColors =
    [
        (0xFFC4A7FF, 0xFF6D28D9), (0xFFF0A3FF, 0xFFA21CAF), (0xFFFF9EC7, 0xFFBE185D), (0xFFD8B4FE, 0xFF7E22CE),
        (0xFFF472B6, 0xFFDB2777), (0xFFE9A8F2, 0xFF86198F), (0xFFB794F4, 0xFF5B21B6),
    ];

    private ElementTheme? _glowTheme;

    /// <summary>
    /// Lays a soft violet to magenta wash over the acrylic: violet in the top left corner behind the list, magenta in the
    /// bottom right corner, fading out towards the middle. Letter headers are lavender.
    /// </summary>
    private void UpdateGlow()
    {
        if (_glowTheme == Root.ActualTheme) return;
        _glowTheme = Root.ActualTheme;
        Windows.UI.Color start = s_glowStart, end = s_glowEnd;
        Windows.UI.Color With(Windows.UI.Color color, byte alpha) => Windows.UI.Color.FromArgb(alpha, color.R, color.G, color.B);

        var glow = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(1, 1) };
        glow.GradientStops.Add(new GradientStop { Color = With(start, 0x4A), Offset = 0 });
        glow.GradientStops.Add(new GradientStop { Color = With(start, 0x00), Offset = 0.5 });
        glow.GradientStops.Add(new GradientStop { Color = With(end, 0x00), Offset = 0.55 });
        glow.GradientStops.Add(new GradientStop { Color = With(end, 0x38), Offset = 1 });
        Glow.Background = glow;

        ((SolidColorBrush)Application.Current.Resources["HighlightTextBrush"]).Color = Root.ActualTheme == ElementTheme.Light
            ? Windows.UI.Color.FromArgb(255, 0x6D, 0x28, 0xD9)
            : Windows.UI.Color.FromArgb(255, 0xC4, 0xA7, 0xFF);
    }

    private Brush GroupTitleBrush(int index)
    {
        (uint dark, uint light) = s_groupColors[index % s_groupColors.Length];
        uint color = Root.ActualTheme == ElementTheme.Light ? light : dark;
        return new SolidColorBrush(Windows.UI.Color.FromArgb((byte)(color >> 24), (byte)(color >> 16), (byte)(color >> 8), (byte)color));
    }

    // ---------------------------------------------------------------- group area background menu

    private void OnGroupAreaRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (e.Handled) return;
        var flyout = new MenuFlyout();
        flyout.Items.Add(MenuItem(Loc.NewGroup, "", () =>
        {
            TileGroup created = _layout.AddGroup(ShortestColumn(), int.MaxValue, Loc.NewGroup);
            SaveLayout();
            RenderGroups();
            StartRename(created.Id);
        }));
        List<string> missing = MissingPins();
        if (missing.Count > 0)
        {
            flyout.Items.Add(MenuItem($"{Loc.RemoveUninstalledTiles} ({missing.Count})", "", () =>
            {
                // The catalog may have refreshed since the flyout opened; keep apps that have returned meanwhile.
                List<string> stillMissing = MissingPins().Intersect(missing, StringComparer.OrdinalIgnoreCase).ToList();
                if (stillMissing.Count > 0) RemovePins(stillMissing, "Removed the tiles of uninstalled apps on request");
            }));
        }
        if (_beforeCleanup is { } before)
        {
            flyout.Items.Add(MenuItem($"{Loc.UndoCleanup} ({before.Count})", "", UndoCleanup));
        }
        if (Start11Import.IsAvailable())
        {
            flyout.Items.Add(MenuItem(Loc.ImportStart11, "", () =>
            {
                if (Start11Import.FromRegistry() is not { } imported) return;
                if (!BackUpBeforeBigChange("import")) return;
                _layout = imported;
                SaveLayout();
                RenderGroups();
                foreach (string id in _layout.AllGroups.SelectMany(group => group.Tiles)) RequestIcon(GetItem(id), urgent: true);
            }));
        }
        flyout.Items.Add(new MenuFlyoutSeparator());
        // The sign-in task can only be changed with administrator rights, i.e. from the elevated (installed) menu.
        if (AppLauncher.IsElevated)
        {
            // The Task Scheduler is another process, so it is only asked on a background thread (see RefreshAutostart).
            var autostart = new ToggleMenuFlyoutItem { Text = Loc.StartWithWindows, IsChecked = _autostart == true, IsEnabled = _autostart is not null };
            autostart.Click += (_, _) =>
            {
                bool wanted = autostart.IsChecked;
                _autostart = null;
                Task.Run(() =>
                {
                    bool changed;
                    try
                    {
                        changed = StartupTask.SetAutostart(wanted);
                    }
                    catch (Exception ex)
                    {
                        // An unexpected task definition (edited by hand, for example) must not leave the switch disabled.
                        Log.Write("Changing the start with Windows failed: " + ex.Message);
                        changed = false;
                    }
                    DispatcherQueue.TryEnqueue(() => _autostart = changed ? wanted : !wanted);
                });
            };
            flyout.Items.Add(autostart);
        }
        flyout.Items.Add(MenuItem(Loc.Exit, "", () => ExitRequested?.Invoke()));
        flyout.ShowAt(GroupScroll, new FlyoutShowOptions { Position = e.GetPosition(GroupScroll) });
        e.Handled = true;
    }

    /// <summary>The "start with Windows" setting, read from the Task Scheduler in the background; null while unknown.</summary>
    private bool? _autostart;

    private void RefreshAutostart()
    {
        if (!AppLauncher.IsElevated) return;
        Task.Run(() =>
        {
            try
            {
                bool enabled = StartupTask.IsAutostartEnabled();
                DispatcherQueue.TryEnqueue(() => _autostart = enabled);
            }
            catch (Exception ex)
            {
                Log.Write("Reading the start with Windows failed: " + ex.Message);
            }
        });
    }

    private int ShortestColumn()
    {
        _layout.EnsureColumns();
        int best = 0;
        for (int c = 1; c < _layout.Columns.Count; c++)
        {
            if (ColumnWeight(c) < ColumnWeight(best)) best = c;
        }
        return best;

        int ColumnWeight(int column) => _layout.Columns[column].Groups.Sum(group => 1 + Math.Max(1, (group.Tiles.Count + TilesPerRow - 1) / TilesPerRow) * 2);
    }
}
