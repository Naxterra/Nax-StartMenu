using System.Runtime.InteropServices;

namespace NaxStartMenu.Core.Native;

[ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellItem
{
    [PreserveSig] int BindToHandler(IntPtr bindContext, in Guid handler, in Guid interfaceId, out IntPtr result);
    [PreserveSig] int GetParent(out IShellItem parent);
    [PreserveSig] int GetDisplayName(uint form, out IntPtr name);
    [PreserveSig] int GetAttributes(uint mask, out uint attributes);
    [PreserveSig] int Compare(IShellItem other, uint hint, out int order);
}

[StructLayout(LayoutKind.Sequential)]
internal readonly struct PropertyKey(Guid format, uint id)
{
    public readonly Guid Format = format;
    public readonly uint Id = id;
}

[ComImport, Guid("7e9fb0d3-919f-4307-ab2e-9b1860310c93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellItem2
{
    void BindToHandler();
    void GetParent();
    void GetDisplayName();
    void GetAttributes();
    void Compare();
    void GetPropertyStore();
    void GetPropertyStoreWithCreateObject();
    void GetPropertyStoreForKeys();
    void GetPropertyDescriptionList();
    void Update();
    void GetProperty();
    void GetCLSID();
    void GetFileTime();
    void GetInt32();
    [PreserveSig] int GetString(in PropertyKey key, out IntPtr value);
}

[ComImport, Guid("70629033-e363-4a28-a567-0db78006e6d7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IEnumShellItems
{
    [PreserveSig] int Next(uint count, [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] IShellItem[] items, out uint fetched);
    [PreserveSig] int Skip(uint count);
    [PreserveSig] int Reset();
    [PreserveSig] int Clone(out IEnumShellItems copy);
}

[ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellItemImageFactory
{
    [PreserveSig] int GetImage(NativeSize size, int flags, out IntPtr bitmap);
}

[StructLayout(LayoutKind.Sequential)]
internal struct NativeSize(int width, int height)
{
    public int Width = width;
    public int Height = height;
}

internal static class ShellNative
{
    public static readonly Guid FolderIdAppsFolder = new("1e87508d-89c2-42f0-8a7e-645a0f50ca58");
    public static readonly Guid BindHandlerEnumItems = new("94f60519-2850-4924-aa5a-d15e84868039");
    public static readonly Guid IidShellItem = typeof(IShellItem).GUID;
    public static readonly Guid IidEnumShellItems = typeof(IEnumShellItems).GUID;

    public const uint SigdnNormalDisplay = 0;
    public const uint SigdnParentRelativeParsing = 0x80018001;

    // IShellItemImageFactory flags
    public const int SiigbfResizeToFit = 0x0;
    public const int SiigbfBiggerSizeOk = 0x1;
    public const int SiigbfIconOnly = 0x4;

    public const uint SeeMaskInvokeIdList = 0x0000000C;
    public const uint SeeMaskFlagNoUi = 0x00000400;
    public const uint SeeMaskNoAsync = 0x00000100;

    [DllImport("shell32.dll", ExactSpelling = true)]
    public static extern int SHGetKnownFolderItem(in Guid folderId, uint flags, IntPtr token, in Guid interfaceId, out IShellItem item);

    /// <summary>Resolves an "@dll,-id" resource reference, as desktop.ini files use for localized names.</summary>
    [DllImport("shlwapi.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    public static extern int SHLoadIndirectString(string source, [Out] char[] output, uint outputLength, IntPtr reserved);

    [DllImport("shell32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    public static extern int SHCreateItemFromParsingName(string path, IntPtr bindContext, in Guid interfaceId, out IShellItem item);

    [DllImport("shell32.dll", ExactSpelling = true)]
    public static extern int SHGetIDListFromObject([MarshalAs(UnmanagedType.IUnknown)] object item, out IntPtr idList);

    [DllImport("shell32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    public static extern int SHGetKnownFolderPath(in Guid folderId, uint flags, IntPtr token, out IntPtr path);

    [DllImport("shell32.dll", EntryPoint = "ShellExecuteExW", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern bool ShellExecuteEx(ref ShellExecuteInfo info);

    [DllImport("ole32.dll")]
    public static extern void CoTaskMemFree(IntPtr memory);

    [DllImport("gdi32.dll")]
    public static extern int GetObject(IntPtr gdiObject, int size, out GdiBitmap bitmap);

    [DllImport("gdi32.dll")]
    public static extern int GetDIBits(IntPtr dc, IntPtr bitmap, uint startLine, uint lines, [Out] byte[] bits, ref BitmapInfoHeader info, uint usage);

    [DllImport("gdi32.dll")]
    public static extern bool DeleteObject(IntPtr gdiObject);

    [DllImport("user32.dll")]
    public static extern IntPtr GetDC(IntPtr window);

    [DllImport("user32.dll")]
    public static extern int ReleaseDC(IntPtr window, IntPtr dc);

    public static string? TakeString(IntPtr native)
    {
        if (native == IntPtr.Zero) return null;
        try
        {
            return Marshal.PtrToStringUni(native);
        }
        finally
        {
            CoTaskMemFree(native);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct ShellExecuteInfo
    {
        public int Size;
        public uint Mask;
        public IntPtr Window;
        public string? Verb;
        public string? File;
        public string? Parameters;
        public string? Directory;
        public int Show;
        public IntPtr InstanceApp;
        public IntPtr IdList;
        public string? Class;
        public IntPtr ClassKey;
        public uint HotKey;
        public IntPtr IconOrMonitor;
        public IntPtr Process;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct GdiBitmap
    {
        public int Type;
        public int Width;
        public int Height;
        public int WidthBytes;
        public ushort Planes;
        public ushort BitsPixel;
        public IntPtr Bits;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BitmapInfoHeader
    {
        public int Size;
        public int Width;
        public int Height;
        public ushort Planes;
        public ushort BitCount;
        public uint Compression;
        public uint SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public uint ClrUsed;
        public uint ClrImportant;
    }
}
