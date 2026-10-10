using System.Diagnostics;
using System.Runtime.InteropServices;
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

    private bool _winDown;
    private bool _winChord;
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
    }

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
        IntPtr module = GetModuleHandle(null);
        _keyboardHook = SetWindowsHookEx(WhKeyboardLl, _keyboardProc, module, 0);
        _mouseHook = SetWindowsHookEx(WhMouseLl, _mouseProc, module, 0);
        if (!IsInstalled) Log.Write($"Hook install failed: keyboard={_keyboardHook}, mouse={_mouseHook}, error={Marshal.GetLastWin32Error()}");
        _started.Set();

        while (GetMessage(out Msg message, IntPtr.Zero, 0, 0) > 0)
        {
            // Low-level hooks only need the loop to run; there are no windows on this thread.
        }

        if (_keyboardHook != IntPtr.Zero) UnhookWindowsHookEx(_keyboardHook);
        if (_mouseHook != IntPtr.Zero) UnhookWindowsHookEx(_mouseHook);
        _keyboardHook = _mouseHook = IntPtr.Zero;
    }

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
                if (!_winDown)
                {
                    _winDown = true;
                    _winChord = false;
                }
            }
            else if (up)
            {
                bool alone = _winDown && !_winChord;
                _winDown = false;
                if (alone && Enabled)
                {
                    SendMaskedWinUp((ushort)vk);
                    Raise(TriggerSource.WinKey, null);
                    return 1;
                }
            }
            return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        }

        if (down && _winDown) _winChord = true;

        if (vk == VkEscape)
        {
            if (down && Enabled && IsPressed(VkControl) && !IsPressed(VkMenu) && !IsPressed(VkShift) && !_winDown)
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
                if (_winDown) _winChord = true;
                var data = (MsLlHookStruct*)lParam;
                bool onStart = IsOnStartButton(data->Pt);
                if (Enabled && !_winDown && onStart)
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
                if (_winDown) _winChord = true;
                var data = (MsLlHookStruct*)lParam;
                if (!IsOnStartButton(data->Pt)) CheckOutside(data->Pt);
                break;
            }
        }
        return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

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
    }
}
