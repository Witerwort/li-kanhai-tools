using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace LiKanhaiTools.Native.Bili;

/// <summary>
/// Native guest client for new Bilibili live comments. Events run on a background task;
/// WPF callers must marshal UI updates to their Dispatcher.
/// </summary>
internal sealed class BiliDanmakuClient : IAsyncDisposable
{
    private const int MaxMessageSize = 8 * 1024 * 1024;
    private readonly object _gate = new();
    private readonly BiliRoomBootstrap _bootstrap = new();
    private CancellationTokenSource? _stop;
    private Task? _worker;
    private ClientWebSocket? _socket;
    private bool _disposed;

    public event Action<BiliDanmakuMessage>? Danmaku;
    public event Action? Heartbeat;
    public event Action<string>? Status;
    public event Action<Exception>? Error;

    public bool IsRunning
    {
        get { lock (_gate) return _worker is { IsCompleted: false }; }
    }

    public Task StartAsync(long roomId, CancellationToken token = default)
    {
        if (roomId <= 0) throw new ArgumentOutOfRangeException(nameof(roomId));
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_worker is { IsCompleted: false }) throw new InvalidOperationException("弹幕连接已在运行");
            _stop?.Dispose();
            _stop = CancellationTokenSource.CreateLinkedTokenSource(token);
            var source = _stop;
            _worker = Task.Run(() => RunAsync(roomId, source.Token));
        }
        return Task.CompletedTask;
    }

    public async Task StopAsync()
    {
        Task? worker;
        lock (_gate)
        {
            _stop?.Cancel();
            _socket?.Abort();
            worker = _worker;
        }
        if (worker is not null) await worker.ConfigureAwait(false);
    }

    private async Task RunAsync(long requestedRoom, CancellationToken stop)
    {
        var failures = 0;
        try
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    Emit(Status, "正在获取直播间信息");
                    var connection = await _bootstrap.GetAsync(requestedRoom, stop).ConfigureAwait(false);
                    var host = connection.Hosts[failures % connection.Hosts.Count];
                    await ConnectOnceAsync(connection, host, stop).ConfigureAwait(false);
                    if (!stop.IsCancellationRequested) throw new IOException("弹幕连接已断开");
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
                catch (Exception) when (stop.IsCancellationRequested) { break; }
                catch (BiliFatalException fatal)
                {
                    // Permanent for this room/API shape: stop instead of retrying forever.
                    Emit(Error, fatal);
                    Emit(Status, "连接失败：" + fatal.Message);
                    break;
                }
                catch (Exception error)
                {
                    Emit(Error, error);
                    failures++;
                    var delay = TimeSpan.FromSeconds(Math.Min(30, 2 * Math.Pow(2, Math.Min(failures - 1, 4))));
                    Emit(Status, $"连接中断，{delay.TotalSeconds:0} 秒后重试");
                    try { await Task.Delay(delay, stop).ConfigureAwait(false); }
                    catch (OperationCanceledException) { break; }
                }
            }
        }
        finally
        {
            Emit(Status, "已断开");
        }
    }

    private async Task ConnectOnceAsync(BiliRoomConnection connection, Uri host, CancellationToken stop)
    {
        using var socket = new ClientWebSocket();
        Task? receive = null;
        socket.Options.SetRequestHeader("User-Agent", BiliRoomBootstrap.UserAgent);
        socket.Options.Cookies = _bootstrap.Cookies;
        lock (_gate) _socket = socket;
        try
        {
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop))
            {
                deadline.CancelAfter(TimeSpan.FromSeconds(12));
                await socket.ConnectAsync(host, deadline.Token).ConfigureAwait(false);
            }
            var auth = AuthenticationPayload(connection);
            await SendPacketAsync(socket, 7, auth, stop).ConfigureAwait(false);

            var authenticated = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            var codec = CreateCodec(authenticated);

            receive = ReceiveLoopAsync(socket, codec, stop);
            var winner = await Task.WhenAny(authenticated.Task, receive,
                Task.Delay(TimeSpan.FromSeconds(10), stop)).ConfigureAwait(false);
            if (winner == receive) await receive.ConfigureAwait(false);
            if (winner != authenticated.Task) throw new BiliFatalException("弹幕连接鉴权超时");
            if (await authenticated.Task.ConfigureAwait(false) != 0)
                throw new BiliFatalException("弹幕连接鉴权失败");
            Emit(Status, $"已连接直播间 {connection.RoomId}");

            using var live = CancellationTokenSource.CreateLinkedTokenSource(stop);
            var heartbeat = HeartbeatLoopAsync(socket, live.Token);
            try { await receive.ConfigureAwait(false); }
            finally
            {
                live.Cancel();
                try { await heartbeat.ConfigureAwait(false); }
                catch (OperationCanceledException) { }
            }
        }
        finally
        {
            lock (_gate) { if (ReferenceEquals(_socket, socket)) _socket = null; }
            socket.Abort();
            if (receive is not null)
            {
                try { await receive.ConfigureAwait(false); }
                catch (Exception) { /* The outer receive await reports genuine failures. */ }
            }
        }
    }

    private static byte[] AuthenticationPayload(BiliRoomConnection connection) =>
        JsonSerializer.SerializeToUtf8Bytes(new
        {
            uid = 0,
            roomid = connection.RoomId,
            protover = 3,
            platform = "web",
            type = 2,
            buvid = connection.Buvid,
            key = connection.Token
        });

    private BiliPacketCodec CreateCodec(TaskCompletionSource<int> authenticated)
    {
        var codec = new BiliPacketCodec();
        codec.AuthReply += code => authenticated.TrySetResult(code);
        codec.Heartbeat += () => Emit(Heartbeat);
        codec.Danmaku += message => Emit(Danmaku, message);
        return codec;
    }

    private static async Task HeartbeatLoopAsync(ClientWebSocket socket, CancellationToken token)
    {
        await SendPacketAsync(socket, 2, "{}"u8.ToArray(), token).ConfigureAwait(false);
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
            await SendPacketAsync(socket, 2, "{}"u8.ToArray(), token).ConfigureAwait(false);
    }

    private static async Task SendPacketAsync(ClientWebSocket socket, int operation, byte[] body, CancellationToken token)
    {
        var bytes = BiliPacketCodec.Encode(operation, body);
        await socket.SendAsync(bytes, WebSocketMessageType.Binary, true, token).ConfigureAwait(false);
    }

    private static async Task ReceiveLoopAsync(ClientWebSocket socket, BiliPacketCodec codec, CancellationToken token)
    {
        var buffer = new byte[16 * 1024];
        using var message = new MemoryStream();
        while (!token.IsCancellationRequested)
        {
            var part = await socket.ReceiveAsync(buffer, token).ConfigureAwait(false);
            if (part.MessageType == WebSocketMessageType.Close) return;
            if (part.MessageType != WebSocketMessageType.Binary) continue;
            if (message.Length + part.Count > MaxMessageSize) throw new InvalidDataException("弹幕消息过大");
            message.Write(buffer, 0, part.Count);
            if (!part.EndOfMessage) continue;
            codec.Parse(message.ToArray());
            message.SetLength(0);
        }
    }

    private static void Emit(Action? callback)
    {
        try { callback?.Invoke(); }
        catch (Exception) { /* Subscriber failures must not tear down the network loop. */ }
    }

    private static void Emit<T>(Action<T>? callback, T value)
    {
        try { callback?.Invoke(value); }
        catch (Exception) { /* Subscriber failures must not tear down the network loop. */ }
    }

    public async ValueTask DisposeAsync()
    {
        lock (_gate) _disposed = true;
        await StopAsync().ConfigureAwait(false);
        lock (_gate)
        {
            _stop?.Dispose();
            _stop = null;
        }
        _bootstrap.Dispose();
    }
}
