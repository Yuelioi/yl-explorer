using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;

namespace YLExplorer;

internal enum LaunchMode { Open, ShellFolder, Select }

internal sealed class LaunchPipe : IDisposable
{
    private const int Limit = 128 * 1024;
    private const int InPlaceFlag = 1 << 30, SelectFlag = 1 << 29;
    private static readonly UTF8Encoding Encoding = new(false, true);
    private readonly CancellationTokenSource stop = new();
    private readonly string name;
    private readonly Mutex gate;
    private bool owner;
    public bool IsPrimary => owner;

    internal static string SessionName
    {
        get
        {
            using var identity = WindowsIdentity.GetCurrent();
            using var process = Process.GetCurrentProcess();
            var name = "YL-Explorer.1." + identity.User!.Value + "." + process.SessionId;
#if QUICKER_TEST
            name += ".test." + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                Encoding.GetBytes(AppContext.BaseDirectory)));
#endif
            return name;
        }
    }

    public LaunchPipe(string? testName = null)
    {
        name = testName ?? SessionName;
        gate = new Mutex(false, @"Local\" + name);
        try { owner = gate.WaitOne(0); }
        catch (AbandonedMutexException) { owner = true; }
    }

    public void Listen(Func<string?, LaunchMode, bool> accept) => _ = Task.Run(() => ListenLoop(accept, stop.Token));

    private async Task ListenLoop(Func<string?, LaunchMode, bool> accept, CancellationToken until)
    {
        while (!until.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(until);
                using var request = CancellationTokenSource.CreateLinkedTokenSource(until);
                request.CancelAfter(TimeSpan.FromSeconds(2));
                var header = new byte[4];
                await pipe.ReadExactlyAsync(header, request.Token);
                int message = BinaryPrimitives.ReadInt32LittleEndian(header);
                int flags = message & (InPlaceFlag | SelectFlag);
                if (flags == (InPlaceFlag | SelectFlag)) continue;
                var mode = flags == SelectFlag ? LaunchMode.Select :
                    flags == InPlaceFlag ? LaunchMode.ShellFolder : LaunchMode.Open;
                int size = message & ~flags;
                if (size < 0 || size > Limit) continue;
                var payload = new byte[size];
                await pipe.ReadExactlyAsync(payload, request.Token);
                string? path = size == 0 ? null : Encoding.GetString(payload);
                if (mode != LaunchMode.Open && (path == null || !Path.IsPathFullyQualified(path))) continue;
                if (mode == LaunchMode.Select && Path.GetDirectoryName(path) == null) continue;
                if ((path is null || Workspace.ValidLocation(path)) && accept(path, mode))
                    await pipe.WriteAsync(new byte[] { 1 }, request.Token);
            }
            catch (Exception e) when (e is IOException or DecoderFallbackException or OperationCanceledException) { }
            catch (UnauthorizedAccessException) { return; }
        }
    }

    public bool Forward(string? path, LaunchMode mode) => ForwardAsync(path, mode).GetAwaiter().GetResult();

    private async Task<bool> ForwardAsync(string? path, LaunchMode mode = LaunchMode.Open)
    {
        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await pipe.ConnectAsync(deadline.Token);
            var payload = path is null ? [] : Encoding.GetBytes(path);
            if (payload.Length > Limit) return false;
            var header = new byte[4];
            int flags = mode == LaunchMode.Select ? SelectFlag : mode == LaunchMode.ShellFolder ? InPlaceFlag : 0;
            BinaryPrimitives.WriteInt32LittleEndian(header, payload.Length | flags);
            await pipe.WriteAsync(header, deadline.Token);
            await pipe.WriteAsync(payload, deadline.Token);
            var ack = new byte[1];
            await pipe.ReadExactlyAsync(ack, deadline.Token);
            return ack[0] == 1;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException or EncoderFallbackException)
        { return false; }
    }

    public static async Task Test(ExplorerWindow window)
    {
        string fixture = "YL-Explorer.Test." + Guid.NewGuid().ToString("N");
        using var pipe = new LaunchPipe(fixture);
        if (!pipe.IsPrimary || await Task.Run(() =>
        {
            using var duplicate = new LaunchPipe(fixture);
            return duplicate.IsPrimary;
        })) throw new InvalidOperationException("More than one session owner");
        var expected = Path.GetPathRoot(Environment.SystemDirectory)!;
        var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var routed = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var selected = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        pipe.Listen((p, mode) =>
        {
            window.BeginInvoke(() =>
            {
                window.AcceptLaunch(p, mode);
                var receipt = mode switch
                {
                    LaunchMode.Select => selected,
                    LaunchMode.ShellFolder => routed,
                    _ => tcs
                };
                receipt.TrySetResult(p);
            });
            return true;
        });
        if (await pipe.ForwardAsync("relative-not-accepted"))
            throw new InvalidOperationException("Invalid handoff was accepted");
        if (!await pipe.ForwardAsync(expected) || await tcs.Task.WaitAsync(TimeSpan.FromSeconds(5)) != expected)
            throw new InvalidOperationException("Same-user IPC handoff failed");
        int count = window.TabCount;
        if (!await pipe.ForwardAsync(Environment.SystemDirectory, LaunchMode.ShellFolder) ||
            await routed.Task.WaitAsync(TimeSpan.FromSeconds(5)) != Environment.SystemDirectory ||
            window.TabCount != count)
            throw new InvalidOperationException("Shell handoff created an extra tab or lost the folder");
        if (await pipe.ForwardAsync(null, LaunchMode.Select) ||
            !await pipe.ForwardAsync(Environment.SystemDirectory, LaunchMode.Select) ||
            await selected.Task.WaitAsync(TimeSpan.FromSeconds(5)) != Environment.SystemDirectory)
            throw new InvalidOperationException("Select handoff lost the target or the operation");
    }

    public void Dispose()
    {
        stop.Cancel(); stop.Dispose();
        if (owner) { owner = false; gate.ReleaseMutex(); }
        gate.Dispose();
    }
}
