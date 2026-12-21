# Nax-StartMenu

A fast Start menu for Windows 11, built as a replacement for Start11. It keeps Start11's Windows 10 style layout (icon rail, A to Z app list, columns of tile groups) and fixes what was wrong with it:

- **Opens instantly.** The menu window is created once and only shown and hidden afterwards. The log measures 5 to 30 ms from key press to first frame.
- **Strict A to Z app list** with letter headers and search while typing. It shows the applications from the Windows "All apps" source (shell:AppsFolder) and leaves out help files, websites, uninstallers, broken shortcuts and Windows management consoles. When a program's Start Menu folder holds several shortcuts (Git, Java, Python, Visual Studio and so on), the list shows that folder as one entry that opens with a click, like the Windows list does, so the list holds the installed programs rather than every helper they brought along. Search still finds every app, including those inside folders.
- **Tiles of uninstalled apps go away.** Right-click the empty area next to the groups and choose "Remove tiles of uninstalled apps". The menu also removes a tile by itself when its app disappears while the menu runs and three reads over at least ten minutes miss it. Apps that were already missing when the menu started (for example Store apps still registering after a Windows update) are left to the command. The menu keeps a dated copy of the layout before it removes anything, and "Restore removed tiles" in the same menu puts the last removed tiles back. Apps that vanish only briefly, as during a Store update, keep their tiles, and pinned files, folders, websites and anything on a network share or a removable drive are never removed.
- **Colorful tiles in a purple style.** Each tile takes the main color of its app's icon. Group names come in shades of violet, orchid and pink, a violet to magenta glow lies over the acrylic background, and the menu uses its own purple accent instead of the Windows accent color.
- **Pin from Nax Explorer.** Right-click an application or shortcut and choose "Pin to Nax-StartMenu", then its group. Explorer registers a per-user shortcut and the running menu saves the tile in its protected layout. Shortcut arguments, working directory and icons are retained. This command needs Nax Explorer 0.1.13 or newer.
- **Predictable drag and drop.** The pinned area has two columns of groups, and every group is an ordered list shown three tiles per row. While a tile is dragged, a placeholder shows exactly where it lands, and only the tiles after it in that group move one cell. Other groups never change. Groups can be dragged between and within columns, and dropping on the new-group zone creates a group.

## How it works

- Low-level keyboard and mouse hooks take over the Windows key, Ctrl+Esc and clicks on the taskbar Start button. The Start button position comes from UI Automation, and a click counts only while the taskbar is really on top at that spot, so a fullscreen game or video keeps its clicks. Nothing is injected into Explorer.
- Windows silently removes a low-level hook that misses its time limit. Both hooks are therefore renewed every five seconds, so each one recovers on its own, and renewal keeps the state of held keys. The Windows key state is checked against the real key state, so a release missed on the lock screen cannot leave it stuck, and if Windows does not accept the menu's replacement key events, the real Windows key release is passed on.
- The menu runs **elevated**, like Start11, because Windows does not call the hooks of a normal process while an elevated window has the focus. A scheduled task (`Nax-StartMenu`, at sign-in, highest privileges) starts it without a UAC prompt. Only installing needs administrator rights, once. The task is read and written through the Task Scheduler interface, never through a temporary file. The task runs `Nax-StartMenu-Launcher.exe`, a small program compiled to native code, which builds the menu's environment from an allow-list before it starts the menu: the Windows folders (`SystemRoot`, `windir`, `ProgramFiles`, `ProgramData` and the like), `ComSpec`, `PATHEXT` and `PATH` come from Windows itself, a few user values that do not decide which code is loaded (user name and the user's own folders) are kept, and everything else is dropped, including all .NET runtime settings. Otherwise any program running with normal rights could make the elevated menu load its code by setting a user environment variable.
- The menu is made for **one user per PC**. The sign-in task belongs to the account that installed or last updated the menu, and an installation by another account takes the task over.
- **Known limitation:** like Start11, the elevated menu reads the Windows app list and extracts icons from shortcuts and programs the user can change. Windows does not load per-user COM registrations into elevated processes, so this cannot be used to plant code directly, but a flaw in Windows' own shell parsing would run with administrator rights.
- Apps started from the menu run with **normal rights**, because the elevated menu hands every launch to Explorer. "Als Administrator ausführen" also goes through Explorer and shows the usual UAC prompt.
- WinUI's own drag and drop does not work in an elevated process, so the menu implements dragging with pointer capture. Dropping outside the pinned area cancels a drag.
- Turning off "Mit Windows starten" disables only the logon trigger. The task stays available for manual starts with administrator rights, and updates keep this choice. A manual start with `--show` waits for the elevated instance before opening the menu.

## Build and install

Building needs the installed .NET SDK (`global.json` rolls forward to the newest one), the Visual Studio Build Tools with the C++ workload for the native launcher (`winget install Microsoft.VisualStudio.BuildTools`), and Inno Setup 7 at `%LOCALAPPDATA%\Programs\Inno Setup 7\ISCC.exe` (`winget install JRSoftware.InnoSetup.7`). Running the app needs the .NET 11 desktop runtime or newer, because the app rolls forward to the newest installed major version.

```
pwsh -NoProfile -File scripts\build-installer.ps1
```

