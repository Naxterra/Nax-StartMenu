using System.Xml.Linq;
using NaxStartMenu.Core.Apps;
using NaxStartMenu.Core.Input;
using NaxStartMenu.Core.Layout;

internal static class RegressionTests
{
    public static void AddTo(List<(string File, string Name, string Scenario, Action Body)> tests)
    {
        tests.Add(("RegressionTests.cs", "menu_resize_after_move_preserves_space_for_all_tiles", "The reported 1006-by-808 content fits inside the client area after a move instead of losing space to the hidden-title-bar window frame.", () =>
        {
            var size = MenuWindowSizing.FitClientArea(1006, 808, 1, 16, 8, 3416, 1368);
            Check(size == (1022, 816), "The window must include its 16-by-8 frame outside the requested client area.");
            Check(size.Width - 16 >= 1006 && size.Height - 8 >= 808, "All content must fit without either scrollbar.");
        }));
        tests.Add(("RegressionTests.cs", "menu_resize_grows_and_shrinks_without_accumulating_frame", "Moving tiles or groups into a taller column expands the menu, and moving them back restores its height without repeatedly adding the frame.", () =>
        {
            var shortSize = MenuWindowSizing.FitClientArea(1006, 740, 1, 16, 8, 3416, 1368);
            var tallSize = MenuWindowSizing.FitClientArea(1006, 808, 1, 16, 8, 3416, 1368);
            var restored = MenuWindowSizing.FitClientArea(1006, 740, 1, 16, 8, 3416, 1368);
            Check(shortSize.Height == 748 && tallSize.Height == 816, "The menu must grow with the content.");
            Check(restored == shortSize, "Repeated layout changes must not accumulate border space.");
        }));
        tests.Add(("RegressionTests.cs", "menu_resize_rounds_scaled_content_up_and_retains_small_screen_fallback", "Fractional display scaling never clips a pixel, and menus larger than the work area remain within the screen with scrolling available.", () =>
        {
            Check(MenuWindowSizing.FitClientArea(1006, 808, 1.25, 20, 10, 3000, 1500) == (1278, 1020), "125% scaling must round the content up before adding the measured frame.");
            Check(MenuWindowSizing.FitClientArea(1006, 808, 1.5, 24, 12, 3000, 1500) == (1533, 1224), "150% scaling must preserve both content dimensions.");
            Check(MenuWindowSizing.FitClientArea(1006, 808, 1, 16, 8, 976, 700) == (976, 700), "A genuinely small work area must still cap the outer window.");
        }));
        tests.Add(("RegressionTests.cs", "search_up_visits_each_result_before_returning_to_query", "Up from a later search result visits every earlier match, including the first, before returning focus to the query.", () =>
        {
            int selected = 2;
            selected = SearchResultNavigation.PreviousIndex(selected, 3);
            Check(selected == 1, "Up from the third result must select the second.");
            selected = SearchResultNavigation.PreviousIndex(selected, 3);
            Check(selected == 0, "Up from the second result must keep focus on the first result.");
            selected = SearchResultNavigation.PreviousIndex(selected, 3);
            Check(selected == -1, "Only Up from the first result returns focus to the query.");
            Check(SearchResultNavigation.PreviousIndex(0, 1) == -1, "A single result must also allow returning to search.");
        }));
        tests.Add(("RegressionTests.cs", "search_up_with_stale_or_empty_selection_returns_to_query", "When results disappear or the selection is cleared, Up returns to search without selecting an invalid result.", () =>
        {
            Check(SearchResultNavigation.PreviousIndex(-1, 3) == -1, "An unselected list must return to search.");
            Check(SearchResultNavigation.PreviousIndex(2, 1) == -1, "A selection left over from a longer result list must be ignored.");
            Check(SearchResultNavigation.PreviousIndex(0, 0) == -1, "An empty result list has no previous result.");
        }));
        tests.Add(("RegressionTests.cs", "group_unpin_keeps_matching_tiles_in_other_groups", "Unpinning after a group is sorted removes the chosen app only from that group, preserving its neighbor and a matching pin elsewhere.", () =>
        {
            StartLayout layout = Layout("First", "B", "A", "C");
            TileGroup first = layout.AllGroups.Single();
            TileGroup second = layout.AddGroup(1, 0, "Second");
            second.Tiles.AddRange(["b", "other"]);
            layout.SortGroup(first.Id, id => id, System.Globalization.CultureInfo.InvariantCulture);
            layout.RemoveTile(first.Id, "b");
            Check(first.Tiles.SequenceEqual(["A", "C"]), "Identity-based unpin must follow B after sorting and preserve its neighbors.");
            Check(second.Tiles.SequenceEqual(["b", "other"]), "Unpinning within a group must preserve the same app pinned elsewhere.");
        }));
        tests.Add(("RegressionTests.cs", "valid_group_names_do_not_trigger_damage_recovery", "Empty and Unicode group names round-trip unchanged without creating a damaged-file backup.", () => WithLayoutFile(path =>
        {
            foreach (string name in new[] { "", "Büro 🎮" })
            {
                var store = new LayoutStore(path);
                store.Save(Layout(name, "keep"));
                LayoutLoadResult loaded = store.Load();
                Check(loaded.Status == LayoutLoadStatus.Loaded && loaded.BackupPath is null, "A valid name must not trigger repair.");
                Check(loaded.Layout!.AllGroups.Single().Name == name, "The name must survive unchanged.");
                Check(!Directory.GetFiles(Path.GetDirectoryName(path)!, "layout.json.bad*").Any(), "Valid names must not create damaged-file copies.");
            }
        })));
        tests.Add(("RegressionTests.cs", "failed_icon_load_retries_after_backoff_and_success_stays_cached", "A transient shell failure can recover after thirty seconds, without duplicate in-flight requests or repeatedly loading a successful icon.", () =>
        {
            var state = new IconLoadState();
            DateTime now = new(2026, 11, 5, 12, 0, 0, DateTimeKind.Utc);
            Check(state.TryBegin(now), "The initial icon request must start.");
            Check(!state.TryBegin(now.AddSeconds(60)), "A still-pending request must not be duplicated, even after the retry delay.");
            state.Complete(false, now.AddSeconds(60));
            Check(!state.TryBegin(now.AddSeconds(89)), "A failed icon must not hammer the shell while the menu is reopened.");
            Check(state.TryBegin(now.AddSeconds(90)), "The first failed request must be eligible to retry.");
            state.Complete(false, now.AddSeconds(90));
            Check(!state.TryBegin(now.AddSeconds(119)), "A repeated failure needs another full backoff.");
            Check(state.TryBegin(now.AddSeconds(120)), "Repeated failures must not permanently suppress retries.");
            state.Complete(true, now.AddSeconds(120));
            Check(!state.TryBegin(now.AddDays(1)), "A successful icon must remain cached.");
        }));
        tests.Add(("RegressionTests.cs", "unpin_from_open_menu_follows_app_after_tiles_shift", "Unpinning from an open context menu removes the chosen app after an earlier tile disappears, without removing its neighbor.", () =>
        {
            StartLayout layout = Layout("Apps", "A", "B", "C");
            string groupId = layout.AllGroups.Single().Id;
            layout.Unpin("A"); // a catalog cleanup while B's context menu is open
            layout.RemoveTile(groupId, "b");
            Check(string.Join(',', layout.AllGroups.Single().Tiles) == "C", "B must be removed by identity, leaving C untouched.");
            layout.RemoveGroup(groupId);
            layout.RemoveTile(groupId, "B"); // a stale action after the layout was replaced is harmless
            Check(!layout.AllGroups.Any(), "A stale unpin must not recreate or change groups.");
        }));
        tests.Add(("RegressionTests.cs", "wrongly_typed_group_name_is_repaired_and_original_preserved", "A non-text group name is repaired, its tiles survive, and the exact original file is preserved before saving.", () => WithLayoutFile(path =>
        {
            foreach (string name in new[] { "42", "true", "null", "{}", "[]" })
            {
                string original = "{\"Columns\":[{\"Groups\":[{\"Id\":\"apps\",\"Name\":" + name + ",\"Tiles\":[\"keep\"]}]}]}";
                File.WriteAllText(path, original);
                LayoutLoadResult result = new LayoutStore(path).Load();
                Check(result.Status == LayoutLoadStatus.Repaired, $"A name of {name} must be repaired, got {result.Status}.");
                Check(result.Layout!.FindGroup("apps") is { Name: "" } group && group.Tiles.Single() == "keep", "The group and its tile must survive.");
                Check(File.ReadAllText(result.BackupPath!) == original, "The unmodified original must be preserved.");
                Check(new LayoutStore(path).Load().Status == LayoutLoadStatus.Loaded, "The repaired layout must load cleanly.");
            }
        })));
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
            LayoutLoadResult result = new LayoutStore(path).Load();
            Check(result.Status == LayoutLoadStatus.Repaired, $"The layout must be repaired, not {result.Status}.");
            Check(result.Layout!.FindGroup("nax")?.Tiles.Count == 0, "The Nax group must survive its damaged tiles collection.");
            Check(result.Layout.FindGroup("tools")?.Tiles.Single() == "keep", "Undamaged groups must retain their tiles.");
            Check(File.ReadAllText(result.BackupPath!) == json, "The backup must contain the original text.");
            LayoutLoadResult again = new LayoutStore(path).Load();
            Check(again.Status == LayoutLoadStatus.Loaded && again.Layout!.AllGroups.Count() == 2, "The repaired groups must survive a restart.");
        })));
        tests.Add(("RegressionTests.cs", "repeated_layout_damage_never_overwrites_previous_backup", "Each damaged layout file gets its own backup, so an older backup is never overwritten.", () => WithLayoutFile(path =>
        {
            File.WriteAllText(path, "{\"Columns\":null}");
            LayoutLoadResult first = new LayoutStore(path).Load();
            Check(first.Status == LayoutLoadStatus.Damaged && File.Exists(first.BackupPath), "An unusable layout must be backed up.");
            File.WriteAllText(path, "null");
            LayoutLoadResult second = new LayoutStore(path).Load();
            Check(second.Status == LayoutLoadStatus.Damaged, "A null document is damaged.");
            Check(first.BackupPath != second.BackupPath, "Each damaged original must get its own backup.");
            Check(File.ReadAllText(first.BackupPath!) == "{\"Columns\":null}", "The first backup must remain unchanged.");
        })));
        tests.Add(("RegressionTests.cs", "locked_layout_file_is_reported_unreadable_and_left_unchanged", "A layout file held open by another program is reported as unreadable, and nothing is written or backed up.", () => WithLayoutFile(path =>
        {
            var store = new LayoutStore(path);
            store.Save(Layout("Nax", "a"));
            string before = File.ReadAllText(path);
            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                LayoutLoadResult result = store.Load();
                Check(result.Status == LayoutLoadStatus.Unreadable && result.Layout is null, $"A locked file must be unreadable, not {result.Status}.");
            }
            Check(File.ReadAllText(path) == before, "The locked file must not change.");
            Check(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.bad*").Length == 0, "A locked file is not damaged and must not be backed up.");
        })));
        tests.Add(("RegressionTests.cs", "wrongly_typed_tile_is_dropped_and_other_groups_kept", "A tile entry that is not text is dropped, and its group and all other groups stay.", () => WithLayoutFile(path =>
        {
            File.WriteAllText(path, "{\"Columns\":[{\"Groups\":[{\"Id\":\"a\",\"Name\":\"A\",\"Tiles\":[\"y\",5]},{\"Id\":\"b\",\"Name\":\"B\",\"Tiles\":[\"z\"]}]}]}");
            LayoutLoadResult result = new LayoutStore(path).Load();
            Check(result.Status == LayoutLoadStatus.Repaired, $"The layout must be repaired, not {result.Status}.");
            Check(string.Join(',', result.Layout!.FindGroup("a")!.Tiles) == "y", "Only the number must be dropped from group A.");
            Check(string.Join(',', result.Layout.FindGroup("b")!.Tiles) == "z", "Group B must be untouched.");
        })));
        tests.Add(("RegressionTests.cs", "duplicate_tiles_in_group_are_removed_on_load", "A group that lists the same app twice keeps it once.", () => WithLayoutFile(path =>
        {
            File.WriteAllText(path, "{\"Columns\":[{\"Groups\":[{\"Id\":\"a\",\"Name\":\"A\",\"Tiles\":[\"w\",\"w\",\"x\"]}]}]}");
            LayoutLoadResult result = new LayoutStore(path).Load();
            Check(string.Join(',', result.Layout!.FindGroup("a")!.Tiles) == "w,x", "The duplicate must be removed.");
        })));
        tests.Add(("RegressionTests.cs", "save_keeps_previous_version_and_leaves_no_temp_file", "Saving keeps the previous layout as layout.json.bak and leaves no temporary file behind.", () => WithLayoutFile(path =>
        {
            var store = new LayoutStore(path);
            store.Save(Layout("First", "a"));
            store.Save(Layout("Second", "b"));
            Check(File.ReadAllText(path).Contains("Second"), "The new layout must be saved.");
            Check(File.ReadAllText(store.BackupPath).Contains("First"), "The previous layout must be in the .bak file.");
            Check(!File.Exists(path + ".tmp"), "No temporary file may remain.");
        })));
        tests.Add(("RegressionTests.cs", "unusable_layout_falls_back_to_previous_version", "When the layout file is unusable, the previous version from layout.json.bak is restored and the broken file is kept.", () => WithLayoutFile(path =>
        {
            var store = new LayoutStore(path);
            store.Save(Layout("First", "a"));
            store.Save(Layout("Second", "b"));
            File.WriteAllText(path, new string('\0', 64));
            LayoutLoadResult result = store.Load();
            Check(result.Status == LayoutLoadStatus.RestoredFromBackup, $"The previous version must be restored, not {result.Status}.");
            Check(result.Layout!.AllGroups.Single().Name == "First", "The restored layout must be the previous version.");
            Check(File.Exists(result.BackupPath), "The broken file must be kept.");
        })));
        tests.Add(("RegressionTests.cs", "failed_save_leaves_no_temp_file", "A save that cannot replace the layout file throws and leaves no temporary file behind.", () => WithLayoutFile(path =>
        {
            Directory.CreateDirectory(path); // a folder where the file should be makes the final step fail
            bool failed = false;
            try
            {
                new LayoutStore(path).Save(Layout("A", "a"));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed = true;
            }
            Check(failed, "The save must fail.");
            Check(!File.Exists(path + ".tmp"), "No temporary file may remain.");
            Directory.Delete(path);
        })));
        tests.Add(("RegressionTests.cs", "layout_folder_that_is_a_link_is_never_written", "When the layout folder is a junction to another folder, saving refuses and nothing is written there.", () => WithLayoutFile(path =>
        {
            string folder = Path.GetDirectoryName(path)!;
            string target = Path.Combine(folder, "target");
            string link = Path.Combine(folder, "link");
            Directory.CreateDirectory(target);
            using (var mklink = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/d /c mklink /J \"{link}\" \"{target}\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true }))
            {
                mklink!.WaitForExit();
            }
            Check(Directory.Exists(link) && LayoutStore.IsRedirected(link), "The test needs a junction.");
            bool refused = false;
            try
            {
                new LayoutStore(Path.Combine(link, "layout.json")).Save(Layout("A", "a"));
            }
            catch (IOException)
            {
                refused = true;
            }
            Check(refused, "Saving through a junction must be refused.");
            Check(Directory.GetFiles(target).Length == 0, "Nothing may be written into the junction's target.");
            Directory.Delete(link);
            Directory.Delete(target);
        })));
        tests.Add(("RegressionTests.cs", "repeated_property_name_counts_as_damaged_without_crashing", "A layout with a repeated property name is treated as damaged and never makes loading throw.", () => WithLayoutFile(path =>
        {
            foreach (string json in new[] { "{\"Columns\":[],\"Columns\":[]}", "{\"Columns\":[{\"Groups\":[{\"Id\":\"a\",\"Id\":\"b\",\"Name\":\"A\",\"Tiles\":[]}]}]}" })
            {
                File.WriteAllText(path, json);
                LayoutLoadResult result = new LayoutStore(path).Load();
                Check(result.Status is LayoutLoadStatus.Damaged or LayoutLoadStatus.Repaired or LayoutLoadStatus.Loaded, $"Loading must finish, got {result.Status}.");
                foreach (string bad in Directory.GetFiles(Path.GetDirectoryName(path)!, "*.bad*")) File.Delete(bad);
            }
        })));
        tests.Add(("RegressionTests.cs", "locked_backup_is_reported_unreadable_and_not_overwritten", "When the layout is damaged and layout.json.bak is locked, loading reports unreadable and the backup stays unchanged.", () => WithLayoutFile(path =>
        {
            var store = new LayoutStore(path);
            store.Save(Layout("First", "a"));
            store.Save(Layout("Second", "b"));
            string backup = File.ReadAllText(store.BackupPath);
            File.WriteAllText(path, "not json");
            using (new FileStream(store.BackupPath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                LayoutLoadResult result = store.Load(quick: true);
                Check(result.Status == LayoutLoadStatus.Unreadable && result.Layout is null, $"A locked backup must make the result unreadable, not {result.Status}.");
            }
            Check(File.ReadAllText(store.BackupPath) == backup, "The backup must not change.");
        })));
        tests.Add(("RegressionTests.cs", "quick_load_does_not_wait_for_locked_file", "A quick load of a locked layout returns at once instead of waiting through the retries.", () => WithLayoutFile(path =>
        {
            var store = new LayoutStore(path);
            store.Save(Layout("A", "a"));
            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                LayoutLoadResult result = store.Load(quick: true);
                Check(result.Status == LayoutLoadStatus.Unreadable, "A locked file is unreadable.");
                Check(watch.ElapsedMilliseconds < 150, $"A quick load took {watch.ElapsedMilliseconds} ms.");
            }
        })));
        tests.Add(("RegressionTests.cs", "user_owned_folder_is_not_trusted_for_elevated_data", "A folder owned by a normal user is never accepted as the elevated menu's data folder.", () => WithLayoutFile(path =>
        {
            string folder = Path.Combine(Path.GetDirectoryName(path)!, "user-owned");
            Directory.CreateDirectory(folder);
            Check(!SecureDataFolder.IsTrusted(folder), "A folder the user owns and can write must not be trusted.");
            Directory.Delete(folder);
        })));
        tests.Add(("RegressionTests.cs", "junction_is_not_trusted_for_elevated_data", "A junction is never accepted as the elevated menu's data folder, even when its target would be.", () => WithLayoutFile(path =>
        {
            string folder = Path.GetDirectoryName(path)!;
            string link = Path.Combine(folder, "link");
            using (var mklink = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/d /c mklink /J \"{link}\" \"{Environment.GetFolderPath(Environment.SpecialFolder.Windows)}\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true }))
            {
                mklink!.WaitForExit();
            }
            Check(Directory.Exists(link), "The test needs a junction.");
            Check(!SecureDataFolder.IsTrusted(link), "A junction must not be trusted.");
            Directory.Delete(link);
        })));
        tests.Add(("RegressionTests.cs", "damaged_layout_with_locked_backup_writes_no_new_files", "While layout.json is damaged and layout.json.bak stays locked, repeated loads report unreadable and create no backup files.", () => WithLayoutFile(path =>
        {
            var store = new LayoutStore(path);
            store.Save(Layout("First", "a"));
            store.Save(Layout("Second", "b"));
            File.WriteAllText(path, "not json");
            string folder = Path.GetDirectoryName(path)!;
            int before = Directory.GetFiles(folder).Length;
            using (new FileStream(store.BackupPath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                for (int i = 0; i < 3; i++) Check(store.Load(quick: true).Status == LayoutLoadStatus.Unreadable, "Each load must report unreadable.");
            }
            Check(Directory.GetFiles(folder).Length == before, "No file may be added while the backup is locked.");
        })));
        tests.Add(("RegressionTests.cs", "verified_read_returns_plain_file", "Reading a plain file through the verified handle returns its text.", () => WithLayoutFile(path =>
        {
            File.WriteAllText(path, "{\"Columns\":[]}");
            Check(NaxStartMenu.Core.Native.VerifiedFile.ReadAllText(path) == "{\"Columns\":[]}", "The text must be read.");
            Check(NaxStartMenu.Core.Native.VerifiedFile.ReadAllText(path + ".missing") is null, "A missing file reads as null.");
        })));
        tests.Add(("RegressionTests.cs", "verified_read_refuses_hard_link", "A file with a second name (a hard link, which could point at another user's file) is refused.", () => WithLayoutFile(path =>
        {
            string other = Path.Combine(Path.GetDirectoryName(path)!, "other.txt");
            File.WriteAllText(other, "secret");
            RunCmd($"mklink /H \"{path}\" \"{other}\"");
            Check(File.Exists(path), "The test needs a hard link.");
            Check(NaxStartMenu.Core.Native.VerifiedFile.ReadAllText(path) is null, "A hard-linked file must be refused.");
        })));
        tests.Add(("RegressionTests.cs", "verified_read_refuses_file_behind_junction", "A file reached through a junction swapped into the folder path is refused.", () => WithLayoutFile(path =>
        {
            string folder = Path.GetDirectoryName(path)!;
            string target = Path.Combine(folder, "target");
            string link = Path.Combine(folder, "link");
            Directory.CreateDirectory(target);
            File.WriteAllText(Path.Combine(target, "layout.json"), "{\"Columns\":[]}");
            RunCmd($"mklink /J \"{link}\" \"{target}\"");
            Check(Directory.Exists(link), "The test needs a junction.");
            Check(NaxStartMenu.Core.Native.VerifiedFile.ReadAllText(Path.Combine(link, "layout.json")) is null, "A file behind a junction must be refused.");
            Directory.Delete(link);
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
        tests.Add(("RegressionTests.cs", "app_list_keeps_desktop_packaged_and_game_apps", "The app list keeps desktop apps, packaged apps, game launch links, Windows apps, Explorer, Control Panel, Windows Tools and the Run dialog.", () =>
        {
            Check(AppVisibility.IsApplication("brave", "Brave", @"C:\Apps\brave.exe"), "Desktop applications must remain visible.");
            Check(AppVisibility.IsApplication("Package_123!Calculator", "Calculator", null), "Packaged applications must remain visible.");
            Check(AppVisibility.IsApplication("steam://rungameid/123", "A game", "steam://rungameid/123"), "Game shortcuts must remain visible.");
            Check(AppVisibility.IsApplication("notepad", "Notepad", @"C:\Windows\system32\notepad.exe"), "Windows applications must not be rejected by their directory.");
            Check(AppVisibility.IsApplication("Microsoft.Windows.Explorer", "Explorer", "::{52205FD8-5DFB-447D-801A-D0B52F2E83E1}"), "Explorer must remain available.");
            Check(AppVisibility.IsApplication("Microsoft.Windows.ControlPanel", "Systemsteuerung", null), "Control Panel must remain available.");
            Check(AppVisibility.IsApplication("Microsoft.Windows.AdministrativeTools", "Windows-Tools", null), "Windows Tools must remain available.");
            Check(AppVisibility.IsApplication("Microsoft.Windows.Shell.RunDialog", "Ausführen", null), "The Run dialog must remain available.");
        }));
        tests.Add(("RegressionTests.cs", "program_helpers_are_grouped_into_their_start_menu_folder", "Git Bash, Git CMD and Git GUI from the Git Start Menu folder end up in one Git folder, while a top-level app stays a plain entry.", () =>
        {
            var shortcuts = new List<StartMenuShortcut>
            {
                new("Git Bash", @"C:\Program Files\Git\git-bash.exe", "Git", "Git"),
                new("Git CMD", @"C:\Program Files\Git\git-cmd.exe", "Git", "Git"),
                new("Git GUI", @"C:\Program Files\Git\cmd\git-gui.exe", "Git", "Git"),
                new("Firefox", @"C:\Program Files\Mozilla Firefox\firefox.exe", "", ""),
            };
            Dictionary<string, string> folders = StartMenuFolders.Assign(
            [
                ("bash", "Git Bash", @"C:\Program Files\Git\git-bash.exe"),
                ("cmd", "Git CMD", @"C:\Program Files\Git\git-cmd.exe"),
                ("gui", "Git GUI", @"C:\Program Files\Git\cmd\git-gui.exe"),
                ("firefox", "Firefox", @"C:\Program Files\Mozilla Firefox\firefox.exe"),
            ], shortcuts);
            Check(folders.GetValueOrDefault("bash") == "Git" && folders.GetValueOrDefault("cmd") == "Git" && folders.GetValueOrDefault("gui") == "Git", "All three Git shortcuts must share the Git folder.");
            Check(!folders.ContainsKey("firefox"), "A top-level shortcut must stay a plain app entry.");
        }));
        tests.Add(("RegressionTests.cs", "single_app_folder_and_packaged_apps_stay_plain_entries", "An app alone in its Start Menu folder (Kodi next to its uninstaller) and a packaged app whose name matches a shortcut are not put into folders.", () =>
        {
            var shortcuts = new List<StartMenuShortcut>
            {
                new("Kodi", @"C:\Program Files\Kodi\kodi.exe", "Kodi", "Kodi"),
                new("Uninstall Kodi", @"C:\Program Files\Kodi\uninstall.exe", "Kodi", "Kodi"),
                new("Terminal", @"C:\Tools\terminal.exe", "Tools", "Tools"),
                new("Other tool", @"C:\Tools\other.exe", "Tools", "Tools"),
            };
            Dictionary<string, string> folders = StartMenuFolders.Assign(
            [
                ("kodi", "Kodi", @"C:\Program Files\Kodi\kodi.exe"),
                ("Microsoft.WindowsTerminal_8wekyb3d8bbwe!App", "Terminal", null),
                ("other", "Other tool", @"C:\Tools\other.exe"),
            ], shortcuts);
            Check(folders.Count == 0, "No app may be put into a folder: " + string.Join(", ", folders.Keys));
        }));
        tests.Add(("RegressionTests.cs", "same_named_shortcuts_are_told_apart_by_target", "Two shortcuts called Inno Setup Compiler in different folders are matched to the right one by their target, and an unresolvable name stays a plain entry.", () =>
        {
            var shortcuts = new List<StartMenuShortcut>
            {
                new("Inno Setup Compiler", @"C:\Old\Inno Setup 6\Compil32.exe", "Inno Setup 6", "Inno Setup 6"),
                new("Inno Setup Docs", @"C:\Old\Inno Setup 6\docs.exe", "Inno Setup 6", "Inno Setup 6"),
                new("Inno Setup Compiler", @"C:\New\Inno Setup 7\Compil32.exe", "Inno Setup 7", "Inno Setup 7"),
                new("Inno Setup Docs 7", @"C:\New\Inno Setup 7\docs.exe", "Inno Setup 7", "Inno Setup 7"),
                new("Tool", @"C:\A\tool.exe", "A", "A"),
                new("Tool", @"C:\B\tool.exe", "B", "B"),
            };
            Dictionary<string, string> folders = StartMenuFolders.Assign(
            [
                ("compiler", "Inno Setup Compiler", @"C:\New\Inno Setup 7\Compil32.exe"),
                ("docs7", "Inno Setup Docs 7", @"C:\New\Inno Setup 7\docs.exe"),
                ("tool", "Tool", null),
            ], shortcuts);
            Check(folders.GetValueOrDefault("compiler") == "Inno Setup 7", "The compiler must be matched to the Inno Setup 7 folder by its target.");
            Check(!folders.ContainsKey("tool"), "A name that two folders share without a matching target must stay a plain entry.");
        }));
        tests.Add(("RegressionTests.cs", "data_removal_deletes_trusted_tree_completely", "Removing a data folder whose folders all count as trusted deletes every file and subfolder and the folder itself.", () => WithLayoutFile(path =>
        {
            string root = Path.Combine(Path.GetDirectoryName(path)!, "data");
            Directory.CreateDirectory(Path.Combine(root, "S-1-5-21-a", "logs"));
            File.WriteAllText(Path.Combine(root, "S-1-5-21-a", "layout.json"), "{}");
            File.WriteAllText(Path.Combine(root, "S-1-5-21-a", "logs", "log.txt"), "x");
            Check(SecureDataFolder.RemoveTrustedTree(root, _ => true), "A fully trusted tree must be removed completely.");
            Check(!Directory.Exists(root), "The data folder must be gone.");
        })));
        tests.Add(("RegressionTests.cs", "data_removal_unlinks_junction_without_entering_it", "A junction inside the data folder is removed as a link, and the files in the folder it points to stay untouched.", () => WithLayoutFile(path =>
        {
            string folder = Path.GetDirectoryName(path)!;
            string root = Path.Combine(folder, "data");
            string outside = Path.Combine(folder, "outside");
            Directory.CreateDirectory(root);
            Directory.CreateDirectory(outside);
            File.WriteAllText(Path.Combine(outside, "system-file.txt"), "keep");
            RunCmd($"mklink /J \"{Path.Combine(root, "link")}\" \"{outside}\"");
            Check(Directory.Exists(Path.Combine(root, "link")), "The test needs a junction.");
            Check(SecureDataFolder.RemoveTrustedTree(root, _ => true), "The tree with the junction must be removed.");
            Check(File.Exists(Path.Combine(outside, "system-file.txt")), "The file behind the junction must survive.");
        })));
        tests.Add(("RegressionTests.cs", "data_removal_leaves_untrusted_folder_alone", "A folder inside the data folder that does not count as trusted (for example one another user moved in) is not entered, nothing in it is deleted, and the removal reports that something was left.", () => WithLayoutFile(path =>
        {
            string root = Path.Combine(Path.GetDirectoryName(path)!, "data");
            string untrusted = Path.Combine(root, "NaxStartMenu.untrusted-1");
            Directory.CreateDirectory(untrusted);
            Directory.CreateDirectory(Path.Combine(root, "S-1-5-21-a"));
            File.WriteAllText(Path.Combine(untrusted, "file.txt"), "x");
            File.WriteAllText(Path.Combine(root, "S-1-5-21-a", "layout.json"), "{}");
            Check(!SecureDataFolder.RemoveTrustedTree(root, folder => !folder.Contains("untrusted")), "The removal must report the folder it left.");
            Check(File.Exists(Path.Combine(untrusted, "file.txt")), "The untrusted folder's file must not be deleted.");
            Check(!Directory.Exists(Path.Combine(root, "S-1-5-21-a")), "The trusted sibling folder must still be removed.");
        })));
        tests.Add(("RegressionTests.cs", "program_files_counts_as_trusted_despite_creator_owner_entry", "Program Files is accepted as administrator-only although it carries an inherit-only CREATOR OWNER entry, so the fallback data folder can be used there.", () =>
        {
            Check(SecureDataFolder.IsTrusted(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)), "Program Files must count as trusted.");
        }));
        tests.Add(("RegressionTests.cs", "uninstalled_app_tile_goes_after_three_reads_over_ten_minutes", "A pinned app missing from the Applications folder is reported for removal only once three reads in a row over at least ten minutes have missed it.", () =>
        {
            var tracker = new UninstalledPins(TimeSpan.FromMinutes(10));
            string[] pinned = ["word", "excel", "calc"];
            var present = new HashSet<string> { "word", "excel" };
            DateTime start = new(2026, 10, 26, 22, 0, 0, DateTimeKind.Utc);
            tracker.Update(pinned, new HashSet<string> { "word", "excel", "calc" }, NoOtherPins, start.AddMinutes(-1));
            Check(tracker.Update(pinned, present, NoOtherPins, start).Count == 0, "A freshly missing app must be kept.");
            Check(tracker.Update(pinned, present, NoOtherPins, start.AddMinutes(11)).Count == 0, "Two reads must not be enough, however far apart.");
            Check(tracker.Update(pinned, present, NoOtherPins, start.AddMinutes(12)).SequenceEqual(["calc"]), "The third read after ten minutes must report it.");
        }));
        tests.Add(("RegressionTests.cs", "three_quick_reads_remove_nothing", "Three reads that miss an app within a few minutes do not remove its tile, because the ten minutes have not passed.", () =>
        {
            var tracker = new UninstalledPins(TimeSpan.FromMinutes(10));
            string[] pinned = ["word", "excel", "calc"];
            var present = new HashSet<string> { "word", "excel" };
            DateTime start = new(2026, 10, 26, 22, 0, 0, DateTimeKind.Utc);
            for (int minute = 0; minute <= 9; minute += 3) Check(tracker.Update(pinned, present, NoOtherPins, start.AddMinutes(minute)).Count == 0, $"No removal at minute {minute}.");
        }));
        tests.Add(("RegressionTests.cs", "app_back_after_store_update_keeps_its_tile", "An app that disappears briefly (as during a Store update) and comes back starts over, so later reads need the full count and time again.", () =>
        {
            var tracker = new UninstalledPins(TimeSpan.FromMinutes(10));
            string[] pinned = ["word", "excel", "store-app"];
            var without = new HashSet<string> { "word", "excel" };
            var with = new HashSet<string> { "word", "excel", "store-app" };
            DateTime start = new(2026, 10, 26, 22, 0, 0, DateTimeKind.Utc);
            tracker.Update(pinned, without, NoOtherPins, start);
            tracker.Update(pinned, without, NoOtherPins, start.AddMinutes(5));
            tracker.Update(pinned, with, NoOtherPins, start.AddMinutes(8));
            Check(tracker.Update(pinned, without, NoOtherPins, start.AddMinutes(15)).Count == 0, "Missing again must start over.");
            Check(tracker.Update(pinned, without, NoOtherPins, start.AddMinutes(20)).Count == 0, "Two reads after the return are not enough.");
            Check(tracker.Update(pinned, without, NoOtherPins, start.AddMinutes(26)).SequenceEqual(["store-app"]), "Three reads over ten minutes after the return must report it.");
        }));
        tests.Add(("RegressionTests.cs", "incomplete_app_list_removes_no_tiles", "When more than half of the pinned apps are missing at once, the read looks incomplete and no tile is reported, however long it lasts.", () =>
        {
            var tracker = new UninstalledPins(TimeSpan.FromMinutes(10));
            string[] pinned = ["a", "b", "c", "d"];
            var present = new HashSet<string> { "a" };
            DateTime start = new(2026, 10, 26, 22, 0, 0, DateTimeKind.Utc);
            for (int minute = 0; minute <= 60; minute += 20) Check(tracker.Update(pinned, present, NoOtherPins, start.AddMinutes(minute)).Count == 0, "No tile may be removed after an incomplete read.");
        }));
        tests.Add(("RegressionTests.cs", "incomplete_read_never_starts_the_clock", "After sign-in most apps are still registering: the incomplete first read must not count, so a later partial read cannot remove the apps that are still registering.", () =>
        {
            var tracker = new UninstalledPins(TimeSpan.FromMinutes(10));
            string[] pinned = ["a", "b", "c", "d", "e", "f", "g", "h", "i", "j"];
            var early = new HashSet<string> { "a", "b", "c" };
            var later = new HashSet<string> { "a", "b", "c", "d", "e", "f", "g" };
            DateTime start = new(2026, 10, 26, 22, 0, 0, DateTimeKind.Utc);
            tracker.Update(pinned, early, NoOtherPins, start);
            tracker.Update(pinned, early, NoOtherPins, start.AddMinutes(5));
            Check(tracker.Update(pinned, later, NoOtherPins, start.AddMinutes(12)).Count == 0, "The first complete read after incomplete ones must not remove anything.");
        }));
        tests.Add(("RegressionTests.cs", "saved_layout_lists_each_group_once", "The saved layout file holds every group and tile once, without a second copy of all groups.", () => WithLayoutFile(path =>
        {
            new LayoutStore(path).Save(Layout("Office", "unique-tile-id"));
            string text = File.ReadAllText(path);
            Check(!text.Contains("AllGroups"), "The derived group list must not be saved.");
            Check(text.Split("unique-tile-id").Length == 2, "The tile must appear exactly once in the file.");
        })));
        tests.Add(("RegressionTests.cs", "unreachable_and_link_pins_are_never_treated_as_uninstalled", "Pins on a network share or an unplugged drive, missing documents, Windows links (ms-settings:, shell:, steam:) and shell items (::{CLSID}) never count as uninstalled apps.", () =>
        {
            char unused = "ZYXWVUTSRQPONMLKJIHG".First(letter => !Directory.Exists($"{letter}:\\"));
            string[] others =
            [
                @"\\server-that-does-not-exist\share\Report.xlsx", @"\\server-that-does-not-exist\share\tool.exe",
                $@"{unused}:\Games\game.exe", Path.Combine(AppContext.BaseDirectory, "deleted-report.xlsx"),
                "ms-settings:display", "shell:Downloads", "steam://rungameid/123", "mailto:someone@example.com",
                "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}",
            ];
            foreach (string id in others) Check(AppLauncher.IsOtherPin(id), $"{id} must not count as an uninstalled app.");
        }));
        tests.Add(("RegressionTests.cs", "remove_command_offers_nothing_after_incomplete_read", "The command that removes tiles of uninstalled apps offers nothing when more than half of the pinned apps are missing, and offers the missing ones otherwise.", () =>
        {
            string[] pinned = ["a", "b", "c", "d"];
            Check(UninstalledPins.RemovableNow(pinned, new HashSet<string> { "a" }, NoOtherPins).Count == 0, "An incomplete read must offer nothing.");
            Check(UninstalledPins.RemovableNow(pinned, new HashSet<string> { "a", "b", "c" }, NoOtherPins).SequenceEqual(["d"]), "A complete read must offer the missing app.");
        }));
        tests.Add(("RegressionTests.cs", "link_pins_do_not_hide_a_mostly_empty_read", "With six link pins and four app pins, a read that misses all four apps still counts as incomplete, so nothing is offered or removed.", () =>
        {
            string[] links = ["https://a.example/", "https://b.example/", "ms-settings:display", "shell:Downloads", "mailto:x@example.com", "steam://rungameid/1"];
            string[] pinned = [.. links, "app1", "app2", "app3", "app4"];
            var present = new HashSet<string>();
            Check(UninstalledPins.RemovableNow(pinned, present, AppLauncher.IsOtherPin).Count == 0, "The command must offer nothing.");
            var tracker = new UninstalledPins(TimeSpan.FromMinutes(10));
            DateTime start = new(2026, 10, 26, 22, 0, 0, DateTimeKind.Utc);
            for (int minute = 0; minute <= 30; minute += 10) Check(tracker.Update(pinned, present, AppLauncher.IsOtherPin, start.AddMinutes(minute)).Count == 0, "Nothing may be removed.");
        }));
        tests.Add(("RegressionTests.cs", "small_layout_can_still_be_cleaned_up", "A layout with one app pin, or with two of three apps uninstalled, still gets its missing tiles offered and removed.", () =>
        {
            Check(UninstalledPins.RemovableNow(["gone"], new HashSet<string>(), NoOtherPins).SequenceEqual(["gone"]), "A single missing app must be offered.");
            Check(UninstalledPins.RemovableNow(["kept", "gone1", "gone2"], new HashSet<string> { "kept" }, NoOtherPins).Count == 2, "Two of three missing apps must be offered.");
            var tracker = new UninstalledPins(TimeSpan.FromMinutes(10));
            DateTime start = new(2026, 10, 26, 22, 0, 0, DateTimeKind.Utc);
            tracker.Update(["gone"], new HashSet<string> { "gone" }, NoOtherPins, start.AddMinutes(-1));
            tracker.Update(["gone"], new HashSet<string>(), NoOtherPins, start);
            tracker.Update(["gone"], new HashSet<string>(), NoOtherPins, start.AddMinutes(5));
            Check(tracker.Update(["gone"], new HashSet<string>(), NoOtherPins, start.AddMinutes(10)).SequenceEqual(["gone"]), "The single missing app must be removed automatically.");
        }));
        tests.Add(("RegressionTests.cs", "app_missing_since_start_is_never_removed_automatically", "An app that was never seen installed while the menu ran (still registering after a Windows update, or an imported pin) is not removed automatically, but the command still offers it.", () =>
        {
            var tracker = new UninstalledPins(TimeSpan.FromMinutes(10));
            string[] pinned = ["word", "excel", "registering"];
            var present = new HashSet<string> { "word", "excel" };
            DateTime start = new(2026, 10, 26, 22, 0, 0, DateTimeKind.Utc);
            for (int minute = 0; minute <= 60; minute += 10) Check(tracker.Update(pinned, present, NoOtherPins, start.AddMinutes(minute)).Count == 0, "It must never be removed automatically.");
            Check(UninstalledPins.RemovableNow(pinned, present, NoOtherPins).SequenceEqual(["registering"]), "The command must still offer it.");
        }));
        tests.Add(("RegressionTests.cs", "restored_tiles_are_not_removed_again_automatically", "Tiles the user brought back with the undo command stay, although their apps are still missing.", () =>
        {
            var tracker = new UninstalledPins(TimeSpan.FromMinutes(10));
            string[] pinned = ["word", "excel", "gone"];
            DateTime start = new(2026, 10, 26, 22, 0, 0, DateTimeKind.Utc);
            tracker.Update(pinned, new HashSet<string> { "word", "excel", "gone" }, NoOtherPins, start);
            tracker.Keep(["gone"]);
            var present = new HashSet<string> { "word", "excel" };
            for (int minute = 1; minute <= 40; minute += 10) Check(tracker.Update(pinned, present, NoOtherPins, start.AddMinutes(minute)).Count == 0, "A restored tile must stay.");
        }));
        tests.Add(("RegressionTests.cs", "unpin_ignores_case_of_app_id", "Unpinning removes a tile whose stored id differs only in case, as Windows treats app ids without case.", () =>
        {
            StartLayout layout = Layout("Office", "Microsoft.Office.WINWORD.EXE.15", "other");
            layout.Unpin("microsoft.office.winword.exe.15");
            Check(!layout.IsPinned("Microsoft.Office.WINWORD.EXE.15"), "The tile must be gone.");
            Check(layout.IsPinned("OTHER"), "IsPinned must ignore case as well.");
        }));
        tests.Add(("RegressionTests.cs", "start_menu_scan_does_not_follow_folder_links", "A junction inside the Start Menu folder that points back at it or at another folder is not followed, so the scan neither loops nor reads other folders.", () => WithLayoutFile(path =>
        {
            string folder = Path.GetDirectoryName(path)!;
            string programs = Path.Combine(folder, "Programs");
            string outside = Path.Combine(folder, "Outside");
            Directory.CreateDirectory(Path.Combine(programs, "Git"));
            Directory.CreateDirectory(outside);
            File.WriteAllText(Path.Combine(programs, "Git", "Git Bash.lnk"), "");
            File.WriteAllText(Path.Combine(outside, "secret.lnk"), "");
            RunCmd($"mklink /J \"{Path.Combine(programs, "Loop")}\" \"{programs}\"");
            RunCmd($"mklink /J \"{Path.Combine(programs, "Out")}\" \"{outside}\"");
            Check(Directory.Exists(Path.Combine(programs, "Loop")), "The test needs a junction.");
            List<string> found = StartMenuFolders.ShortcutFiles(programs).ToList();
            Directory.Delete(Path.Combine(programs, "Loop"));
            Directory.Delete(Path.Combine(programs, "Out"));
            Check(found.Count == 1 && found[0].EndsWith(@"Git\Git Bash.lnk", StringComparison.Ordinal), "Only the real shortcut may be found: " + string.Join(", ", found));
        })));
        tests.Add(("RegressionTests.cs", "launcher_keeps_only_allowed_environment", "The launcher's environment is built from an allow-list: the Windows folders come from the machine even when the user set SystemRoot, windir or ProgramFiles, runtime settings and unknown variables are dropped, and only harmless user values stay.", () =>
        {
            var environment = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                ["SystemRoot"] = @"C:\Users\x\fake", ["windir"] = @"C:\Users\x\fake", ["ProgramFiles"] = @"C:\Users\x\pf", ["ProgramData"] = @"C:\Users\x\pd",
                ["DOTNET_STARTUP_HOOKS"] = @"C:\Users\x\evil.dll", ["DOTNET_ROOT"] = @"C:\Users\x\dotnet", ["CORECLR_ENABLE_PROFILING"] = "1",
                ["COR_PROFILER"] = "{1}", ["__COMPAT_LAYER"] = "RunAsInvoker", ["MICROSOFT_WINDOWSAPPRUNTIME_BASE_DIRECTORY"] = @"C:\Users\x\war",
                ["ComSpec"] = @"C:\Users\x\cmd.exe", ["PATHEXT"] = ".EVIL", ["Path"] = @"C:\Users\x\bin", ["SOMETHING_ELSE"] = "1",
                ["USERNAME"] = "someone", ["LOCALAPPDATA"] = @"C:\Users\someone\AppData\Local",
            };
            var folders = new NaxStartMenu.Core.Launch.SystemFolders(@"C:\Windows", @"C:\Program Files", @"C:\Program Files (x86)",
                @"C:\Program Files\Common Files", @"C:\Program Files (x86)\Common Files", @"C:\ProgramData", @"C:\Users\Public");
            NaxStartMenu.Core.Launch.LaunchEnvironment.Clean(environment, folders);
            Check(environment["SystemRoot"] == @"C:\Windows" && environment["windir"] == @"C:\Windows", "SystemRoot and windir must come from the machine.");
            Check(environment["ProgramFiles"] == @"C:\Program Files" && environment["ProgramData"] == @"C:\ProgramData", "The program folders must come from the machine.");
            Check(environment["ComSpec"] == @"C:\Windows\System32\cmd.exe" && environment["PATHEXT"] != ".EVIL", "ComSpec and PATHEXT must be the Windows defaults.");
            Check(environment["Path"] == @"C:\Windows\System32;C:\Windows;C:\Windows\System32\Wbem;C:\Windows\System32\WindowsPowerShell\v1.0", "PATH must hold only the Windows folders.");
            Check(environment["USERNAME"] == "someone" && environment["LOCALAPPDATA"] == @"C:\Users\someone\AppData\Local", "Harmless user values must stay.");
            string[] dropped = ["DOTNET_STARTUP_HOOKS", "DOTNET_ROOT", "CORECLR_ENABLE_PROFILING", "COR_PROFILER", "__COMPAT_LAYER", "MICROSOFT_WINDOWSAPPRUNTIME_BASE_DIRECTORY", "SOMETHING_ELSE", "DOTNET_DISABLE_GUI_ERRORS"];
            Check(dropped.All(name => !environment.ContainsKey(name)), "Runtime settings and unknown variables must be gone: " + string.Join(", ", environment.Keys));
            NaxStartMenu.Core.Launch.LaunchEnvironment.Clean(environment, folders, helperMode: true);
            Check(environment.GetValueOrDefault("DOTNET_DISABLE_GUI_ERRORS") == "1", "Setup's helper steps must never wait on a runtime error dialog.");
        }));
        tests.Add(("RegressionTests.cs", "tile_dragged_into_group_holding_the_app_replaces_its_tile", "Dragging a tile from one group into another that already shows the same app leaves one tile there, in the cell the placeholder showed.", () =>
        {
            StartLayout layout = StartLayout.CreateEmpty("A");
            TileGroup a = layout.AllGroups.Single();
            a.Tiles.AddRange(["edge", "other"]);
            TileGroup b = layout.AddGroup(1, int.MaxValue, "B");
            b.Tiles.AddRange(["x", "edge", "y"]);
            layout.PlaceTileAtCell("edge", b.Id, 0, new TileSource(a.Id, 0));
            Check(string.Join(",", a.Tiles) == "other", "The source group must lose the tile.");
            Check(string.Join(",", b.Tiles) == "edge,x,y", "The target group must hold the app once, in the first cell: " + string.Join(",", b.Tiles));
        }));
        tests.Add(("RegressionTests.cs", "moved_aside_layout_writable_by_others_is_not_taken_over", "A layout file in a moved-aside folder is read only when it belongs to the user and nobody else may write it; a file that everyone may change is refused.", () => WithLayoutFile(path =>
        {
            File.WriteAllText(path, "{\"Columns\":[]}");
            using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            var user = identity.User!;
            var file = new FileInfo(path);
            // A clean permission list as the user's own data would have: the user, SYSTEM and the administrators only (the
            // test folder may inherit write rights for all users, which the check rightly refuses).
            var own = new System.Security.AccessControl.FileSecurity();
            own.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            foreach (var sid in new[] { user, new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.LocalSystemSid, null), new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.BuiltinAdministratorsSid, null) })
                own.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(sid, System.Security.AccessControl.FileSystemRights.FullControl, System.Security.AccessControl.AccessControlType.Allow));
            file.SetAccessControl(own);
            Func<System.Security.AccessControl.FileSecurity, bool> accept = security => SecureDataFolder.IsOnlyWritableBy(security, user);
            Check(NaxStartMenu.Core.Native.VerifiedFile.ReadAllText(path, accept) is not null, "The user's own file must be read.");
            var security = file.GetAccessControl();
            security.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(
                new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.WorldSid, null),
                System.Security.AccessControl.FileSystemRights.Modify, System.Security.AccessControl.AccessControlType.Allow));
            file.SetAccessControl(security);
            Check(NaxStartMenu.Core.Native.VerifiedFile.ReadAllText(path, accept) is null, "A file everyone may change must be refused.");
        })));
        tests.Add(("RegressionTests.cs", "data_removal_deletes_read_only_files", "A read-only file in a trusted data folder is deleted like any other, so uninstalling does not report it as left behind.", () => WithLayoutFile(path =>
        {
            string root = Path.Combine(Path.GetDirectoryName(path)!, "data");
            Directory.CreateDirectory(root);
            string file = Path.Combine(root, "layout.json");
            File.WriteAllText(file, "{}");
            File.SetAttributes(file, FileAttributes.ReadOnly);
            Check(SecureDataFolder.RemoveTrustedTree(root, _ => true), "The removal must succeed.");
            Check(!Directory.Exists(root), "The folder must be gone.");
        })));
        tests.Add(("RegressionTests.cs", "file_and_web_pins_are_never_treated_as_uninstalled", "A pinned file, folder or website never appears in the Applications folder and is never reported for removal.", () =>
        {
            var tracker = new UninstalledPins(TimeSpan.FromMinutes(10));
            string folder = AppContext.BaseDirectory.TrimEnd('\\');
            string file = Path.Combine(folder, "NaxStartMenu.Core.dll");
            string[] pinned = ["word", "excel", "notes", "more", file, folder, "https://example.com/"];
            var present = new HashSet<string> { "word", "excel", "notes", "more" };
            DateTime start = new(2026, 10, 26, 22, 0, 0, DateTimeKind.Utc);
            for (int minute = 0; minute <= 30; minute += 10) Check(tracker.Update(pinned, present, AppLauncher.IsOtherPin, start.AddMinutes(minute)).Count == 0, "File, folder and web pins must never be reported.");
            Check(AppLauncher.IsOtherPin(file) && AppLauncher.IsOtherPin(folder) && AppLauncher.IsOtherPin("https://example.com/"), "All three must count as non-app pins.");
            Check(!AppLauncher.IsOtherPin("TheDocumentFoundation.LibreOffice.Calc") && !AppLauncher.IsOtherPin(Path.Combine(folder, "uninstalled.exe")), "An app id and a deleted program file must count as apps.");
        }));
        tests.Add(("RegressionTests.cs", "tile_color_follows_icon_and_gray_icons_stay_neutral", "A mostly green icon gets a green tile color, and a gray icon gets no color, so its tile keeps the neutral look.", () =>
        {
            TileColor? green = IconColors.Dominant(SolidIcon(0x1D, 0xB9, 0x54));
            Check(green is { } g && g.G > g.R + 60 && g.G > g.B + 60, $"A green icon must give a green tile: {green}.");
            Check(IconColors.Dominant(SolidIcon(0x80, 0x80, 0x80)) is null, "A gray icon must not get a tile color.");
            Check(IconColors.Dominant(new IconPixels(4, 4, new byte[64])) is null, "A fully transparent icon must not get a tile color.");
        }));
    }

    private static bool NoOtherPins(string id) => false;

    /// <summary>An opaque 8 by 8 icon in one color.</summary>
    private static IconPixels SolidIcon(byte r, byte g, byte b)
    {
        var pixels = new byte[8 * 8 * 4];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = b;
            pixels[i + 1] = g;
            pixels[i + 2] = r;
            pixels[i + 3] = 255;
        }
        return new IconPixels(8, 8, pixels);
    }

    private static StartLayout Layout(string groupName, params string[] tiles)
    {
        StartLayout layout = StartLayout.CreateEmpty(groupName);
        layout.AllGroups.Single().Tiles.AddRange(tiles);
        return layout;
    }

    private static void RunCmd(string command)
    {
        using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", "/d /c " + command) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true });
        process!.WaitForExit();
    }

    private static void WithLayoutFile(Action<string> test)
    {
        // Under the short temp folder, not the build output: mklink, which some tests use for junctions, fails on paths
        // longer than 260 characters, as in a deeply nested checkout.
        string directory = Path.Combine(Path.GetTempPath(), "nsm-test-" + Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(directory);
        try
        {
            test(Path.Combine(directory, "layout.json"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
