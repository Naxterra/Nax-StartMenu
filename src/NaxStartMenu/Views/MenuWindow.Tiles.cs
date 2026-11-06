using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using NaxStartMenu.Core.Layout;
using NaxStartMenu.Services;
using Windows.Foundation;
using Windows.System;
using DispatcherQueuePriority = Microsoft.UI.Dispatching.DispatcherQueuePriority;

namespace NaxStartMenu.Views;

/// <summary>
/// The pinned groups and drag and drop.
/// </summary>
/// <remarks>
/// <para>
/// Each group is a fixed grid of three tiles per row. While a tile is dragged over a group, a placeholder sits in the
/// cell under the pointer and only the tiles after it in that group move one cell on; nothing else changes. Dropping puts
/// the tile exactly where the placeholder is.
/// </para>
/// <para>
/// Dragging is done here with plain pointer events and pointer capture, not with the system drag and drop of WinUI:
/// that does not work at all in an elevated process (UIPI), and this menu runs elevated.
/// </para>
/// </remarks>
public sealed partial class MenuWindow
{
    private const double TileSize = 96;
    private const double TileGap = 4;
    private const int TilesPerRow = 3;
    private const double GroupWidth = TilesPerRow * TileSize + (TilesPerRow - 1) * TileGap;
    private const double DimmedSourceOpacity = 0.35;
    private const double DragThreshold = 6;

    private readonly List<GroupView> _groupViews = [];
    private readonly List<ColumnView> _columnViews = [];
    private (GroupView View, TextBox Editor)? _renaming;

    private PendingDrag? _pending;
    private DragPayload? _drag;
    private DropTarget? _target;
    private FrameworkElement? _ghost;
    private Point _ghostOffset;
    private bool _suppressTap;
    private Control? _dragListRow;

    private abstract record DragPayload;

    /// <param name="Source">Null when the app comes from the app list.</param>
    private sealed record TileDrag(string AppId, TileSource? Source) : DragPayload;

    private sealed record GroupDrag(string GroupId) : DragPayload;

    /// <summary>A press that becomes a drag once the pointer has moved a few pixels.</summary>
    /// <param name="ListRow">The app list row it started on, whose hover look must be reset afterwards.</param>
    private sealed record PendingDrag(DragPayload Payload, Point Start, uint PointerId, Point GhostOffset, Func<FrameworkElement> CreateGhost, Control? ListRow = null);

    private abstract record DropTarget;

    private sealed record GroupTarget(GroupView View) : DropTarget;

    private sealed record ColumnTarget(ColumnView Column, int Index) : DropTarget;

    private sealed record NewGroupTarget(ColumnView Column) : DropTarget;

