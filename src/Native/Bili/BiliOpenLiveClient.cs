using System.Diagnostics;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace LiKanhaiTools.Native.Bili;

internal sealed class BiliOpenLiveClient : IAsyncDisposable
{
    private const int MaxFrame = 8 * 1024 * 1024;
    private readonly HttpClient _http;
    private readonly BiliOpenLiveApi _api;
    private readonly TimeSpan _heartbeatInterval;
    private readonly Func<Uri, CancellationToken, Task<WebSocket>> _connect;
    private readonly BiliOpenLiveReplay _replay;
    private readonly object _gate = new();
    private readonly CancellationTokenSource _stop = new();
    private Task? _session;
    private Task? _disposal;
    private bool _endFailed;
    private volatile bool _running;

    public BiliOpenLiveClient() : this(BiliOpenLiveApi.DirectHandler(), ConnectSocketAsync) { }
    public BiliOpenLiveClient(BiliOpenLiveReplay replay) : this(BiliOpenLiveApi.DirectHandler(), ConnectSocketAsync,
        replay: replay) { }

    internal BiliOpenLiveClient(HttpMessageHandler http, Func<Uri, CancellationToken, Task<WebSocket>> connect,
        TimeSpan? heartbeatInterval = null, BiliOpenLiveReplay? replay = null)
    {
        _http = new HttpClient(http);
        _api = new BiliOpenLiveApi(_http);
        _connect = connect;
        _heartbeatInterval = heartbeatInterval ?? TimeSpan.FromSeconds(20);
        _replay = replay ?? new BiliOpenLiveReplay();
    }

    public event Action<string>? Status;
    public event Action<BiliDanmakuMessage>? Danmaku;
    public event Action? Heartbeat;
    public bool IsRunning => _running;

