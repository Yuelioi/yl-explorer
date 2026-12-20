using System.Text.Json.Nodes;

namespace YLExplorer;

internal sealed partial class ExplorerSession
{
    internal async Task<byte[]> HandleQuicker(QuickerRequest request, CancellationToken ct)
    {
        if (exiting || recent == null) throw QuickerError.Gone();
        if (!recent.Options.QuickerEnabled) throw QuickerError.Disabled();
        var window = recent;
        if (request.Target is { } target)
        {
            if (target["pid"]!.GetValue<int>() != Environment.ProcessId) throw QuickerError.Gone();
            ulong handle = ulong.Parse(QuickerRequest.Text(target["hwnd"]));
            window = windows.SingleOrDefault(w => w.IsHandleCreated && (ulong)w.Handle == handle)
                ?? throw QuickerError.Gone();
        }
        if (request.Op == "views")
        {
            IEnumerable<ExplorerWindow> scope = request.Target == null ? windows : [window];
            return request.Ok(new { items = scope.SelectMany(w => w.QuickerViews()).ToArray() });
        }
        if (request.Op == "context") return window.QuickerContext(request);

        // Filesystem access can block. Validate the view on the UI thread only
        // after this work, immediately before dispatching a change.
        string[] paths = await Task.Run(request.Paths, ct);
        ct.ThrowIfCancellationRequested();
        if (exiting || !windows.Contains(window)) throw QuickerError.Gone();
        if (!window.Options.QuickerEnabled) throw QuickerError.Disabled();
        if (!window.Enabled) throw QuickerError.WindowBusy();
        if (request.Op == "setSelection") return window.QuickerSelect(request, paths);
        bool reveal = request.Op == "reveal";
        string folder = reveal ? Path.GetDirectoryName(paths[0])! : paths[0];
        if (request.Mode == "newWindow")
        {
            if (windows.Count >= Workspace.MaxWindows) throw QuickerError.Large();
            window = Create(window, new SavedTab(folder, false)) ?? throw QuickerError.Gone();
        }
        return await window.QuickerOpen(request, folder, reveal ? paths : [], ct);
    }
}

internal sealed partial class ExplorerWindow
{
    private string windowId = Guid.NewGuid().ToString("N");
    protected override void OnHandleCreated(EventArgs e)
    {
        windowId = Guid.NewGuid().ToString("N");
        base.OnHandleCreated(e);
    }
    private long viewRevision;
    private string WindowHandle => ((ulong)Handle).ToString();
    private string PaneId(FolderTab tab) => tab == peer ? (rightActive ? "left" : "right") :
        tab == Current && rightActive ? "right" : "left";

    private static string? DirectoryOf(FolderTab tab) =>
        tab.SearchQuery == null && Path.IsPathFullyQualified(tab.Location) ? tab.Location : null;

    private static object LocationOf(FolderTab tab) => DirectoryOf(tab) is { } path
        ? new { kind = "fileSystem", path }
        : new { kind = "virtual", label = tab.Name };

    internal IEnumerable<object> QuickerViews()
    {
        foreach (var tab in tabs)
            yield return new
            {
                hwnd = WindowHandle, pid = Environment.ProcessId, tabId = tab.Id, paneId = PaneId(tab),
                location = LocationOf(tab), activeTab = tab == Current || tab == peer, focusedPane = tab == Current
            };
    }

    private FolderTab ReadyTab()
    {
        if (closing || Current?.Pane == null) throw QuickerError.Gone();
        if (switching || Current.Pane.Navigating || Current.Pane.FolderPath == null) throw QuickerError.Changed();
        return Current;
    }

    internal byte[] QuickerContext(QuickerRequest request)
    {
        var tab = ReadyTab();
        var fields = request.Args["fields"]!.AsArray().Select(QuickerRequest.Text).ToArray();
        var result = new Dictionary<string, object>
        {
            ["hwnd"] = WindowHandle, ["pid"] = Environment.ProcessId,
            ["view"] = new
            {
                hwnd = WindowHandle, pid = Environment.ProcessId, windowId, tabId = tab.Id, paneId = PaneId(tab),
                revision = viewRevision.ToString(), selectionRevision = tab.SelectionRevision.ToString()
            }
        };
        if (fields.Contains("location")) result["location"] = LocationOf(tab);
        if (fields.Contains("selection")) result["selection"] = tab.Pane!.QuickerSelection();
        return request.Ok(result);
    }

