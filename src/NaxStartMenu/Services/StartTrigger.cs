using System.Diagnostics;
using System.Runtime.InteropServices;
using NaxStartMenu.Core.Input;
using static NaxStartMenu.Services.NativeMethods;

namespace NaxStartMenu.Services;

internal enum TriggerSource
{
    WinKey,
    CtrlEscape,
    StartButton,
    Command,
}

/// <param name="Source">What opened the menu.</param>
/// <param name="Point">Screen point of a Start button click, used to pick the monitor.</param>
/// <param name="Timestamp">Stopwatch timestamp taken inside the hook, for measuring open latency.</param>
internal readonly record struct TriggerEvent(TriggerSource Source, Point? Point, long Timestamp);

/// <summary>
/// Takes over the Windows key, Ctrl+Esc and clicks on the taskbar's Start button with low-level hooks on a dedicated
/// thread. Nothing is injected into Explorer.
/// </summary>
/// <remarks>
/// Windows opens its Start menu when the Win key goes up with no other key pressed in between. To stop that, the hook
/// swallows the physical Win-up and sends a harmless unassigned key (0xE8) followed by its own Win-up, so Windows sees
/// a Win chord. Win shortcuts such as Win+E keep working because Win-down and the other keys pass through untouched.
/// Low-level hooks are not called while an elevated window has the focus (UIPI); then Windows' own Start opens.
/// <para>
/// Windows silently removes a low-level hook when its callback times out. Both hooks are renewed every five seconds,
/// because activity from one hook cannot establish whether the other is still installed. Renewal preserves key state.
/// </para>
/// </remarks>
internal sealed class StartTrigger : IDisposable
{
    /// <summary>Marks input this app injects ("NAXS"), so the hook lets it pass untouched.</summary>
    internal static readonly UIntPtr Marker = 0x4E415853;

    private readonly HookProc _keyboardProc;
    private readonly HookProc _mouseProc;
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _started = new();
    private uint _threadId;
    private IntPtr _keyboardHook;
    private IntPtr _mouseHook;

    private const uint WmReinstallHooks = 0x8001;
    private readonly Timer _watchdog;
    private int _renewalPending;
    private int _disposed;

    private readonly WinKeyState _win = new();
    private bool _swallowLeftUp;
    private bool _swallowEscapeUp;

    // Screen rectangle of the open menu; written by the UI thread, read by the hook. A torn read only risks one
    // missed or extra dismissal check.
    private volatile bool _menuOpen;
    private Rect _menuRect;

    private readonly StartButtonLocator _startButtons = new();

    public StartTrigger()
    {
        _keyboardProc = KeyboardProc;
        _mouseProc = MouseProc;
        _thread = new Thread(Run) { IsBackground = true, Name = "Nax-StartMenu hooks", Priority = ThreadPriority.Highest };
        _thread.Start();
        // A hook thread that dies before it reports must not hang the start forever while it holds the single-instance
        // mutex; the error ends the start cleanly (App.OnLaunched shuts down and releases the mutex).
        if (!_started.Wait(TimeSpan.FromSeconds(15))) throw new InvalidOperationException("The keyboard and mouse hook thread did not start.");
        _watchdog = new Timer(_ => RequestHookRenewal(), null, 5000, 5000);
#if DEBUG
        // The test can remove either hook independently without affecting the other.
        string? drop = Environment.GetEnvironmentVariable("NAXSTART_TEST_DROP_HOOKS");
        if (drop is "1" or "keyboard" or "mouse")
            _ = Task.Delay(4000).ContinueWith(_ =>
            {
                if (Volatile.Read(ref _disposed) == 0)
                    PostThreadMessage(_threadId, WmDropHooksForTest, drop == "keyboard" ? 1 : drop == "mouse" ? 2 : 3, IntPtr.Zero);
            });
#endif
    }

#if DEBUG
    private const uint WmDropHooksForTest = 0x8002;
#endif

