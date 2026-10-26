using System.Xml.Linq;
using NaxStartMenu.Core.Apps;
using NaxStartMenu.Core.Input;
using NaxStartMenu.Core.Layout;

internal static class RegressionTests
{
    public static void AddTo(List<(string File, string Name, string Scenario, Action Body)> tests)
    {
        tests.Add(("RegressionTests.cs", "duplicate_list_pin_lands_in_displayed_cell", "Dragging an already pinned app from the list puts it in the cell its placeholder showed.", () =>
        {
            StartLayout layout = StartLayout.CreateEmpty("Apps");
            TileGroup group = layout.AllGroups.Single();
            group.Tiles.AddRange(["A", "B", "C"]);
            Check(StartLayout.PreviewSourceIndex(group, "A", null) == 0, "The preview must replace the existing A tile.");
            layout.PlaceTileAtCell("A", group.Id, 2);
            Check(string.Join(',', group.Tiles) == "B,C,A", "A must land in cell two, where its placeholder was displayed.");
            layout.PlaceTileAtCell("C", group.Id, 0, new TileSource(group.Id, 1));
            Check(string.Join(',', group.Tiles) == "C,B,A", "Moving an existing tile backwards must still work.");
        }));
        tests.Add(("RegressionTests.cs", "new_pin_and_cross_group_move_keep_displayed_positions", "A new pin and a move between groups both land where their placeholders were shown.", () =>
        {
            StartLayout layout = StartLayout.CreateEmpty("First");
            TileGroup first = layout.AllGroups.Single();
            first.Tiles.AddRange(["A", "B"]);
            TileGroup second = layout.AddGroup(1, 0, "Second");
            second.Tiles.Add("C");
            layout.PlaceTileAtCell("D", second.Id, 0);
            layout.PlaceTileAtCell("B", second.Id, 1, new TileSource(first.Id, 1));
            Check(string.Join(',', first.Tiles) == "A" && string.Join(',', second.Tiles) == "D,B,C", "The source and destination orders must match the drop.");
        }));
        tests.Add(("RegressionTests.cs", "damaged_layout_keeps_recoverable_groups_and_backs_up_original", "A layout with damaged collections keeps every recoverable group and saves the original file as a backup.", () => WithLayoutFile(path =>
        {
            const string json = "{\"Columns\":[{\"Groups\":[{\"Id\":\"nax\",\"Name\":\"Nax\",\"Tiles\":null},{\"Id\":\"tools\",\"Name\":\"Tools\",\"Tiles\":[\"keep\"]},null]},null]}";
            File.WriteAllText(path, json);
            var store = new LayoutStore(path);
            StartLayout layout = store.Load() ?? throw new Exception("The recoverable layout must be loaded.");
            Check(layout.FindGroup("nax")?.Tiles.Count == 0, "The Nax group must survive its damaged tiles collection.");
            Check(layout.FindGroup("tools")?.Tiles.Single() == "keep", "Undamaged groups must retain their tiles.");
            Check(File.ReadAllText(store.RecoveryBackupPath!) == json, "The backup must contain the original bytes as text.");
            Check(new LayoutStore(path).Load()?.AllGroups.Count() == 2, "The repaired groups must survive a restart.");
        })));
        tests.Add(("RegressionTests.cs", "repeated_layout_damage_never_overwrites_previous_backup", "Each damaged layout file gets its own backup, so an older backup is never overwritten.", () => WithLayoutFile(path =>
        {
            File.WriteAllText(path, "{\"Columns\":null}");
            var first = new LayoutStore(path);
            Check(first.Load() is null && File.Exists(first.RecoveryBackupPath), "An unusable layout must be backed up before fallback.");
            File.WriteAllText(path, "null");
            var second = new LayoutStore(path);
            Check(second.Load() is null, "A null document must use the fallback.");
            Check(first.RecoveryBackupPath != second.RecoveryBackupPath, "Each damaged original must get its own backup.");
            Check(File.ReadAllText(first.RecoveryBackupPath!) == "{\"Columns\":null}", "The first backup must remain unchanged.");
        })));
        tests.Add(("RegressionTests.cs", "disabling_autostart_keeps_task_for_manual_elevation", "Turning off the start with Windows disables only the logon trigger and keeps the elevated task for manual starts.", () =>
        {
            const string xml = "<Task xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\"><Triggers><LogonTrigger><UserId>test-user</UserId></LogonTrigger></Triggers><Principals><Principal><RunLevel>HighestAvailable</RunLevel></Principal></Principals><Settings/><Actions><Exec><Command>menu.exe</Command></Exec></Actions></Task>";
            Check(StartupTaskDefinition.StartsAtLogon(xml), "A logon trigger is enabled when its flag is omitted.");
            string disabled = StartupTaskDefinition.SetStartsAtLogon(xml, false);
            Check(!StartupTaskDefinition.StartsAtLogon(disabled), "The logon trigger must be disabled.");
            XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
            XDocument document = XDocument.Parse(disabled);
            Check(document.Descendants(ns + "Settings").Single().Element(ns + "Enabled")?.Value == "true", "The task must remain available for manual starts.");
            Check(document.Descendants(ns + "RunLevel").Single().Value == "HighestAvailable", "Manual starts must still elevate.");
            Check(document.Descendants(ns + "Command").Single().Value == "menu.exe", "The launch action must survive.");
            Check(StartupTaskDefinition.StartsAtLogon(StartupTaskDefinition.SetStartsAtLogon(disabled, true)), "The setting must be reversible.");
        }));
        tests.Add(("RegressionTests.cs", "app_list_hides_documents_uninstallers_and_consoles", "The app list hides help files, websites, uninstallers, management consoles and libraries.", () =>
        {
            Check(!AppVisibility.IsApplication("docs", "Manual", @"C:\Apps\manual.chm"), "Help files must be hidden.");
            Check(!AppVisibility.IsApplication("web", "Support", "https://example.com/"), "Support websites must be hidden.");
            Check(!AppVisibility.IsApplication("uninstall", "Product entfernen", @"C:\Apps\unins000.exe"), "Uninstallers must be hidden.");
            Check(!AppVisibility.IsApplication("taskschd", "Aufgabenplanung", @"C:\Windows\system32\taskschd.msc"), "Management consoles must be hidden.");
            Check(!AppVisibility.IsApplication("dll", "Internal library", @"C:\Windows\system32\example.dll"), "Libraries must be hidden.");
        }));
        tests.Add(("RegressionTests.cs", "app_list_keeps_desktop_packaged_and_game_apps", "The app list keeps desktop apps, packaged apps, game launch links, Windows apps and Explorer.", () =>
        {
            Check(AppVisibility.IsApplication("brave", "Brave", @"C:\Apps\brave.exe"), "Desktop applications must remain visible.");
            Check(AppVisibility.IsApplication("Package_123!Calculator", "Calculator", null), "Packaged applications must remain visible.");
            Check(AppVisibility.IsApplication("steam://rungameid/123", "A game", "steam://rungameid/123"), "Game shortcuts must remain visible.");
            Check(AppVisibility.IsApplication("notepad", "Notepad", @"C:\Windows\system32\notepad.exe"), "Windows applications must not be rejected by their directory.");
            Check(AppVisibility.IsApplication("Microsoft.Windows.Explorer", "Explorer", "::{52205FD8-5DFB-447D-801A-D0B52F2E83E1}"), "Explorer must remain available.");
        }));
    }

    private static void WithLayoutFile(Action<string> test)
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "layout-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            test(Path.Combine(directory, "layout.json"));
        }
        finally
        {
            foreach (string file in Directory.GetFiles(directory)) File.Delete(file);
            Directory.Delete(directory);
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
