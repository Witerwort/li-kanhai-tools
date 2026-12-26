using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace LiKanhaiTools.Native.Bili;

// Confined to one desktop dispatcher. The browser owns authentication and the socket.
internal sealed class BiliWebSession(long room) : IDisposable
{
    private const int MaxFrameMessages = 512;
    private const int MaxReplayIds = 32768;
    private static readonly TimeSpan Freshness = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan SenderClockLead = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan HeartbeatTimeout = TimeSpan.FromSeconds(75);
    private readonly HashSet<(string? GiftSender, string Id)> _seen = [];
    private readonly Queue<((string? GiftSender, string Id) Key, DateTimeOffset SeenAt)> _replayOrder = [];
    private bool _onRoom;
    private bool _onLoginPage;
    private bool _disposed;
    private bool _roomLoadedAfterLogin;
    private bool _loginConfirmed;
    private string? _socket;
    private DateTimeOffset? _authorizedAt;
    private DateTimeOffset? _armedAt;
    private DateTimeOffset? _lastHeartbeat;

    public bool IsConnected => _authorizedAt.HasValue;
    public bool IsReceiving => IsConnected && _armedAt.HasValue;
    public bool NeedsReload { get; private set; }

    internal static bool TryParseRoom(string? input, out long room)
    {
        var value = input?.Trim();
        return BiliRoomId.TryParse(value, out room) &&
            (value!.All(char.IsAsciiDigit) || IsRoomPage(value, room));
    }

    internal static bool IsRoomPage(string? url, long room)
    {
        if (room <= 0 || !TryHttps(url, "live.bilibili.com", out var uri)) return false;
        string path = "/" + room.ToString(CultureInfo.InvariantCulture);
        string raw = url!.Split('?', '#')[0];
        int slash = raw.IndexOf('/', "https://".Length);
        return slash >= 0 && uri!.AbsolutePath == raw[slash..] &&
            (uri.AbsolutePath == path || uri.AbsolutePath == path + "/");
    }

    internal static bool IsLoginPage(string? url) => TryHttps(url, "passport.bilibili.com", out _);

    private static bool TryHttps(string? url, string host, out Uri? page) =>
        Uri.TryCreate(url, UriKind.Absolute, out page) && page.Scheme == "https" &&
        page.IdnHost == host && page.IsDefaultPort && page.UserInfo.Length == 0 &&
        url!.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && !url.Contains('\\') &&
        !url.Split('?', '#')[0].Contains('@');

    internal static async Task<long> ResolveRoomAsync(long requested, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        using var handler = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false };
        using var http = new HttpClient(handler);
        string id = requested.ToString(CultureInfo.InvariantCulture);
        using var response = await http.GetAsync($"https://api.live.bilibili.com/room/v1/Room/get_info?room_id={id}",
            HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
        var bytes = new byte[32 * 1024];
        int count = await stream.ReadAtLeastAsync(bytes, bytes.Length, false, timeout.Token);
        if (count == bytes.Length || !TryReadRoomId(Encoding.UTF8.GetString(bytes, 0, count), requested, out long verified))
            throw new InvalidDataException("B 站未返回可核对的直播间号。");
        return verified;
    }