    /// <summary>Raised on the hook thread. Handlers must return quickly (post to the UI thread).</summary>
    public event Action<TriggerEvent>? Triggered;

    /// <summary>Raised on the hook thread when a mouse button goes down outside the open menu.</summary>
    public event Action<Point>? OutsideClick;

    public volatile bool Enabled = true;

    /// <summary>Tells the hook where the menu is (null = closed), so clicks elsewhere can close it.</summary>
    public void SetMenuBounds(Rect? bounds)
    {
        if (bounds is { } rect) _menuRect = rect;
        _menuOpen = bounds is not null;
    }

    public bool IsInstalled => _keyboardHook != IntPtr.Zero && _mouseHook != IntPtr.Zero;

    private void Run()
    {
        _threadId = GetCurrentThreadId();
        InstallHooks();
        _started.Set();

        // Renewal happens on the hook thread so a callback cannot observe partially replaced handles.
        while (GetMessage(out Msg message, IntPtr.Zero, 0, 0) > 0)
        {
            if (message.Message == WmReinstallHooks)
            {
                InstallHooks();
                Interlocked.Exchange(ref _renewalPending, 0);
            }
#if DEBUG
            else if (message.Message == WmDropHooksForTest)
            {
                if (((int)message.WParam & 1) != 0 && _keyboardHook != IntPtr.Zero)
                    UnhookWindowsHookEx(_keyboardHook);
                if (((int)message.WParam & 2) != 0 && _mouseHook != IntPtr.Zero)
                    UnhookWindowsHookEx(_mouseHook);
                LogLater($"Test: hooks dropped with mask {message.WParam}.");
            }
#endif
        }
        RemoveHooks();
    }

    private void InstallHooks()
    {
        IntPtr module = GetModuleHandle(null);
        IntPtr keyboard = SetWindowsHookEx(WhKeyboardLl, _keyboardProc, module, 0);
        if (keyboard != IntPtr.Zero)
        {
            if (_keyboardHook != IntPtr.Zero) UnhookWindowsHookEx(_keyboardHook);
            _keyboardHook = keyboard;
        }
        else LogLater($"Installing the keyboard hook failed with error {Marshal.GetLastWin32Error()}.");
        IntPtr mouse = SetWindowsHookEx(WhMouseLl, _mouseProc, module, 0);
        if (mouse != IntPtr.Zero)
        {
            if (_mouseHook != IntPtr.Zero) UnhookWindowsHookEx(_mouseHook);
            _mouseHook = mouse;
        }
        else LogLater($"Installing the mouse hook failed with error {Marshal.GetLastWin32Error()}.");
    }

    // The hook thread also runs the hook callbacks, so it never waits for the log file (another thread may hold its lock
    // or a scanner the file); the line is written by the thread pool.
    private static void LogLater(string text) => ThreadPool.QueueUserWorkItem(_ => Log.Write(text));

    private void RemoveHooks()
    {
        // Unhooking a hook that Windows already removed just fails; that is fine.
        if (_keyboardHook != IntPtr.Zero) UnhookWindowsHookEx(_keyboardHook);
        if (_mouseHook != IntPtr.Zero) UnhookWindowsHookEx(_mouseHook);
        _keyboardHook = _mouseHook = IntPtr.Zero;
    }

    /// <summary>Queues one renewal without inspecting input activity or a wrapping uptime counter.</summary>
    private void RequestHookRenewal()
    {
        if (Volatile.Read(ref _disposed) != 0 || Interlocked.Exchange(ref _renewalPending, 1) != 0) return;
        if (!PostThreadMessage(_threadId, WmReinstallHooks, IntPtr.Zero, IntPtr.Zero))
            Interlocked.Exchange(ref _renewalPending, 0);
    }

