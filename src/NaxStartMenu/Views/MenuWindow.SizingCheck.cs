#if DEBUG
using System.Diagnostics;
using System.Text.Json;
using NaxStartMenu.Core.Layout;
using NaxStartMenu.Services;
using Windows.Graphics;
using static NaxStartMenu.Services.NativeMethods;

namespace NaxStartMenu.Views;

public sealed partial class MenuWindow
{
    /// <summary>Exercises real WinUI layout off-screen, without activation, input, hooks or installed-instance IPC.</summary>
    internal async void CheckLayoutSize(string output, Action finished)
    {
        var results = new List<object>();
        bool passed = true;
        string? error = null;
        _visible = true; // keep the prewarm callback from hiding the test window while it is measured
        try
        {
            await Measure("initial");
            TileGroup source = _layout.AllGroups.First(group => group.Tiles.Count > 0);
            TileGroup target = _layout.AllGroups.Last(group => group != source);
            _layout.PlaceTile(source.Tiles[0], target.Id, target.Tiles.Count, new TileSource(source.Id, 0));
            await Measure("tile-moved");
            _layout.MoveGroup(source.Id, _layout.Columns.Count - 1, int.MaxValue);
            await Measure("group-moved");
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
                File.WriteAllText(output, JsonSerializer.Serialize(new { Passed = passed, Error = error, Cases = results },
                    new JsonSerializerOptions { WriteIndented = true }));
            }
            finally
            {
                finished();
            }
        }

        async Task Measure(string scenario)
        {
            AppWindow.Hide();
            RenderGroups();
            PositionFor(new TriggerEvent(TriggerSource.Command, null, Stopwatch.GetTimestamp()));
            AppWindow.Move(new PointInt32(-32000, -32000));
            AppWindow.Show(false);
            await Task.Delay(200);
            Root.UpdateLayout();
            double wantedWidth = MenuWidthDip(), wantedHeight = Math.Max(MenuHeightDip, GroupsHeightDip());
            bool fits = Root.ActualWidth + 0.5 >= wantedWidth && Root.ActualHeight + 0.5 >= wantedHeight
                && GroupScroll.ScrollableWidth <= 0.5 && GroupScroll.ScrollableHeight <= 0.5;
            passed &= fits;
            GetWindowRect(_hwnd, out Rect outer);
            GetClientRect(_hwnd, out Rect client);
            results.Add(new
            {
                Scenario = scenario, Passed = fits,
                WindowWidth = outer.Width, WindowHeight = outer.Height,
                ClientWidth = client.Width, ClientHeight = client.Height,
                WantedWidthDip = wantedWidth, WantedHeightDip = wantedHeight,
                ScrollableWidth = GroupScroll.ScrollableWidth, ScrollableHeight = GroupScroll.ScrollableHeight,
            });
        }
    }
}
#endif