    private FolderTab CheckView(QuickerRequest request)
    {
        var t = request.Target!;
        var tab = ReadyTab();
        if (QuickerRequest.Text(t["windowId"]) != windowId) throw QuickerError.Gone();
        if (QuickerRequest.Text(t["tabId"]) != tab.Id || QuickerRequest.Text(t["paneId"]) != PaneId(tab) ||
            QuickerRequest.Text(t["revision"]) != viewRevision.ToString() ||
            request.Op == "setSelection" && QuickerRequest.Text(t["selectionRevision"]) != tab.SelectionRevision.ToString())
            throw QuickerError.Changed();
        if (request.Op is "setSelection" or "navigate")
        {
            var expected = request.Args["expectedDirectory"];
            if ((expected == null ? null : QuickerRequest.LocalPath(expected)) != DirectoryOf(tab))
                throw QuickerError.Changed();
        }
        return tab;
    }

    internal byte[] QuickerSelect(QuickerRequest request, string[] paths)
    {
        var tab = CheckView(request);
        if (DirectoryOf(tab) is not { } folder) throw QuickerError.Unsupported();
        if (paths.Any(p => Path.GetDirectoryName(p) != folder)) throw QuickerError.Invalid();
        if (!tab.Pane!.TrySelectPaths(paths, () => CheckView(request), out var actual))
            throw new QuickerError("pathNotFound", "部分项目不在当前视图中。");
        return SelectionReply(request, paths, actual);
    }

    private static byte[] SelectionReply(QuickerRequest request, string[] paths, string[] actual)
    {
        var missing = paths.Except(actual, StringComparer.Ordinal).Select(path => new { path, code = "notSelected" }).ToArray();
        if (missing.Length != 0) return request.Ok(new { selectedCount = actual.Length, failures = missing }, partial: true);
        if (actual.Length != paths.Length) throw QuickerError.Changed();
        return request.Op == "reveal" ? request.Ok(new { effect = "selected" }) :
            request.Ok(new { selectedCount = actual.Length });
    }

    internal async Task<byte[]> QuickerOpen(QuickerRequest request, string folder, string[] reveal, CancellationToken ct)
    {
        bool navigate = request.Op == "navigate";
        if (navigate || request.Mode == "currentTab")
        {
            var active = CheckView(request);
            if (DirectoryOf(active) != folder) active.Pane!.Navigate(folder, false);
        }
        else if (request.Mode != "newWindow")
        {
            int existing = request.Mode == null && Options.ReuseExternal
                ? tabs.FindIndex(t => DirectoryOf(t) == folder) : -1;
            if (existing >= 0) Select(existing);
            else if (OpenTab(folder, false) == null) throw QuickerError.Large();
        }
        if (!navigate) AcceptLaunch(null);
        var tab = Current ?? throw QuickerError.Gone();
        var pane = tab.Pane ?? throw QuickerError.Gone();
        for (int attempt = 0; attempt < 80; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            if (closing || pane.IsDisposed || pane.FindForm() != this) throw QuickerError.Gone();
            if (!Options.QuickerEnabled) throw QuickerError.Disabled();
            if (!Enabled) throw QuickerError.WindowBusy();
            if (Current != tab) throw QuickerError.Changed();
            if (!pane.Navigating && pane.Results == null && pane.FolderPath == folder)
            {
                if (navigate) return request.Ok(new { location = LocationOf(tab) });
                if (reveal.Length == 0) return request.Ok(new { effect = "opened" });
                if (pane.TrySelectPaths(reveal, () =>
                    {
                        if (Current != tab || DirectoryOf(tab) != folder || pane.Navigating) throw QuickerError.Changed();
                    }, out var actual))
                    return SelectionReply(request, reveal, actual);
            }
            await Task.Delay(50, ct);
        }
        if (navigate) throw new QuickerError("internalError", "未能确认目录切换结果。");
        return request.Ok(new { effect = pane.FolderPath == folder ? "opened" : "requested" });
    }
}
