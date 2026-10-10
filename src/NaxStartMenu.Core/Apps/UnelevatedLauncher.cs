using System.Runtime.InteropServices;

namespace NaxStartMenu.Core.Apps;

/// <summary>
/// Starts programs from an elevated process with normal rights, by asking the desktop's Explorer (which runs
/// unelevated) to do the ShellExecute. This is the documented way through IShellDispatch2 of the desktop folder view.
/// Call from an STA thread.
/// </summary>
internal static class UnelevatedLauncher
{
    private const int CsidlDesktop = 0;
    private const int SwcDesktop = 8;
    private const int SwfoNeedDispatch = 1;
    private const uint SvgioBackground = 0;
    private static readonly Guid s_clsidShellWindows = new("9BA05972-F6A8-11CF-A442-00A0C90A8F39");
    private static readonly Guid s_sidTopLevelBrowser = new("4C96BE40-915C-11CF-99D3-00AA004AE837");
    private static readonly Guid s_iidShellBrowser = typeof(IShellBrowser).GUID;
    private static readonly Guid s_iidDispatch = new("00020400-0000-0000-C000-000000000046");

    public static void ShellExecute(string file, string? arguments = null, string? verb = null)
    {
        object? shellWindows = null, desktop = null, browser = null, view = null, folderView = null;
        try
        {
            shellWindows = Activator.CreateInstance(Type.GetTypeFromCLSID(s_clsidShellWindows, throwOnError: true)!)!;
            object location = CsidlDesktop;
            object root = null!;
            Marshal.ThrowExceptionForHR(((IShellWindows)shellWindows).FindWindowSW(ref location, ref root, SwcDesktop, out _, SwfoNeedDispatch, out desktop));
            if (desktop is null) throw new InvalidOperationException("Explorer's desktop window was not found.");

            Marshal.ThrowExceptionForHR(((IServiceProvider)desktop).QueryService(s_sidTopLevelBrowser, s_iidShellBrowser, out IntPtr browserPointer));
            browser = Marshal.GetObjectForIUnknown(browserPointer);
            Marshal.Release(browserPointer);
            Marshal.ThrowExceptionForHR(((IShellBrowser)browser).QueryActiveShellView(out IShellView shellView));
            view = shellView;
            Marshal.ThrowExceptionForHR(shellView.GetItemObject(SvgioBackground, s_iidDispatch, out IntPtr folderViewPointer));
            folderView = Marshal.GetObjectForIUnknown(folderViewPointer);
            Marshal.Release(folderViewPointer);

            dynamic application = ((dynamic)folderView).Application;
            try
            {
                application.ShellExecute(file, arguments ?? "", "", verb ?? "", 1);
            }
            finally
            {
                Marshal.ReleaseComObject(application);
            }
        }
        finally
        {
            foreach (object? com in new[] { folderView, view, browser, desktop, shellWindows })
            {
                if (com is not null && Marshal.IsComObject(com)) Marshal.ReleaseComObject(com);
            }
        }
    }

    [ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IShellWindows
    {
        void GetCount();
        void Item();
        void NewEnum();
        void Register();
        void RegisterPending();
        void Revoke();
        void OnNavigate();
        void OnActivated();
        [PreserveSig]
        int FindWindowSW(ref object location, ref object locationRoot, int windowClass, out int window, int options, [MarshalAs(UnmanagedType.IDispatch)] out object? dispatch);
    }

    [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IServiceProvider
    {
        [PreserveSig]
        int QueryService(in Guid service, in Guid interfaceId, out IntPtr result);
    }

    [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellBrowser
    {
        void GetWindow();
        void ContextSensitiveHelp();
        void InsertMenusSB();
        void SetMenuSB();
        void RemoveMenusSB();
        void SetStatusTextSB();
        void EnableModelessSB();
        void TranslateAcceleratorSB();
        void BrowseObject();
        void GetViewStateStream();
        void GetControlWindow();
        void SendControlMsg();
        [PreserveSig]
        int QueryActiveShellView(out IShellView view);
    }

    [ComImport, Guid("000214E3-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellView
    {
        void GetWindow();
        void ContextSensitiveHelp();
        void TranslateAccelerator();
        void EnableModeless();
        void UIActivate();
        void Refresh();
        void CreateViewWindow();
        void DestroyViewWindow();
        void GetCurrentInfo();
        void AddPropertySheetPages();
        void SaveViewState();
        void SelectItem();
        [PreserveSig]
        int GetItemObject(uint item, in Guid interfaceId, out IntPtr result);
    }
}