    internal static bool TryReadRoomId(string json, long requested, out long room)
    {
        room = 0;
        if (requested <= 0) return false;
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("code", out var code) ||
                code.ValueKind != JsonValueKind.Number || !code.TryGetInt32(out int result) || result != 0 ||
                !root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object ||
                !data.TryGetProperty("room_id", out var canonical) || canonical.ValueKind != JsonValueKind.Number ||
                !canonical.TryGetInt64(out long actual) || actual <= 0) return false;
            if (actual != requested && (!data.TryGetProperty("short_id", out var alias) ||
                alias.ValueKind != JsonValueKind.Number || !alias.TryGetInt64(out long shortId) || shortId != requested))
                return false;
            room = actual;
            return true;
        }
        catch (JsonException) { return false; }
    }

    public void Navigate(string? url, bool afterLoginReload = false)
    {
        _onRoom = !_disposed && IsRoomPage(url, room);
        _onLoginPage = !_disposed && IsLoginPage(url);
        _roomLoadedAfterLogin = _onRoom && afterLoginReload;
        NeedsReload = false;
        ResetSocket();
    }

    private bool OnRoom(string? page) => !_disposed && _onRoom && IsRoomPage(page, room);

    public void SocketCreated(string? page, string? socketId, string? socketUrl, string? initiator = null)
    {
        if (!OnRoom(page) || NeedsReload || string.IsNullOrEmpty(socketId) || socketId.Length > 128 ||
            socketUrl is null or { Length: > 1024 } || !BiliOpenLiveClient.TrySocketUri(socketUrl, out _) ||
            socketUrl.IndexOf('/', "wss://".Length) != socketUrl.Length - "/sub".Length ||
            !IsRoomInitiator(initiator)) return;
        if (_socket is null) _socket = socketId;
        else if (_socket != socketId) RequireReload();
    }

    private bool IsRoomInitiator(string? source)
    {
        // The browser sometimes reports an unknown initiator. Top-level navigation and the unique
        // socket still delimit observation. When the browser knows the initiator, reject foreign sources.
        if (string.IsNullOrEmpty(source)) return true;
        if (!Uri.TryCreate(source, UriKind.Absolute, out var script) ||
            !TryHttps(source, script.IdnHost, out _) || IsLoginPage(source)) return false;
        if (BiliRoomId.TryParse(source, out _)) return IsRoomPage(source, room);
        return script.IdnHost.EndsWith(".bilibili.com", StringComparison.Ordinal) ||
            script.IdnHost.EndsWith(".hdslb.com", StringComparison.Ordinal);
    }

    public void SocketClosed(string? socketId)
    {
        if (_socket is not null && socketId == _socket) ResetSocket();
    }

    public bool MatchesSocket(string? page, string? socketId) =>
        OnRoom(page) && !NeedsReload && _socket is not null && socketId == _socket;

    // A true result on the initial room revokes the guest socket and requests a new document.
    public bool ApplyLoginCheck(string? page, bool? isLoggedIn, DateTimeOffset now)
    {
        if (_onLoginPage && IsLoginPage(page) && isLoggedIn == true)
        {
            _onLoginPage = false;
            return true;
        }
        if (!OnRoom(page) || isLoggedIn is null) return false;
        if (isLoggedIn == false)
        {
            if (_roomLoadedAfterLogin) ResetSocket();
            _roomLoadedAfterLogin = false;
            return false;
        }
        if (!_roomLoadedAfterLogin)
        {
            _onRoom = false;
            ResetSocket();
            return true;
        }
        if (!NeedsReload && !CheckTimeout(now))
        {
            _loginConfirmed = true;
            ArmWhenReady(now);
        }
        return false;
    }

    private void ArmWhenReady(DateTimeOffset now)
    {
        if (_loginConfirmed && IsConnected) _armedAt ??= now;
    }

    public bool CheckTimeout(DateTimeOffset now)
    {
        if (_lastHeartbeat is not { } heartbeat || now - heartbeat <= HeartbeatTimeout) return false;
        RequireReload();
        return true;
    }

    public IReadOnlyList<BiliDanmakuMessage> Receive(string? page, string? socketId, ReadOnlySpan<byte> bytes,
        DateTimeOffset now)
    {
        if (!MatchesSocket(page, socketId) || CheckTimeout(now)) return [];
        bool receiving = IsReceiving;
        int? auth = null;
        bool repeatedAuth = false, heartbeat = false, overflow = false;
        var messages = new List<BiliDanmakuMessage>();
        var codec = new BiliPacketCodec { ExpansionBudget = 8 * 1024 * 1024, ExpectedRoom = room };
        codec.AuthReply += code =>
        {
            repeatedAuth |= auth.HasValue;
            auth = code;
        };
        codec.Heartbeat += () => heartbeat = true;
        if (receiving)
            codec.Danmaku += message =>
            {
                if (messages.Count < MaxFrameMessages) messages.Add(message);
                else overflow = true;
            };
        try { codec.Parse(bytes); }
        catch (Exception error) when (error is IOException or InvalidDataException or JsonException or InvalidOperationException)
        {
            RequireReload();
            return [];
        }
        if (overflow || repeatedAuth || auth.HasValue && (auth != 0 || IsConnected))
        {
            RequireReload();
            return [];
        }
        if (auth == 0)
        {
            _authorizedAt = _lastHeartbeat = now;
            ArmWhenReady(now);
            return [];
        }
        if (IsConnected && heartbeat) _lastHeartbeat = now;
        if (_authorizedAt is not { } authorized || _armedAt is not { } armed) return [];

        while (_replayOrder.TryPeek(out var first) && now - first.SeenAt > Freshness)
            _seen.Remove(_replayOrder.Dequeue().Key);
        var accepted = new List<BiliDanmakuMessage>();
        foreach (var message in messages)
        {
            TimeSpan clockLead = message.GiftId is null ? SenderClockLead : TimeSpan.Zero;
            if (message.SentAt is not { } sent || sent <= authorized || sent <= armed ||
                sent - now > clockLead || now - sent > Freshness || message.UserName.Length > 512 ||
                message.Text.Length is 0 or > 2000 || message.Text.Contains('\0')) continue;
            string? id = message.GiftId ?? message.MessageId;
            string? giftSender = message.GiftId is not null ? message.UserId : null;
            if (id is null || (message.GiftId is not null && giftSender is null) || _seen.Count >= MaxReplayIds) continue;
            var key = (giftSender, id);
            if (!_seen.Add(key)) continue;
            _replayOrder.Enqueue((key, now));
            accepted.Add(message with { ReceivedAt = now });
        }
        return accepted;
    }

    public void RequireReload()
    {
        if (_disposed) return;
        ResetSocket();
        NeedsReload = true;
    }

    private void ResetSocket()
    {
        _socket = null;
        _authorizedAt = _lastHeartbeat = null;
        _armedAt = null;
        _loginConfirmed = false;
    }

    public void Dispose()
    {
        _disposed = true;
        Navigate(null);
        _seen.Clear();
        _replayOrder.Clear();
    }
}