    private sealed class GroupView(TileGroup group, int column)
    {
        public TileGroup Group { get; } = group;
        public int Column { get; } = column;
        public StackPanel Root { get; } = new() { Spacing = 6, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
        public Grid Header { get; } = new() { Height = 30, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
        public TextBlock Title { get; } = new() { VerticalAlignment = VerticalAlignment.Center, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        public Grid Tiles { get; } = new() { ColumnSpacing = TileGap, RowSpacing = TileGap, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
        public List<FrameworkElement> TileElements { get; } = [];
        public Border Placeholder { get; } = new() { Width = TileSize, Height = TileSize, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(2) };
        public TextBlock EmptyHint { get; } = new() { Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Text = Loc.EmptyGroup };
        public int? PreviewIndex { get; set; }
    }

    private sealed class ColumnView(int index)
    {
        public int Index { get; } = index;
        public StackPanel Stack { get; } = new() { Spacing = 18, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), MinHeight = 200 };
        // The negative margins cancel the extra stack spacing, so showing the line never shifts the groups.
        public Border Insertion { get; } = new() { Height = 3, Margin = new Thickness(0, -10.5, 0, -10.5), CornerRadius = new CornerRadius(1.5), Visibility = Visibility.Collapsed };
        public Border DropZone { get; } = new() { Height = 64, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), Visibility = Visibility.Collapsed };
        public List<GroupView> Groups { get; } = [];
    }

    // ---------------------------------------------------------------- rendering

    private void RenderGroups()
    {
        var focused = _groupViews.SelectMany(view => view.TileElements.OfType<Button>()
            .Select((tile, index) => (GroupId: view.Group.Id, Index: index, Tile: tile)))
            .FirstOrDefault(entry => entry.Tile.FocusState == FocusState.Keyboard);
        _layout.EnsureColumns();
        _groupViews.Clear();
        _columnViews.Clear();
        ColumnsHost.Children.Clear();
        ColumnsHost.ColumnDefinitions.Clear();

        Brush accent = ThemeBrush("AccentFillColorDefaultBrush");
        for (int c = 0; c < _layout.Columns.Count; c++)
        {
            ColumnsHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(GroupWidth) });
            var column = new ColumnView(c);
            column.Insertion.Background = accent;
            column.DropZone.Background = ThemeBrush("DropZoneBrush");
            column.DropZone.BorderBrush = ThemeBrush("ControlStrokeColorDefaultBrush");
            column.DropZone.Child = new TextBlock
            {
                Text = Loc.DropForNewGroup,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = ThemeBrush("TextFillColorSecondaryBrush"),
            };

            foreach (TileGroup group in _layout.Columns[c].Groups)
            {
                GroupView view = BuildGroup(group, c);
                column.Groups.Add(view);
                _groupViews.Add(view);
                column.Stack.Children.Add(view.Root);
            }
            column.Stack.Children.Add(column.DropZone);
            Grid.SetColumn(column.Stack, c);
            ColumnsHost.Children.Add(column.Stack);
            _columnViews.Add(column);
        }
        if (_visible && _lastTrigger is { } trigger) PositionFor(trigger); // a column may have grown or shrunk
        if (_visible && focused.Tile is not null) FocusTile(focused.GroupId, ((AppItem)focused.Tile.Tag).Id, focused.Index);
    }

    private void FocusTile(string groupId, string appId, int fallbackIndex)
    {
        List<FrameworkElement>? tiles = _groupViews.FirstOrDefault(view => view.Group.Id == groupId)?.TileElements;
        FrameworkElement? target = tiles?.FirstOrDefault(tile => tile.Tag is AppItem app && StartLayout.SameApp(app.Id, appId))
            ?? (tiles is { Count: > 0 } ? tiles[Math.Clamp(fallbackIndex, 0, tiles.Count - 1)] : null);
        if (target is Control control)
        {
            control.Focus(FocusState.Keyboard);
            control.StartBringIntoView();
        }
        else SearchBox.Focus(FocusState.Keyboard);
    }

