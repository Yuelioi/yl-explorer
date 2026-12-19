using System.Runtime.InteropServices;

namespace YLExplorer;

internal sealed partial class ExplorerPane
{
    internal bool Navigating { get; private set; }

    internal string[] QuickerSelection()
    {
        int count = 0;
        WithView(view => Check(view.ItemCount(1, out count)));
        if (count == 0) return [];
        if (count > QuickerRequest.Limit / 6) throw QuickerError.Large();
        try
        {
            var paths = SelectionPaths();
            if (paths.Length != count) throw QuickerError.Changed();
            return paths;
        }
        catch (InvalidOperationException) { throw QuickerError.Unsupported(); }
    }

    // Resolve just the requested children, not every item in the directory.
    // Preflight all child PIDLs before replacing the existing selection.
    internal bool TrySelectPaths(string[] paths, Action checkTarget, out string[] actual)
    {
        bool applied = false;
        var shell = View<IShellView>() ?? throw QuickerError.Changed();
        var ids = new nint[paths.Length];
        try
        {
            WithView(view =>
            {
                for (int i = 0; i < paths.Length; i++)
                {
                    if (SHParseDisplayName(paths[i], 0, out ids[i], 0, out _) < 0 ||
                        view.GetSelectionState(ILFindLastID(ids[i]), out _) != 0) return;
                }
                checkTarget();
                const uint select = 1, deselectOthers = 4, ensureVisible = 8, focused = 16;
                if (ids.Length == 0) Check(view.SelectItem(-1, deselectOthers));
                for (int i = 0; i < ids.Length; i++)
                {
                    uint flags = i == 0 ? select | deselectOthers | ensureVisible | focused : select;
                    if (shell.SelectItem(ILFindLastID(ids[i]), flags) != 0) break;
                }
                applied = true;
            });
        }
        finally
        {
            foreach (nint id in ids) if (id != 0) Marshal.FreeCoTaskMem(id);
            Marshal.ReleaseComObject(shell);
        }
        actual = applied ? QuickerSelection() : [];
        return applied;
    }
}
