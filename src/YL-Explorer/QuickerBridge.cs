using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using System.Security.Principal;

namespace YLExplorer;

// The CLI owns stdout and exits after one reply. The GUI owns all Shell objects.
internal sealed class QuickerBridge : IDisposable
{
    private static string Name => LaunchPipe.SessionName + ".quicker.v1";
    private readonly CancellationTokenSource stop = new();

    [DllImport("kernel32.dll")]
    private static extern bool GetNamedPipeClientSessionId(SafePipeHandle pipe, out int sessionId);

    private static bool Elevated()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    internal static int Run(string[] args)
    {
        string? id = null;
        try
        {
            if (args is ["--quicker-fm", "describe"])
                return Output(QuickerRequest.Encode(QuickerRequest.Description));
            if (args is not ["--quicker-fm", "call", "--request-file", var path] ||
                !Path.IsPathFullyQualified(path) || path.StartsWith(@"\\")) return 2;
            byte[] bytes;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (stream.Length > QuickerRequest.Limit)
                {
                    var prefix = new byte[QuickerRequest.Limit];
                    stream.ReadExactly(prefix);
                    var reader = new System.Text.Json.Utf8JsonReader(prefix, false, default);
                    while (reader.Read())
                    {
                        if (reader.CurrentDepth != 1 || reader.TokenType != System.Text.Json.JsonTokenType.PropertyName ||
                            !reader.ValueTextEquals("requestId"u8)) continue;
                        if (!reader.Read() || reader.TokenType != System.Text.Json.JsonTokenType.String) return 2;
                        id = reader.GetString();
                        if (string.IsNullOrEmpty(id)) return 2;
                        throw QuickerError.Large();
                    }
                    return 2;
                }
                bytes = new byte[(int)stream.Length];
                stream.ReadExactly(bytes);
            }
            var request = QuickerRequest.Parse(bytes, out id);
            if (Elevated()) throw QuickerError.Denied("连接程序以管理员身份运行。请用普通权限启动 Quicker 和 YL-Explorer，再重试。");
            bool running = Mutex.TryOpenExisting(@"Local\" + LaunchPipe.SessionName, out var mutex);
            mutex?.Dispose();
            if (!running)
            {
                if (!request.CanStart)
                {
                    if (request.Op == "views" && request.Target == null) return Output(request.Ok(new { items = Array.Empty<object>() }));
                    throw new QuickerError("notRunning", "请先打开 YL-Explorer。");
                }
                string pathToWorkspace;
                try { pathToWorkspace = ProfileStore.User.Resolve(); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
                { throw QuickerError.Denied("无法读取配置目录。请在 YL-Explorer 中检查配置位置后重试。"); }
                var (workspace, recovered) = Workspace.Read(pathToWorkspace);
                if (recovered) throw QuickerError.Denied("无法从当前配置确认授权。请打开 YL-Explorer，在「设置 → 系统集成」中重新开启 Quicker 访问。");
                if (workspace.Options?.QuickerEnabled != true) throw QuickerError.Disabled();
                _ = request.Paths();
                using var launcher = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--quicker-launch")
                    { UseShellExecute = false, CreateNoWindow = true }) ?? throw new InvalidOperationException();
                if (!launcher.WaitForExit(5000) || launcher.ExitCode != 0) return 3;
            }
            var reply = Call(bytes, running).GetAwaiter().GetResult();
#if QUICKER_TEST
            if (Environment.GetEnvironmentVariable("YL_TEST_PAUSE_REPLY") == "1")
            {
                Console.Error.WriteLine("delivered");
                Thread.Sleep(15000);
            }
#endif
            return Output(reply);
        }
        catch (Exception ex)
        {
            if (id == null || ex is OperationCanceledException or EndOfStreamException) return 3;
            try { return Output(QuickerRequest.Error(id, ex)); }
            catch { return 3; }
        }
    }

