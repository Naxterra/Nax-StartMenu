using System.Runtime.InteropServices;
using static NaxStartMenu.Services.NativeMethods;

namespace NaxStartMenu.Services;

/// <summary>
/// Knows where the taskbar Start buttons are, via UI Automation (AutomationId "StartButton"). A background thread keeps
/// the rectangles current, so the mouse hook only compares numbers and never waits for Explorer.
/// </summary>
/// <remarks>
/// The taskbar's hidden "Start" child window is not reliable on Windows 11: it can be missing or sit somewhere else, and
/// then clicks inside the menu were taken for Start button clicks and swallowed.
/// </remarks>
internal sealed class StartButtonLocator : IDisposable
{
    private const int UiaAutomationIdPropertyId = 30011;
    private const int UiaBoundingRectanglePropertyId = 30001;
    private const int TreeScopeDescendants = 4;
    private static readonly TimeSpan s_interval = TimeSpan.FromMilliseconds(500);
    private const uint GaRoot = 2;

    private readonly Thread _thread;
    private readonly ManualResetEventSlim _stop = new();
    private volatile Rect[] _buttons = [];
    private bool _loggedFailure;

    public StartButtonLocator()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "Nax-StartMenu start button" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    public bool Contains(Point point)
    {
        foreach (Rect rect in _buttons)
        {
            if (rect.Contains(point)) return true;
        }
        return false;
    }

    private void Run()
    {
        IUIAutomation? automation = null;
        object? condition = null;
        var cached = new Dictionary<IntPtr, IUIAutomationElement>();
        do
        {
            try
            {
                automation ??= (IUIAutomation)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("ff48dba4-60ef-4201-aa87-54103eef594e"), throwOnError: true)!)!;
                if (condition is null)
                    Marshal.ThrowExceptionForHR(automation.CreatePropertyCondition(UiaAutomationIdPropertyId, "StartButton", out condition));

                var found = new List<Rect>();
                foreach (IntPtr taskbar in Taskbars())
                {
                    if (!cached.TryGetValue(taskbar, out IUIAutomationElement? button) || !TryGetRect(button, out Rect rect))
                    {
                        cached.Remove(taskbar);
                        button = Find(automation, condition!, taskbar);
                        if (button is null || !TryGetRect(button, out rect)) continue;
                        cached[taskbar] = button;
                    }
                    // Only while the taskbar is really on top at the button: a fullscreen game or video covering it keeps
                    // its clicks there.
                    if (rect.Width > 0 && rect.Height > 0 && IsTaskbarOnTop(taskbar, rect)) found.Add(rect);
                }
                foreach (IntPtr gone in cached.Keys.Where(window => !IsWindow(window)).ToList()) cached.Remove(gone);
                _buttons = [.. found];
                FullScreenAppRunning = IsFullScreenAppRunning();
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException)
            {
                // Explorer restarting; try again next round.
                cached.Clear();
                _buttons = [];
            }
            catch (Exception ex)
            {
                // Anything else must not end the whole menu from this background thread; stop matching clicks and retry.
                cached.Clear();
                _buttons = [];
                if (!_loggedFailure)
                {
                    _loggedFailure = true;
                    Log.Write("Locating the Start button failed: " + ex);
                }
            }
        }
        while (!_stop.Wait(s_interval));
    }

    /// <summary>
    /// Whether Windows itself considers a full-screen app running (a game, a video, a presentation), refreshed with the
    /// button rectangles. The mouse hook reads it instead of asking, because the call may wait for the shell.
    /// </summary>
    public bool FullScreenAppRunning { get => _fullScreen; private set => _fullScreen = value; }

    private volatile bool _fullScreen;

    private static bool IsFullScreenAppRunning() =>
        SHQueryUserNotificationState(out int state) == 0 && state is QunsBusy or QunsRunningD3DFullScreen or QunsPresentationMode;

    private const int QunsBusy = 2;
    private const int QunsRunningD3DFullScreen = 3;
    private const int QunsPresentationMode = 4;

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int state);

    /// <summary>Whether the window at the button's center belongs to this taskbar (not a window covering it).</summary>
    private static bool IsTaskbarOnTop(IntPtr taskbar, Rect button)
    {
        var center = new Point { X = button.Left + button.Width / 2, Y = button.Top + button.Height / 2 };
        IntPtr hit = WindowFromPoint(center);
        return hit != IntPtr.Zero && GetAncestor(hit, GaRoot) == taskbar;
    }

    private static IEnumerable<IntPtr> Taskbars()
    {
        IntPtr primary = FindWindow("Shell_TrayWnd", null);
        if (primary != IntPtr.Zero) yield return primary;
        IntPtr secondary = IntPtr.Zero;
        while ((secondary = FindWindowEx(IntPtr.Zero, secondary, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero) yield return secondary;
    }

    private static IUIAutomationElement? Find(IUIAutomation automation, object condition, IntPtr taskbar)
    {
        if (automation.ElementFromHandle(taskbar, out IUIAutomationElement? root) != 0 || root is null) return null;
        return root.FindFirst(TreeScopeDescendants, condition, out IUIAutomationElement? button) == 0 ? button : null;
    }

    private static bool TryGetRect(IUIAutomationElement element, out Rect rect)
    {
        rect = default;
        try
        {
            if (element.GetCurrentPropertyValue(UiaBoundingRectanglePropertyId, out object? value) != 0 || value is not double[] { Length: 4 } box) return false;
            rect = new Rect { Left = (int)box[0], Top = (int)box[1], Right = (int)(box[0] + box[2]), Bottom = (int)(box[1] + box[3]) };
            return rect.Width > 0;
        }
        catch (COMException)
        {
            return false;
        }
    }

    public void Dispose()
    {
        _stop.Set();
    }

    // Only the members used here are declared; the others keep their vtable slots as placeholders.
    [ComImport, Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomation
    {
        void CompareElements();
        void CompareRuntimeIds();
        void GetRootElement();
        [PreserveSig] int ElementFromHandle(IntPtr window, out IUIAutomationElement? element);
        void ElementFromPoint();
        void GetFocusedElement();
        void GetRootElementBuildCache();
        void ElementFromHandleBuildCache();
        void ElementFromPointBuildCache();
        void GetFocusedElementBuildCache();
        void CreateTreeWalker();
        void GetControlViewWalker();
        void GetContentViewWalker();
        void GetRawViewWalker();
        void GetRawViewCondition();
        void GetControlViewCondition();
        void GetContentViewCondition();
        void CreateCacheRequest();
        void CreateTrueCondition();
        void CreateFalseCondition();
        [PreserveSig] int CreatePropertyCondition(int propertyId, [MarshalAs(UnmanagedType.Struct)] object value, [MarshalAs(UnmanagedType.IUnknown)] out object condition);
    }

    [ComImport, Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationElement
    {
        void SetFocus();
        void GetRuntimeId();
        [PreserveSig] int FindFirst(int scope, [MarshalAs(UnmanagedType.IUnknown)] object condition, out IUIAutomationElement? found);
        void FindAll();
        void FindFirstBuildCache();
        void FindAllBuildCache();
        void BuildUpdatedCache();
        [PreserveSig] int GetCurrentPropertyValue(int propertyId, [MarshalAs(UnmanagedType.Struct)] out object? value);
    }
}
