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
/// Windows silently removes a low-level hook whose callback misses the system timeout once (for example while the
/// process is paused by a garbage collection on a busy machine); nothing reports it. A watchdog therefore compares the
/// time of the last user input (GetLastInputInfo) with the last hook call and reinstalls the hooks when input has
/// been passing them by.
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

    private const uint WmReinstallHooks = 0x8001; // WM_APP + 1
    private const int MissedInputMs = 1500;
    private readonly Timer _watchdog;
    private int _lastHookTick = Environment.TickCount;
    private int _lastReinstallTick;
    private int _reinstallsWithoutCall;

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
        _started.Wait();
        _watchdog = new Timer(_ => CheckHooks(), null, 2000, 1000);
#if DEBUG
        // NAXSTART_TEST_DROP_HOOKS=1: drop the hooks after 4 s to test that the watchdog brings them back.
        if (Environment.GetEnvironmentVariable("NAXSTART_TEST_DROP_HOOKS") == "1")
            _ = Task.Delay(4000).ContinueWith(_ => PostThreadMessage(_threadId, WmDropHooksForTest, IntPtr.Zero, IntPtr.Zero));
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

        // Low-level hooks only need the loop to run; the only message is the watchdog's reinstall request.
        while (GetMessage(out Msg message, IntPtr.Zero, 0, 0) > 0)
        {
            if (message.Message == WmReinstallHooks)
            {
                RemoveHooks();
                InstallHooks();
            }
#if DEBUG
            else if (message.Message == WmDropHooksForTest)
            {
                RemoveHooks(); // what Windows does to a hook that timed out
                Log.Write("Test: hooks dropped");
            }
#endif
        }
        RemoveHooks();
    }

    private void InstallHooks()
    {
        IntPtr module = GetModuleHandle(null);
        _keyboardHook = SetWindowsHookEx(WhKeyboardLl, _keyboardProc, module, 0);
        _mouseHook = SetWindowsHookEx(WhMouseLl, _mouseProc, module, 0);
        _win.Reset();
        _swallowLeftUp = _swallowEscapeUp = false;
        if (!IsInstalled) Log.Write($"Hook install failed: keyboard={_keyboardHook}, mouse={_mouseHook}, error={Marshal.GetLastWin32Error()}");
    }

    private void RemoveHooks()
    {
        // Unhooking a hook that Windows already removed just fails; that is fine.
        if (_keyboardHook != IntPtr.Zero) UnhookWindowsHookEx(_keyboardHook);
        if (_mouseHook != IntPtr.Zero) UnhookWindowsHookEx(_mouseHook);
        _keyboardHook = _mouseHook = IntPtr.Zero;
    }

    /// <summary>Runs every second on a pool thread: has user input arrived that the hooks never saw?</summary>
    private void CheckHooks()
    {
        var info = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
        if (!GetLastInputInfo(ref info)) return;
        int now = Environment.TickCount;
        int lastInput = (int)info.Time;
        int lastHook = Volatile.Read(ref _lastHookTick);
        if (lastInput - lastHook < MissedInputMs || now - lastInput > 10_000) return;

        // Back off when reinstalling does not help (e.g. input on the secure desktop, which no hook sees).
        int wait = Math.Min(2000 << Math.Min(_reinstallsWithoutCall, 5), 60_000);
        if (now - _lastReinstallTick < wait) return;
        _lastReinstallTick = now;
        _reinstallsWithoutCall++;
        Log.Write($"Hooks missed input for {lastInput - lastHook} ms; reinstalling (attempt {_reinstallsWithoutCall})");
        PostThreadMessage(_threadId, WmReinstallHooks, IntPtr.Zero, IntPtr.Zero);
    }

    private void NoteHookCall()
    {
        Volatile.Write(ref _lastHookTick, Environment.TickCount);
        _reinstallsWithoutCall = 0;
    }

    private unsafe IntPtr KeyboardProc(int code, IntPtr wParam, IntPtr lParam)
    {
        NoteHookCall();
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
                if (alone && Enabled)
                {
                    SendMaskedWinUp((ushort)vk);
                    Raise(TriggerSource.WinKey, null);
                    return 1;
                }
            }
            return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        }

        bool winHeld = down ? _win.OnOtherInput(IsWinPhysicallyDown()) : _win.IsHeld(IsWinPhysicallyDown());

        if (vk == VkEscape)
        {
            if (down) _swallowEscapeUp = false; // a new press: an older swallowed release can no longer come
            if (down && Enabled && IsPressed(VkControl) && !IsPressed(VkMenu) && !IsPressed(VkShift) && !winHeld)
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
        NoteHookCall();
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
            Log.Write("Outside-click handler failed: " + ex);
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
            Log.Write("Trigger handler failed: " + ex);
        }
    }

    private static bool IsPressed(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    private static void SendMaskedWinUp(ushort winVk)
    {
        Input[] inputs =
        [
            new() { Type = InputKeyboard, Keyboard = new KeybdInput { Vk = VkMask, ExtraInfo = Marker } },
            new() { Type = InputKeyboard, Keyboard = new KeybdInput { Vk = VkMask, Flags = KeyEventFKeyUp, ExtraInfo = Marker } },
            new() { Type = InputKeyboard, Keyboard = new KeybdInput { Vk = winVk, Flags = KeyEventFKeyUp, ExtraInfo = Marker } },
        ];
        if (SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>()) != inputs.Length)
            Log.Write("SendInput for the Win mask failed: " + Marshal.GetLastWin32Error());
    }

    /// <summary>On a taskbar Start button, and never inside the open menu (which may overlap the taskbar area).</summary>
    private bool IsOnStartButton(Point point)
    {
        if (_menuOpen && _menuRect.Contains(point)) return false;
        return _startButtons.Contains(point);
    }

    public void Dispose()
    {
        if (_threadId != 0) PostThreadMessage(_threadId, WmQuit, IntPtr.Zero, IntPtr.Zero);
        _thread.Join(2000);
        _started.Dispose();
        _startButtons.Dispose();
        _watchdog.Dispose();
    }
}
