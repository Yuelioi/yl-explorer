using System.Runtime.InteropServices;

namespace YLExplorer;

internal static class FileOperations
{
    private static readonly Guid FileOperationClass = new("3AD05575-8857-4850-9277-11B85BDB8E09");
    private const uint AddUndo = 0x20000000;

    // Copy absolute Shell IDs while the view still owns the selection. Neither the view
    // nor any of its apartment-bound COM objects may follow us to the worker.
    internal static Task<bool> DeleteAsync(IShellItemArray selection, bool permanent)
    {
        Marshal.ThrowExceptionForHR(selection.GetCount(out uint count));
        if (count == 0) throw new InvalidOperationException("请先选择文件或文件夹。");
        var ids = new nint[count];
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void FreeIds()
        {
            foreach (var id in ids) Marshal.FreeCoTaskMem(id);
        }
        try
        {
            for (uint i = 0; i < count; ++i)
            {
                Marshal.ThrowExceptionForHR(selection.GetItemAt(i, out var item));
                try { Marshal.ThrowExceptionForHR(SHGetIDListFromObject(item, out ids[i])); }
                finally { Marshal.ReleaseComObject(item); }
            }

            // A foreground STA lets the Shell finish even if the last tab closes.
            var worker = new Thread(() =>
            {
                try { completion.SetResult(Delete(ids, permanent)); }
                catch (Exception ex) { completion.SetException(ex); }
                finally { FreeIds(); }
            }) { Name = "Shell delete" };
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();
        }
        catch
        {
            FreeIds();
            throw;
        }
        return completion.Task;
    }

    private static bool Delete(nint[] ids, bool permanent)
    {
        Marshal.ThrowExceptionForHR(SHCreateShellItemArrayFromIDLists((uint)ids.Length, ids, out var items));
        try
        {
            // An owner on the UI thread would disable the entire explorer during progress.
            const uint warnOnPermanentDelete = 0x4000, recycle = 0x80000;
            return Perform(0, warnOnPermanentDelete | (permanent ? 0 : recycle | AddUndo),
                operation => operation.DeleteItems(items));
        }
        finally { Marshal.ReleaseComObject(items); }
    }

    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern int SHGetIDListFromObject(IShellItem item, out nint id);

    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern int SHCreateShellItemArrayFromIDLists(uint count, [In] nint[] ids, out IShellItemArray items);

    // The shell owns conflict prompts, progress, cancellation and the Explorer undo stack.
    internal static bool Transfer(nint owner, IShellItemArray selection, string destination, bool move, bool undo = true)
    {
        Marshal.ThrowExceptionForHR(ShellItems.SHCreateItemFromParsingName(destination, 0, typeof(IShellItem).GUID, out var target));
        try
        {
            return Perform(owner, undo ? AddUndo : 0, operation =>
            {
                if (move) operation.MoveItems(selection, target);
                else operation.CopyItems(selection, target);
            });
        }
        finally { Marshal.ReleaseComObject(target); }
    }

    private static bool Perform(nint owner, uint flags, Action<IFileOperation> enqueue)
    {
        var operation = (IFileOperation)Activator.CreateInstance(Type.GetTypeFromCLSID(FileOperationClass, true)!)!;
        try
        {
            if (owner != 0) operation.SetOwnerWindow(owner);
            operation.SetOperationFlags(flags);
            enqueue(operation);
            operation.PerformOperations();
            operation.GetAnyOperationsAborted(out bool aborted);
            return !aborted;
        }
        finally { Marshal.ReleaseComObject(operation); }
    }

    [ComImport, Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOperation
    {
        void Advise(nint sink, out uint cookie);
        void Unadvise(uint cookie);
        void SetOperationFlags(uint flags);
        void SetProgressMessage(nint message);
        void SetProgressDialog(nint dialog);
        void SetProperties(nint properties);
        void SetOwnerWindow(nint owner);
        void ApplyPropertiesToItem(nint item);
        void ApplyPropertiesToItems(nint items);
        void RenameItem(nint item, nint name, nint sink);
        void RenameItems(nint items, nint name);
        void MoveItem(nint item, nint target, nint name, nint sink);
        void MoveItems([MarshalAs(UnmanagedType.IUnknown)] object items, IShellItem target);
        void CopyItem(nint item, nint target, nint name, nint sink);
        void CopyItems([MarshalAs(UnmanagedType.IUnknown)] object items, IShellItem target);
        void DeleteItem(nint item, nint sink);
        void DeleteItems([MarshalAs(UnmanagedType.IUnknown)] object items);
        void NewItem(nint folder, uint attributes, nint name, nint template, nint sink);
        void PerformOperations();
        void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
    }
}
