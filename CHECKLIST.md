# Must never happen

This list names what Nax-StartMenu must never do. Every release report marks each item as verified by a named test or as not verified.

1. The menu never loses or silently overwrites the user's layout. A damaged layout file is backed up under its own name before it is repaired or replaced, and a layout that cannot be read is never saved over. The only automatic layout change is removing the tiles of uninstalled apps, and a dated copy of the layout is kept first.
2. A crash or power loss never leaves `layout.json` half-written or empty.
3. A locked or unreadable data file never stops the menu from starting, and a failed start never leaves a process behind that blocks later starts.
4. An app started from the menu never runs with administrator rights unless the user chose that, and then Windows always shows its UAC prompt.
5. The elevated process never runs, reads back or writes anything that a normal-rights program can swap first, such as an executable outside Program Files, a temporary file or a link in its data folder.
6. Uninstalling never leaves the scheduled task, the old Run key value or the program folder behind, even when the app itself can no longer start.
7. An update never resets the user's "Mit Windows starten" choice and never leaves the user without a running menu.
8. The hooks never swallow a key or click that was not meant for the menu, such as Windows key shortcuts, clicks on other windows, clicks inside the open menu or clicks on a fullscreen app covering the taskbar.
9. The menu never leaves the Windows key or any other key or mouse button logically pressed, also not after a release it did not see or a failed SendInput.
10. A hook callback never waits for disk, network or another thread, and the user interface thread never waits for another process, so the menu can never slow down or freeze the system's keyboard and mouse input.
11. The menu never keeps running with hooks that Windows removed for longer than the renewal interval.
12. The menu never injects input into other programs, except the documented unassigned mask key with the replacement Windows key release that follows it, and the empty input that lets it take the foreground.
13. The menu never sends data about the user's apps or layout off the PC.
