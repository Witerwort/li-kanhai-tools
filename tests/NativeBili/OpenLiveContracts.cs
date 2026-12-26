using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using LiKanhaiTools.Native.Bili;

internal static class OpenLiveContracts
{
    private const string Host = "wss://broadcastlv.chat.bilibili.com/sub";
    private const string Auth = "{\"test_handshake\":\"handshake-fixture\"}";
    private const string Key = "key-id-fixture";
    private const string Secret = "key-secret-fixture";
    private const string Code = "anchor-code-fixture";
    private const string Game = "game-id-fixture";
    private const string Viewer = "123";
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(5);

    internal static async Task RunAsync()
    {
        using var direct = BiliOpenLiveApi.DirectHandler();
        Require(!direct.AllowAutoRedirect && !direct.UseProxy && !direct.UseCookies &&
            direct.SslOptions.RemoteCertificateValidationCallback is null,
            "Production HTTPS and WSS handler disables redirects, proxy and cookies while preserving TLS certificate validation");
        string first = await SessionAsync(1001, false);
        string renamed = await SessionAsync(1001, true);
        string otherApp = await SessionAsync(1002, false);
        Require(first == renamed && first != otherApp && first != Viewer && !long.TryParse(first, out _),
            "Open ID is stable through reconnect and rename, scoped to the application, separate from legacy numeric UID");

        await RejectedAsync("ws://broadcastlv.chat.bilibili.com/sub", null, 42, 0, 1);
        await RejectedAsync("wss://broadcastlv.chat.bilibili.com.invalid/sub", null, 42, 0, 1);
        await RejectedAsync("wss://broadcastlv.chat.bilibili.com:444/sub", null, 42, 0, 1);
        await RejectedAsync(Host, null, 99, 0, 1);
        await RejectedAsync(Host, HttpRequestError.NameResolutionError, 42, 0, 0);
        await RejectedAsync(Host, HttpRequestError.SecureConnectionError, 42, 0, 0);
        await RejectedAsync(Host, null, 42, 0, 0, startStatus: HttpStatusCode.Redirect);
        await RejectedAsync(Host, null, 42, 0, 0, businessRejection: true);
        await RejectedAsync(Host, null, 42, 1, 1, authCode: -101);
        await CancellationAsync();
        await SocketAuthCancellationAsync();
        await RemoteEndAsync();
        GiftEvents();
        Console.WriteLine("PASS Open Live rejects insecure transport, room mismatch, DNS/TLS failure and rejected socket auth without exposing fixture credentials");
    }

    private static BiliOpenLiveCredentials Credentials(long appId) => new(appId, Key, Secret, Code);

