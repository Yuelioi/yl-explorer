using System.Runtime.InteropServices;

namespace YueliExplorer;

internal sealed class ExplorerPane : Panel
{
    private IExplorerBrowser? browser;
    private uint eventCookie;
    private bool advised, initialized;

    public const string ThisPc = "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}";
    private static readonly Guid BrowserClass = new("71F96385-DDD6-48D3-A0C1-AE06E8B055FB");
    private static readonly Guid ShellViewInterface = new("000214E3-0000-0000-C000-000000000046");
    private const uint NoBorder = 0x40, NoPersistViewState = 0x80;
    public const uint ParentFolder = 0x2000, Back = 0x4000, Forward = 0x8000;

    public string? FolderPath { get; private set; }
    public string DisplayName { get; private set; } = "新标签";
    public event Action? FolderChanged;
    public event Action<string>? NavigationFailed;

    private NativeRect BoundsForBrowser() => new(0, 0, ClientSize.Width, ClientSize.Height);

    private void InitializeBrowser()
    {
        if (browser != null) return;
        var type = Type.GetTypeFromCLSID(BrowserClass, throwOnError: true)!;
        browser = (IExplorerBrowser)Activator.CreateInstance(type)!;
        try
        {
            var bounds = BoundsForBrowser();
            var settings = new FolderSettings(4, 0); // FVM_DETAILS
            Check(browser.Initialize(Handle, in bounds, in settings));
            initialized = true;
            Check(browser.SetOptions(NoBorder | NoPersistViewState));
            Check(browser.Advise(new NavigationEvents(this), out eventCookie));
            advised = true;
        }
        catch
        {
            ReleaseBrowser();
            throw;
        }
    }

    public void Navigate(string path, bool expandVariables = true)
    {
        var input = expandVariables ? Environment.ExpandEnvironmentVariables(path.Trim().Trim('"')) : path;
        if (input.Length == 0) return;
        try
        {
            InitializeBrowser();
            const uint isFolder = 0x20000000; // SFGAO_FOLDER
            int hr = SHParseDisplayName(input, 0, out nint id, isFolder, out uint attributes);
            try
            {
                Check(hr);
                if ((attributes & isFolder) == 0)
                {
                    NavigationFailed?.Invoke("不是文件夹：" + input);
                    return;
                }
                Check(browser!.BrowseToIDList(id, 0));
            }
            finally { if (id != 0) Marshal.FreeCoTaskMem(id); }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        { NavigationFailed?.Invoke("打不开：" + input + $"（0x{ex.HResult:X8}）"); }
    }

    public void NavigateHistory(uint flag)
    {
        if (browser == null) return;
        if (browser.BrowseToIDList(0, flag) < 0)
            NavigationFailed?.Invoke("没有可跳转的位置");
    }

    public bool HasNativeView()
    {
        if (browser == null) return false;
        int hr = browser.GetCurrentView(in ShellViewInterface, out nint view);
        if (view == 0) return false;
        Marshal.Release(view);
        return hr >= 0;
    }

    protected override void OnResize(EventArgs eventargs)
    {
        base.OnResize(eventargs);
        if (!initialized || browser == null) return;
        var bounds = BoundsForBrowser();
        _ = browser.SetRect(0, bounds);
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        ReleaseBrowser();
        base.OnHandleDestroyed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) ReleaseBrowser();
        base.Dispose(disposing);
    }

    private void ReleaseBrowser()
    {
        var old = browser;
        if (old == null) return;
        browser = null;
        if (advised) _ = old.Unadvise(eventCookie);
        if (initialized) _ = old.Destroy();
        advised = initialized = false;
        Marshal.FinalReleaseComObject(old);
    }

    private static void Check(int hr) { if (hr < 0) throw new COMException("Windows Shell request failed", hr); }

    private static string? NameOf(nint id, uint kind)
    {
        int hr = SHGetNameFromIDList(id, kind, out nint name);
        try { return hr >= 0 ? Marshal.PtrToStringUni(name) : null; }
        finally { if (name != 0) Marshal.FreeCoTaskMem(name); }
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    private sealed class NavigationEvents(ExplorerPane owner) : IExplorerBrowserEvents
    {
        public int OnNavigationPending(nint id) => 0;
        public int OnViewCreated(nint view) => 0;
        public int OnNavigationComplete(nint id)
        {
            owner.FolderPath = NameOf(id, 0x80028000); // SIGDN_DESKTOPABSOLUTEPARSING
            owner.DisplayName = NameOf(id, 0) ?? owner.FolderPath ?? "文件夹";
            owner.FolderChanged?.Invoke();
            return 0;
        }
        public int OnNavigationFailed(nint id)
        {
            owner.NavigationFailed?.Invoke("未能打开该文件夹");
            return 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct NativeRect(int Left, int Top, int Right, int Bottom);
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct FolderSettings(uint ViewMode, uint Flags);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHParseDisplayName(string name, nint bindingContext, out nint id, uint mask, out uint attributes);
    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern int SHGetNameFromIDList(nint id, uint displayType, out nint name);

    [ComImport, Guid("DFD3B6B5-C10C-4BE9-85F6-A66969F402F6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IExplorerBrowser
    {
        [PreserveSig] int Initialize(nint parent, in NativeRect bounds, in FolderSettings settings);
        [PreserveSig] int Destroy();
        [PreserveSig] int SetRect(nint deferredPosition, NativeRect bounds);
        [PreserveSig] int SetPropertyBag([MarshalAs(UnmanagedType.LPWStr)] string bag);
        [PreserveSig] int SetEmptyText([MarshalAs(UnmanagedType.LPWStr)] string text);
        [PreserveSig] int SetFolderSettings(in FolderSettings settings);
        [PreserveSig] int Advise([MarshalAs(UnmanagedType.Interface)] IExplorerBrowserEvents events, out uint cookie);
        [PreserveSig] int Unadvise(uint cookie);
        [PreserveSig] int SetOptions(uint options);
        [PreserveSig] int GetOptions(out uint options);
        [PreserveSig] int BrowseToIDList(nint id, uint flags);
        [PreserveSig] int BrowseToObject(nint obj, uint flags);
        [PreserveSig] int FillFromObject(nint obj, uint flags);
        [PreserveSig] int RemoveAll();
        [PreserveSig] int GetCurrentView(in Guid iid, out nint result);
    }
}

[ComImport, Guid("361BBDC7-E6EE-4E13-BE58-58E2240C810F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IExplorerBrowserEvents
{
    [PreserveSig] int OnNavigationPending(nint id);
    [PreserveSig] int OnViewCreated(nint view);
    [PreserveSig] int OnNavigationComplete(nint id);
    [PreserveSig] int OnNavigationFailed(nint id);
}