    static int Output(byte[] bytes)
    {
        using var output = Console.OpenStandardOutput();
        output.Write(bytes);
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfo
    {
        public int Size;
        public nint Reserved, Desktop, Title;
        public int X, Y, Width, Height, Columns, Rows, Fill, Flags;
        public short Show, ReservedSize;
        public nint ReservedData, Input, Output, Error;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo { public nint Process, Thread; public int Pid, Tid; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool CreateProcessW(string app, System.Text.StringBuilder command, nint pa, nint ta,
        bool inherit, uint flags, nint environment, string? directory, ref StartupInfo start, out ProcessInfo info);
    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);

    internal static int Launch()
    {
        // Redirecting stdout is insufficient: inherited copies of the caller's
        // pipe handles also keep EOF pending until the GUI exits.
        var start = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>() };
        string exe = Environment.ProcessPath!;
        if (!CreateProcessW(exe, new($"\"{exe}\" --quicker-start"), 0, 0, false, 0, 0,
            AppContext.BaseDirectory, ref start, out var info)) return 3;
        CloseHandle(info.Thread);
        CloseHandle(info.Process);
        return 0;
    }

    static async Task<byte[]> Call(byte[] bytes, bool running)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        using var pipe = new NamedPipeClientStream(".", Name, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, TokenImpersonationLevel.Identification);
        try { await pipe.ConnectAsync(running ? 2500 : 8000, deadline.Token); }
        catch (TimeoutException) { throw new QuickerError("notRunning", "连接超时。请退出所有 YL-Explorer 窗口，重新打开后再试。"); }
        await Write(pipe, bytes, deadline.Token);
        return await Read(pipe, deadline.Token);
    }

    static async Task Write(Stream stream, byte[] bytes, CancellationToken ct)
    {
        byte[] header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, bytes.Length);
        await stream.WriteAsync(header, ct);
        await stream.WriteAsync(bytes, ct);
    }

    static async Task<byte[]> Read(Stream stream, CancellationToken ct)
    {
        byte[] header = new byte[4];
        await stream.ReadExactlyAsync(header, ct);
        int length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length is <= 0 or > QuickerRequest.Limit) throw QuickerError.Large();
        var bytes = new byte[length];
        await stream.ReadExactlyAsync(bytes, ct);
        return bytes;
    }

    internal QuickerBridge(ExplorerSession session)
    {
        var ui = SynchronizationContext.Current ?? throw new InvalidOperationException();
        using var process = Process.GetCurrentProcess();
        int sessionId = process.SessionId;
        var token = stop.Token;
        _ = Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    using var pipe = new NamedPipeServerStream(Name, PipeDirection.InOut, 1,
                        PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    await pipe.WaitForConnectionAsync(token);
                    using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
                    limit.CancelAfter(TimeSpan.FromSeconds(10));
                    var data = await Read(pipe, limit.Token);
                    var request = QuickerRequest.Parse(data, out _);
                    byte[] reply;
                    try
                    {
                        if (!GetNamedPipeClientSessionId(pipe.SafePipeHandle, out int caller) || caller != sessionId)
                            throw QuickerError.Denied("无法确认同一登录会话。请在同一个 Windows 桌面中启动 Quicker 和 YL-Explorer。");
                        if (Elevated())
                            throw QuickerError.Denied("YL-Explorer 正在以管理员身份运行。请退出所有窗口，使用普通权限重新启动。");
                        var result = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
                        var ct = limit.Token;
                        ui.Post(async _ =>
                        {
                            try
                            {
                                ct.ThrowIfCancellationRequested();
                                result.TrySetResult(await session.HandleQuicker(request, ct));
                            }
                            catch (Exception e) { result.TrySetException(e); }
                        }, null);
                        reply = await result.Task.WaitAsync(ct);
                    }
                    catch (Exception ex) { reply = QuickerRequest.Error(request.Id, ex); }
                    await Write(pipe, reply, limit.Token);
                }
                catch (OperationCanceledException) { }
                catch (UnauthorizedAccessException) { break; }
                catch (IOException) { await Task.Delay(50); }
                catch (Exception e) when (e is QuickerError or System.Text.Json.JsonException or InvalidOperationException) { }
            }
        });
    }

    public void Dispose() { stop.Cancel(); stop.Dispose(); }
}