    // Remote Desktop and virtual machine windows send the Windows key to the other computer when they fill the screen
    // (their default); then the key is left alone. In a window it stays local, so the menu opens as usual. The process
    // name is looked up once per process id; this asks only the kernel and never waits for disk or another process.
    private static readonly HashSet<string> s_remoteClients = new(StringComparer.OrdinalIgnoreCase)
    {
        "mstsc.exe", "msrdc.exe", "msrdcw.exe", "vmconnect.exe", "vmware.exe", "vmware-vmx.exe", "VirtualBoxVM.exe", "Windows365.exe",
    };

    private uint _lastForegroundProcess;
    private bool _lastForegroundIsRemote;

    private bool RemoteClientInFront()
    {
        IntPtr window = GetForegroundWindow();
        if (window == IntPtr.Zero || GetWindowThreadProcessId(window, out uint processId) == 0) return false;
        if (processId == _lastForegroundProcess) return _lastForegroundIsRemote && ForegroundFillsItsMonitor();
        bool remote = false;
        IntPtr process = OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (process != IntPtr.Zero)
        {
            try
            {
                var path = new char[1024];
                int length = path.Length;
                if (QueryFullProcessImageNameW(process, 0, path, ref length)) remote = s_remoteClients.Contains(Path.GetFileName(new string(path, 0, length)));
            }
            finally
            {
                CloseHandle(process);
            }
        }
        _lastForegroundProcess = processId;
        _lastForegroundIsRemote = remote;
        return remote && ForegroundFillsItsMonitor();
    }

