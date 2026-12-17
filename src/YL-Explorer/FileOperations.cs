using System.Runtime.InteropServices;

namespace YLExplorer;

internal static class FileOperations
{
    private static readonly Guid FileOperationClass = new("3AD05575-8857-4850-9277-11B85BDB8E09");

    // The shell owns conflict prompts, progress, cancellation and the Explorer undo stack.
    internal static bool Transfer(nint owner, IShellItemArray selection, string destination, bool move, bool undo = true)
    {
        Marshal.ThrowExceptionForHR(ShellItems.SHCreateItemFromParsingName(destination, 0, typeof(IShellItem).GUID, out var target));
        try
        {
            var operation = (IFileOperation)Activator.CreateInstance(Type.GetTypeFromCLSID(FileOperationClass, true)!)!;
            try
            {
                operation.SetOwnerWindow(owner);
                const uint addUndo = 0x20000000;
                operation.SetOperationFlags(undo ? addUndo : 0);
                if (move) operation.MoveItems(selection, target);
                else operation.CopyItems(selection, target);
                operation.PerformOperations();
                operation.GetAnyOperationsAborted(out bool aborted);
                return !aborted;
            }
            finally { Marshal.ReleaseComObject(operation); }
        }
        finally { Marshal.ReleaseComObject(target); }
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
        void DeleteItems(nint items);
        void NewItem(nint folder, uint attributes, nint name, nint template, nint sink);
        void PerformOperations();
        void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
    }
}
