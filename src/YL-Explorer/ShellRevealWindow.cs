using System.Runtime.InteropServices;

namespace YLExplorer;

// exdisp.idl, IWebBrowser followed by IWebBrowserApp. Windows asks for this
// dual interface even when the registered window is a file manager.
[ComVisible(true), Guid("0002DF05-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
public interface IRevealWindow
{
    void GoBack();
    void GoForward();
    void GoHome();
    void GoSearch();
    void Navigate(string url, nint flags, nint frame, nint data, nint headers);
    void Refresh();
    void Refresh2(nint level);
    void Stop();
    object Application { [return: MarshalAs(UnmanagedType.IDispatch)] get; }
    object Parent { [return: MarshalAs(UnmanagedType.IDispatch)] get; }
    object Container { [return: MarshalAs(UnmanagedType.IDispatch)] get; }
    [DispId(203)] object Document { [return: MarshalAs(UnmanagedType.IDispatch)] get; }
    bool TopLevelContainer { get; }
    string Type { get; }
    int Left { get; set; }
    int Top { get; set; }
    int Width { get; set; }
    int Height { get; set; }
    [DispId(210)] string LocationName { get; }
    [DispId(211)] string LocationURL { get; }
    bool Busy { get; }
    void Quit();
    void ClientToWindow(ref int x, ref int y);
    void PutProperty(string key, object value);
    object GetProperty(string key);
    [DispId(0)] string Name { get; }
    [DispId(-515)] nint HWND { get; }
    [DispId(400)] string FullName { get; }
    [DispId(401)] string Path { get; }
    bool Visible { get; set; }
    bool StatusBar { get; set; }
    string StatusText { get; set; }
    int ToolBar { get; set; }
    bool MenuBar { get; set; }
    bool FullScreen { get; set; }
}

// SHOpenFolderAndSelectItems gets Document from IWebBrowserApp, then asks
// that document for the folder's IShellView. Expose only a selection proxy,
// never the Form, its native view or a general browser automation object.
[ComVisible(true), ClassInterface(ClassInterfaceType.None), ComDefaultInterface(typeof(IRevealWindow))]
public sealed class ShellRevealWindow : IRevealWindow, IShellServiceProvider
{
    private volatile Func<ExplorerPane?>? current;
    private volatile Control? dispatcher;
    internal string Folder { get; }
    public nint HWND { get; }
    public object Document => this;

    internal ShellRevealWindow(Control owner, string folder, Func<ExplorerPane?> current)
    {
        HWND = owner.Handle;
        dispatcher = owner;
        Folder = folder;
        this.current = current;
    }

    internal void Disconnect()
    {
        current = null;
        dispatcher = null;
    }

    internal ExplorerPane? Current => current?.Invoke();

    internal int WithView(Func<ExplorerPane, int> select)
    {
        // The COM callable wrapper may receive calls on a worker. Resolve the
        // active pane on its UI thread and finish before the caller frees the PIDL.
        const int abort = unchecked((int)0x80004004);
        if (dispatcher is not { IsHandleCreated: true } owner) return abort;
        int Apply() => Current is { } pane ? select(pane) : abort;
        try { return owner.InvokeRequired ? owner.Invoke(Apply) : Apply(); }
        catch (InvalidOperationException) { return abort; }
    }

    int IShellServiceProvider.QueryService(in Guid service, in Guid iid, out nint result)
    {
        result = 0;
        if (service != typeof(IFolderView).GUID || iid != ExplorerPane.ShellViewInterface ||
            current == null) return unchecked((int)0x80004002);
        result = ExplorerPane.SelectionProxy(this);
        return 0;
    }

    void IRevealWindow.GoBack() => throw new NotImplementedException();
    void IRevealWindow.GoForward() => throw new NotImplementedException();
    void IRevealWindow.GoHome() => throw new NotImplementedException();
    void IRevealWindow.GoSearch() => throw new NotImplementedException();
    void IRevealWindow.Navigate(string url, nint flags, nint frame, nint data, nint headers) => throw new NotImplementedException();
    void IRevealWindow.Refresh() => throw new NotImplementedException();
    void IRevealWindow.Refresh2(nint level) => throw new NotImplementedException();
    void IRevealWindow.Stop() => throw new NotImplementedException();
    object IRevealWindow.Application => throw new NotImplementedException();
    object IRevealWindow.Parent => throw new NotImplementedException();
    object IRevealWindow.Container => throw new NotImplementedException();
    bool IRevealWindow.TopLevelContainer => true;
    string IRevealWindow.Type => "Folder";
    int IRevealWindow.Left { get => 0; set => throw new NotImplementedException(); }
    int IRevealWindow.Top { get => 0; set => throw new NotImplementedException(); }
    int IRevealWindow.Width { get => 0; set => throw new NotImplementedException(); }
    int IRevealWindow.Height { get => 0; set => throw new NotImplementedException(); }
    string IRevealWindow.LocationName => Path.GetFileName(Folder);
    string IRevealWindow.LocationURL => new Uri(Folder).AbsoluteUri;
    bool IRevealWindow.Busy => false;
    void IRevealWindow.Quit() => throw new NotImplementedException();
    void IRevealWindow.ClientToWindow(ref int x, ref int y) => throw new NotImplementedException();
    void IRevealWindow.PutProperty(string key, object value) => throw new NotImplementedException();
    object IRevealWindow.GetProperty(string key) => throw new NotImplementedException();
    string IRevealWindow.Name => "YL-Explorer";
    string IRevealWindow.FullName => Environment.ProcessPath!;
    string IRevealWindow.Path => System.AppContext.BaseDirectory;
    bool IRevealWindow.Visible { get => true; set => throw new NotImplementedException(); }
    bool IRevealWindow.StatusBar { get => false; set => throw new NotImplementedException(); }
    string IRevealWindow.StatusText { get => ""; set => throw new NotImplementedException(); }
    int IRevealWindow.ToolBar { get => 0; set => throw new NotImplementedException(); }
    bool IRevealWindow.MenuBar { get => false; set => throw new NotImplementedException(); }
    bool IRevealWindow.FullScreen { get => false; set => throw new NotImplementedException(); }
}

internal sealed partial class ExplorerPane
{
    internal static nint SelectionProxy(ShellRevealWindow registration) =>
        Marshal.GetComInterfaceForObject(new SelectionView(registration), typeof(IShellView));

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    private sealed class SelectionView(ShellRevealWindow registration) : IShellView
    {
        int IShellView.SelectItem(nint id, uint flags)
        {
            // SVSI_SELECT | DESELECTOTHERS | ENSUREVISIBLE | FOCUSED.
            // Do not accept rename, positioning, or a stale request after switching tabs.
            const uint allowed = 0x1D;
            const int abort = unchecked((int)0x80004004);
            if (id == 0 || (flags & 1) == 0 || (flags & ~allowed) != 0) return abort;
            return registration.WithView(pane =>
            {
                if (pane.View<IShellView>() is not { } view) return abort;
                try { return view.SelectItem(id, flags); }
                finally { Marshal.ReleaseComObject(view); }
            });
        }

        int IShellView.GetWindow(out nint window) { window = registration.HWND; return 0; }
        void IShellView.ContextSensitiveHelp(int enter) => throw new NotImplementedException();
        int IShellView.TranslateAccelerator(in ShellMessage message) => NotImplemented;
        void IShellView.EnableModeless(int enable) => throw new NotImplementedException();
        void IShellView.UIActivate(uint state) => throw new NotImplementedException();
        int IShellView.Refresh() => NotImplemented;
        void IShellView.CreateViewWindow(nint old, nint settings, nint browser, nint rect, out nint window) => throw new NotImplementedException();
        void IShellView.DestroyViewWindow() => throw new NotImplementedException();
        void IShellView.GetCurrentInfo(nint settings) => throw new NotImplementedException();
        void IShellView.AddPropertySheetPages(uint reserved, nint add, nint data) => throw new NotImplementedException();
        void IShellView.SaveViewState() => throw new NotImplementedException();
        int IShellView.GetItemObject(uint what, in Guid iid, out IContextMenu menu) { menu = null!; return NotImplemented; }
        private const int NotImplemented = unchecked((int)0x80004001);
    }
}