    private GroupView BuildGroup(TileGroup group, int column)
    {
        var view = new GroupView(group, column);
        view.Title.Text = group.Name;
        view.Title.Foreground = GroupTitleBrush(_groupViews.Count);
        view.Header.Children.Add(view.Title);
        view.Header.PointerPressed += (_, e) =>
        {
            if (_renaming?.View == view) return; // clicks in the name editor
            Point offset = e.GetCurrentPoint(view.Header).Position;
            BeginPending(e, new GroupDrag(group.Id), offset, () => CreateGroupGhost(group));
        };
        view.Header.DoubleTapped += (_, e) =>
        {
            StartRename(group.Id);
            e.Handled = true;
        };
        view.Header.RightTapped += (_, e) =>
        {
            CreateGroupFlyout(group).ShowAt(view.Header, new FlyoutShowOptions { Position = e.GetPosition(view.Header) });
            e.Handled = true;
        };

        for (int i = 0; i < TilesPerRow; i++) view.Tiles.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(TileSize) });
        view.Placeholder.BorderBrush = ThemeBrush("AccentFillColorDefaultBrush");
        view.Placeholder.Background = ThemeBrush("DropZoneBrush");
        view.EmptyHint.Foreground = ThemeBrush("TextFillColorTertiaryBrush");
        Grid.SetColumnSpan(view.EmptyHint, TilesPerRow);

        for (int i = 0; i < group.Tiles.Count; i++) view.TileElements.Add(CreateTile(GetItem(group.Tiles[i]), group, i));
        view.Tiles.Children.Add(view.EmptyHint);
        view.Tiles.Children.Add(view.Placeholder);
        foreach (FrameworkElement tile in view.TileElements) view.Tiles.Children.Add(tile);

        view.Root.Children.Add(view.Header);
        view.Root.Children.Add(view.Tiles);
        ArrangeGroup(view);
        return view;
    }

    /// <summary>Icon and name on a tile background; used for tiles and for the drag image.</summary>
    private Grid CreateTileVisual(AppItem item, Brush background)
    {
        var icon = new Image
        {
            Width = 40,
            Height = 40,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, -14, 0, 0),
        };
        icon.SetBinding(Image.SourceProperty, new Binding { Source = item, Path = new PropertyPath(nameof(AppItem.Icon)) });
        var label = new TextBlock
        {
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 2,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(7, 0, 7, 5),
        };
        label.SetBinding(TextBlock.TextProperty, new Binding { Source = item, Path = new PropertyPath(nameof(AppItem.Name)) });
        var tile = new Grid { Width = TileSize, Height = TileSize, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Tag = item };
        tile.SetBinding(Panel.BackgroundProperty, new Binding { Source = item, Path = new PropertyPath(nameof(AppItem.TileBackground)), FallbackValue = background, TargetNullValue = background });
        tile.SetBinding(Grid.BorderBrushProperty, new Binding { Source = item, Path = new PropertyPath(nameof(AppItem.TileBorder)) });
        // Hover lightens the tile through this layer, so the bound color background stays in place.
        var hover = new Border { Background = ThemeBrush("TileHoverOverlayBrush"), Opacity = 0, OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(100) } };
        tile.Children.Add(hover);
        tile.Children.Add(icon);
        tile.Children.Add(label);
        tile.PointerEntered += (_, _) => hover.Opacity = 1;
        tile.PointerExited += (_, _) => hover.Opacity = 0;
        return tile;
    }

    private FrameworkElement CreateTile(AppItem item, TileGroup group, int index)
    {
        Grid visual = CreateTileVisual(item, ThemeBrush("TileBrush"));
        visual.SetBinding(UIElement.OpacityProperty, new Binding { Source = item, Path = new PropertyPath(nameof(AppItem.TileOpacity)) });
        var tile = new Button
        {
            Width = TileSize,
            Height = TileSize,
            Content = visual,
            Tag = item,
            Style = (Style)Root.Resources["TileButtonStyle"],
            ContextFlyout = CreateAppFlyout(item, group),
        };
        var tooltip = new ToolTip();
        tooltip.SetBinding(ContentControl.ContentProperty, new Binding { Source = item, Path = new PropertyPath(nameof(AppItem.Description)) });
        ToolTipService.SetToolTip(tile, tooltip);
        tile.SetBinding(Microsoft.UI.Xaml.Automation.AutomationProperties.NameProperty,
            new Binding { Source = item, Path = new PropertyPath(nameof(AppItem.Name)) });
        tile.SetBinding(Microsoft.UI.Xaml.Automation.AutomationProperties.HelpTextProperty,
            new Binding { Source = item, Path = new PropertyPath(nameof(AppItem.Description)) });

        // Buttons handle their own presses. Listen to handled events so pointer dragging still starts normally.
        tile.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) =>
        {
            Point offset = e.GetCurrentPoint(tile).Position;
            BeginPending(e, new TileDrag(item.Id, new TileSource(group.Id, index)), offset, () => CreateTileVisual(item, ThemeBrush("TileHoverBrush")));
        }), handledEventsToo: true);
        tile.Click += (_, _) =>
        {
            if (_suppressTap || _drag is not null) return;
            Launch(item, asAdministrator: IsCtrlShiftDown());
        };
        return tile;
    }

    private FrameworkElement CreateGroupGhost(TileGroup group)
    {
        return new Border
        {
            Width = GroupWidth,
            Height = 30,
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(8, 0, 8, 0),
            Background = ThemeBrush("TileHoverBrush"),
            BorderBrush = ThemeBrush("AccentFillColorDefaultBrush"),
            BorderThickness = new Thickness(1),
            Child = new TextBlock { Text = group.Name, VerticalAlignment = VerticalAlignment.Center, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold },
        };
    }

    /// <summary>Puts the tiles of a group into grid cells, with the drag placeholder if one is active.</summary>
    private void ArrangeGroup(GroupView view)
    {
        int sourceIndex = _drag is TileDrag tileDrag ? StartLayout.PreviewSourceIndex(view.Group, tileDrag.AppId, tileDrag.Source) : -1;
        var order = new List<FrameworkElement>();
        for (int i = 0; i < view.TileElements.Count; i++)
        {
            FrameworkElement tile = view.TileElements[i];
            bool isSource = sourceIndex == i;
            if (isSource && view.PreviewIndex is not null)
            {
                tile.Visibility = Visibility.Collapsed; // its new place is the placeholder
                continue;
            }
            tile.Visibility = Visibility.Visible;
            tile.Opacity = isSource ? DimmedSourceOpacity : 1.0;
            order.Add(tile);
        }

        if (view.PreviewIndex is int preview)
        {
            view.Placeholder.Visibility = Visibility.Visible;
            order.Insert(Math.Clamp(preview, 0, order.Count), view.Placeholder);
        }
        else
        {
            view.Placeholder.Visibility = Visibility.Collapsed;
        }
        view.EmptyHint.Visibility = order.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        view.Root.Opacity = _drag is GroupDrag drag && drag.GroupId == view.Group.Id ? DimmedSourceOpacity : 1.0;

        int rows = Math.Max(1, (order.Count + TilesPerRow - 1) / TilesPerRow);
        while (view.Tiles.RowDefinitions.Count < rows) view.Tiles.RowDefinitions.Add(new RowDefinition { Height = new GridLength(TileSize) });
        while (view.Tiles.RowDefinitions.Count > rows) view.Tiles.RowDefinitions.RemoveAt(view.Tiles.RowDefinitions.Count - 1);
        for (int k = 0; k < order.Count; k++)
        {
            Grid.SetRow(order[k], k / TilesPerRow);
            Grid.SetColumn(order[k], k % TilesPerRow);
        }
    }

    /// <summary>
    /// A theme brush for the menu's current theme. A plain lookup in the application resources answers for the theme the
    /// app started in, so after Windows switches between light and dark mode it would return the old brushes; the theme
    /// dictionaries (the app's own, then those of the WinUI control resources) are therefore searched by theme name.
    /// </summary>
    private Brush ThemeBrush(string key)
    {
        string[] names = Root.ActualTheme == ElementTheme.Light ? ["Light"] : ["Dark", "Default"];
        return Find(Application.Current.Resources) ?? (Brush)Application.Current.Resources[key];

        Brush? Find(ResourceDictionary dictionary)
        {
            foreach (string name in names)
            {
                if (dictionary.ThemeDictionaries.TryGetValue(name, out object? themed) && themed is ResourceDictionary theme && theme.TryGetValue(key, out object? brush) && brush is Brush found)
                    return found;
            }
            foreach (ResourceDictionary merged in dictionary.MergedDictionaries)
            {
                if (Find(merged) is { } found) return found;
            }
            return null;
        }
    }

    // ---------------------------------------------------------------- pointer handling

    private void WireDragInput()
    {
        Root.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(OnDragPointerMoved), handledEventsToo: true);
        Root.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(OnDragPointerReleased), handledEventsToo: true);
        Root.PointerCaptureLost += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, Root) && _drag is not null) CancelDrag();
        };
        // List rows handle their own presses (selection), so listen to handled presses too.
        AppList.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) =>
        {
            if ((e.OriginalSource as FrameworkElement)?.DataContext is not AppItem item) return;
            BeginPending(e, new TileDrag(item.Id, null), new Point(TileSize / 2, TileSize / 2), () => CreateTileVisual(item, ThemeBrush("TileHoverBrush")), FindAncestor<ListViewItem>(e.OriginalSource as DependencyObject));
        }), handledEventsToo: true);
    }

    private void BeginPending(PointerRoutedEventArgs e, DragPayload payload, Point ghostOffset, Func<FrameworkElement> createGhost, Control? listRow = null)
    {
        PointerPoint point = e.GetCurrentPoint(Root);
        if (!point.Properties.IsLeftButtonPressed || _drag is not null) return;
        _pending = new PendingDrag(payload, point.Position, e.Pointer.PointerId, ghostOffset, createGhost, listRow);
    }

    private static T? FindAncestor<T>(DependencyObject? element) where T : DependencyObject
    {
        while (element is not null and not T) element = VisualTreeHelper.GetParent(element);
        return element as T;
    }

    private void OnDragPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        Point position = e.GetCurrentPoint(Root).Position;
        if (_drag is null)
        {
            if (_pending is not { } pending || pending.PointerId != e.Pointer.PointerId) return;
            if (!e.GetCurrentPoint(Root).Properties.IsLeftButtonPressed)
            {
                _pending = null;
                return;
            }
            double dx = position.X - pending.Start.X, dy = position.Y - pending.Start.Y;
            if (dx * dx + dy * dy < DragThreshold * DragThreshold) return;
            StartDrag(pending, e);
        }
        MoveGhost(position);
        UpdateTarget(position);
        e.Handled = true;
    }

    private void OnDragPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        _pending = null;
        if (_drag is null) return;
        UpdateTarget(e.GetCurrentPoint(Root).Position);
        // The release ends a drag, not a click: no launch, no list item click.
        _suppressTap = true;
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => _suppressTap = false);
        Drop();
        Root.ReleasePointerCaptures();
        e.Handled = true;
    }

    private void StartDrag(PendingDrag pending, PointerRoutedEventArgs e)
    {
        _pending = null;
        CommitRename();
        _drag = pending.Payload;
        _dragListRow = pending.ListRow;
        _target = null;
        Root.CapturePointer(e.Pointer);

        _ghost = pending.CreateGhost();
        _ghost.Opacity = 0.85;
        _ghost.IsHitTestVisible = false;
        _ghostOffset = pending.GhostOffset;
        DragLayer.Children.Add(_ghost);

        ShowDropZones(true);
        foreach (GroupView view in _groupViews) ArrangeGroup(view);
    }

    private void MoveGhost(Point position)
    {
        if (_ghost is null) return;
        Canvas.SetLeft(_ghost, position.X - _ghostOffset.X);
        Canvas.SetTop(_ghost, position.Y - _ghostOffset.Y);
    }

    private Rect BoundsInRoot(FrameworkElement element)
    {
        if (element.Visibility != Visibility.Visible || element.ActualWidth <= 0) return Rect.Empty;
        return element.TransformToVisual(Root).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));
    }

    /// <summary>Works out what is under the pointer and shows the matching placeholder or insertion line.</summary>
    private void UpdateTarget(Point position)
    {
        DropTarget? target = null;
        bool inside = BoundsInRoot(Root).Contains(position) && BoundsInRoot(GroupScroll).Contains(position);
        ColumnView? zone = inside ? _columnViews.FirstOrDefault(column => BoundsInRoot(column.DropZone).Contains(position)) : null;
        if (zone is not null)
        {
            target = new NewGroupTarget(zone);
        }
        else if (inside && _drag is TileDrag)
        {
            GroupView? view = _groupViews.FirstOrDefault(v => BoundsInRoot(v.Root).Contains(position));
            if (view is not null) target = new GroupTarget(view);
        }
        else if (inside && _drag is GroupDrag)
        {
            ColumnView? column = _columnViews.FirstOrDefault(c =>
            {
                Rect bounds = BoundsInRoot(c.Stack);
                return !bounds.IsEmpty && position.X >= bounds.Left && position.X < bounds.Right;
            });
            if (column is not null) target = new ColumnTarget(column, GroupInsertIndex(column, position));
        }
        _target = target;

        // Tile placeholder: only in the group under the pointer.
        foreach (GroupView view in _groupViews)
        {
            int? index = target is GroupTarget { View: var hovered } && hovered == view ? TileIndexAt(view, position) : null;
            if (view.PreviewIndex == index) continue;
            view.PreviewIndex = index;
            ArrangeGroup(view);
        }

        // Group insertion line: only in the column under the pointer.
        foreach (ColumnView column in _columnViews)
        {
            if (target is ColumnTarget columnTarget && columnTarget.Column == column) ShowInsertion(column, columnTarget.Index);
            else column.Insertion.Visibility = Visibility.Collapsed;
        }
    }

    /// <summary>The cell under the pointer, counted without the dragged tile.</summary>
    private int TileIndexAt(GroupView view, Point position)
    {
        Point point = Root.TransformToVisual(view.Tiles).TransformPoint(position);
        int column = Math.Clamp((int)Math.Floor(point.X / (TileSize + TileGap)), 0, TilesPerRow - 1);
        int row = Math.Max(0, (int)Math.Floor(point.Y / (TileSize + TileGap)));
        int existing = _drag is TileDrag tile ? StartLayout.PreviewSourceIndex(view.Group, tile.AppId, tile.Source) : -1;
        int count = view.Group.Tiles.Count - (existing >= 0 ? 1 : 0);
        return Math.Clamp(row * TilesPerRow + column, 0, count);
    }

    /// <summary>Before the first group whose vertical middle is below the pointer.</summary>
    private int GroupInsertIndex(ColumnView column, Point position)
    {
        for (int i = 0; i < column.Groups.Count; i++)
        {
            Rect bounds = BoundsInRoot(column.Groups[i].Root);
            if (bounds.IsEmpty) continue;
            if (position.Y < bounds.Top + bounds.Height / 2) return i;
        }
        return column.Groups.Count;
    }

    private static void ShowInsertion(ColumnView column, int index)
    {
        UIElementCollection children = column.Stack.Children;
        UIElement before = index < column.Groups.Count ? column.Groups[index].Root : column.DropZone;
        int current = children.IndexOf(column.Insertion);
        if (current < 0 || current + 1 != children.IndexOf(before))
        {
            if (current >= 0) children.RemoveAt(current);
            children.Insert(Math.Max(0, children.IndexOf(before)), column.Insertion);
        }
        column.Insertion.Visibility = Visibility.Visible;
    }

    private void Drop()
    {
        switch (_drag, _target)
        {
            case (TileDrag tile, GroupTarget { View: var view }):
            {
                int index = view.PreviewIndex ?? view.Group.Tiles.Count;
                Apply(() => _layout.PlaceTileAtCell(tile.AppId, view.Group.Id, index, tile.Source));
                break;
            }
            case (TileDrag tile, NewGroupTarget { Column: var column }):
            {
                string? newGroupId = null;
                Apply(() =>
                {
                    TileGroup created = _layout.AddGroup(column.Index, int.MaxValue, Loc.NewGroup);
                    _layout.PlaceTile(tile.AppId, created.Id, 0, tile.Source);
                    newGroupId = created.Id;
                }, () => StartRename(newGroupId!));
                break;
            }
            case (GroupDrag group, ColumnTarget { Column: var column, Index: var index }):
                Apply(() => _layout.MoveGroup(group.GroupId, column.Index, index));
                break;
            case (GroupDrag group, NewGroupTarget { Column: var column }):
                Apply(() => _layout.MoveGroup(group.GroupId, column.Index, int.MaxValue));
                break;
            default:
                CancelDrag();
                break;
        }
    }

    private void ShowDropZones(bool show)
    {
        foreach (ColumnView column in _columnViews)
        {
            column.DropZone.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (!show) column.Insertion.Visibility = Visibility.Collapsed;
        }
    }

    /// <summary>Changes the layout, saves it and redraws.</summary>
    private void Apply(Action change, Action? afterRender = null)
    {
        try
        {
            change();
        }
        catch (ArgumentException ex)
        {
            Log.Write("Layout change rejected: " + ex.Message);
        }
        ClearDragState();
        SaveLayout();
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Normal, () =>
        {
            RenderGroups();
            afterRender?.Invoke();
        });
    }

    /// <summary>Ends a drag without changing anything (Escape, release outside a target, menu closed).</summary>
    private void CancelDrag()
    {
        bool wasDragging = _drag is not null;
        ClearDragState();
        if (!wasDragging) return;
        foreach (GroupView view in _groupViews)
        {
            view.PreviewIndex = null;
            ArrangeGroup(view);
        }
        Root.ReleasePointerCaptures();
    }

    private void ClearDragState()
    {
        _pending = null;
        _drag = null;
        _target = null;
        if (_ghost is not null)
        {
            DragLayer.Children.Remove(_ghost);
            _ghost = null;
        }
        // The drag took the pointer capture, so the row never saw the pointer leave and would stay highlighted.
        if (_dragListRow is not null)
        {
            VisualStateManager.GoToState(_dragListRow, "Normal", useTransitions: false);
            _dragListRow = null;
        }
        ShowDropZones(false);
    }

    // ---------------------------------------------------------------- group menu and renaming

    private MenuFlyout CreateGroupFlyout(TileGroup group)
    {
        var flyout = new MenuFlyout();
        flyout.Items.Add(MenuItem(Loc.RenameGroup, "", () => StartRename(group.Id)));
        flyout.Items.Add(MenuItem(Loc.SortGroup, "", () =>
        {
            _layout.SortGroup(group.Id, id => GetItem(id).Name, _culture);
            SaveLayout();
            RenderGroups();
        }));
        flyout.Items.Add(new MenuFlyoutSeparator());
        flyout.Items.Add(MenuItem(Loc.NewGroup, "", () =>
        {
            int column = _layout.Columns.FindIndex(c => c.Groups.Contains(group));
            int index = column >= 0 ? _layout.Columns[column].Groups.IndexOf(group) + 1 : 0;
            TileGroup created = _layout.AddGroup(Math.Max(0, column), index, Loc.NewGroup);
            SaveLayout();
            RenderGroups();
            StartRename(created.Id);
        }));
        flyout.Items.Add(MenuItem(Loc.RemoveGroup, "", () =>
        {
            if (!BackUpBeforeBigChange("remove")) return;
            _layout.RemoveGroup(group.Id);
            SaveLayout();
            RenderGroups();
        }));
        return flyout;
    }

    private void StartRename(string groupId)
    {
        CommitRename();
        GroupView? view = _groupViews.FirstOrDefault(v => v.Group.Id == groupId);
        if (view is null) return;
        var editor = new TextBox { Text = view.Group.Name, VerticalAlignment = VerticalAlignment.Center, MinHeight = 0, Padding = new Thickness(6, 3, 6, 3) };
        view.Title.Visibility = Visibility.Collapsed;
        view.Header.Children.Add(editor);
        _renaming = (view, editor);
        editor.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Enter)
            {
                CommitRename();
                e.Handled = true;
            }
            else if (e.Key == VirtualKey.Escape)
            {
                CancelRename();
                e.Handled = true;
            }
        };
        editor.LostFocus += (_, _) => CommitRename();
        editor.Loaded += (_, _) =>
        {
            editor.Focus(FocusState.Programmatic);
            editor.SelectAll();
        };
    }

    private void CommitRename()
    {
        if (_renaming is not { } renaming) return;
        _renaming = null;
        string name = renaming.Editor.Text.Trim();
        if (name.Length > 0 && name != renaming.View.Group.Name)
        {
            _layout.RenameGroup(renaming.View.Group.Id, name);
            SaveLayout();
        }
        renaming.View.Title.Text = renaming.View.Group.Name;
        renaming.View.Header.Children.Remove(renaming.Editor);
        renaming.View.Title.Visibility = Visibility.Visible;
    }

    private void CancelRename()
    {
        if (_renaming is not { } renaming) return;
        renaming.Editor.Text = renaming.View.Group.Name;
        CommitRename();
    }
}
