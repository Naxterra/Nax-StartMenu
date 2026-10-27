# Changelog

## 0.1.2

- The sign-in task now starts the menu through `Nax-StartMenu-Launcher.exe`, a native program that removes the .NET runtime settings (profilers, startup hooks, `DOTNET_ROOT` and similar) and the user's PATH from the environment. Before, any program running with normal rights could make the elevated menu load its own code at the next sign-in by setting a user environment variable. Setup's helper steps run through the launcher as well, and the menu itself no longer supports startup hooks.
- Setup no longer offers a folder choice and refuses any folder outside Program Files, also one given with `/DIR`, and the task is only set up for a copy in a protected Program Files folder. Before, a copy in a folder that other users can change could have been replaced and then run with administrator rights.
- The task is only set up for the account signed in to the session. When an administrator's password is entered for a standard user, Setup says so instead of giving the task to the administrator.
- The Start Menu scan no longer follows folder links, so a link pointing back at the Start Menu or at a drive can no longer make the elevated menu loop or walk the whole disk, and the scan depth and size are limited.
- The "start with Windows" setting is read and changed on a background thread, so a busy Task Scheduler can no longer freeze the menu. A passing Task Scheduler error during an update no longer turns a disabled autostart back on.
- Importing from Start11 and removing a group are cancelled when no backup of the layout can be made.
- When the data folder was moved aside because other users could change it, the layout is taken over from there and the menu says so. The layout of builds before 0.1.1 is taken over only once, and a save that Windows interrupts halfway no longer loses the newest layout.
- Tiles are removed automatically only for apps that were seen installed and then disappeared while the menu ran. Apps that are missing from the start, such as Store apps still registering after a Windows update, are left to the right-click command. The right-click menu can restore the tiles of the last cleanup.
- Holding Ctrl+Esc no longer makes the menu flicker, and the Windows key and Ctrl+Esc are left alone while a Remote Desktop or virtual machine window is in front. A click at the Start button's place counts only while a visible taskbar that no full-screen window covers is there.
- The uninstaller removes the old `Run` entry of early builds, uses the launcher for its helper step, deletes read-only files in the data folders and treats generic write rights as write rights when it checks a folder. App ids in the layout are compared without case everywhere, the elevated menu starts `shutdown.exe` with its full path, and after an internal error the menu reloads the saved layout instead of saving a change that stopped halfway.
- A fresh installation on a PC without the scheduled task now works. Before, setting up the task crashed whenever no task existed yet, because Windows reported the missing task in a form the menu did not catch, so only updates of an existing installation succeeded. Starting the installed copy without the task no longer crashes for the same reason.
- When Setup cannot set up or start the task, it now also ends with exit code 9, so a silent installation no longer reports success.
- When the app cannot run during uninstallation, the uninstaller still removes the fallback data folder inside Program Files, so the program folder does not stay behind.
- Rows in the app list now report their names to screen readers and UI Automation.
- The app list now groups a program's helper shortcuts the way the Windows list does. When a program's Start Menu folder holds several apps (for example Git Bash, Git CMD and Git GUI), the list shows one "Git" folder that opens and closes with a click or Enter, and it closes again when the menu closes. A program alone in its folder stays a plain entry, and search still finds every app.
- Tiles now carry the main color of their app's icon as a soft gradient with a thin edge, and gray icons keep the neutral tile. The menu has its own purple style: group names in shades of violet, orchid and pink, lavender letter headers, purple and pink rail icons, a violet to magenta glow over the acrylic background, and a purple accent for selection marks, focus lines and drop markers instead of the Windows accent color. The search box is rounded.
- Pinned tiles now get their icons first after the app list loads.
- Tiles of uninstalled apps now disappear. Right-clicking the empty area next to the groups offers "Remove tiles of uninstalled apps" when there are any, and the menu also removes such a tile by itself once three reads of the Windows app list in a row, spread over at least ten minutes, have missed its app. Before removing, the menu keeps a dated copy of the layout (`layout.before-cleanup-*.json`, the five newest and the very first), and when that copy cannot be made it removes nothing. An app that disappears only briefly, as during a Store update, keeps its tile. A read in which more than half of the pinned apps are missing looks incomplete, removes nothing and resets the count. Only app ids and missing program files on a local fixed drive can count as uninstalled. Pinned files, folders, websites, Windows links and shell items, and anything on a network share or on a removable or disconnected drive are never removed this way, and network paths are recognized without contacting the server. The command offers nothing while the app list looks incomplete, judged from the app pins only and from four app pins upward, and pinned paths are checked on a background thread. An app list read that Windows ends with an error is now discarded instead of being taken as complete.
- Uninstalling now removes the data folders through the app, which deletes only folders that no normal user can change, instead of walking `%ProgramData%\NaxStartMenu` without that check. The `UserData` fallback folder in the program folder is always removed. When a folder has to stay because another user can change it, or the app cannot start, the uninstaller names the folders that remain.
- The elevated menu now uses `%ProgramData%\NaxStartMenu` again as soon as it can be secured and checks the program folder itself before using the fallback inside it. Between the two folders the newer layout wins, and a layout taken over from the fallback is removed there, so changes are neither dropped nor rolled back.
- The menu now shows why no protected data folder could be created, and it shows a notice when saving a change fails.
- Pressing Down in the search box now also reaches a folder at the top of the list, and switching between light and dark mode now updates the group and header colors and the neutral tiles.