    private const uint ProcessQueryLimitedInformation = 0x1000;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inheritHandle, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageNameW(IntPtr process, int flags, [Out] char[] path, ref int length);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    private unsafe IntPtr KeyboardProc(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code < 0) return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        var data = (KbdLlHookStruct*)lParam;
        if (data->ExtraInfo == Marker) return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);

        int message = (int)wParam;
        bool down = message is WmKeyDown or WmSysKeyDown;
        bool up = message is WmKeyUp or WmSysKeyUp;
        int vk = (int)data->VkCode;

        if (vk is VkLWin or VkRWin)
        {
            if (down)
            {
                _win.OnWinDown(Environment.TickCount);
            }
            else if (up)
            {
                bool alone = _win.OnWinUp();
                // If Windows did not take the replacement events (desktop switch, UAC prompt), the real release must pass
                // on, or the Windows key would stay logically pressed and turn the next keys into shortcuts.
                if (alone && Enabled && !RemoteClientInFront() && SendMaskedWinUp((ushort)vk))
                {
                    Raise(TriggerSource.WinKey, null);
                    return 1;
                }
            }
            return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        }

        bool winHeld = down ? _win.OnOtherInput(IsWinPhysicallyDown()) : _win.IsHeld(IsWinPhysicallyDown());

        if (vk == VkEscape)
        {
            // Holding Ctrl+Esc repeats the key-down; those repeats are swallowed without toggling the menu again. A repeat is
            // recognized from the key's real state (in a low-level hook it still shows the state before this event), so a
            // missed release can never make later presses count as repeats, and Ctrl+Shift+Esc always passes.
            if (down && _swallowEscapeUp && IsPressed(VkEscape) && IsPressed(VkControl) && !IsPressed(VkShift)) return 1;
            if (down) _swallowEscapeUp = false; // a new press: an older swallowed release can no longer come
            if (down && Enabled && IsPressed(VkControl) && !IsPressed(VkMenu) && !IsPressed(VkShift) && !winHeld && !RemoteClientInFront())
            {
                _swallowEscapeUp = true;
                Raise(TriggerSource.CtrlEscape, null);
                return 1;
            }
            if (up && _swallowEscapeUp)
            {
                _swallowEscapeUp = false;
                return 1;
            }
        }
        return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    private unsafe IntPtr MouseProc(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code < 0) return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        int message = (int)wParam;
        switch (message)
        {
            case WmLButtonDown:
            {
                _swallowLeftUp = false; // a new press: an older swallowed release can no longer come
                bool winHeld = _win.OnOtherInput(IsWinPhysicallyDown());
                var data = (MsLlHookStruct*)lParam;
                bool onStart = IsOnStartButton(data->Pt);
                if (Enabled && !winHeld && onStart)
                {
                    _swallowLeftUp = true;
                    Raise(TriggerSource.StartButton, data->Pt);
                    return 1;
                }
                if (!onStart) CheckOutside(data->Pt);
                break;
            }
            case WmLButtonUp when _swallowLeftUp:
                _swallowLeftUp = false;
                return 1;
            case WmRButtonDown or WmMButtonDown or WmXButtonDown:
            {
                _win.OnOtherInput(IsWinPhysicallyDown());
                var data = (MsLlHookStruct*)lParam;
                if (!IsOnStartButton(data->Pt)) CheckOutside(data->Pt);
                break;
            }
        }
        return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    private static bool IsWinPhysicallyDown() => IsPressed(VkLWin) || IsPressed(VkRWin);

    private void CheckOutside(Point point)
    {
        if (!_menuOpen || _menuRect.Contains(point)) return;
        try
        {
            OutsideClick?.Invoke(point);
        }
        catch (Exception ex)
        {
            ThreadPool.QueueUserWorkItem(_ => Log.Write("Outside-click handler failed: " + ex));
        }
    }

    private void Raise(TriggerSource source, Point? point)
    {
        long timestamp = Stopwatch.GetTimestamp();
        try
        {
            Triggered?.Invoke(new TriggerEvent(source, point, timestamp));
        }
        catch (Exception ex)
        {
            ThreadPool.QueueUserWorkItem(_ => Log.Write("Trigger handler failed: " + ex));
        }
    }

    private static bool IsPressed(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    /// <summary>Sends the mask key and a replacement Win-up; false when Windows did not insert all three events.</summary>
    private static bool SendMaskedWinUp(ushort winVk)
    {
        Input[] inputs =
        [
            new() { Type = InputKeyboard, Keyboard = new KeybdInput { Vk = VkMask, ExtraInfo = Marker } },
            new() { Type = InputKeyboard, Keyboard = new KeybdInput { Vk = VkMask, Flags = KeyEventFKeyUp, ExtraInfo = Marker } },
            new() { Type = InputKeyboard, Keyboard = new KeybdInput { Vk = winVk, Flags = KeyEventFKeyUp, ExtraInfo = Marker } },
        ];
        uint sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());
        if (sent == inputs.Length) return true;
        int error = Marshal.GetLastWin32Error();
        // Only the mask key-down went in: its release is sent on its own, so the mask key never stays logically pressed.
        if (sent == 1) SendInput(1, [inputs[1]], Marshal.SizeOf<Input>());
        // Logging writes a file, which a hook callback must never wait for.
        ThreadPool.QueueUserWorkItem(_ => Log.Write($"SendInput for the Win mask inserted {sent} of {inputs.Length} events (error {error}); the real release was passed on."));
        return false;
    }

    /// <summary>On a taskbar Start button, and never inside the open menu (which may overlap the taskbar area).</summary>
    private bool IsOnStartButton(Point point)
    {
        if (_menuOpen && _menuRect.Contains(point)) return false;
        return _startButtons.Contains(point) && IsOnVisibleTaskbar(point);
    }

    /// <summary>
    /// The Start button rectangle comes from a lookup up to half a second old. In that time an auto-hide taskbar can slide
    /// away, so the click must also land on a visible taskbar right now. Whether a full-screen app covers it comes from
    /// Windows' own report, refreshed with the rectangles every half second; in the first half second after an app goes
    /// full screen, a click on the Start button's place can still open the menu. Only window-manager reads and that
    /// cached report are used here (no messages are sent, the shell is not asked), so the hook never waits.
    /// </summary>
    private bool IsOnVisibleTaskbar(Point point)
    {
        // The primary taskbar and each secondary one are looked up on their own, independent of their order on screen
        // (a clicked secondary taskbar moves above the primary one).
        if (IsOnTaskbar(FindWindow("Shell_TrayWnd", null), point)) return true;
        for (IntPtr taskbar = FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Shell_SecondaryTrayWnd", null); taskbar != IntPtr.Zero;
             taskbar = FindWindowEx(IntPtr.Zero, taskbar, "Shell_SecondaryTrayWnd", null))
        {
            if (IsOnTaskbar(taskbar, point)) return true;
        }
        return false;
    }

    // A window only covers the taskbar as a full-screen app when Windows also reports one running: a normal window sized
    // to the whole screen (with an auto-hidden taskbar, its invisible borders reach past every edge) leaves Start usable.
    private bool IsOnTaskbar(IntPtr taskbar, Point point) =>
        taskbar != IntPtr.Zero && IsWindowVisible(taskbar) && GetWindowRect(taskbar, out Rect rect) && rect.Contains(point)
        && !(_startButtons.FullScreenAppRunning && ForegroundFillsMonitorOf(taskbar));

    /// <summary>
    /// True when the foreground window fills the whole monitor of <paramref name="reference"/> as a full-screen window does
    /// (a game, a video, a full-screen remote desktop). A maximized window does not count: its invisible borders reach past
    /// the monitor edges as well, but it leaves the taskbar usable.
    /// </summary>
    private static bool ForegroundFillsMonitorOf(IntPtr reference)
    {
        IntPtr foreground = GetForegroundWindow();
        if (foreground == IntPtr.Zero || foreground == reference) return false;
        IntPtr monitorHandle = MonitorFromWindow(reference, MonitorDefaultToNearest);
        return MonitorFromWindow(foreground, MonitorDefaultToNearest) == monitorHandle && FillsMonitor(foreground, monitorHandle, countMaximized: false);
    }

    /// <summary>
    /// True when the foreground window covers the whole monitor it is on without a title bar, maximized style or not.
    /// Used for Remote Desktop and virtual machine windows, whose full-screen window may carry the maximized style. A
    /// merely maximized window of theirs keeps its title bar, so it does not count, also when an auto-hidden taskbar lets
    /// its invisible borders reach past every edge of the monitor.
    /// </summary>
    private static bool ForegroundFillsItsMonitor()
    {
        IntPtr foreground = GetForegroundWindow();
        return foreground != IntPtr.Zero && FillsMonitor(foreground, MonitorFromWindow(foreground, MonitorDefaultToNearest), countMaximized: true);
    }

    private static bool FillsMonitor(IntPtr foreground, IntPtr monitorHandle, bool countMaximized)
    {
        if ((!countMaximized && IsZoomed(foreground)) || !GetWindowRect(foreground, out Rect window)) return false;
        // For Remote Desktop and VM windows (countMaximized) full screen also means no title bar, which a maximized one
        // keeps. For Start button clicks it is not required: some full-screen apps keep the title bar style, and a click
        // there must still go to them.
        if (countMaximized && ((long)GetWindowLongPtr(foreground, GwlStyle) & WsCaption) == WsCaption) return false;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitorHandle, ref info)) return false;
        Rect monitor = info.Monitor;
        var className = new System.Text.StringBuilder(64);
        GetClassName(foreground, className, className.Capacity);
        // The desktop window covers the monitor as well, but is not over the taskbar.
        if (className.ToString() is "Progman" or "WorkerW") return false;
        return window.Left <= monitor.Left && window.Top <= monitor.Top && window.Right >= monitor.Right && window.Bottom >= monitor.Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool IsZoomed(IntPtr window);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _watchdog.Dispose();
        if (_threadId != 0) PostThreadMessage(_threadId, WmQuit, IntPtr.Zero, IntPtr.Zero);
        _thread.Join(2000);
        _started.Dispose();
        _startButtons.Dispose();
    }
}
