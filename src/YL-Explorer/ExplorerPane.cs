using System.Runtime.InteropServices;

namespace YLExplorer;

internal sealed partial class ExplorerPane(bool persistView = true) : Panel
{
    private IExplorerBrowser? browser;
    private uint eventCookie;
    private bool advised, initialized, sited;

    public const string ThisPc = "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}";
    private static readonly Guid BrowserClass = new("71F96385-DDD6-48D3-A0C1-AE06E8B055FB");
    internal static readonly Guid ShellViewInterface = new("000214E3-0000-0000-C000-000000000046");
    private const uint ShowFrames = 0x02, NoBorder = 0x40, NoPersistViewState = 0x80;
    private const uint HeaderOnlyInDetails = 0x01000000; // FWF_NOHEADERINALLVIEWS
    public const uint ParentFolder = 0x2000, Back = 0x4000, Forward = 0x8000;

    public string? FolderPath { get; private set; }
    public FolderSearch? Results { get; private set; }
    private readonly List<FolderSearch?> travel = [];
    private int position = -1, travelStep;
    private FolderSearch? pendingSearch;
    public bool CanGoBack => position > 0;
    public bool CanGoForward => position + 1 < travel.Count;
    public string DisplayName { get; private set; } = "新标签";
    public event Action? FolderChanged;
    public event Action? SelectionChanged;
    public event Action<string>? NavigationFailed;

    // A new ExplorerBrowser paints white before DirectUI has processed the first
    // navigation. Keep its real layout size outside the dark panel's clip until
    // Windows has processed the pending paint messages.
    private bool awaitingFirstView;
    private NativeRect BoundsForBrowser() => awaitingFirstView
        ? new(-ClientSize.Width, 0, 0, ClientSize.Height)
        : new(0, 0, ClientSize.Width, ClientSize.Height);

    private void RevealFirstView(object? sender, EventArgs e)
    {
        Application.Idle -= RevealFirstView;
        awaitingFirstView = false;
        if (initialized && browser != null) _ = browser.SetRect(0, BoundsForBrowser());
    }

    private void InitializeBrowser()
    {
        if (browser != null) return;
        var type = Type.GetTypeFromCLSID(BrowserClass, throwOnError: true)!;
        browser = (IExplorerBrowser)Activator.CreateInstance(type)!;
        try
        {
            awaitingFirstView = AppTheme.Dark && Visible;
            var bounds = BoundsForBrowser();
            Check(((IObjectWithSite)browser).SetSite(new BrowserSite(() => SelectionChanged?.Invoke(), OpenSelectedDirectory)));
            sited = true;
            // The browser creates its window border during Initialize.
            Check(browser.SetOptions(ShowFrames | NoBorder | (persistView ? 0 : NoPersistViewState)));
            var settings = new FolderSettings(uint.MaxValue, HeaderOnlyInDetails); // FVM_AUTO respects the folder's view.
            Check(browser.Initialize(Handle, in bounds, in settings));
            initialized = true;
            Check(browser.SetPropertyBag("YL-Explorer"));
            Check(browser.Advise(new NavigationEvents(this), out eventCookie));
            advised = true;
        }
        catch
        {
            ReleaseBrowser();
            throw;
        }
    }

    // Handle a plain double-click/Enter before the Shell invokes the registered
    // Directory or Drive verb. That verb would re-enter the app as a new launch.
    internal bool OpenSelectedDirectory()
    {
        if (ModifierKeys != Keys.None || !IsHandleCreated || Disposing || IsDisposed) return false;
        if (SelectedFolder(fileSystemOnly: true) is not { } path) return false;
        // Return from the Shell callback before replacing its view.
        BeginInvoke(() =>
        {
            if (!IsDisposed && !Disposing && browser != null) Navigate(path, false);
        });
        return true;
    }

