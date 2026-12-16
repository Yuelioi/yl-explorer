using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;

namespace YueliExplorer;

internal sealed class LaunchPipe : IDisposable
{
    private const int Limit = 128 * 1024;
    private static readonly UTF8Encoding Encoding = new(false, true);
    private readonly CancellationTokenSource stop = new();
    private readonly string name;
    private readonly Mutex? gate;
    private bool owner;
    public bool IsPrimary => owner;

    public LaunchPipe(string? testName = null)
    {
        if (testName != null) { name = testName; return; }
        using var identity = WindowsIdentity.GetCurrent();
        using var process = Process.GetCurrentProcess();
        name = "YueliExplorer.1." + identity.User!.Value + "." + process.SessionId;
        gate = new Mutex(false, @"Local\" + name);
        try { owner = gate.WaitOne(0); }
        catch (AbandonedMutexException) { owner = true; }
    }

    public void Listen(Func<string?, bool> accept) => _ = Task.Run(() => ListenLoop(accept, stop.Token));

    private async Task ListenLoop(Func<string?, bool> accept, CancellationToken until)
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
                int size = BinaryPrimitives.ReadInt32LittleEndian(header);
                if (size < 0 || size > Limit) continue;
                var payload = new byte[size];
                await pipe.ReadExactlyAsync(payload, request.Token);
                string? path = size == 0 ? null : Encoding.GetString(payload);
                if ((path is null || Workspace.ValidLocation(path)) && accept(path))
                    await pipe.WriteAsync(new byte[] { 1 }, request.Token);
            }
            catch (Exception e) when (e is IOException or DecoderFallbackException or OperationCanceledException) { }
            catch (UnauthorizedAccessException) { return; }
        }
    }

    public bool Forward(string? path) => ForwardAsync(path).GetAwaiter().GetResult();

    private async Task<bool> ForwardAsync(string? path)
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
            BinaryPrimitives.WriteInt32LittleEndian(header, payload.Length);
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
        string fixture = "YueliExplorer.Test." + Guid.NewGuid().ToString("N");
        using var pipe = new LaunchPipe(fixture);
        var expected = Path.GetPathRoot(Environment.SystemDirectory)!;
        var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        pipe.Listen(p =>
        {
            window.BeginInvoke(() => { window.AcceptLaunch(p); tcs.TrySetResult(p); });
            return true;
        });
        if (await pipe.ForwardAsync("relative-not-accepted"))
            throw new InvalidOperationException("Invalid handoff was accepted");
        if (!await pipe.ForwardAsync(expected) || await tcs.Task.WaitAsync(TimeSpan.FromSeconds(5)) != expected)
            throw new InvalidOperationException("Same-user IPC handoff failed");
    }

    public void Dispose()
    {
        stop.Cancel(); stop.Dispose();
        if (owner) { owner = false; gate!.ReleaseMutex(); }
        gate?.Dispose();
    }
}
