# Helpers for testing the menu by hand-free input: dot-source this file in PowerShell 7.
# Injected input does not reach an elevated menu (UIPI), so drive a dev build or check state only.
Add-Type -AssemblyName System.Drawing
Add-Type @"
using System; using System.Runtime.InteropServices; using System.Text;
public static class NaxUi {
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, int x, int y, uint d, UIntPtr e);
  [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string c, string n);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern int GetSystemMetrics(int i);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  public struct RECT { public int L, T, R, B; }

  // Absolute injected mouse moves; WinUI ignores SetCursorPos-only movement when it detects drags.
  public static void MoveTo(int x, int y) { int w = GetSystemMetrics(0), h = GetSystemMetrics(1); mouse_event(0x8001, (int)((x * 65535L + w / 2) / (w - 1)), (int)((y * 65535L + h / 2) / (h - 1)), 0, UIntPtr.Zero); }
  public static void Key(byte vk) { keybd_event(vk, 0, 0, UIntPtr.Zero); System.Threading.Thread.Sleep(40); keybd_event(vk, 0, 2, UIntPtr.Zero); }
  public static string Foreground() { IntPtr h = GetForegroundWindow(); var t = new StringBuilder(256); var c = new StringBuilder(256); GetWindowText(h, t, 256); GetClassName(h, c, 256); return "'" + t + "' (" + c + ")"; }
}
"@

$script:NaxShotDir = Join-Path ([System.IO.Path]::GetTempPath()) "NaxStartMenu-ui"
[System.IO.Directory]::CreateDirectory($script:NaxShotDir) | Out-Null

function Menu-Handle { [NaxUi]::FindWindow("WinUIDesktopWin32WindowClass", "Nax-StartMenu") }
function Menu-Rect { $r = New-Object NaxUi+RECT; [void][NaxUi]::GetWindowRect((Menu-Handle), [ref]$r); $r }
function Menu-Visible { [NaxUi]::IsWindowVisible((Menu-Handle)) }
function Press-Win { [NaxUi]::Key(0x5B) }

# Coordinates relative to the menu window's top-left corner.
function Drag([int]$x1, [int]$y1, [int]$x2, [int]$y2, [int]$steps = 25) {
  $r = Menu-Rect
  [NaxUi]::MoveTo($r.L + $x1, $r.T + $y1); Start-Sleep -Milliseconds 120
  [NaxUi]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 150
  for ($i = 1; $i -le $steps; $i++) {
    [NaxUi]::MoveTo($r.L + $x1 + [int](($x2 - $x1) * $i / $steps), $r.T + $y1 + [int](($y2 - $y1) * $i / $steps)); Start-Sleep -Milliseconds 25
  }
  Start-Sleep -Milliseconds 300
  [NaxUi]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 600
}

# Saves a capture of the menu window and returns its path.
function Shot([string]$name) {
  $r = Menu-Rect
  $b = New-Object System.Drawing.Bitmap ($r.R - $r.L), ($r.B - $r.T)
  $g = [System.Drawing.Graphics]::FromImage($b); $g.CopyFromScreen($r.L, $r.T, 0, 0, $b.Size); $g.Dispose()
  $path = Join-Path $script:NaxShotDir "$name.png"; $b.Save($path); $b.Dispose(); $path
}
