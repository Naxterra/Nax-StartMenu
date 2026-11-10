using NaxStartMenu.Core.Apps;
using NaxStartMenu.Core.Layout;

internal static class ExternalPinTests
{
    public static void AddTo(List<(string File, string Name, string Scenario, Action Body)> tests)
    {
        tests.Add(("ExternalPinTests.cs", "external_pin_persists_one_tile_in_selected_group", "An external pin persists in the requested group, repeats do not reorder or duplicate it, and other groups stay unchanged.", () => WithFolder(root =>
        {
            var layout = StartLayout.CreateEmpty("Games");
            TileGroup games = layout.AllGroups.Single();
            games.Tiles.Add("before");
            TileGroup other = layout.AddGroup(1, 0, "Other");
            other.Tiles.Add("untouched");
            var store = new LayoutStore(Path.Combine(root, "layout.json"));
            string app = Path.Combine(root, "Example.lnk");
            Assert(ExternalPinning.Apply(layout, store, app, games.Id).Success, "pin saved");
            games.Tiles.Add("after");
            Assert(ExternalPinning.Apply(layout, store, app.ToUpperInvariant(), games.Id).Success, "repeat saved");
            Assert(games.Tiles.SequenceEqual(new[] { "before", app, "after" }), "repeat preserves order and casing");
            Assert(other.Tiles.SequenceEqual(new[] { "untouched" }), "other group retained");
            Assert(store.Load().Layout!.FindGroup(games.Id)!.Tiles.SequenceEqual(games.Tiles), "pin survives reload");
        })));
        tests.Add(("ExternalPinTests.cs", "external_pin_updates_existing_executable_without_duplicate", "Pinning a shortcut over its plain executable retains the original position and saves the shortcut's launch settings.", () => WithFolder(root =>
        {
            var layout = StartLayout.CreateEmpty("Games");
            TileGroup games = layout.AllGroups.Single();
            games.Tiles.AddRange(["before", @"C:\Apps\Example.exe", "after"]);
            var store = new LayoutStore(Path.Combine(root, "layout.json"));
            string app = Path.Combine(root, "Example.lnk");
            Assert(ExternalPinning.Apply(layout, store, app, games.Id, @"C:\Apps\Example.exe").Success, "pin saved");
            Assert(games.Tiles.SequenceEqual(new[] { "before", app, "after" }), "existing slot reused");
        })));
        tests.Add(("ExternalPinTests.cs", "external_pin_failure_restores_group", "A locked layout and a removed group return failure without retaining a partial pin or changing saved tiles.", () => WithFolder(root =>
        {
            var layout = StartLayout.CreateEmpty("Games");
            TileGroup games = layout.AllGroups.Single(); games.Tiles.Add("existing");
            string file = Path.Combine(root, "layout.json");
            var store = new LayoutStore(file); store.Save(layout);
            using (var locked = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Assert(!ExternalPinning.Apply(layout, store, "new", games.Id).Success, "failure reported");
            Assert(games.Tiles.SequenceEqual(new[] { "existing" }), "in-memory state rolled back");
            Assert(!ExternalPinning.Apply(layout, store, "new", "removed").Success, "stale group rejected");
            Assert(store.Load().Layout!.AllGroups.Single().Tiles.SequenceEqual(new[] { "existing" }), "saved layout unchanged");
        })));
        tests.Add(("ExternalPinTests.cs", "external_pin_keeps_distinct_shortcut_launch_settings", "Only a plain shortcut can replace an existing executable tile; shortcuts with arguments or a custom working directory remain distinct.", () => WithFolder(root =>
        {
            string link = Path.Combine(root, "Example.lnk");
            object shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
            object? shortcut = null;
            try
            {
                shortcut = ((dynamic)shell).CreateShortcut(link);
                ((dynamic)shortcut).TargetPath = Environment.ProcessPath!;
                ((dynamic)shortcut).WorkingDirectory = Path.GetDirectoryName(Environment.ProcessPath!)!;
                ((dynamic)shortcut).Save();
                Assert(RegisteredPin.EquivalentExecutable(link) == Environment.ProcessPath!, "plain shortcut recognized");
                ((dynamic)shortcut).Arguments = "--profile example";
                ((dynamic)shortcut).Save();
                Assert(RegisteredPin.EquivalentExecutable(link) is null, "arguments distinguish shortcut");
                ((dynamic)shortcut).Arguments = "";
                ((dynamic)shortcut).WorkingDirectory = root;
                ((dynamic)shortcut).Save();
                Assert(RegisteredPin.EquivalentExecutable(link) is null, "working directory distinguishes shortcut");
            }
            finally
            {
                if (shortcut is not null) System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shortcut);
                System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell);
            }
        })));
        tests.Add(("ExternalPinTests.cs", "external_pin_only_accepts_registered_shortcuts", "External requests reject relative paths, path traversal, sibling directories, executables and missing files.", () => WithFolder(root =>
        {
            string programs = Path.Combine(root, "Programs"); Directory.CreateDirectory(programs);
            string shortcut = Path.Combine(programs, "App.lnk"); File.WriteAllText(shortcut, "link");
            Assert(RegisteredPin.IsValid(shortcut, programs), "registered link accepted");
            string sibling = Path.Combine(root, "Programs-other"); Directory.CreateDirectory(sibling);
            string outside = Path.Combine(sibling, "App.lnk"); File.WriteAllText(outside, "link");
            Assert(!RegisteredPin.IsValid(outside, programs), "sibling rejected");
            Assert(!RegisteredPin.IsValid(Path.Combine(programs, "..", "Programs-other", "App.lnk"), programs), "traversal rejected");
            Assert(!RegisteredPin.IsValid("App.lnk", programs), "relative rejected");
            Assert(!RegisteredPin.IsValid(Path.Combine(programs, "missing.lnk"), programs), "missing rejected");
            Assert(!RegisteredPin.IsValid(Path.Combine(programs, "app.exe"), programs), "executable rejected");
            Assert(AppCatalog.AppsFolderPath(shortcut) == shortcut, "shortcut launch and icon lookup use filesystem target");
            Assert(AppCatalog.AppsFolderPath("Example.App!App") == @"shell:AppsFolder\Example.App!App", "packaged app lookup retained");
        })));
    }
    private static void Assert(bool value, string message) { if (!value) throw new Exception(message); }
    private static void WithFolder(Action<string> body)
    {
        string root = Path.Combine(Path.GetTempPath(), "NaxPinTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try { body(root); } finally { Directory.Delete(root, recursive: true); }
    }
}
