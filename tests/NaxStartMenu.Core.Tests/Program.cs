using System.Globalization;
using NaxStartMenu.Core.Apps;
using NaxStartMenu.Core.Input;
using NaxStartMenu.Core.Layout;

// Console test runner: each test throws on failure, every result is printed as file::name, scenario and PASS or FAIL,
// and the exit code is the number of failures.
var tests = new List<(string File, string Name, string Scenario, Action Body)>
{
    ("Program.cs", "insert_from_list_shifts_only_later_tiles", "Pinning from the app list into a group moves only the tiles after the drop position.", () =>
    {
        StartLayout layout = Two(out TileGroup a, out TileGroup b);
        layout.PlaceTile("x", a.Id, 1);
        Equal("1,x,2,3", a);
        Equal("4,5", b);
    }),
    ("Program.cs", "insert_at_or_beyond_end_appends", "Inserting at the end or beyond the end of a group appends the tile.", () =>
    {
        StartLayout layout = Two(out TileGroup a, out _);
        layout.PlaceTile("x", a.Id, 3);
        layout.PlaceTile("y", a.Id, 99);
        Equal("1,2,3,x,y", a);
    }),
    ("Program.cs", "pinning_app_already_in_group_moves_it_instead_of_duplicating", "Pinning an app that is already in the group moves the existing tile instead of adding a second one.", () =>
    {
        StartLayout layout = Two(out TileGroup a, out _);
        layout.PlaceTile("3", a.Id, 0);
        Equal("3,1,2", a);
        layout.PlaceTile("3", a.Id, 3);
        Equal("1,2,3", a);
    }),
    ("Program.cs", "move_forward_inside_group_lands_at_marker", "Moving a tile forward inside a group puts it where the marker was.", () =>
    {
        StartLayout layout = Two(out TileGroup a, out _);
        // Marker before "3" (index 2) while dragging "1" from index 0.
        layout.PlaceTile("1", a.Id, 2, new TileSource(a.Id, 0));
        Equal("2,1,3", a);
    }),
    ("Program.cs", "move_backward_inside_group_lands_at_marker", "Moving a tile backward inside a group puts it where the marker was.", () =>
    {
        StartLayout layout = Two(out TileGroup a, out _);
        layout.PlaceTile("3", a.Id, 0, new TileSource(a.Id, 2));
        Equal("3,1,2", a);
    }),
    ("Program.cs", "move_between_groups_leaves_other_tiles_untouched", "Moving a tile to another group changes only the source and target positions.", () =>
    {
        StartLayout layout = Two(out TileGroup a, out TileGroup b);
        layout.PlaceTile("2", b.Id, 1, new TileSource(a.Id, 1));
        Equal("1,3", a);
        Equal("4,2,5", b);
    }),
    ("Program.cs", "wrong_drag_source_is_rejected_and_layout_unchanged", "A move whose source does not hold the tile is rejected and the layout stays unchanged.", () =>
    {
        StartLayout layout = Two(out TileGroup a, out TileGroup b);
        Throws(() => layout.PlaceTile("2", b.Id, 0, new TileSource(a.Id, 0)));
        Equal("1,2,3", a);
        Equal("4,5", b);
    }),
    ("Program.cs", "group_moves_between_and_within_columns", "A group can move to the other column and to another place in its own column.", () =>
    {
        StartLayout layout = Two(out TileGroup a, out TileGroup b);
        TileGroup c = layout.AddGroup(0, 1, "C");
        layout.MoveGroup(a.Id, 1, 1);
        Assert(layout.Columns[0].Groups.Single() == c, "column 0 keeps C");
        Assert(layout.Columns[1].Groups[0] == b && layout.Columns[1].Groups[1] == a, "A after B");
        layout.MoveGroup(a.Id, 1, 0);
        Assert(layout.Columns[1].Groups[0] == a, "A first");
        layout.MoveGroup(b.Id, 1, 2); // to the end, index counted before the move
        Assert(layout.Columns[1].Groups[1] == b, "B last");
    }),
    ("Program.cs", "group_sort_uses_german_alphabet_rules", "Sorting a group's tiles treats Ä like A, as German readers expect.", () =>
    {
        var layout = StartLayout.CreateEmpty("G");
        TileGroup g = layout.Columns[0].Groups[0];
        g.Tiles.AddRange(["zoo", "apfel", "Ärger", "baum"]);
        layout.SortGroup(g.Id, id => id, CultureInfo.GetCultureInfo("de-DE"));
        Equal("apfel,Ärger,baum,zoo", g);
    }),
    ("Program.cs", "start11_import_keeps_reading_order_and_drops_gaps", "The Start11 import keeps the tiles in reading order and closes the gaps Start11 left.", () =>
    {
        string[] groups = ["$PINNEDDEF$|Office|0|0|0|0|0|1|0|0||0||9999|0|0||-1|", "GRP2002|Internet|0|0|0|0|1|2|0|0||0||9999|0|0||-1|", "GRP2003|Medien|0"];
        var contents = new Dictionary<string, string[]>
        {
            ["$PINNEDDEF$"] = ["Calc|-1|1|0|0|-1||1|1|0|-1", "Writer|-1|1|2|0|-1||2|1|0|-1"],
            ["GRP2002"] = ["MailApp|-1|1|4|2|-1||5|1|0|-1", "Browser|-1|1|0|0|-1||1|1|0|-1", @"{6D809377-6AF0-444B-8957-A3773F02200E}\VpnApp\VpnApp.exe|-1|1|0|2|-1||4|1|0|-1", "NoteApp_x!NoteApp|-1|1|4|0|-1||3|1|0|-1"],
        };
        StartLayout layout = Start11Import.Build(groups, key => contents.TryGetValue(key, out string[]? lines) ? lines : [])!;
        Assert(layout.Columns[0].Groups[0].Name == "Office", "Office first in column 0");
        Equal("Calc,Writer", layout.Columns[0].Groups[0]);
        Assert(layout.Columns[1].Groups[0].Name == "Internet", "Internet in column 1");
        Equal(@"Browser,NoteApp_x!NoteApp,{6D809377-6AF0-444B-8957-A3773F02200E}\VpnApp\VpnApp.exe,MailApp", layout.Columns[1].Groups[0]);
        Assert(layout.Columns[0].Groups[1].Name == "Medien" && layout.Columns[0].Groups[1].Tiles.Count == 0, "empty Medien kept");
    }),
    ("Program.cs", "letter_header_ignores_accents_and_groups_digits_under_hash", "Accented names sort under their base letter, and names starting with a digit go under #.", () =>
    {
        Assert(AppSorting.HeaderOf("Ärger") == "A", "Ä");
        Assert(AppSorting.HeaderOf("1Password") == "#", "digit");
        Assert(AppSorting.HeaderOf("  steam") == "S", "lowercase + space");
        Assert(AppSorting.HeaderOf("Øresund") == "#" || AppSorting.HeaderOf("Øresund") == "O", "Ø does not crash");
    }),
    ("Program.cs", "app_sort_puts_digits_first_and_ignores_case", "The app list puts names starting with a digit first and ignores upper and lower case.", () =>
    {
        var apps = new[] { "zeta", "Alpha", "1Password", "beta", "Äpfel" }.Select(n => new AppEntry(n, n));
        string order = string.Join(",", AppSorting.Sort(apps, CultureInfo.GetCultureInfo("de-DE")).Select(a => a.Name));
        Assert(order == "1Password,Alpha,Äpfel,beta,zeta", order);
    }),
    ("Program.cs", "win_alone_opens_menu_win_shortcut_does_not", "The Windows key pressed alone opens the menu, and a Windows key shortcut does not.", () =>
    {
        var win = new WinKeyState();
        win.OnWinDown(1000);
        Assert(win.OnWinUp(), "Win alone");
        win.OnWinDown(2000);
        win.OnOtherInput(winPhysicallyDown: true); // Win+E
        Assert(!win.OnWinUp(), "Win+E");
        win.OnWinDown(3000);
        Assert(win.OnWinUp(), "next Win alone after a shortcut");
    }),
    ("Program.cs", "held_win_with_key_repeat_opens_when_released_alone", "Holding the Windows key with key repeat and releasing it alone still opens the menu.", () =>
    {
        var win = new WinKeyState();
        for (int t = 0; t <= 3000; t += 33) win.OnWinDown(t);
        Assert(win.OnWinUp(), "held then released");
    }),
    ("Program.cs", "win_release_missed_on_lock_screen_next_press_still_opens", "When the release of Win+L happens on the lock screen, the next Windows key press still opens the menu.", () =>
    {
        var win = new WinKeyState();
        win.OnWinDown(1000);
        win.OnOtherInput(winPhysicallyDown: true); // Win+L, then the release happens on the lock screen
        win.OnWinDown(60_000); // after unlocking, a new press
        Assert(win.OnWinUp(), "new press after a missed release");
    }),
    ("Program.cs", "win_release_missed_start_click_uses_real_key_state", "After a missed Windows key release, a Start click checks the real key state and is not taken for a shortcut.", () =>
    {
        var win = new WinKeyState();
        win.OnWinDown(1000);
        win.OnOtherInput(winPhysicallyDown: true);
        Assert(!win.OnOtherInput(winPhysicallyDown: false), "the Start click after unlocking must not count as Win held");
        win.OnWinDown(1500);
        Assert(win.OnWinUp(), "and the state is clean again");
    }),
    ("Program.cs", "search_ranks_prefix_then_word_start_then_contains", "Search lists names starting with the query first, then names with a word starting with it, then other matches.", () =>
    {
        var apps = AppSorting.Sort(new[] { "Microsoft Store", "Steam", "Steam Support Center", "Masterplan", "Nax-Steamer" }.Select(n => new AppEntry(n, n)), CultureInfo.InvariantCulture);
        string result = string.Join(",", AppSorting.Search(apps, "ste").Select(a => a.Name));
        Assert(result == "Steam,Steam Support Center,Nax-Steamer,Masterplan", result);
        Assert(AppSorting.Search(apps, "sup steam").Single().Name == "Steam Support Center", "all words must match");
    }),
};