This publishes `artifacts\NaxStartMenu-v<version>-win-x64` and builds `artifacts\NaxStartMenu-v<version>-setup-win-x64.exe`. The installer always puts the app in `C:\Program Files\Nax-StartMenu` and refuses any other folder, also one given with `/DIR`, because normal processes must not be able to replace an exe that a task runs elevated. It registers the sign-in task for the account signed in to the session and starts the menu. When Setup cannot set up or start the task, it ends with exit code 9, and a cancelled or failed update starts the existing menu again. Uninstalling removes the program folder and the task. It asks whether to delete the saved layouts and logs in `%ProgramData%\NaxStartMenu` as well, and a silent uninstall keeps them. The `UserData` fallback folder inside the program folder is always removed with the program. Uninstalling deletes only folders that no normal user can change, and a folder another user created there in advance is left for its owner to delete.

The tests run with `dotnet run --project tests\NaxStartMenu.Core.Tests`. They cover layout placement, saving and recovering the layout file, the Start11 import, sorting, search, application filtering, the startup setting and the Windows key logic. With `-- --catalog` they print the visible and hidden entries on this PC and check icons without launching applications. With `-- --live` they also check the Explorer launch path. Debug builds accept `NAXSTART_TEST_DROP_HOOKS=keyboard`, `mouse` or `1` to remove one hook or both after four seconds, which tests the automatic renewal. Setting `NAXSTART_UI_TEST=1` makes a debug window visible to desktop automation tools.

Command line: `Nax-StartMenu.exe --show` toggles the menu, and `--exit` stops the running instance.

Keyboard search: Down focuses the selected result, Up from the first search result returns to the search box, and Ctrl+F focuses and selects the search query. Pasted queries can separate words with spaces, tabs or line breaks. On narrow screens the tile area can scroll horizontally to keep every group reachable.

Pinned tiles support Tab and arrow navigation, Enter or Space to launch, and Shift+F10 or the Menu key for their context menu. Failed icon loads can retry after thirty seconds on the next open or catalog refresh, without reloading successful icons.

For isolated UI checks, run a **Debug** build with `--ui-test`. It opens an unelevated window alongside the installed menu, uses a new `%TEMP%\NaxStartMenu-ui-<id>` data folder and installs no keyboard or mouse hooks. It stays visible on deactivation so desktop automation can inspect it. An optional `--ui-test-layout <path>` copies a fixture into that temporary folder without changing the source file. It does not signal or stop the installed instance. Close it through its own Exit context-menu command. These switches are unavailable in Release builds.

The Debug-only `--ui-test-size-check <result.json> --ui-test-layout <path>` checks the real window and scroll extents before and after moving a tile and a group. It runs off-screen without activation or input and exits after writing its results. The fixture should contain at least two groups and fit on the primary monitor.

The Debug-only `--ui-test-folder-check <result.json> --ui-test-layout <path>` expands and collapses the installed app-list folders and test folders with up to 256 entries in an off-screen window. It checks scroll anchoring, list contents, pinned-tile rendering and disabled row transitions, and records update/render timings without sending input or changing the installed instance.

## Data

The installed (elevated) menu keeps its data in `%ProgramData%\NaxStartMenu\<user SID>`. That folder belongs to Administrators, and the user may only read it, so no normal-rights program can redirect the elevated menu's writes. If that folder cannot be secured (for example because another user created it first and keeps it open), the menu uses `UserData\<user SID>` inside its program folder, where normal users cannot create anything. A copy started without administrator rights (for example a development build) uses `%LOCALAPPDATA%\NaxStartMenu`. The elevated menu takes an existing layout over from there once, reading it only through a verified file handle so that a link swapped in at that moment is refused. An existing layout is never replaced by that old one. If the old file is locked at that moment, the menu says where it is.

| What | File in the data folder |
|---|---|
| Layout (groups and tiles) | `layout.json` |
| Previous layout, kept at every save | `layout.json.bak` |
| Damaged layout files, kept for recovery | `layout.json.bad`, later ones with a date and a unique suffix |
| Copies made before an import, before removing a group or before removing tiles of uninstalled apps (the five newest and the very first of each kind) | `layout.before-import-*.json`, `layout.before-remove-*.json`, `layout.before-cleanup-*.json` |
| Log (start, open latency, layout saves, errors) | `log.txt`, with the older part in `log.txt.old` |

On first start the layout is imported from Start11 (`HKCU\Software\Stardock\Start8\Start8.ini`) when present. The group area's context menu can import it again.

Saving writes a temporary file, flushes it to the disk and then swaps it in, so a crash or power loss cannot leave a half-written layout. Loading keeps everything that is usable: a broken group or tile entry is dropped instead of the whole layout, and a file that cannot be used falls back to `layout.json.bak`. When the file exists but is locked by another program, the menu runs with a temporary layout, does not save over the file, and tries again each time it opens. If the protected folder cannot be created or is not owned by Administrators, the elevated menu moves it aside and takes the user's layout over from it only when that file belongs to the user or the administrators and nobody else may write it. In either case the menu shows a notice. If no protected folder can be used at all, it keeps the layout in memory only, writes nothing (also no log) and shows a notice in the menu. An elevated process never writes the log before its protected folder is set.

## License

This software is under the Nax Source-Available License 1.1. You may install and use the official release builds, privately and at work, and you may read the source code. Modifying the software, redistributing it and selling it need the written permission of the owner. See [LICENSE](LICENSE).

