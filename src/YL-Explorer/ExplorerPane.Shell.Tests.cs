using System.Runtime.InteropServices;

namespace YLExplorer;

internal sealed partial class ExplorerPane
{
    // Exercise COM marshaling and stale selection requests without registering
    // smoke-test windows in the user's ShellWindows collection.
    internal void CheckShellSelection(string file)
    {
        var receiver = new ShellRevealWindow(this, FolderPath!, () => this);
        Marshal.Release(Marshal.GetIDispatchForObject(receiver));
        var document = (IShellServiceProvider)receiver.Document;
        Check(document.QueryService(typeof(IFolderView).GUID, ShellViewInterface, out var pointer));
        try
        {
            var proxy = (IShellView)Marshal.GetObjectForIUnknown(pointer);
            Check(SHParseDisplayName(file, 0, out var absolute, 0, out _));
            try
            {
                nint child = ILFindLastID(absolute);
                if (proxy.SelectItem(child, 0x1D) != 0 || proxy.SelectItem(child, 3 /* edit */) >= 0)
                    throw new InvalidOperationException("Shell selection must allow reveal but reject rename");
                receiver.Disconnect();
                if (proxy.SelectItem(child, 0x1D) >= 0)
                    throw new InvalidOperationException("A disconnected document accepted a selection");
            }
            finally { Marshal.FreeCoTaskMem(absolute); }
        }
        finally { Marshal.Release(pointer); }
    }
}
