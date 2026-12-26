using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LiKanhaiTools.Native.Bili;

internal sealed class BiliOpenLiveCredentials
{
    public BiliOpenLiveCredentials(long appId, string accessKeyId, string accessKeySecret, string anchorCode)
    {
        if (appId <= 0) throw new ArgumentException("项目 ID 必须是正整数。");
        if (!ValidField(accessKeyId)) throw new ArgumentException("请填写有效的 AccessKey ID。");
        if (!ValidField(accessKeySecret)) throw new ArgumentException("请填写有效的 AccessKey Secret。");
        if (!ValidField(anchorCode)) throw new ArgumentException("请填写有效的主播身份码。");
        (AppId, AccessKeyId, AccessKeySecret, AnchorCode) = (appId, accessKeyId, accessKeySecret, anchorCode);
    }

    public long AppId { get; }
    public string AccessKeyId { get; }
    public string AccessKeySecret { get; }
    public string AnchorCode { get; }

    private static bool ValidField(string value) =>
        value.Length is > 0 and <= 256 && value.All(ch => ch is > ' ' and <= '~');
}

internal sealed class BiliOpenLiveException(string message) : Exception(message);

internal sealed class BiliOpenLiveApi(HttpClient http)
{
    private const string Origin = "https://live-open.biliapi.com";
    private const int MaxResponse = 256 * 1024;

    public static SocketsHttpHandler DirectHandler() => new()
    {
        AllowAutoRedirect = false, UseProxy = false, UseCookies = false,
    };

    public async Task<JsonElement> PostAsync(string endpoint, object payload, BiliOpenLiveCredentials credentials,
        CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(8));
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(payload);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, Origin + "/v2/app/" + endpoint);
            request.Content = new ByteArrayContent(body);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            Sign(request, body, credentials);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw new BiliOpenLiveException(response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                    ? "B 站拒绝访问，请检查项目和开放平台凭据。"
                    : "B 站开放平台请求失败，请稍后重试。");

            using var bytes = new MemoryStream();
            await using var source = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
            byte[] buffer = new byte[4096];
            int read;
            while ((read = await source.ReadAsync(buffer, deadline.Token).ConfigureAwait(false)) != 0)
            {
                if (bytes.Length + read > MaxResponse) throw BadResponse();
                bytes.Write(buffer, 0, read);
            }
            using var json = JsonDocument.Parse(bytes.GetBuffer().AsMemory(0, (int)bytes.Length));
            JsonElement root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("code", out var field) ||
                field.ValueKind != JsonValueKind.Number || !field.TryGetInt32(out int code)) throw BadResponse();
            if (code != 0)
                throw new BiliOpenLiveException(endpoint == "start"
                    ? "B 站拒绝启动互动项目，请检查项目状态、开放平台凭据和主播身份码。"
                    : "B 站拒绝互动项目请求。");
            return root.TryGetProperty("data", out var data) ? data.Clone() : default;
        }
        finally { CryptographicOperations.ZeroMemory(body); }
    }

    public static BiliOpenLiveException BadResponse() => new("B 站开放平台返回的数据不完整。");

    private static void Sign(HttpRequestMessage request, byte[] body, BiliOpenLiveCredentials credentials)
    {
        var headers = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["x-bili-accesskeyid"] = credentials.AccessKeyId,
            ["x-bili-content-md5"] = Convert.ToHexString(MD5.HashData(body)).ToLowerInvariant(),
            ["x-bili-signature-method"] = "HMAC-SHA256",
            ["x-bili-signature-nonce"] = Guid.NewGuid().ToString(),
            ["x-bili-signature-version"] = "1.0",
            ["x-bili-timestamp"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
        };
        foreach (var (name, value) in headers) request.Headers.Add(name, value);
        byte[] key = Encoding.UTF8.GetBytes(credentials.AccessKeySecret);
        try
        {
            byte[] fields = Encoding.UTF8.GetBytes(string.Join('\n', headers.Select(header => header.Key + ":" + header.Value)));
            byte[] digest = HMACSHA256.HashData(key, fields);
            request.Headers.Add("Authorization", Convert.ToHexString(digest).ToLowerInvariant());
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }
}