    public Task StartAsync(BiliOpenLiveCredentials credentials, long? expectedRoom,
        CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (_disposal is not null || _session is not null)
                throw new InvalidOperationException("请新建主播授权连接。");
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _session = Task.Run(() => RunAsync(credentials, expectedRoom, ready, cancellationToken));
            return ready.Task;
        }
    }

    private async Task RunAsync(BiliOpenLiveCredentials credentials, long? expectedRoom,
        TaskCompletionSource ready, CancellationToken cancellationToken)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token, cancellationToken);
        CancellationToken token = lifetime.Token;
        string? gameId = null;
        string? failure = null;
        try
        {
            // Recover a game_id returned after a user disconnects so the issued project can be ended.
            token.ThrowIfCancellationRequested();
            JsonElement start = await _api.PostAsync("start", new { app_id = credentials.AppId, code = credentials.AnchorCode },
                credentials, CancellationToken.None).ConfigureAwait(false);
            gameId = Field(Field(start, "game_info"), "game_id").GetString();
            if (string.IsNullOrWhiteSpace(gameId) || gameId.Length > 512)
            {
                gameId = null;
                throw BiliOpenLiveApi.BadResponse();
            }
            token.ThrowIfCancellationRequested();
            long room = Field(Field(start, "anchor_info"), "room_id").GetInt64();
            if (room <= 0) throw BiliOpenLiveApi.BadResponse();
            if (expectedRoom is { } expected && room != expected)
                throw new BiliOpenLiveException("授权房间与填写的直播间号不一致，请核对直播间长号。");
            var websocket = Field(start, "websocket_info");
            string? auth = Field(websocket, "auth_body").GetString();
            if (string.IsNullOrWhiteSpace(auth) || auth.Length > 16 * 1024) throw BiliOpenLiveApi.BadResponse();
            using var project = CancellationTokenSource.CreateLinkedTokenSource(token);
            Task connection = ConnectAndReceiveAsync(Field(websocket, "wss_link"), auth, room, credentials.AppId, gameId,
                ready, project.Token);
            Task heartbeat = ProjectHeartbeatAsync(credentials, gameId, project.Token);
            await UntilFirstEndsAsync(connection, heartbeat, project).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (BiliOpenLiveEndedException)
        {
            gameId = null;
            failure = "B 站已结束互动项目，请重新授权连接。";
        }
        catch (BiliOpenLiveException error) { failure = error.Message; }
        catch (Exception)
        {
            failure = "连接 B 站开放平台失败，请检查网络或稍后重试。";
        }
        finally
        {
            _running = false;
            if (gameId is not null)
            {
                try
                {
                    await _api.PostAsync("end", new { app_id = credentials.AppId, game_id = gameId }, credentials,
                        CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception)
                {
                    _endFailed = true;
                    const string endFailure = "B 站未确认互动项目结束，心跳已停止，请稍后重试连接。";
                    failure = failure is null ? endFailure : failure + " " + endFailure;
                }
            }
            if (!ready.Task.IsCompleted)
            {
                if (failure is not null) ready.TrySetException(new BiliOpenLiveException(failure));
                else ready.TrySetCanceled(token);
            }
            else if (!token.IsCancellationRequested)
            {
                if (failure is not null) Status?.Invoke("连接失败：" + failure);
                Status?.Invoke("已断开");
            }
        }
    }

    private async Task ConnectAndReceiveAsync(JsonElement links, string auth, long room, long appId, string gameId,
        TaskCompletionSource ready, CancellationToken token)
    {
        using WebSocket socket = await OpenSocketAsync(links, token).ConfigureAwait(false);
        using var connected = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var authTimeout = CancellationTokenSource.CreateLinkedTokenSource(connected.Token);
        authTimeout.CancelAfter(TimeSpan.FromSeconds(8));
        bool authenticated = false;
        long lastHeartbeat = Stopwatch.GetTimestamp();
        var events = new BiliOpenLiveEvents(appId, room, _replay, gameId);
        var codec = new BiliPacketCodec
        {
            OpenLiveCommand = json =>
            {
                if (authenticated && !connected.IsCancellationRequested &&
                    events.Parse(json, DateTimeOffset.Now) is { } message) Danmaku?.Invoke(message);
            },
        };
        codec.AuthReply += code =>
        {
            if (authenticated || connected.IsCancellationRequested) return;
            if (code != 0) throw new BiliOpenLiveException("B 站直播长连接授权失败，请重新输入主播身份码。");
            authenticated = true;
            _running = true;
            Interlocked.Exchange(ref lastHeartbeat, Stopwatch.GetTimestamp());
            authTimeout.CancelAfter(Timeout.InfiniteTimeSpan);
            Status?.Invoke("已连接直播间（B站主播授权）");
            ready.TrySetResult();
        };
        codec.Heartbeat += () =>
        {
            if (!authenticated || connected.IsCancellationRequested) return;
            Interlocked.Exchange(ref lastHeartbeat, Stopwatch.GetTimestamp());
            Heartbeat?.Invoke();
        };
        byte[] authBody = Encoding.UTF8.GetBytes(auth);
        byte[] authPacket = BiliPacketCodec.Encode(7, authBody);
        try
        {
            await socket.SendAsync(authPacket.AsMemory(), WebSocketMessageType.Binary, true, authTimeout.Token)
                .ConfigureAwait(false);
        }
        finally
        {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(authBody);
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(authPacket);
        }
        Task receive = ReceiveAsync(socket, codec, authTimeout.Token);
        Task heartbeat = SocketHeartbeatAsync(socket, ready.Task, () => Interlocked.Read(ref lastHeartbeat),
            connected.Token);
        await UntilFirstEndsAsync(receive, heartbeat, connected).ConfigureAwait(false);
    }

    private static async Task UntilFirstEndsAsync(Task left, Task right, CancellationTokenSource lifetime)
    {
        Task completed = await Task.WhenAny(left, right).ConfigureAwait(false);
        lifetime.Cancel();
        try { await completed.ConfigureAwait(false); }
        finally
        {
            try { await (completed == right ? left : right).ConfigureAwait(false); }
            catch (Exception) when (lifetime.IsCancellationRequested) { }
        }
    }

    private static async Task ReceiveAsync(WebSocket socket, BiliPacketCodec codec, CancellationToken token)
    {
        var buffer = new byte[8192];
        using var frame = new MemoryStream();
        while (true)
        {
            var part = await socket.ReceiveAsync(buffer.AsMemory(), token).ConfigureAwait(false);
            if (part.MessageType == WebSocketMessageType.Close)
                throw new BiliOpenLiveException("B 站已关闭直播长连接，请重新授权连接。");
            if (part.MessageType != WebSocketMessageType.Binary || frame.Length + part.Count > MaxFrame)
                throw new BiliOpenLiveException("B 站直播长连接返回了无效的数据。");
            frame.Write(buffer, 0, part.Count);
            if (!part.EndOfMessage) continue;
            codec.Parse(frame.GetBuffer().AsSpan(0, (int)frame.Length));
            frame.SetLength(0);
        }
    }

    private async Task SocketHeartbeatAsync(WebSocket socket, Task ready, Func<long> lastHeartbeat, CancellationToken token)
    {
        await ready.WaitAsync(token).ConfigureAwait(false);
        byte[] frame = BiliPacketCodec.Encode(2, ReadOnlySpan<byte>.Empty);
        using var tick = new PeriodicTimer(_heartbeatInterval);
        do
        {
            if (Stopwatch.GetElapsedTime(lastHeartbeat()) > TimeSpan.FromSeconds(55))
                throw new BiliOpenLiveException("直播长连接心跳超时，请重新授权连接。");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            await socket.SendAsync(frame.AsMemory(), WebSocketMessageType.Binary, true, timeout.Token).ConfigureAwait(false);
        }
        while (await tick.WaitForNextTickAsync(token).ConfigureAwait(false));
    }

    private async Task ProjectHeartbeatAsync(BiliOpenLiveCredentials credentials, string gameId, CancellationToken token)
    {
        using var tick = new PeriodicTimer(_heartbeatInterval);
        do
        {
            await _api.PostAsync("heartbeat", new { game_id = gameId }, credentials, token).ConfigureAwait(false);
        }
        while (await tick.WaitForNextTickAsync(token).ConfigureAwait(false));
    }

    private async Task<WebSocket> OpenSocketAsync(JsonElement links, CancellationToken token)
    {
        if (links.ValueKind != JsonValueKind.Array) throw BiliOpenLiveApi.BadResponse();
        foreach (var link in links.EnumerateArray().Take(4))
        {
            if (link.ValueKind != JsonValueKind.String || !TrySocketUri(link.GetString(), out var uri)) continue;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            try { return await _connect(uri!, timeout.Token).ConfigureAwait(false); }
            catch (Exception) when (!token.IsCancellationRequested) { }
        }
        token.ThrowIfCancellationRequested();
        throw new BiliOpenLiveException("无法连接 B 站官方直播长连接，请稍后重试。");
    }

    internal static bool TrySocketUri(string? input, out Uri? uri)
    {
        if (!Uri.TryCreate(input, UriKind.Absolute, out uri) || uri.Scheme != "wss" ||
            uri.HostNameType != UriHostNameType.Dns || uri.Port is not (443 or 2245) ||
            uri.AbsolutePath != "/sub" || uri.UserInfo.Length != 0 || uri.Query.Length != 0 ||
            uri.Fragment.Length != 0 || input!.Contains('@') || input.Contains('\\')) return false;

        const string domain = ".chat.bilibili.com";
        string host = uri.IdnHost;
        if (!host.EndsWith(domain, StringComparison.Ordinal)) return false;
        string label = host[..^domain.Length];
        return label.Length is > 0 and <= 63 && char.IsAsciiLetterOrDigit(label[0]) &&
            char.IsAsciiLetterOrDigit(label[^1]) && label.All(ch => char.IsAsciiLetterOrDigit(ch) || ch == '-');
    }

    private static async Task<WebSocket> ConnectSocketAsync(Uri uri, CancellationToken token)
    {
        var socket = new ClientWebSocket();
        try
        {
            using var invoker = new HttpMessageInvoker(BiliOpenLiveApi.DirectHandler());
            await socket.ConnectAsync(uri, invoker, token).ConfigureAwait(false);
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private static JsonElement Field(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var value) ? value
            : throw BiliOpenLiveApi.BadResponse();

    public ValueTask DisposeAsync()
    {
        lock (_gate) return new ValueTask(_disposal ??= DisposeCoreAsync());
    }

    private async Task DisposeCoreAsync()
    {
        _stop.Cancel();
        try
        {
            if (_session is { } session) await session.ConfigureAwait(false);
        }
        finally
        {
            _http.Dispose();
            _stop.Dispose();
        }
    }

    public bool EndUnconfirmed => _endFailed;
}
