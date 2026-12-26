using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

namespace LiKanhaiTools;

internal sealed partial class ModelCatalogClient : IModelCatalogClient, IDisposable
{
    private const int MaxResponseBytes = 1024 * 1024;
    private const int MaxListedModels = 1000;
    private static readonly TimeSpan GenerationTimeout = TimeSpan.FromSeconds(75);
    private static readonly HttpClient Remote = CreateClient(useProxy: true);
    private static readonly HttpClient Local = CreateClient(useProxy: false);
    private readonly HttpClient? _injected;
    private readonly TimeSpan _generationTimeout = GenerationTimeout;

    public ModelCatalogClient() { }

    internal ModelCatalogClient(HttpMessageHandler handler) : this(handler, GenerationTimeout) { }

    internal ModelCatalogClient(HttpMessageHandler handler, TimeSpan generationTimeout)
    {
        _injected = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        _generationTimeout = generationTimeout;
    }

    public async Task<ModelListResult> ListAsync(ModelProfile profile, string? key, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        using var request = new HttpRequestMessage(HttpMethod.Get, MakeUri(profile, "models"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        ApplyAuthentication(request, profile.Provider, key);
        var transport = _injected ?? (ModelEndpoint.IsLoopback(request.RequestUri!) ? Local : Remote);
        try
        {
            using var response = await transport.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                deadline.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return StatusFailure(response.StatusCode);
            if (response.Content.Headers.ContentLength > MaxResponseBytes) return Oversized();
            return await ReadModelsAsync(response.Content, key, deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return Fail("连接检测超时，请检查 API 地址和网络后重试。");
        }
        catch (InvalidDataException)
        {
            token.ThrowIfCancellationRequested();
            return InvalidResponse();
        }
        catch (Exception error) when (error is HttpRequestException or IOException)
        {
            token.ThrowIfCancellationRequested();
            return Fail("无法连接模型服务，请检查 API 地址、代理和网络。");
        }
    }

    private static HttpClient CreateClient(bool useProxy) => new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = useProxy,
        AutomaticDecompression = DecompressionMethods.All,
        PooledConnectionLifetime = TimeSpan.FromMinutes(10)
    }) { Timeout = Timeout.InfiniteTimeSpan };

    private static Uri MakeUri(ModelProfile profile, string path)
    {
        var address = new Uri($"{profile.BaseUrl.TrimEnd('/')}/{path}", UriKind.Absolute);
        if (address.UserInfo.Length > 0 || address.Query.Length > 0 || address.Fragment.Length > 0 ||
            (address.Scheme != Uri.UriSchemeHttps && !(address.Scheme == Uri.UriSchemeHttp && ModelEndpoint.IsLoopback(address))))
            throw new ModelConnectionException("API 地址无效，请核对接入配置。");
        return address;
    }

    private static void ApplyAuthentication(HttpRequestMessage request, ModelProvider provider, string? key)
    {
        if (provider == ModelProvider.Anthropic)
        {
            request.Headers.Add("anthropic-version", "2026-10-21");
            if (key is not null) request.Headers.Add("x-api-key", key);
        }
        else if (key is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
    }

    private static async Task<ModelListResult> ReadModelsAsync(HttpContent content, string? key, CancellationToken token)
    {
        using var body = await content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var copy = new MemoryStream();
        var chunk = new byte[8192];
        while (true)
        {
            int count = await body.ReadAsync(chunk.AsMemory(), token).ConfigureAwait(false);
            if (count == 0) break;
            if (copy.Length + count > MaxResponseBytes) return Oversized();
            copy.Write(chunk, 0, count);
        }
        token.ThrowIfCancellationRequested();
        return ParseModels(copy.GetBuffer().AsMemory(0, checked((int)copy.Length)), key);
    }

    private static ModelListResult ParseModels(ReadOnlyMemory<byte> body, string? key)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("data", out var models) ||
                models.ValueKind != JsonValueKind.Array)
                return InvalidResponse();

            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var model in models.EnumerateArray())
            {
                if (model.ValueKind != JsonValueKind.Object || !model.TryGetProperty("id", out var value) ||
                    value.ValueKind != JsonValueKind.String)
                    return InvalidResponse();
                string id = value.GetString()!;
                if (id.Length is > 0 and <= 256 && !id.Any(char.IsControl) &&
                    (key is null || !id.Contains(key, StringComparison.Ordinal)))
                    ids.Add(id);
            }
            bool hasMore = ids.Count > MaxListedModels ||
                (root.TryGetProperty("has_more", out var more) && more.ValueKind == JsonValueKind.True);
            return new(true, "模型列表接口可访问。",
                Array.AsReadOnly(ids.Order(StringComparer.Ordinal).Take(MaxListedModels).ToArray()), hasMore);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException) { return InvalidResponse(); }
    }

    private static ModelListResult StatusFailure(HttpStatusCode status) => (int)status switch
    {
        >= 300 and < 400 => Fail("服务返回重定向，请填写最终 API 地址。"),
        401 => Fail("API 密钥未通过鉴权（HTTP 401）。"),
        403 => Fail("服务拒绝访问（HTTP 403），请检查密钥权限。"),
        404 or 405 => Fail($"模型列表接口不可用（HTTP {(int)status}），请检查 API 地址，或手动填写模型 ID。"),
        429 => Fail("服务限流或额度不足（HTTP 429）。"),
        _ => Fail($"模型服务返回 HTTP {(int)status}，请检查服务状态和配置。")
    };

    private static ModelListResult InvalidResponse() => Fail("服务未返回兼容的模型列表，可手动填写模型 ID。");
    private static ModelListResult Oversized() => Fail("模型列表响应过大，已停止读取。");
    private static ModelListResult Fail(string message) => new(false, message, Array.Empty<string>());

    public void Dispose() => _injected?.Dispose();
}
