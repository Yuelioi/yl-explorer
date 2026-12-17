using System.Runtime.InteropServices;

namespace YLExplorer;

// Let the same Windows view handle search results, navigation, context menus and selection.
// Build a condition instead of interpolating a user string into a search-ms URI.
internal sealed record FolderSearch(string Scope, string Query)
{
    private static readonly Guid SearchFolderClass = new("14010E02-BBBD-41F0-88E3-EDA371216584");
    private static readonly Guid ConditionClass = new("E03E85B0-7BE3-4000-BA98-6C13DE9FA486");

    internal nint CreateId()
    {
        Marshal.ThrowExceptionForHR(ShellItems.SHCreateItemFromParsingName(ShellItems.ParseLocation(Scope),
            0, typeof(IShellItem).GUID, out var root));
        IShellItemArray? scope = null;
        ISearchFolderItemFactory? folder = null;
        IConditionFactory? factory = null;
        nint condition = 0;
        var value = new StringValue();
        try
        {
            SHCreateShellItemArrayFromShellItem(root, typeof(IShellItemArray).GUID, out scope);
            folder = (ISearchFolderItemFactory)Activator.CreateInstance(Type.GetTypeFromCLSID(SearchFolderClass, true)!)!;
            factory = (IConditionFactory)Activator.CreateInstance(Type.GetTypeFromCLSID(ConditionClass, true)!)!;
            value.Kind = 31; // VT_LPWSTR
            value.Pointer = Marshal.StringToCoTaskMemUni(Query);
            const int contains = 9, wildcards = 11;
            factory.MakeLeaf("System.FileName", Query.IndexOfAny(['*', '?']) >= 0 ? wildcards : contains,
                0, in value, 0, 0, 0, false, out condition);
            folder.SetDisplayName("搜索 “" + Query + "”");
            folder.SetScope(scope);
            folder.SetCondition(condition);
            folder.GetIDList(out var id);
            return id;
        }
        finally
        {
            if (condition != 0) Marshal.Release(condition);
            Marshal.FreeCoTaskMem(value.Pointer);
            if (factory != null) Marshal.ReleaseComObject(factory);
            if (folder != null) Marshal.ReleaseComObject(folder);
            if (scope != null) Marshal.ReleaseComObject(scope);
            Marshal.ReleaseComObject(root);
        }
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct StringValue
    {
        [FieldOffset(0)] internal ushort Kind;
        [FieldOffset(8)] internal nint Pointer;
    }

    [DllImport("shell32.dll", ExactSpelling = true, PreserveSig = false)]
    private static extern void SHCreateShellItemArrayFromShellItem(IShellItem item, in Guid iid, out IShellItemArray scope);

    [ComImport, Guid("A5EFE073-B16F-474F-9F3E-9F8B497A3E08"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IConditionFactory
    {
        void MakeNot(nint child, bool simplify, out nint result);
        void MakeAndOr(int op, nint children, bool simplify, out nint result);
        void MakeLeaf([MarshalAs(UnmanagedType.LPWStr)] string property, int operation, nint valueType,
            in StringValue value, nint propertyTerm, nint operationTerm, nint valueTerm, bool expand, out nint result);
    }

    [ComImport, Guid("A0FFBC28-5482-4366-BE27-3E81E78E06C2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISearchFolderItemFactory
    {
        void SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name);
        void SetFolderTypeID(Guid type);
        void SetFolderLogicalViewMode(int view);
        void SetIconSize(int size);
        void SetVisibleColumns(uint count, nint keys);
        void SetSortColumns(uint count, nint columns);
        void SetGroupColumn(nint key);
        void SetStacks(uint count, nint keys);
        void SetScope(IShellItemArray scope);
        void SetCondition(nint condition);
        void GetShellItem(in Guid iid, out nint item);
        void GetIDList(out nint id);
    }
}
