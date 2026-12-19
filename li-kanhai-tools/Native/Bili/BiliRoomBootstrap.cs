using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LiKanhaiTools.Native.Bili;

internal sealed record BiliRoomConnection(long RoomId, string Token, string Buvid, IReadOnlyList<Uri> Hosts);

/// <summary>Fetches the room identity, WBI key, and current token/host list before opening WebSocket.</summary>
internal sealed class BiliRoomBootstrap : IDisposable
{
    public const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/120 Safari/537.36";
    private static readonly int[] KeyOrder =
    [
        46, 47, 18, 2, 53, 8, 23, 32, 15, 50, 10, 31, 58, 3, 45, 35,
        27, 43, 5, 49, 33, 9, 42, 19, 29, 28, 14, 39, 12, 38, 41, 13
    ];

    private readonly CookieContainer _cookies = new();
    private readonly HttpClient _http;

    public BiliRoomBootstrap()
    {
        _http = new HttpClient(new HttpClientHandler { CookieContainer = _cookies })
        {
            Timeout = TimeSpan.FromSeconds(12)
        };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
    }

    public async Task<BiliRoomConnection> GetAsync(long requestedRoomId, CancellationToken token)
    {
        if (requestedRoomId <= 0) throw new ArgumentOutOfRangeException(nameof(requestedRoomId));
        // Guest identity is session local. No login cookie or account token is stored.
        try
        {
            using var _ = await _http.GetAsync("https://www.bilibili.com/", token);
        }
        catch (HttpRequestException) { }
        catch (TaskCanceledException) when (!token.IsCancellationRequested) { }
        var buvid = _cookies.GetCookies(new Uri("https://www.bilibili.com/"))["buvid3"]?.Value ?? string.Empty;

        using var room = await GetJsonAsync(
            $"https://api.live.bilibili.com/room/v1/Room/get_info?room_id={requestedRoomId}", token);
        var roomData = RequireSuccess(room.RootElement).GetProperty("data");
        var realRoomId = roomData.GetProperty("room_id").GetInt64();
        if (realRoomId <= 0) throw new BiliFatalException("直播间号无效");

        using var nav = await GetJsonAsync("https://api.bilibili.com/x/web-interface/nav", token);
        // The guest nav endpoint may return code=-101 (not logged in) while
        // still providing usable wbi_img keys in data.
        var images = nav.RootElement.GetProperty("data").GetProperty("wbi_img");
        var img = ImageKey(images.GetProperty("img_url").GetString());
        var sub = ImageKey(images.GetProperty("sub_url").GetString());
        var joined = img + sub;
        if (joined.Length < 64) throw new BiliFatalException("未取得有效的 WBI 签名材料");
        var key = new string(KeyOrder.Select(i => joined[i]).ToArray());
        var wts = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var query = $"id={realRoomId}&type=0&wts={wts}";
        var hash = Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(query + key)))
            .ToLowerInvariant();

        using var config = await GetJsonAsync(
            $"https://api.live.bilibili.com/xlive/web-room/v1/index/getDanmuInfo?{query}&w_rid={hash}", token);
        var data = RequireSuccess(config.RootElement).GetProperty("data");
        var wsToken = data.GetProperty("token").GetString();
        if (string.IsNullOrWhiteSpace(wsToken)) throw new BiliFatalException("弹幕服务器没有返回鉴权令牌");
        var hosts = ReadHosts(data);
        return new BiliRoomConnection(realRoomId, wsToken, buvid, hosts);
    }

    private static IReadOnlyList<Uri> ReadHosts(JsonElement data)
    {
        var hosts = new List<Uri>();
        foreach (var host in data.GetProperty("host_list").EnumerateArray())
        {
            var name = host.GetProperty("host").GetString();
            var port = host.GetProperty("wss_port").GetInt32();
            if (name is null || !name.EndsWith(".chat.bilibili.com", StringComparison.OrdinalIgnoreCase)
                || port is < 1 or > 65535) continue;
            hosts.Add(new UriBuilder("wss", name, port, "/sub").Uri);
        }
        if (hosts.Count == 0) throw new BiliFatalException("弹幕服务器列表为空或不受信任");
        return hosts;
    }

    public CookieContainer Cookies => _cookies;

    private async Task<JsonDocument> GetJsonAsync(string url, CancellationToken token)
    {
        using var response = await _http.GetAsync(url, token);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(token);
        return await JsonDocument.ParseAsync(stream, cancellationToken: token);
    }

    private static JsonElement RequireSuccess(JsonElement root)
    {
        if (!root.TryGetProperty("code", out var code) || code.GetInt32() != 0)
        {
            // Never include raw response data: it may contain a short-lived connection token.
            // API error codes (e.g. -400 for a missing room) are permanent for this room,
            // so the caller must stop instead of retrying forever.
            throw new BiliFatalException($"B 站接口返回错误码 {(code.ValueKind == JsonValueKind.Undefined ? "missing" : code.GetRawText())}");
        }
        return root;
    }

    private static string ImageKey(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return string.Empty;
        return Path.GetFileNameWithoutExtension(uri.AbsolutePath);
    }

    public void Dispose() => _http.Dispose();
}