## 0.1.1

- The keyboard and mouse hooks now recover independently through regular renewal, including after long Windows uptime.
- The app list now hides documentation, website shortcuts, uninstallers, missing desktop targets and administrative utilities while retaining applications and games.
- Control Panel, Windows Tools and the Run dialog stay in the app list.
- Disabling automatic startup now preserves the scheduled task used for manual elevation, and updates retain the startup preference.
- A manual `--show` launch now waits for the elevated instance to become ready and forwards the request.
- Releasing a group outside the pinned area now cancels the drag.
- Dragging an already pinned app from the app list now places it exactly where its placeholder appears.
- Damaged layout collections now recover without dropping intact groups, and each original damaged file receives its own backup.
- Pressing Escape while renaming a group now cancels the rename without also closing the menu.
- Setup now reports a failed task registration or a failed request to start the task instead of silently finishing with a broken startup configuration. Windows only confirms that the start was requested, not that the menu is running.
- Saving the layout now flushes it to the disk before swapping it in and keeps the previous version as `layout.json.bak`. A power loss right after a change can no longer leave an empty layout, and an unusable layout falls back to the previous version.
- A layout file that another program holds open no longer stops the menu from starting. The menu runs with a temporary layout, never saves over the locked file and loads the real one at the next open.
- A single broken entry in the layout no longer discards every group. Entries that are not text are dropped, and duplicate tiles within a group are removed.
- Importing from Start11 and removing a group now keep a dated copy of the previous layout (the last five of each).
- If starting the menu fails, the process now exits instead of keeping the single-instance lock without a window, hooks or events.
- The elevated menu now keeps its layout and log in `%ProgramData%\NaxStartMenu\<user SID>`, a folder owned by Administrators that the user can only read, instead of the user-writable `%LOCALAPPDATA%\NaxStartMenu`. A normal-rights program can therefore no longer redirect the elevated menu's file writes with a junction. The layout is moved there once, and a folder in that place that is not owned by Administrators is moved aside.
- If the folder in `%ProgramData%` cannot be secured, the elevated menu uses a protected `UserData` folder inside its program folder, and when no protected folder can be used at all, the menu shows a notice that changes are not saved. The menu also shows a notice while the layout file is locked.
- An elevated process, including the installer's helper modes, never writes its log before the protected folder is set, and the layout migration reads the old file only through a verified handle that refuses links.
- Uninstalling asks whether to delete the saved layouts and logs.
- A layout file with a repeated property name no longer stops the menu from starting, and a briefly locked `layout.json.bak` is no longer treated as missing and overwritten. While it stays locked, opening the menu no longer adds a new backup file each time.
- While the layout file is locked, opening the menu no longer waits for retries, and discarded temporary changes are written to the log.
- The scheduled task is now read and written through the Task Scheduler interface instead of `schtasks.exe` and a temporary XML file in the user's writable temp folder. This also fixes non-ASCII account names and keeps the menu from waiting for a separate process. The task restarts the menu up to three times if it crashes.
- "Als Administrator ausführen" and Ctrl+Shift launches now go through Explorer, so Windows shows its normal UAC prompt instead of the elevated menu passing on its rights silently.
- A click at the Start button's position no longer opens the menu while a fullscreen game or video covers the taskbar there.
- If Windows does not accept the replacement key events for a lone Windows key press, the real key release is now passed on, so the key cannot stay logically pressed.
- The menu no longer taps Alt to take the foreground, which could leave the previous app in its menu-bar mode.
- A refresh of the app list no longer rebuilds the groups while a group name is being edited.
- An unexpected error while locating the Start button no longer ends the whole menu.
- The menu runs on the newest installed .NET runtime when .NET 11 is gone, and uninstalling removes the scheduled task without starting the app.
- The test runner prints every test as file::name with its scenario and result.