    private static async Task<string> SessionAsync(long appId, bool renamed)
    {
        using var api = new OpenLiveHttp(Host);
        using var socket = new OpenLiveSocket();
        int connections = 0;
        int replies = 0;
        var messages = new ConcurrentQueue<BiliDanmakuMessage>();
        var delivered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var statuses = new ConcurrentQueue<string>();
        await using (var client = new BiliOpenLiveClient(api, (uri, _) =>
        {
            Require(uri.AbsoluteUri == Host, "Connect to the exact official URI returned by start");
            Interlocked.Increment(ref connections);
            return Task.FromResult<WebSocket>(socket);
        }, TimeSpan.FromMilliseconds(35)))
        {
            client.Status += statuses.Enqueue;
            client.Heartbeat += () => Interlocked.Increment(ref replies);
            client.Danmaku += message =>
            {
                messages.Enqueue(message);
                if (message.Text == "边界验证完毕") delivered.TrySetResult();
            };
            using var timeout = new CancellationTokenSource(Deadline);
            var start = client.StartAsync(Credentials(appId), 42, timeout.Token);
            await socket.AuthSeen.Task.WaitAsync(Deadline);
            await api.AppHeartbeatSeen.Task.WaitAsync(Deadline);
            Require(!start.IsCompleted && !socket.HeartbeatSeen.Task.IsCompleted,
                "Project heartbeat starts independently while socket delivery and heartbeat await official auth");
            socket.Push(5, Danmaku(42, Viewer, "身份待核", "授权前禁收", "pre-auth"));
            socket.Push(8, "{\"code\":0}");
            await start.WaitAsync(Deadline);
            await socket.HeartbeatSeen.Task.WaitAsync(Deadline);
            socket.Push(3, "");
            socket.Push(5, Danmaku(43, Viewer, "同名", "错房禁收", "wrong-room"));
            socket.Push(5, Danmaku(42, Viewer, renamed ? "改名" : "同名", "查询五维：赵云", "valid"));
            socket.Push(5, Danmaku(42, "distinct-open-id", renamed ? "改名" : "同名", "边界验证完毕", "done"));
            await delivered.Task.WaitAsync(Deadline);
            Require(Volatile.Read(ref replies) > 0, "Socket heartbeat response enters existing heartbeat callback");
            await Task.WhenAll(client.DisposeAsync().AsTask(), client.DisposeAsync().AsTask()).WaitAsync(Deadline);
            socket.Push(5, Danmaku(42, Viewer, "已断开", "旧连接禁收", "post-end"));
        }
        var rows = messages.ToArray();
        Require(connections == 1 && rows.Length == 2 && rows[0].Text == "查询五维：赵云"
            && rows[0].UserName == (renamed ? "改名" : "同名") && rows[0].UserId is not null
            && rows[1].UserId is not null && rows[0].UserId != rows[1].UserId,
            "Forward query fields, drop other-room messages and keep identical display names separate");
        var requests = api.Requests.ToArray();
        Require(requests[0].Path == "/v2/app/start" && requests[^1].Path == "/v2/app/end" &&
            requests.Count(request => request.Path == "/v2/app/end") == 1 &&
            requests.Any(request => request.Path == "/v2/app/heartbeat"), "Start, application heartbeat and exactly one end");
        using var startBody = JsonDocument.Parse(requests[0].Body);
        Require(startBody.RootElement.GetProperty("app_id").GetInt64() == appId &&
            startBody.RootElement.GetProperty("code").GetString() == Code, "Start uses the selected App ID and anchor authorization");
        Require(requests[0].IsSigned && requests[^1].IsSigned, "API start and end carry authentication headers");
        using var endBody = JsonDocument.Parse(requests[^1].Body);
        Require(endBody.RootElement.GetProperty("app_id").GetInt64() == appId &&
            endBody.RootElement.GetProperty("game_id").GetString() == Game, "End retires the issued game ID");
        EnsureRedacted(statuses.Append(Credentials(appId).ToString() ?? ""));
        Console.WriteLine("PASS Open Live start, server handshake, two heartbeats, same-room forwarding and end");
        return rows[0].UserId!;
    }

    private static async Task RejectedAsync(string host, HttpRequestError? error, long room,
        int expectedConnections, int expectedEnds, int? authCode = null,
        HttpStatusCode? startStatus = null, bool businessRejection = false)
    {
        using var api = new OpenLiveHttp(host, error, startStatus, businessRejection);
        using var socket = new OpenLiveSocket();
        if (authCode.HasValue) socket.Push(8, JsonSerializer.Serialize(new { code = authCode.Value }));
        int connections = 0;
        using var timeout = new CancellationTokenSource(Deadline);
        var diagnostics = new ConcurrentQueue<string>();
        await using (var client = new BiliOpenLiveClient(api, (_, _) =>
        {
            Interlocked.Increment(ref connections);
            return Task.FromResult<WebSocket>(socket);
        }, TimeSpan.FromMilliseconds(35)))
        {
            client.Status += diagnostics.Enqueue;
            Exception? failure = null;
            try { await client.StartAsync(Credentials(1001), room, timeout.Token).WaitAsync(Deadline); }
            catch (Exception exception) { failure = exception; }
            Require(failure is not null and not OperationCanceledException and not TimeoutException,
                "Rejection must happen before the test deadline");
            diagnostics.Enqueue(failure!.ToString());
        }
        Require(connections == expectedConnections && api.Requests.Count(request => request.Path == "/v2/app/end") == expectedEnds,
            "Fail closed and retire only an already-created application session");
        EnsureRedacted(diagnostics);
    }