    public void Navigate(string path, bool expandVariables = true)
    {
        var input = expandVariables ? Environment.ExpandEnvironmentVariables(path.Trim().Trim('"')) : path;
        if (input.Length == 0) return;
        try
        {
            InitializeBrowser();
            const uint isFolder = 0x20000000; // SFGAO_FOLDER
            int hr = SHParseDisplayName(ShellItems.ParseLocation(input), 0, out nint id, isFolder, out uint attributes);
            try
            {
                Check(hr);
                if ((attributes & isFolder) == 0)
                {
                    NavigationFailed?.Invoke("不是文件夹：" + input);
                    return;
                }
                pendingSearch = null;
                travelStep = 0;
                Check(browser!.BrowseToIDList(id, 0));
            }
            finally { if (id != 0) Marshal.FreeCoTaskMem(id); }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        { NavigationFailed?.Invoke("无法打开文件夹。请检查路径和访问权限，或按 Esc 恢复原地址。"); }
    }

    public void Search(FolderSearch search)
    {
        try
        {
            InitializeBrowser();
            nint id = search.CreateId();
            try
            {
                travelStep = 0;
                pendingSearch = search;
                Check(browser!.BrowseToIDList(id, 0));
            }
            finally { Marshal.FreeCoTaskMem(id); }
        }
        catch (Exception ex) when (ex is COMException or ArgumentException or InvalidCastException)
        {
            pendingSearch = null;
            NavigationFailed?.Invoke("无法搜索这个位置。请打开一个文件夹后重试。");
        }
    }

    public void NavigateHistory(uint flag)
    {
        if (browser == null) return;
        if (flag == ParentFolder && Results != null) { Navigate(Results.Scope, false); return; }
        pendingSearch = null;
        travelStep = flag switch { Back when CanGoBack => -1, Forward when CanGoForward => 1, _ => 0 };
        if (browser.BrowseToIDList(0, flag) < 0)
        {
            travelStep = 0;
            NavigationFailed?.Invoke("没有可跳转的位置");
        }
    }

    private void Arrived(nint id)
    {
        zoomRemainder = 0;
        // Keep only the scope and query. The native travel log owns the actual search PIDL.
        if (travelStep != 0) position += travelStep;
        else
        {
            travel.RemoveRange(position + 1, travel.Count - position - 1);
            travel.Add(pendingSearch);
            position = travel.Count - 1;
        }
        Results = travel[position];
        travelStep = 0;
        pendingSearch = null;
        FolderPath = Results?.Scope ?? NameOf(id, ShellItems.ParsingName);
        DisplayName = NameOf(id, 0) ?? FolderPath ?? "文件夹";
        if (awaitingFirstView)
        {
            Application.Idle -= RevealFirstView;
            Application.Idle += RevealFirstView;
        }
        FolderChanged?.Invoke();
    }

    public bool HasNativeView()
    {
        if (browser == null || awaitingFirstView) return false;
        int hr = browser.GetCurrentView(in ShellViewInterface, out nint view);
        if (view == 0) return false;
        Marshal.Release(view);
        return hr >= 0;
    }

    internal T? View<T>() where T : class
    {
        if (browser == null || browser.GetCurrentView(typeof(T).GUID, out var ptr) < 0 || ptr == 0)
            return null;
        try { return (T)Marshal.GetObjectForIUnknown(ptr); }
        finally { Marshal.Release(ptr); }
    }

    public string? SelectedFile()
    {
        var view = View<IFolderView>();
        if (view == null) return null;
        try
        {
            const uint selection = 1; // SVGIO_SELECTION
            if (view.Items(selection, typeof(IShellItemArray).GUID, out var items) < 0 || items == null)
                return null;
            try { return ShellItems.SingleName(items, ShellItems.FileSystemPath); }
            finally { Marshal.ReleaseComObject(items); }
        }
        finally { Marshal.ReleaseComObject(view); }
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
        if (awaitingFirstView) Application.Idle -= RevealFirstView;
        awaitingFirstView = false;
        var old = browser;
        if (old == null) return;
        browser = null;
        if (advised) _ = old.Unadvise(eventCookie);
        if (initialized) _ = old.Destroy();
        if (sited) _ = ((IObjectWithSite)old).SetSite(null);
        advised = initialized = sited = false;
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
        public int OnNavigationPending(nint id) { owner.Navigating = true; return 0; }
        public int OnViewCreated(nint view) => 0;
        public int OnNavigationComplete(nint id)
        {
            owner.Navigating = false;
            owner.Arrived(id);
            return 0;
        }
        public int OnNavigationFailed(nint id)
        {
            owner.Navigating = false;
            owner.travelStep = 0;
            owner.pendingSearch = null;
            owner.NavigationFailed?.Invoke("未能打开该文件夹");
            return 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct NativeRect(int Left, int Top, int Right, int Bottom);
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct FolderSettings(uint ViewMode, uint Flags);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern int SHParseDisplayName(string name, nint bindingContext, out nint id, uint mask, out uint attributes);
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