RegressionTests.AddTo(tests);
ExternalPinTests.AddTo(tests);

tests.Add(("Program.cs", "search_treats_pasted_whitespace_as_word_separators", "Search accepts tabs, line breaks and nonbreaking spaces between query words, keeping the same ranking.", () =>
{
    var apps = AppSorting.Sort(new[] { "Visual Studio", "Visual Studio Code", "Other App" }.Select(n => new AppEntry(n, n)), CultureInfo.InvariantCulture);
    string expected = string.Join(',', AppSorting.Search(apps, "visual studio").Select(a => a.Id));
    foreach (string query in new[] { "visual\tstudio", "visual\r\nstudio", "visual\u00a0studio", "  visual  studio  " })
        Assert(string.Join(',', AppSorting.Search(apps, query).Select(a => a.Id)) == expected, "Pasted whitespace must separate search words.");
    Assert(AppSorting.Search(apps, "\t\r\n\u00a0").SequenceEqual(apps), "Whitespace-only searches must return all apps.");
}));

// --live: checks against this PC's shell and Start11 settings (not part of the default run).
if (args.Contains("--live") || args.Contains("--catalog"))
{
    tests.Clear();
    tests.Add(("Program.cs", "live_catalog_resolves_start11_pins_and_icons", "On this PC the shell catalog resolves every Start11 pin, loads icons and resolves desktop app paths.", () =>
    {
        List<AppEntry> apps = [];
        var thread = new Thread(() => apps = AppCatalog.Enumerate(includeHidden: true));
        thread.SetApartmentState(ApartmentState.STA);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        thread.Start();
        thread.Join();
        Console.WriteLine($"      {apps.Count(app => app.ShowInAppList)} applications and {apps.Count(app => !app.ShowInAppList)} hidden shell entries were read in {watch.ElapsedMilliseconds} ms.");
        if (args.Contains("--catalog"))
        {
            foreach (AppEntry app in apps.OrderBy(app => app.Name)) Console.WriteLine($"      {(app.ShowInAppList ? "KEEP" : "HIDE")} {app.Name} [{app.Id}]");
        }
        Assert(apps.Count > 20, "too few apps");
        var ids = apps.Select(app => app.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        StartLayout? imported = Start11Import.FromRegistry();
        if (imported is not null)
        {
            foreach (TileGroup group in imported.AllGroups)
            {
                foreach (string tile in group.Tiles)
                {
                    Console.WriteLine($"      [{group.Name}] {(ids.Contains(tile) ? "ok     " : "MISSING")} {tile}");
                }
            }
        }
        int withIcon = 0;
        watch.Restart();
        var iconThread = new Thread(() =>
        {
            foreach (AppEntry app in apps.Where(app => app.ShowInAppList).Take(40))
            {
                if (AppCatalog.GetIcon(app.Id, 48) is { Width: > 0 }) withIcon++;
            }
        });
        iconThread.SetApartmentState(ApartmentState.STA);
        iconThread.Start();
        iconThread.Join();
        Console.WriteLine($"      icons: {withIcon}/40 in {watch.ElapsedMilliseconds} ms");
        foreach (AppEntry app in apps.Where(app => app.Id.Contains('\\')).Take(8))
        {
            Console.WriteLine($"      path {app.Name}: {AppLauncher.TryGetFilePath(app.Id) ?? "(none)"}");
        }
    }));
    if (!args.Contains("--catalog")) tests.Add(("Program.cs", "live_explorer_starts_process_unelevated", "On this PC Explorer starts a process on the menu's behalf, which is the unelevated launch path.", () =>
    {
        string marker = Path.Combine(Path.GetTempPath(), $"naxstart-marker-{Guid.NewGuid():N}.txt");
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                UnelevatedLauncher.ShellExecute("powershell.exe", $"-NoProfile -WindowStyle Hidden -Command \"Set-Content -LiteralPath '{marker}' -Value ok\"");
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null) throw error;
        for (int i = 0; i < 50 && !File.Exists(marker); i++) Thread.Sleep(200);
        Assert(File.Exists(marker), "marker file was not written");
        File.Delete(marker);
    }));
}

int failures = 0;
foreach (var (file, name, scenario, body) in tests)
{
    try
    {
        body();
        Console.WriteLine($"{file}::{name} | {scenario} | PASS");
    }
    catch (Exception ex)
    {
        failures++;
        Console.WriteLine($"{file}::{name} | {scenario} | FAIL: {ex.Message}");
    }
}
Console.WriteLine(failures == 0 ? $"All {tests.Count} tests passed." : $"{failures} of {tests.Count} tests failed.");
return failures;

static StartLayout Two(out TileGroup a, out TileGroup b)
{
    var layout = StartLayout.CreateEmpty("A");
    a = layout.Columns[0].Groups[0];
    a.Tiles.AddRange(["1", "2", "3"]);
    b = layout.AddGroup(1, 0, "B");
    b.Tiles.AddRange(["4", "5"]);
    return layout;
}

static void Equal(string expected, TileGroup group)
{
    string actual = string.Join(",", group.Tiles);
    if (actual != expected) throw new Exception($"group {group.Name}: expected [{expected}], got [{actual}]");
}

static void Assert(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

static void Throws(Action action)
{
    try
    {
        action();
    }
    catch (ArgumentException)
    {
        return;
    }
    throw new Exception("expected ArgumentException");
}
