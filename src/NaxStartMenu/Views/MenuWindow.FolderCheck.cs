#if DEBUG
using System.Diagnostics;
using System.Text.Json;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using NaxStartMenu.Services;
using Windows.Graphics;

namespace NaxStartMenu.Views;

public sealed partial class MenuWindow
{
    /// <summary>Exercises folder expansion in the real list off-screen, without activating a window or sending input.</summary>
    internal async void CheckFolderExpansion(string output, Action finished)
    {
        var results = new List<object>();
        bool passed = true;
        string? error = null;
        _visible = true;
        try
        {
            AppWindow.Hide();
            PositionFor(new TriggerEvent(TriggerSource.Command, null, Stopwatch.GetTimestamp()));
            AppWindow.Move(new PointInt32(-32000, -32000));
            AppWindow.Show(false);
            var load = Stopwatch.StartNew();
            while (_catalogLoading || _allRows.Count == 0)
            {
                if (load.Elapsed > TimeSpan.FromSeconds(15)) throw new TimeoutException("The test catalog did not load.");
                await Task.Delay(50);
            }
            _catalogLoadedAt = DateTime.UtcNow;
            foreach (FolderItem folder in _allRows.OfType<FolderItem>().ToList())
                await CheckFolder(folder, "installed-catalog");

            // A larger folder must stay cheap and anchored too, even though the installed folders are smaller.
            foreach (int count in new[] { 2, 32, 256 })
            {
                _folderChildren.Clear();
                var folder = new FolderItem("Folder", Enumerable.Range(0, count)
                    .Select(i => new AppItem($"fixture-child-{i}", $"Child {i:D3}")).ToList());
                _allRows = new(Enumerable.Range(0, 25).Select(i => (object)new AppItem($"before-{i}", $"Before {i}"))
                    .Append(folder).Concat(Enumerable.Range(0, 25).Select(i => (object)new AppItem($"after-{i}", $"After {i}"))));
                ApplySearch();
                await CheckFolder(folder, "synthetic");
            }

            async Task CheckFolder(FolderItem folder, string source)
            {
                AppList.ScrollIntoView(folder);
                await Task.Delay(400);
                Root.UpdateLayout();
                double beforeOffset = FindScroll(AppList)?.VerticalOffset ?? 0;
                object[] beforeRows = _allRows.ToArray();
                object[] beforeGroups = _groupViews.Select(view => (object)view.Root).ToArray();
                int folderIndex = _allRows.IndexOf(folder);
                var watch = Stopwatch.StartNew();
                ToggleFolder(folder);
                double toggleMs = watch.Elapsed.TotalMilliseconds;
                Root.UpdateLayout();
                var frame = new RenderTargetBitmap();
                await frame.RenderAsync(Root);
                double renderMs = watch.Elapsed.TotalMilliseconds;
                double afterOffset = FindScroll(AppList)?.VerticalOffset ?? 0;
                bool anchored = Math.Abs(beforeOffset - afterOffset) < 1;
                bool rowsCorrect = folder.IsExpanded && _allRows.Count == beforeRows.Length + folder.Apps.Count
                    && _allRows.Skip(folderIndex + 1).Take(folder.Apps.Count).SequenceEqual(folder.Apps);
                bool pinsPreserved = beforeGroups.SequenceEqual(_groupViews.Select(view => (object)view.Root));
                var tiles = new RenderTargetBitmap();
                await tiles.RenderAsync(ColumnsHost);
                byte[] tilePixels = (await tiles.GetPixelsAsync()).ToArray();
                int paintedPixels = 0;
                for (int i = 3; i < tilePixels.Length; i += 4) if (tilePixels[i] > 0) paintedPixels++;
                bool animationsDisabled = AppList.ItemContainerTransitions is null or { Count: 0 };
                bool rendered = frame.PixelWidth > 0 && frame.PixelHeight > 0
                    && (!_layout.AllGroups.Any(group => group.Tiles.Count > 0) || paintedPixels > 1000);
                bool folderRealized = AppList.ContainerFromItem(folder) is ListViewItem;
                ToggleFolder(folder);
                bool collapsed = !folder.IsExpanded && beforeRows.SequenceEqual(_allRows)
                    && folder.Apps.All(app => !_folderChildren.Contains(app));
                bool casePassed = anchored && rowsCorrect && pinsPreserved && rendered && collapsed && animationsDisabled && folderRealized;
                passed &= casePassed;
                results.Add(new
                {
                    Source = source, Folder = folder.Name, Children = folder.Apps.Count, Passed = casePassed,
                    ToggleMs = toggleMs, RenderMs = renderMs, BeforeOffset = beforeOffset, AfterOffset = afterOffset,
                    Anchored = anchored, RowsCorrect = rowsCorrect, PinsPreserved = pinsPreserved,
                    Rendered = rendered, PaintedTilePixels = paintedPixels, Collapsed = collapsed,
                    AnimationsDisabled = animationsDisabled, FolderRealized = folderRealized,
                });
                await Task.Delay(100);
            }
        }
        catch (Exception ex)
        {
            passed = false;
            error = ex.ToString();
        }
        finally
        {
            try
            {
                File.WriteAllText(output, JsonSerializer.Serialize(new { Passed = passed && results.Count > 0, Error = error, Cases = results },
                    new JsonSerializerOptions { WriteIndented = true }));
            }
            finally { finished(); }
        }

        static ScrollViewer? FindScroll(Microsoft.UI.Xaml.DependencyObject element)
        {
            if (element is ScrollViewer scroll) return scroll;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
                if (FindScroll(VisualTreeHelper.GetChild(element, i)) is { } found) return found;
            return null;
        }
    }
}
#endif
