# Nax-StartMenu

A fast Start menu for Windows 11, built as a replacement for Start11. It keeps Start11's Windows 10 style layout (icon rail, A to Z app list, columns of tile groups) and fixes what was wrong with it:

- **Opens instantly.** The menu window is created once and only shown and hidden afterwards; the log measures 5 to 30 ms from key press to first frame.
- **Strict A to Z app list** with letter headers, built from the same source as the Windows "All apps" list (shell:AppsFolder), plus search while typing.
- **Predictable drag and drop.** Groups are ordered lists in a fixed three-column grid. While a tile is dragged, a placeholder shows exactly where it lands, and only the tiles after it in that group move one cell; other groups never change. Groups can be dragged between and within columns, and dropping on "Hier ablegen" creates a new group.

## How it works

- Low-level keyboard and mouse hooks take over the Windows key, Ctrl+Esc and clicks on the taskbar Start button. The Start button position comes from UI Automation. Nothing is injected into Explorer. If Windows silently removes the hooks, a watchdog reinstalls them, and the Windows key state is checked against the real key state, so a release the hooks never saw (for example on the lock screen) cannot leave it stuck.
- The menu runs **elevated**, like Start11, because Windows does not call the hooks of a normal process while an elevated window has the focus. A scheduled task (`Nax-StartMenu`, at sign-in, highest privileges) starts it without a UAC prompt. Only installing needs administrator rights, once.
- Apps started from the menu run with **normal rights**: the elevated menu hands each launch to Explorer. "Als Administrator ausführen" still starts an app elevated.
- WinUI's own drag and drop does not work in an elevated process, so the menu implements dragging with pointer capture.

## Build and install

Building needs the installed .NET SDK (`global.json` rolls forward to the newest one) and Inno Setup 7 at `%LOCALAPPDATA%\Programs\Inno Setup 7\ISCC.exe` (`winget install JRSoftware.InnoSetup.7`).

```
pwsh -NoProfile -File scripts\build-installer.ps1
```

This publishes `artifacts\NaxStartMenu-v<version>-win-x64` and builds `artifacts\NaxStartMenu-v<version>-setup-win-x64.exe`. The installer puts the app in `C:\Program Files\Nax-StartMenu` (normal processes must not be able to replace an exe that a task runs elevated), registers the sign-in task and starts the menu.

The tests run with `dotnet run --project tests\NaxStartMenu.Core.Tests` and cover the layout logic, the Start11 import, sorting, search and the Windows key logic. With `-- --live` they also check this PC's app list, the Start11 ids, icons and the Explorer launch path. `tools\ui-harness.ps1` has helpers for driving an unelevated dev build with injected input.

Command line: `Nax-StartMenu.exe --show` toggles the menu, `--exit` stops the running instance.

## Data

| What | Where |
|---|---|
| Layout (groups and tiles) | `%LOCALAPPDATA%\NaxStartMenu\layout.json` |
| Log (start, open latency, layout saves, errors) | `%LOCALAPPDATA%\NaxStartMenu\log.txt` |

On first start the layout is imported from Start11 (`HKCU\Software\Stardock\Start8\Start8.ini`) when present. The group area's context menu can import it again.

## License

MIT, see [LICENSE](LICENSE).
