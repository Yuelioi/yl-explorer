using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Channels;

namespace YLExplorer;

// The registered document previewer must run in its own process. Never load its DLL into our UI.
internal sealed class DocumentPreview : IDisposable
{
    // RPC calls, including Unload, can block if the server dies. Keep every call off
    // the form thread and serialize resize requests with the lifetime of the preview.
    private readonly Channel<Size> sizes = Channel.CreateBounded<Size>(new BoundedChannelOptions(1)
    {
        SingleReader = true, FullMode = BoundedChannelFullMode.DropOldest
    });
    private readonly TaskCompletionSource<bool> ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal static bool Supports(string extension) => extension.ToLowerInvariant() is
        ".pdf" or ".docx" or ".xlsx" or ".pptx" or ".rtf";

    internal Task<bool> ShowAsync(string path, nint window, Size size, CancellationToken token)
    {
        _ = Task.Run(() => Serve(path, window, size, token));
        return ready.Task.WaitAsync(TimeSpan.FromSeconds(12), token);
    }

    private async Task Serve(string path, nint window, Size size, CancellationToken token)
    {
        try
        {
            var handler = Open(path);
            if (handler == null) { ready.TrySetResult(false); return; }
            try
            {
                token.ThrowIfCancellationRequested();
                ((IInitializeWithFile)handler).Initialize(path, 0);
                token.ThrowIfCancellationRequested();
                handler.SetWindow(window, new Rect(0, 0, size.Width, size.Height));
                token.ThrowIfCancellationRequested();
                handler.DoPreview();
                ready.TrySetResult(true);
                await foreach (var next in sizes.Reader.ReadAllAsync())
                {
                    if (token.IsCancellationRequested) break;
                    handler.SetRect(new Rect(0, 0, next.Width, next.Height));
                }
            }
            finally
            {
                try { _ = handler.Unload(); }
                finally { Marshal.ReleaseComObject(handler); }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { ready.TrySetCanceled(); }
        catch (Exception ex) when (ex is ExternalException or InvalidCastException or IOException or
            InvalidOperationException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            ready.TrySetException(ex);
        }
    }

    internal static bool TryHandler(string extension, out Guid id)
    {
        id = default;
        if (!Supports(extension)) return false;
        var cls = new StringBuilder(128);
        uint length = (uint)cls.Capacity;
        var iid = typeof(IPreviewHandler).GUID;
        const uint shellExtension = 16, associationIsExtension = 0x1000;
        return AssocQueryString(associationIsExtension, shellExtension, extension, iid.ToString("B"), cls, ref length) == 0 &&
            Guid.TryParse(cls.ToString(), out id);
    }

    private static IPreviewHandler? Open(string path)
    {
        if (!TryHandler(Path.GetExtension(path), out var id)) return null;
        const uint localServer = 4;
        var iid = typeof(IPreviewHandler).GUID;
        Marshal.ThrowExceptionForHR(CoCreateInstance(id, 0, localServer, iid, out var previewer));
        return previewer;
    }

    internal void Resize(Size size)
    {
        if (size.Width > 0 && size.Height > 0) sizes.Writer.TryWrite(size);
    }

    public void Dispose() => sizes.Writer.TryComplete();

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int AssocQueryString(uint flags, uint kind, string extension, string extra, StringBuilder value, ref uint length);
    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out IPreviewHandler previewer);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Rect(int Left, int Top, int Right, int Bottom);

    [ComImport, Guid("B7D14566-0509-4CCE-A71F-0A554233BD9B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IInitializeWithFile { void Initialize([MarshalAs(UnmanagedType.LPWStr)] string path, uint mode); }

    [ComImport, Guid("8895B1C6-B41F-4C1C-A562-0D564250836F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPreviewHandler
    {
        void SetWindow(nint parent, in Rect bounds);
        void SetRect(in Rect bounds);
        void DoPreview();
        [PreserveSig] int Unload();
    }
}
