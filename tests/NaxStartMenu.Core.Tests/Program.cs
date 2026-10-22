using System.Globalization;
using NaxStartMenu.Core.Apps;
using NaxStartMenu.Core.Input;
using NaxStartMenu.Core.Layout;

// Console test runner, like the other Nax projects: each test throws on failure; exit code = number of failures.
var tests = new List<(string Name, Action Body)>
{
    ("Insert from list shifts only later tiles", () =>
    {
        StartLayout layout = Two(out TileGroup a, out TileGroup b);
        layout.PlaceTile("x", a.Id, 1);
        Equal("1,x,2,3", a);
        Equal("4,5", b);
    }),
    ("Insert at end and beyond end appends", () =>
    {
        StartLayout layout = Two(out TileGroup a, out _);
        layout.PlaceTile("x", a.Id, 3);
        layout.PlaceTile("y", a.Id, 99);
        Equal("1,2,3,x,y", a);
    }),
    ("Pinning an app already in the group moves it instead of duplicating", () =>
    {
        StartLayout layout = Two(out TileGroup a, out _);
        layout.PlaceTile("3", a.Id, 0);
        Equal("3,1,2", a);
        layout.PlaceTile("3", a.Id, 3);
        Equal("1,2,3", a);
    }),
    ("Move forward inside a group lands where the marker was", () =>
    {
        StartLayout layout = Two(out TileGroup a, out _);
        // Marker before "3" (index 2) while dragging "1" from index 0.
        layout.PlaceTile("1", a.Id, 2, new TileSource(a.Id, 0));
        Equal("2,1,3", a);
    }),
    ("Move backward inside a group", () =>
    {
        StartLayout layout = Two(out TileGroup a, out _);
        layout.PlaceTile("3", a.Id, 0, new TileSource(a.Id, 2));
        Equal("3,1,2", a);
    }),
    ("Move between groups leaves the rest untouched", () =>
    {
        StartLayout layout = Two(out TileGroup a, out TileGroup b);
        layout.PlaceTile("2", b.Id, 1, new TileSource(a.Id, 1));
        Equal("1,3", a);
        Equal("4,2,5", b);
    }),
    ("A wrong source is rejected and nothing changes", () =>
    {
        StartLayout layout = Two(out TileGroup a, out TileGroup b);
        Throws(() => layout.PlaceTile("2", b.Id, 0, new TileSource(a.Id, 0)));
        Equal("1,2,3", a);
        Equal("4,5", b);
    }),
    ("Move group to the other column and within a column", () =>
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
    ("Sort group uses German rules", () =>
    {
        var layout = StartLayout.CreateEmpty("G");
        TileGroup g = layout.Columns[0].Groups[0];
        g.Tiles.AddRange(["zoo", "apfel", "Ärger", "baum"]);
        layout.SortGroup(g.Id, id => id, CultureInfo.GetCultureInfo("de-DE"));
        Equal("apfel,Ärger,baum,zoo", g);
    }),
    ("Start11 import keeps reading order and drops gaps", () =>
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
    ("Letter headers", () =>
    {
        Assert(AppSorting.HeaderOf("Ärger") == "A", "Ä");
        Assert(AppSorting.HeaderOf("1Password") == "#", "digit");
        Assert(AppSorting.HeaderOf("  steam") == "S", "lowercase + space");
        Assert(AppSorting.HeaderOf("Øresund") == "#" || AppSorting.HeaderOf("Øresund") == "O", "Ø does not crash");
    }),
    ("Sort puts # first and is case-insensitive", () =>
    {
        var apps = new[] { "zeta", "Alpha", "1Password", "beta", "Äpfel" }.Select(n => new AppEntry(n, n));
        string order = string.Join(",", AppSorting.Sort(apps, CultureInfo.GetCultureInfo("de-DE")).Select(a => a.Name));
        Assert(order == "1Password,Alpha,Äpfel,beta,zeta", order);
    }),
    ("Win alone opens, Win+key does not", () =>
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
    ("Held Win with key repeat still opens when released alone", () =>
    {
        var win = new WinKeyState();
        for (int t = 0; t <= 3000; t += 33) win.OnWinDown(t);
        Assert(win.OnWinUp(), "held then released");
    }),
    ("Release missed on the lock screen: the next Win press still opens", () =>
    {
        var win = new WinKeyState();
        win.OnWinDown(1000);
        win.OnOtherInput(winPhysicallyDown: true); // Win+L, then the release happens on the lock screen
        win.OnWinDown(60_000); // after unlocking, a new press
        Assert(win.OnWinUp(), "new press after a missed release");
    }),
    ("Release missed: a click checks the real key state and is no Win chord", () =>
    {
        var win = new WinKeyState();
        win.OnWinDown(1000);
        win.OnOtherInput(winPhysicallyDown: true);
        Assert(!win.OnOtherInput(winPhysicallyDown: false), "the Start click after unlocking must not count as Win held");
        win.OnWinDown(1500);
        Assert(win.OnWinUp(), "and the state is clean again");
    }),
    ("Search ranks prefix, then word start, then contains", () =>
    {
        var apps = AppSorting.Sort(new[] { "Microsoft Store", "Steam", "Steam Support Center", "Masterplan", "Nax-Steamer" }.Select(n => new AppEntry(n, n)), CultureInfo.InvariantCulture);
        string result = string.Join(",", AppSorting.Search(apps, "ste").Select(a => a.Name));
        Assert(result == "Steam,Steam Support Center,Nax-Steamer,Masterplan", result);
        Assert(AppSorting.Search(apps, "sup steam").Single().Name == "Steam Support Center", "all words must match");
    }),
};

// --live: checks against this PC's shell and Start11 settings (not part of the default run).
if (args.Contains("--live"))
{
    tests.Clear();
    tests.Add(("Live: catalog, Start11 ids, icons, file paths", () =>
    {
        List<AppEntry> apps = [];
        var thread = new Thread(() => apps = AppCatalog.Enumerate());
        thread.SetApartmentState(ApartmentState.STA);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        thread.Start();
        thread.Join();
        Console.WriteLine($"      {apps.Count} apps in {watch.ElapsedMilliseconds} ms");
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
            foreach (AppEntry app in apps.Take(40))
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
    tests.Add(("Live: Explorer starts a process for us (unelevated launch path)", () =>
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
foreach (var (name, body) in tests)
{
    try
    {
        body();
        Console.WriteLine($"PASS  {name}");
    }
    catch (Exception ex)
    {
        failures++;
        Console.WriteLine($"FAIL  {name}: {ex.Message}");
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