    private static async Task CancellationAsync()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var endpoint = new OpenLiveHttp(Host, startRelease: release.Task);
        using var cancellation = new CancellationTokenSource(Deadline);
        int sockets = 0;
        await using (var client = new BiliOpenLiveClient(endpoint, (_, _) =>
        {
            Interlocked.Increment(ref sockets);
            throw new InvalidOperationException("Unexpected socket after cancellation");
        }))
        {
            Task started = client.StartAsync(Credentials(1001), null, cancellation.Token);
            try
            {
                await endpoint.StartSeen.Task.WaitAsync(Deadline);
                cancellation.Cancel();
            }
            finally { release.TrySetResult(); }
            try
            {
                await started.WaitAsync(Deadline);
                throw new InvalidOperationException("Canceled start was reported ready");
            }
            catch (OperationCanceledException) { }
        }
        Require(sockets == 0 && endpoint.Requests.Select(request => request.Path)
            .SequenceEqual(["/v2/app/start", "/v2/app/end"]),
            "If a game ID arrives after cancellation, end it exactly once without starting a socket or heartbeat");
    }

    private static async Task SocketAuthCancellationAsync()
    {
        using var endpoint = new OpenLiveHttp(Host);
        using var socket = new OpenLiveSocket();
        using var cancellation = new CancellationTokenSource(Deadline);
        var statuses = new ConcurrentQueue<string>();
        await using (var client = new BiliOpenLiveClient(endpoint, (_, _) => Task.FromResult<WebSocket>(socket)))
        {
            client.Status += statuses.Enqueue;
            Task started = client.StartAsync(Credentials(1001), null, cancellation.Token);
            await socket.AuthSeen.Task.WaitAsync(Deadline);
            cancellation.Cancel();
            try
            {
                await started.WaitAsync(Deadline);
                throw new InvalidOperationException("Canceled authorization was reported ready");
            }
            catch (OperationCanceledException) { }
        }
        var routes = endpoint.Requests.Select(request => request.Path).ToArray();
        Require(!statuses.Any(status => status.Contains("已连接", StringComparison.Ordinal)) &&
            !socket.HeartbeatSeen.Task.IsCompleted && routes[0] == "/v2/app/start" &&
            routes[^1] == "/v2/app/end" && routes.Count(path => path == "/v2/app/end") == 1,
            "Cancellation while awaiting op8 retires the obtained game ID and never publishes ready or enters socket heartbeat");
    }

    private static async Task RemoteEndAsync()
    {
        using var endpoint = new OpenLiveHttp(Host);
        using var socket = new OpenLiveSocket();
        var seen = new ConcurrentQueue<string>();
        var firstDispatch = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var statuses = new ConcurrentQueue<string>();
        using var timeout = new CancellationTokenSource(Deadline);
        await using (var client = new BiliOpenLiveClient(endpoint, (_, _) => Task.FromResult<WebSocket>(socket)))
        {
            client.Status += status =>
            {
                statuses.Enqueue(status);
                if (status.Contains("已断开", StringComparison.Ordinal)) ended.TrySetResult();
            };
            client.Danmaku += message =>
            {
                seen.Enqueue(message.Text);
                if (message.Text == "当前会话仍在") firstDispatch.TrySetResult();
            };
            socket.Push(8, "{\"code\":0}");
            await client.StartAsync(Credentials(1001), 42, timeout.Token).WaitAsync(Deadline);
            socket.Push(5, EndEvent("other-game"));
            socket.Push(5, Danmaku(42, Viewer, "房间测试", "当前会话仍在", "alive"));
            await firstDispatch.Task.WaitAsync(Deadline);
            socket.Push(5, EndEvent(Game));
            socket.Push(5, Danmaku(42, Viewer, "房间测试", "远端结束禁收", "remote-ended"));
            await ended.Task.WaitAsync(Deadline);
        }
        Require(seen.SequenceEqual(["当前会话仍在"]) &&
            statuses.Any(status => status.Contains("已结束", StringComparison.Ordinal)) &&
            !endpoint.Requests.Any(request => request.Path == "/v2/app/end"),
            "Only the matching remote end terminates current session, publishes a reason and blocks subsequent messages");
        EnsureRedacted(statuses);
    }

    private static string EndEvent(string gameId) => JsonSerializer.Serialize(new
    {
        cmd = "LIVE_OPEN_PLATFORM_INTERACTION_END",
        data = new { game_id = gameId, timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds() }
    });

    private static void GiftEvents()
    {
        var now = DateTimeOffset.UtcNow;
        var codec = new BiliOpenLiveEvents(1001, 42);
        BiliDanmakuMessage? Gift(string id, long room = 42, bool paid = true, long actual = 250,
            int count = 1, bool combo = false, bool blind = false, string? sender = Viewer)
        {
            var frame = JsonSerializer.SerializeToUtf8Bytes(new
            {
                cmd = "LIVE_OPEN_PLATFORM_SEND_GIFT",
                data = new { room_id = room, open_id = sender, uname = "礼物测试", msg_id = id, paid,
                    gift_num = count, gift_id = 51, gift_name = "合成礼物", price = 2000, r_price = actual,
                    combo_gift = combo, blind_gift = new { status = blind }, timestamp = now.ToUnixTimeSeconds() }
            });
            return codec.Parse(frame, now);
        }
        var valid = Gift("confirmed-gift");
        Require(valid is { GiftId: not null, GiftCount: 1, GiftValue: 250, UserId: not null, Cumulative: false },
            "A confirmed ordinary gift forwards actual paid value, quantity and verified sender");
        var sameAccount = codec.Parse(Encoding.UTF8.GetBytes(Danmaku(42, Viewer, "不同显示名", "查询积分", "gift-owner")), now);
        Require(sameAccount?.UserId == valid?.UserId, "Gift and query reach the same verified ledger account");
        var otherRoom = new BiliOpenLiveEvents(1001, 43);
        Require(otherRoom.Parse(Encoding.UTF8.GetBytes(Danmaku(43, Viewer, "新房间", "查询积分", "other-room")), now)
            ?.UserId == valid?.UserId, "Moving rooms under the same application keeps the verified account");
        Require(Gift("confirmed-gift") is null && Gift("free", paid: false) is null &&
            Gift("zero", actual: 0) is null && Gift("combo", combo: true) is null &&
            Gift("blind", blind: true) is null && Gift("multi", count: 2) is null &&
            Gift("wrong-room", room: 43) is null && Gift("anonymous", sender: null) is null &&
            codec.Parse(Encoding.UTF8.GetBytes(Danmaku(42, "", "无身份", "查询积分", "no-id")), now) is null,
            "Drop duplicate, free, unverified, ambiguous, wrong-room and unidentified events");
        Console.WriteLine("PASS Open Live actual-value gifts and identity, rejecting duplicate or ambiguous events");
    }

    private static string Danmaku(long room, string openId, string displayName, string message, string id) =>
        JsonSerializer.Serialize(new
        {
            cmd = "LIVE_OPEN_PLATFORM_DM",
            data = new { room_id = room, open_id = openId, uname = displayName, msg = message, msg_id = id,
                timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds() }
        });

    private static void EnsureRedacted(IEnumerable<string> diagnostics)
    {
        foreach (string text in diagnostics)
            foreach (string canary in new[] { Key, Secret, Code, Game, "handshake-fixture", "sign-fixture" })
                Require(!text.Contains(canary, StringComparison.Ordinal), "Diagnostic contains private session material");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class OpenLiveHttp(string host, HttpRequestError? failure = null, HttpStatusCode? startStatus = null,
        bool businessRejection = false, Task? startRelease = null) : HttpMessageHandler
    {
        public ConcurrentQueue<(string Path, string Body, bool IsSigned)> Requests { get; } = new();
        public TaskCompletionSource StartSeen { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource AppHeartbeatSeen { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri;
            Require(request.Method == HttpMethod.Post && uri is { Scheme: "https", Host: "live-open.biliapi.com" },
                "Official API receives HTTPS POST only");
            var path = uri!.AbsolutePath;
            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            Requests.Enqueue((path, body, request.Headers.Contains("Authorization") &&
                request.Headers.TryGetValues("x-bili-accesskeyid", out var values) && values.SequenceEqual([Key])));
            if (failure.HasValue)
                throw new HttpRequestException(failure.Value, $"{Key} {Secret} {Code} {Auth} {Game} sign-fixture");
            if (path == "/v2/app/start")
            {
                StartSeen.TrySetResult();
                if (startRelease is not null) await startRelease.WaitAsync(cancellationToken);
                if (startStatus.HasValue)
                {
                    var redirected = new HttpResponseMessage(startStatus.Value);
                    redirected.Headers.Location = new Uri("https://not-official.invalid/path");
                    return redirected;
                }
                if (businessRejection)
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(JsonSerializer.Serialize(new
                        {
                            code = -101,
                            message = $"{Key} {Secret} {Code} {Auth} {Game} sign-fixture"
                        }))
                    };
            }
            if (path == "/v2/app/heartbeat")
            {
                using var heartbeat = JsonDocument.Parse(body);
                Require(heartbeat.RootElement.GetProperty("game_id").GetString() == Game, "Heartbeat uses the issued game ID");
                AppHeartbeatSeen.TrySetResult();
            }
            Require(path is "/v2/app/start" or "/v2/app/heartbeat" or "/v2/app/end", "Unexpected official API route");
            var response = path == "/v2/app/start"
                ? JsonSerializer.Serialize(new { code = 0, data = new { game_info = new { game_id = Game },
                    anchor_info = new { room_id = 42 }, websocket_info = new { auth_body = Auth, wss_link = new[] { host } } } })
                : "{\"code\":0,\"data\":{}}";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(response, Encoding.UTF8, "application/json") };
        }
    }

    private sealed class OpenLiveSocket : WebSocket
    {
        private readonly Channel<byte[]> _incoming = Channel.CreateUnbounded<byte[]>();
        private WebSocketState _state = WebSocketState.Open;
        public TaskCompletionSource AuthSeen { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource HeartbeatSeen { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override WebSocketCloseStatus? CloseStatus => null;
        public override string? CloseStatusDescription => null;
        public override WebSocketState State => _state;
        public override string? SubProtocol => null;

        public void Push(int operation, string payload) =>
            Require(_incoming.Writer.TryWrite(BiliPacketCodec.Encode(operation, Encoding.UTF8.GetBytes(payload))),
                "Queue synthetic packet");

        public override async Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancellationToken)
        {
            var packet = await _incoming.Reader.ReadAsync(cancellationToken);
            packet.AsSpan().CopyTo(buffer.AsSpan());
            return new WebSocketReceiveResult(packet.Length, WebSocketMessageType.Binary, true);
        }

        public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType messageType, bool endOfMessage,
            CancellationToken cancellationToken)
        {
            var bytes = buffer.AsSpan();
            Require(messageType == WebSocketMessageType.Binary && endOfMessage && bytes.Length >= 16 &&
                BinaryPrimitives.ReadInt32BigEndian(bytes) == bytes.Length, "Send a complete binary protocol frame");
            int operation = BinaryPrimitives.ReadInt32BigEndian(bytes[8..]);
            if (operation == 7)
            {
                Require(BinaryPrimitives.ReadInt16BigEndian(bytes[6..]) == 1 &&
                    bytes[16..].SequenceEqual(Encoding.UTF8.GetBytes(Auth)), "Use the official handshake version and server auth_body verbatim");
                AuthSeen.TrySetResult();
            }
            else
            {
                Require(operation == 2, "Only socket auth and heartbeat operations expected");
                HeartbeatSeen.TrySetResult();
            }
            return Task.CompletedTask;
        }

        public override Task CloseAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken)
        {
            _state = WebSocketState.Closed;
            return Task.CompletedTask;
        }

        public override Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken) =>
            CloseAsync(closeStatus, statusDescription, cancellationToken);

        public override void Abort() => _state = WebSocketState.Aborted;
        public override void Dispose() => _state = WebSocketState.Closed;
    }
}
