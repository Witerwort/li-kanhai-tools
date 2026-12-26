using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace LiKanhaiTools;

internal sealed class VoiceSynthesisClient : IVoiceSynthesisClient, IVoiceCloneClient, IDisposable
{
    private const int MaxResponseBytes = 16 * 1024 * 1024;
    private const int MaxModelListBytes = 1024 * 1024;
    private const int MaxCloneResponseBytes = 1024 * 1024;
    private const long MaxCloneAudioBytes = 20L * 1024 * 1024;
    private const string CloneTranscriptionModel = "FunAudioLLM/SenseVoiceSmall";
    private const string InvalidCloneAudioMessage = "仅支持 MP3/WAV 录音文件，且文件必须存在、非空且不超过 20 MB。";
    private const string RedirectCloneMessage = "语音服务返回重定向，已拒绝跟随；请填写最终 API 地址。";
    private const string TooLargeCloneResponseMessage = "语音服务响应体超出 1 MB 限制，已停止读取。";
    private const string InvalidCloneResponseMessage = "语音服务返回了无法解析的响应。";
    private const string NetworkCloneMessage = "无法连接语音服务或读取录音文件，请检查文件和网络后重试。";
    private const int MaxListedModels = 1000;
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan ModelListTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan DefaultCloneTranscriptionTimeout = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan DefaultCloneUploadTimeout = TimeSpan.FromSeconds(120);
    private static readonly string[] VoiceModelKeywords = ["tts", "voice", "speech", "audio", "cosy"];
    private static readonly HttpClient Remote = CreateClient(useProxy: true);
    private static readonly HttpClient Local = CreateClient(useProxy: false);
    private readonly HttpClient? _injected;
    private readonly TimeSpan _timeout = DefaultTimeout;
    private readonly TimeSpan _cloneTranscriptionTimeout = DefaultCloneTranscriptionTimeout;
    private readonly TimeSpan _cloneUploadTimeout = DefaultCloneUploadTimeout;

    public VoiceSynthesisClient()
    {
    }

    internal VoiceSynthesisClient(HttpMessageHandler handler)
        : this(handler, DefaultTimeout)
    {
    }

    internal VoiceSynthesisClient(HttpMessageHandler handler, TimeSpan timeout)
    {
        _injected = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        _timeout = timeout;
        _cloneTranscriptionTimeout = timeout;
        _cloneUploadTimeout = timeout;
    }

    public async Task<VoiceSynthesisResult> SynthesizeAsync(ModelProfile profile, string? key,
        VoiceSynthesisRequest request, CancellationToken token)
    {
        if (profile.Kind != ModelProfileKind.Voice || profile.Voice is not { } voice ||
            string.IsNullOrWhiteSpace(profile.ModelId))
        {
            return VoiceSynthesisResult.Unavailable(VoiceSynthesisFailure.MissingProfile, "语音模型配置不完整。");
        }

        VoiceAudioFormat format = request.Format ?? voice.Format;
        double speed = request.Speed ?? voice.Speed;
        if (string.IsNullOrWhiteSpace(request.Text) || !double.IsFinite(speed) || speed is < 0.5 or > 2.0 ||
            !Enum.IsDefined(format))
        {
            return VoiceSynthesisResult.Unavailable(VoiceSynthesisFailure.InvalidInput, "语音合成请求参数无效。", format);
        }

        var watch = Stopwatch.StartNew();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(_timeout);

        HttpRequestMessage httpRequest;
        try
        {
            httpRequest = BuildRequest(profile, voice, key, request.Text.Trim(), speed, format);
        }
        catch (ModelConnectionException error)
        {
            return VoiceSynthesisResult.Unavailable(VoiceSynthesisFailure.InvalidInput, error.Message, format,
                elapsed: watch.Elapsed);
        }

        using (httpRequest)
        {
            var transport = _injected ?? (ModelEndpoint.IsLoopback(httpRequest.RequestUri!) ? Local : Remote);
            try
            {
                using var response = await transport.SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead,
                    deadline.Token).ConfigureAwait(false);
                int status = (int)response.StatusCode;
                if (status is >= 300 and < 400)
                {
                    return VoiceSynthesisResult.Unavailable(VoiceSynthesisFailure.RedirectRejected,
                        "语音服务返回重定向，请填写最终 API 地址。", format, status, watch.Elapsed);
                }

                if (!response.IsSuccessStatusCode)
                {
                    return VoiceSynthesisResult.Unavailable(VoiceSynthesisFailure.Http,
                        DescribeHttpStatus(response.StatusCode), format, status, watch.Elapsed);
                }

                if (response.Content.Headers.ContentLength > MaxResponseBytes)
                {
                    return VoiceSynthesisResult.Unavailable(VoiceSynthesisFailure.ResponseTooLarge,
                        "语音响应体超出 16 MB 限制，已停止读取。", format, status, watch.Elapsed);
                }

                byte[]? payload = await ReadBoundedBytesAsync(response.Content, deadline.Token).ConfigureAwait(false);
                if (payload is null)
                {
                    return VoiceSynthesisResult.Unavailable(VoiceSynthesisFailure.ResponseTooLarge,
                        "语音响应体超出 16 MB 限制，已停止读取。", format, status, watch.Elapsed);
                }

                if (payload.Length == 0)
                {
                    return VoiceSynthesisResult.Unavailable(VoiceSynthesisFailure.Empty,
                        "语音服务未返回音频数据。", format, status, watch.Elapsed);
                }

                string? mediaType = response.Content.Headers.ContentType?.MediaType;
                return ParsePayload(voice.Provider, payload, mediaType, format, status, watch.Elapsed);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                return VoiceSynthesisResult.Unavailable(VoiceSynthesisFailure.Timeout,
                    "语音合成请求超时，请检查 API 地址和网络后重试。", format, elapsed: watch.Elapsed);
            }
            catch (InvalidDataException)
            {
                token.ThrowIfCancellationRequested();
                return VoiceSynthesisResult.Unavailable(VoiceSynthesisFailure.InvalidEnvelope,
                    "语音服务返回了无法解析的响应格式。", format, elapsed: watch.Elapsed);
            }
            catch (Exception error) when (error is HttpRequestException or IOException)
            {
                token.ThrowIfCancellationRequested();
                return VoiceSynthesisResult.Unavailable(VoiceSynthesisFailure.Network,
                    "无法连接语音服务，请检查 API 地址、代理和网络。", format, elapsed: watch.Elapsed);
            }
        }
    }

    public async Task<ModelListResult> ListModelsAsync(ModelProfile profile, string? key, CancellationToken token)
    {
        if (profile.Kind != ModelProfileKind.Voice || profile.Voice is not { } voice)
        {
            return new(false, "语音模型配置不完整。", Array.Empty<string>());
        }

        if (voice.Provider is VoiceProvider.Volcengine or VoiceProvider.MiniMax or VoiceProvider.DashScope)
        {
            return new(true, "该服务商未提供通用模型目录接口，已载入常用语音模型，也可手动输入。",
                BuiltInVoiceModels(voice.Provider));
        }

        if (voice.Provider == VoiceProvider.SiliconFlow)
        {
            var filtered = await FetchModelsEndpointAsync(profile.BaseUrl, "models",
                "type=audio&sub_type=text-to-speech", key, prioritizeVoice: true, filterVoiceOnly: false, token)
                .ConfigureAwait(false);
            if (filtered.Success && filtered.Models.Count > 0)
            {
                return filtered;
            }

            if (!filtered.Success && filtered.Message.Contains("HTTP 401", StringComparison.Ordinal))
            {
                return filtered;
            }

            return await FetchModelsEndpointAsync(profile.BaseUrl, "models", null, key,
                prioritizeVoice: true, filterVoiceOnly: false, token).ConfigureAwait(false);
        }

        if (voice.Provider == VoiceProvider.OpenAI)
        {
            return await FetchModelsEndpointAsync(profile.BaseUrl, "models", null, key,
                prioritizeVoice: true, filterVoiceOnly: true, token).ConfigureAwait(false);
        }

        return await FetchModelsEndpointAsync(profile.BaseUrl, "models", null, key,
            prioritizeVoice: true, filterVoiceOnly: false, token).ConfigureAwait(false);
    }

    private async Task<ModelListResult> FetchModelsEndpointAsync(string baseUrl, string path, string? query,
        string? key, bool prioritizeVoice, bool filterVoiceOnly, CancellationToken token)
    {
        Uri endpoint;
        try
        {
            endpoint = MakeListUri(baseUrl, path, query);
        }
        catch (ModelConnectionException error)
        {
            return new(false, error.Message, Array.Empty<string>());
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(ModelListTimeout);
        using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        try
        {
            ApplyBearer(request, key);
        }
        catch (ModelConnectionException error)
        {
            return new(false, error.Message, Array.Empty<string>());
        }

        var transport = _injected ?? (ModelEndpoint.IsLoopback(endpoint) ? Local : Remote);
        try
        {
            using var response = await transport.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                deadline.Token).ConfigureAwait(false);
            int status = (int)response.StatusCode;
            if (status is >= 300 and < 400)
            {
                return new(false, "语音服务返回重定向，请填写最终 API 地址。", Array.Empty<string>());
            }

            if (!response.IsSuccessStatusCode)
            {
                return new(false, DescribeHttpStatus(response.StatusCode), Array.Empty<string>());
            }

            if (response.Content.Headers.ContentLength > MaxModelListBytes)
            {
                return new(false, "语音模型列表响应过大，已停止读取。", Array.Empty<string>());
            }

            byte[]? payload = await ReadBoundedBytesAsync(response.Content, MaxModelListBytes, deadline.Token)
                .ConfigureAwait(false);
            if (payload is null)
            {
                return new(false, "语音模型列表响应过大，已停止读取。", Array.Empty<string>());
            }

            return ParseVoiceModelList(payload, key, prioritizeVoice, filterVoiceOnly);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return new(false, "获取语音模型列表超时，请检查 API 地址和网络后重试。", Array.Empty<string>());
        }
        catch (InvalidDataException)
        {
            token.ThrowIfCancellationRequested();
            return new(false, "语音服务未返回兼容的模型列表，可手动填写模型 ID。", Array.Empty<string>());
        }
        catch (Exception error) when (error is HttpRequestException or IOException)
        {
            token.ThrowIfCancellationRequested();
            return new(false, "无法连接语音服务，请检查 API 地址、代理和网络。", Array.Empty<string>());
        }
    }

    private static Uri MakeListUri(string baseUrl, string path, string? query)
    {
        string raw = string.IsNullOrEmpty(query)
            ? $"{baseUrl.TrimEnd('/')}/{path}"
            : $"{baseUrl.TrimEnd('/')}/{path}?{query}";
        var address = new Uri(raw, UriKind.Absolute);
        if (address.UserInfo.Length > 0 || address.Fragment.Length > 0 ||
            (address.Scheme != Uri.UriSchemeHttps &&
             !(address.Scheme == Uri.UriSchemeHttp && ModelEndpoint.IsLoopback(address))))
        {
            throw new ModelConnectionException("语音 API 地址无效，请核对接入配置。");
        }

        return address;
    }

    private static ModelListResult ParseVoiceModelList(byte[] payload, string? key,
        bool prioritizeVoice, bool filterVoiceOnly)
    {
        try
        {
            using var json = JsonDocument.Parse(payload);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("data", out var models) ||
                models.ValueKind != JsonValueKind.Array)
            {
                return new(false, "语音服务未返回兼容的模型列表，可手动填写模型 ID。", Array.Empty<string>());
            }

            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var model in models.EnumerateArray())
            {
                if (model.ValueKind != JsonValueKind.Object ||
                    !model.TryGetProperty("id", out var value) ||
                    value.ValueKind != JsonValueKind.String)
                {
                    return new(false, "语音服务未返回兼容的模型列表，可手动填写模型 ID。", Array.Empty<string>());
                }

                string id = value.GetString()!;
                if (id.Length is > 0 and <= 256 && !id.Any(char.IsControl) &&
                    (key is null || !id.Contains(key, StringComparison.Ordinal)))
                {
                    ids.Add(id);
                }
            }

            var orderedAll = ids.Order(StringComparer.Ordinal).ToArray();
            var voiceMatched = orderedAll.Where(IsVoiceRelatedModel).ToArray();
            string[] selected;
            if (filterVoiceOnly && voiceMatched.Length > 0)
            {
                selected = voiceMatched;
            }
            else if (prioritizeVoice && voiceMatched.Length > 0)
            {
                selected = voiceMatched
                    .Concat(orderedAll.Where(id => !IsVoiceRelatedModel(id)))
                    .ToArray();
            }
            else
            {
                selected = orderedAll;
            }

            bool hasMore = selected.Length > MaxListedModels ||
                           (root.TryGetProperty("has_more", out var more) && more.ValueKind == JsonValueKind.True);
            return new(true, "已获取语音模型列表。",
                Array.AsReadOnly(selected.Take(MaxListedModels).ToArray()), hasMore);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            return new(false, "语音服务未返回兼容的模型列表，可手动填写模型 ID。", Array.Empty<string>());
        }
    }

    private static bool IsVoiceRelatedModel(string id)
    {
        foreach (string keyword in VoiceModelKeywords)
        {
            if (id.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static IReadOnlyList<string> BuiltInVoiceModels(VoiceProvider provider) => provider switch
    {
        VoiceProvider.Volcengine => Array.AsReadOnly(["seed-tts-2.0", "volcano_tts"]),
        VoiceProvider.MiniMax => Array.AsReadOnly(["speech-02-turbo", "speech-02-hd"]),
        VoiceProvider.DashScope => Array.AsReadOnly(["cosyvoice-v2", "cosyvoice-v1"]),
        _ => Array.Empty<string>()
    };

    private static HttpClient CreateClient(bool useProxy) => new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = useProxy,
        AutomaticDecompression = DecompressionMethods.All
    })
    {
        Timeout = Timeout.InfiniteTimeSpan
    };

    private static HttpRequestMessage BuildRequest(ModelProfile profile, VoiceProfileOptions voice, string? key,
        string text, double speed, VoiceAudioFormat format)
    {
        string formatName = format == VoiceAudioFormat.Wav ? "wav" : "mp3";
        return voice.Provider switch
        {
            VoiceProvider.OpenAI or VoiceProvider.SiliconFlow or VoiceProvider.Custom =>
                BuildOpenAiCompatibleRequest(profile, voice, key, text, speed, formatName),
            VoiceProvider.Volcengine =>
                BuildVolcengineRequest(profile, voice, key, text, speed, formatName),
            VoiceProvider.MiniMax =>
                BuildMiniMaxRequest(profile, voice, key, text, speed, formatName),
            VoiceProvider.DashScope =>
                BuildDashScopeRequest(profile, voice, key, text, speed, formatName),
            _ => throw new ModelConnectionException("不支持的语音服务商。")
        };
    }

    private static HttpRequestMessage BuildOpenAiCompatibleRequest(ModelProfile profile, VoiceProfileOptions voice,
        string? key, string text, double speed, string formatName)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, MakeUri(profile.BaseUrl, "audio/speech"));
        ApplyBearer(request, key);
        string json = JsonSerializer.Serialize(new
        {
            model = profile.ModelId,
            input = text,
            voice = voice.VoiceId,
            response_format = formatName,
            speed
        });
        request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        return request;
    }

    private static HttpRequestMessage BuildVolcengineRequest(ModelProfile profile, VoiceProfileOptions voice,
        string? key, string text, double speed, string formatName)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, MakeUri(profile.BaseUrl, "unidirectional"));
        request.Headers.TryAddWithoutValidation("X-Api-Resource-Id", "volc.service_type.10029");
        if (!string.IsNullOrEmpty(key))
        {
            ValidateHeaderSecret(key);
            int separator = key.IndexOf(':');
            if (separator > 0 && separator < key.Length - 1)
            {
                request.Headers.TryAddWithoutValidation("X-Api-App-Id", key[..separator]);
                request.Headers.TryAddWithoutValidation("X-Api-Access-Key", key[(separator + 1)..]);
            }
            else
            {
                request.Headers.TryAddWithoutValidation("X-Api-Access-Key", key);
                ApplyBearer(request, key);
            }
        }

        int speechRate = Math.Clamp((int)Math.Round((speed - 1.0) * 100.0), -50, 100);
        string json = JsonSerializer.Serialize(new
        {
            user = new { uid = "kanhai-desktop" },
            req_params = new
            {
                text,
                speaker = voice.VoiceId,
                model = profile.ModelId,
                audio_params = new
                {
                    format = formatName,
                    sample_rate = 24000,
                    speech_rate = speechRate
                }
            }
        });
        request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        return request;
    }

    private static HttpRequestMessage BuildMiniMaxRequest(ModelProfile profile, VoiceProfileOptions voice,
        string? key, string text, double speed, string formatName)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, MakeUri(profile.BaseUrl, "t2a_v2"));
        ApplyBearer(request, key);
        string json = JsonSerializer.Serialize(new
        {
            model = profile.ModelId,
            text,
            stream = false,
            output_format = "hex",
            voice_setting = new
            {
                voice_id = voice.VoiceId,
                speed,
                vol = 1.0,
                pitch = 0
            },
            audio_setting = new
            {
                sample_rate = 32000,
                bitrate = 128000,
                format = formatName,
                channel = 1
            }
        });
        request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        return request;
    }

    private static HttpRequestMessage BuildDashScopeRequest(ModelProfile profile, VoiceProfileOptions voice,
        string? key, string text, double speed, string formatName)
    {
        var request = new HttpRequestMessage(HttpMethod.Post,
            MakeUri(profile.BaseUrl, "services/aigc/multimodal-generation/generation"));
        ApplyBearer(request, key);
        string json = JsonSerializer.Serialize(new
        {
            model = profile.ModelId,
            input = new
            {
                text,
                voice = voice.VoiceId
            },
            parameters = new
            {
                format = formatName,
                speed
            }
        });
        request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        return request;
    }

    private static void ApplyBearer(HttpRequestMessage request, string? key)
    {
        if (!string.IsNullOrEmpty(key))
        {
            ValidateHeaderSecret(key);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        }
    }

    private static void ValidateHeaderSecret(string key)
    {
        if (key.Length > 4096 || key.Any(character => character is < '!' or > '~'))
        {
            throw new ModelConnectionException("语音 API 密钥格式无效。");
        }
    }

    private static Uri MakeUri(string baseUrl, string path)
    {
        var address = new Uri($"{baseUrl.TrimEnd('/')}/{path}", UriKind.Absolute);
        if (address.UserInfo.Length > 0 || address.Query.Length > 0 || address.Fragment.Length > 0 ||
            (address.Scheme != Uri.UriSchemeHttps &&
             !(address.Scheme == Uri.UriSchemeHttp && ModelEndpoint.IsLoopback(address))))
        {
            throw new ModelConnectionException("语音 API 地址无效，请核对接入配置。");
        }

        return address;
    }

    private static Task<byte[]?> ReadBoundedBytesAsync(HttpContent content, CancellationToken token) =>
        ReadBoundedBytesAsync(content, MaxResponseBytes, token);

    private static async Task<byte[]?> ReadBoundedBytesAsync(HttpContent content, int maxBytes, CancellationToken token)
    {
        using var body = await content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var copy = new MemoryStream();
        var buffer = new byte[8192];
        while (true)
        {
            int count = await body.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false);
            if (count == 0)
            {
                break;
            }

            if (copy.Length + count > maxBytes)
            {
                return null;
            }

            copy.Write(buffer, 0, count);
        }

        token.ThrowIfCancellationRequested();
        return copy.ToArray();
    }

    private static VoiceSynthesisResult ParsePayload(VoiceProvider provider, byte[] payload, string? mediaType,
        VoiceAudioFormat format, int status, TimeSpan elapsed)
    {
        bool looksJson = LooksLikeJson(mediaType, payload);
        if (provider is VoiceProvider.OpenAI or VoiceProvider.SiliconFlow or VoiceProvider.Custom)
        {
            if (looksJson || IsTextMediaType(mediaType))
            {
                return VoiceSynthesisResult.Unavailable(VoiceSynthesisFailure.InvalidEnvelope,
                    "语音服务未返回音频流，请检查模型 ID、音色和接口地址。", format, status, elapsed);
            }

            return new(true, payload, format, $"语音合成成功（{payload.Length} 字节）。", status, elapsed,
                VoiceSynthesisFailure.None);
        }

        if (!looksJson && !IsTextMediaType(mediaType))
        {
            return new(true, payload, format, $"语音合成成功（{payload.Length} 字节）。", status, elapsed,
                VoiceSynthesisFailure.None);
        }

        return provider switch
        {
            VoiceProvider.Volcengine => ParseVolcengineJson(payload, format, status, elapsed),
            VoiceProvider.MiniMax => ParseMiniMaxJson(payload, format, status, elapsed),
            VoiceProvider.DashScope => ParseDashScopeJson(payload, format, status, elapsed),
            _ => VoiceSynthesisResult.Unavailable(VoiceSynthesisFailure.InvalidEnvelope,
                "语音服务返回了无法解析的响应格式。", format, status, elapsed)
        };
    }

    private static VoiceSynthesisResult ParseVolcengineJson(byte[] payload, VoiceAudioFormat format, int status,
        TimeSpan elapsed)
    {
        try
        {
            string text = Encoding.UTF8.GetString(payload);
            using var audio = new MemoryStream();
            bool sawValidEnvelope = false;
            foreach (string rawLine in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                using var doc = JsonDocument.Parse(rawLine);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    return InvalidEnvelope(format, status, elapsed);
                }

                if (root.TryGetProperty("code", out var codeNode) && codeNode.ValueKind == JsonValueKind.Number &&
                    codeNode.TryGetInt32(out int code) && code != 0 && code != 20000000)
                {
                    return InvalidEnvelope(format, status, elapsed);
                }

                sawValidEnvelope = true;
                if (root.TryGetProperty("data", out var dataNode) && dataNode.ValueKind == JsonValueKind.String)
                {
                    string chunk = dataNode.GetString() ?? "";
                    if (chunk.Length > 0)
                    {
                        byte[] decoded = Convert.FromBase64String(chunk);
                        if (audio.Length + decoded.Length > MaxResponseBytes)
                        {
                            return VoiceSynthesisResult.Unavailable(VoiceSynthesisFailure.ResponseTooLarge,
                                "语音响应体超出 16 MB 限制，已停止读取。", format, status, elapsed);
                        }

                        audio.Write(decoded, 0, decoded.Length);
                    }
                }
            }

            if (!sawValidEnvelope)
            {
                return InvalidEnvelope(format, status, elapsed);
            }

            if (audio.Length == 0)
            {
                return VoiceSynthesisResult.Unavailable(VoiceSynthesisFailure.Empty,
                    "语音服务未返回音频数据。", format, status, elapsed);
            }

            byte[] result = audio.ToArray();
            return new(true, result, format, $"语音合成成功（{result.Length} 字节）。", status, elapsed,
                VoiceSynthesisFailure.None);
        }
        catch (Exception error) when (error is JsonException or FormatException or InvalidOperationException)
        {
            return InvalidEnvelope(format, status, elapsed);
        }
    }

    private static VoiceSynthesisResult ParseMiniMaxJson(byte[] payload, VoiceAudioFormat format, int status,
        TimeSpan elapsed)
    {
        try
        {
            using var doc = JsonDocument.Parse(payload);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return InvalidEnvelope(format, status, elapsed);
            }

            if (root.TryGetProperty("base_resp", out var baseResp) &&
                baseResp.ValueKind == JsonValueKind.Object &&
                baseResp.TryGetProperty("status_code", out var statusCode) &&
                statusCode.ValueKind == JsonValueKind.Number &&
                statusCode.TryGetInt32(out int code) && code != 0)
            {
                return InvalidEnvelope(format, status, elapsed);
            }

            if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object ||
                !data.TryGetProperty("audio", out var audioNode) || audioNode.ValueKind != JsonValueKind.String)
            {
                return InvalidEnvelope(format, status, elapsed);
            }

            string encoded = audioNode.GetString() ?? "";
            if (encoded.Length == 0)
            {
                return VoiceSynthesisResult.Unavailable(VoiceSynthesisFailure.Empty,
                    "语音服务未返回音频数据。", format, status, elapsed);
            }

            byte[]? bytes = TryDecodeHexOrBase64(encoded);
            if (bytes is null || bytes.Length == 0)
            {
                return InvalidEnvelope(format, status, elapsed);
            }

            if (bytes.Length > MaxResponseBytes)
            {
                return VoiceSynthesisResult.Unavailable(VoiceSynthesisFailure.ResponseTooLarge,
                    "语音响应体超出 16 MB 限制，已停止读取。", format, status, elapsed);
            }

            return new(true, bytes, format, $"语音合成成功（{bytes.Length} 字节）。", status, elapsed,
                VoiceSynthesisFailure.None);
        }
        catch (Exception error) when (error is JsonException or FormatException or InvalidOperationException)
        {
            return InvalidEnvelope(format, status, elapsed);
        }
    }

    private static VoiceSynthesisResult ParseDashScopeJson(byte[] payload, VoiceAudioFormat format, int status,
        TimeSpan elapsed)
    {
        try
        {
            using var doc = JsonDocument.Parse(payload);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return InvalidEnvelope(format, status, elapsed);
            }

            if (root.TryGetProperty("code", out var codeNode) && codeNode.ValueKind == JsonValueKind.String &&
                !string.IsNullOrEmpty(codeNode.GetString()))
            {
                return InvalidEnvelope(format, status, elapsed);
            }

            if (!root.TryGetProperty("output", out var output) || output.ValueKind != JsonValueKind.Object ||
                !output.TryGetProperty("audio", out var audio) || audio.ValueKind != JsonValueKind.Object ||
                !audio.TryGetProperty("data", out var dataNode) || dataNode.ValueKind != JsonValueKind.String)
            {
                return InvalidEnvelope(format, status, elapsed);
            }

            string encoded = dataNode.GetString() ?? "";
            if (encoded.Length == 0)
            {
                return VoiceSynthesisResult.Unavailable(VoiceSynthesisFailure.Empty,
                    "语音服务未返回音频数据。", format, status, elapsed);
            }

            byte[] bytes = Convert.FromBase64String(encoded);
            if (bytes.Length == 0)
            {
                return VoiceSynthesisResult.Unavailable(VoiceSynthesisFailure.Empty,
                    "语音服务未返回音频数据。", format, status, elapsed);
            }

            if (bytes.Length > MaxResponseBytes)
            {
                return VoiceSynthesisResult.Unavailable(VoiceSynthesisFailure.ResponseTooLarge,
                    "语音响应体超出 16 MB 限制，已停止读取。", format, status, elapsed);
            }

            return new(true, bytes, format, $"语音合成成功（{bytes.Length} 字节）。", status, elapsed,
                VoiceSynthesisFailure.None);
        }
        catch (Exception error) when (error is JsonException or FormatException or InvalidOperationException)
        {
            return InvalidEnvelope(format, status, elapsed);
        }
    }

    private static byte[]? TryDecodeHexOrBase64(string text)
    {
        string trimmed = text.Trim();
        if (trimmed.Length == 0)
        {
            return null;
        }

        if (trimmed.Length % 2 == 0 && trimmed.All(IsHexDigit))
        {
            try
            {
                return Convert.FromHexString(trimmed);
            }
            catch (FormatException)
            {
            }
        }

        try
        {
            return Convert.FromBase64String(trimmed);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static bool IsHexDigit(char c) =>
        c is (>= '0' and <= '9') or (>= 'a' and <= 'f') or (>= 'A' and <= 'F');

    private static bool LooksLikeJson(string? mediaType, byte[] payload)
    {
        if (mediaType is not null &&
            (mediaType.Contains("json", StringComparison.OrdinalIgnoreCase) ||
             mediaType.Equals("application/x-ndjson", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        for (int index = 0; index < payload.Length; index++)
        {
            byte value = payload[index];
            if (value is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
            {
                continue;
            }

            return value is (byte)'{' or (byte)'[';
        }

        return false;
    }

    private static bool IsTextMediaType(string? mediaType) =>
        mediaType is not null && mediaType.StartsWith("text/", StringComparison.OrdinalIgnoreCase);

    private static VoiceSynthesisResult InvalidEnvelope(VoiceAudioFormat format, int status, TimeSpan elapsed) =>
        VoiceSynthesisResult.Unavailable(VoiceSynthesisFailure.InvalidEnvelope,
            "语音服务返回了无法解析的响应格式。", format, status, elapsed);

    private static string DescribeHttpStatus(HttpStatusCode status) => (int)status switch
    {
        400 => "语音请求参数被服务拒绝（HTTP 400），请检查模型 ID、音色和音频格式。",
        401 => "API 密钥未通过鉴权（HTTP 401），请检查密钥是否正确或已过期。",
        402 => "语音服务返回 HTTP 402：账户余额不足或所选模型需要付费额度，请检查账号余额或更换模型。",
        403 => "语音服务拒绝访问（HTTP 403），请检查密钥权限或账号实名状态。",
        404 or 405 => $"语音接口不可用（HTTP {(int)status}），请检查 API 基础地址或所选模型。",
        429 => "语音服务限流或额度不足（HTTP 429），请稍后重试或检查配额。",
        _ => $"语音服务返回 HTTP {(int)status}，请检查服务状态和配置。"
    };

    public async Task<VoiceTranscriptionResult> TranscribeAsync(ModelProfile profile, string? key,
        string audioPath, CancellationToken token)
    {
        if (ValidateCloneProfile(profile, key) is { } profileFailure)
        {
            return new VoiceTranscriptionResult(false, null, null, CloneProfileFailureMessage(profileFailure),
                null, profileFailure);
        }

        if (!TryGetCloneAudio(audioPath, out string fileName, out string mediaType))
        {
            return new VoiceTranscriptionResult(false, null, null, InvalidCloneAudioMessage, null,
                VoiceCloneFailure.InvalidAudio);
        }

        Uri endpoint;
        try
        {
            endpoint = MakeUri(profile.BaseUrl, "audio/transcriptions");
        }
        catch (ModelConnectionException error)
        {
            return new VoiceTranscriptionResult(false, null, null, error.Message, null,
                VoiceCloneFailure.MissingProfile);
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(_cloneTranscriptionTimeout);
        HttpRequestMessage? request = null;
        try
        {
            request = BuildCloneRequest(endpoint, profile, key, audioPath, fileName, mediaType,
                [("model", CloneTranscriptionModel)]);
            var transport = _injected ?? (ModelEndpoint.IsLoopback(endpoint) ? Local : Remote);
            using var response = await transport.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                deadline.Token).ConfigureAwait(false);
            int status = (int)response.StatusCode;
            if (status is >= 300 and < 400)
            {
                return new VoiceTranscriptionResult(false, null, null, RedirectCloneMessage, status,
                    VoiceCloneFailure.RedirectRejected);
            }

            if (!response.IsSuccessStatusCode)
            {
                return new VoiceTranscriptionResult(false, null, null, DescribeCloneHttpStatus(response.StatusCode),
                    status, VoiceCloneFailure.Http);
            }

            if (response.Content.Headers.ContentLength > MaxCloneResponseBytes)
            {
                return new VoiceTranscriptionResult(false, null, null, TooLargeCloneResponseMessage, status,
                    VoiceCloneFailure.InvalidResponse);
            }

            byte[]? payload = await ReadBoundedBytesAsync(response.Content, MaxCloneResponseBytes, deadline.Token)
                .ConfigureAwait(false);
            if (payload is null)
            {
                return new VoiceTranscriptionResult(false, null, null, TooLargeCloneResponseMessage, status,
                    VoiceCloneFailure.InvalidResponse);
            }

            token.ThrowIfCancellationRequested();
            return ParseTranscription(payload, status);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return new VoiceTranscriptionResult(false, null, null, "录音识别请求超时，请检查网络后重试。", null,
                VoiceCloneFailure.Timeout);
        }
        catch (ModelConnectionException error)
        {
            return new VoiceTranscriptionResult(false, null, null, error.Message, null,
                VoiceCloneFailure.MissingCredential);
        }
        catch (InvalidDataException)
        {
            token.ThrowIfCancellationRequested();
            return new VoiceTranscriptionResult(false, null, null, InvalidCloneResponseMessage, null,
                VoiceCloneFailure.InvalidResponse);
        }
        catch (Exception error) when (error is HttpRequestException or IOException or UnauthorizedAccessException)
        {
            token.ThrowIfCancellationRequested();
            return new VoiceTranscriptionResult(false, null, null, NetworkCloneMessage, null,
                VoiceCloneFailure.Network);
        }
        finally
        {
            request?.Dispose();
        }
    }

    public async Task<VoiceCloneUploadResult> UploadVoiceAsync(ModelProfile profile, string? key,
        string audioPath, string text, string customName, CancellationToken token)
    {
        if (ValidateCloneProfile(profile, key) is { } profileFailure)
        {
            return new VoiceCloneUploadResult(false, null, CloneProfileFailureMessage(profileFailure), null,
                profileFailure);
        }

        if (!TryGetCloneAudio(audioPath, out string fileName, out string mediaType))
        {
            return new VoiceCloneUploadResult(false, null, InvalidCloneAudioMessage, null,
                VoiceCloneFailure.InvalidAudio);
        }

        Uri endpoint;
        try
        {
            endpoint = MakeUri(profile.BaseUrl, "uploads/audio/voice");
        }
        catch (ModelConnectionException error)
        {
            return new VoiceCloneUploadResult(false, null, error.Message, null, VoiceCloneFailure.MissingProfile);
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(_cloneUploadTimeout);
        HttpRequestMessage? request = null;
        try
        {
            request = BuildCloneRequest(endpoint, profile, key, audioPath, fileName, mediaType,
            [
                ("model", profile.ModelId),
                ("customName", customName),
                ("text", text)
            ]);
            var transport = _injected ?? (ModelEndpoint.IsLoopback(endpoint) ? Local : Remote);
            using var response = await transport.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                deadline.Token).ConfigureAwait(false);
            int status = (int)response.StatusCode;
            if (status is >= 300 and < 400)
            {
                return new VoiceCloneUploadResult(false, null, RedirectCloneMessage, status,
                    VoiceCloneFailure.RedirectRejected);
            }

            if (!response.IsSuccessStatusCode)
            {
                return new VoiceCloneUploadResult(false, null, DescribeCloneHttpStatus(response.StatusCode), status,
                    VoiceCloneFailure.Http);
            }

            if (response.Content.Headers.ContentLength > MaxCloneResponseBytes)
            {
                return new VoiceCloneUploadResult(false, null, TooLargeCloneResponseMessage, status,
                    VoiceCloneFailure.InvalidResponse);
            }

            byte[]? payload = await ReadBoundedBytesAsync(response.Content, MaxCloneResponseBytes, deadline.Token)
                .ConfigureAwait(false);
            if (payload is null)
            {
                return new VoiceCloneUploadResult(false, null, TooLargeCloneResponseMessage, status,
                    VoiceCloneFailure.InvalidResponse);
            }

            token.ThrowIfCancellationRequested();
            return ParseUpload(payload, status);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return new VoiceCloneUploadResult(false, null, "音色上传请求超时，请检查网络后重试。", null,
                VoiceCloneFailure.Timeout);
        }
        catch (ModelConnectionException error)
        {
            return new VoiceCloneUploadResult(false, null, error.Message, null, VoiceCloneFailure.MissingCredential);
        }
        catch (InvalidDataException)
        {
            token.ThrowIfCancellationRequested();
            return new VoiceCloneUploadResult(false, null, InvalidCloneResponseMessage, null,
                VoiceCloneFailure.InvalidResponse);
        }
        catch (Exception error) when (error is HttpRequestException or IOException or UnauthorizedAccessException)
        {
            token.ThrowIfCancellationRequested();
            return new VoiceCloneUploadResult(false, null, NetworkCloneMessage, null, VoiceCloneFailure.Network);
        }
        finally
        {
            request?.Dispose();
        }
    }

    private static VoiceCloneFailure? ValidateCloneProfile(ModelProfile profile, string? key)
    {
        if (profile.Kind != ModelProfileKind.Voice || profile.Voice is null ||
            profile.Voice.Provider != VoiceProvider.SiliconFlow ||
            string.IsNullOrWhiteSpace(profile.BaseUrl) || string.IsNullOrWhiteSpace(profile.ModelId))
        {
            return VoiceCloneFailure.MissingProfile;
        }

        return string.IsNullOrWhiteSpace(key) ? VoiceCloneFailure.MissingCredential : null;
    }

    private static string CloneProfileFailureMessage(VoiceCloneFailure failure) =>
        failure == VoiceCloneFailure.MissingCredential
            ? "请先输入硅基流动 API 密钥。"
            : "语音克隆需要完整的硅基流动语音配置。";

    private static bool TryGetCloneAudio(string audioPath, out string fileName, out string mediaType)
    {
        fileName = "";
        mediaType = "";
        if (string.IsNullOrWhiteSpace(audioPath))
        {
            return false;
        }

        string extension;
        try
        {
            extension = Path.GetExtension(audioPath);
        }
        catch (ArgumentException)
        {
            return false;
        }

        if (extension.Equals(".mp3", StringComparison.OrdinalIgnoreCase))
        {
            fileName = "recording.mp3";
            mediaType = "audio/mpeg";
        }
        else if (extension.Equals(".wav", StringComparison.OrdinalIgnoreCase))
        {
            fileName = "recording.wav";
            mediaType = "audio/wav";
        }
        else
        {
            return false;
        }

        try
        {
            var info = new FileInfo(audioPath);
            return info.Exists && info.Length > 0 && info.Length <= MaxCloneAudioBytes;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException)
        {
            return false;
        }
    }

    private static HttpRequestMessage BuildCloneRequest(Uri endpoint, ModelProfile profile, string? key,
        string audioPath, string fileName, string mediaType, IReadOnlyList<(string Name, string Value)> fields)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        try
        {
            ApplyBearer(request, key);
            var content = new MultipartFormDataContent();
            request.Content = content;
            var file = new StreamContent(File.Open(audioPath, FileMode.Open, FileAccess.Read, FileShare.Read));
            file.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
            content.Add(file, "file", fileName);
            foreach (var field in fields)
            {
                content.Add(new StringContent(field.Value, Encoding.UTF8), field.Name);
            }

            return request;
        }
        catch
        {
            request.Dispose();
            throw;
        }
    }

    private static VoiceTranscriptionResult ParseTranscription(byte[] payload, int status)
    {
        try
        {
            using var json = JsonDocument.Parse(payload);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("text", out var textNode) || textNode.ValueKind != JsonValueKind.String)
            {
                return new VoiceTranscriptionResult(false, null, null, InvalidCloneResponseMessage, status,
                    VoiceCloneFailure.InvalidResponse);
            }

            string text = textNode.GetString() ?? "";
            if (!root.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object ||
                !usage.TryGetProperty("seconds", out var secondsNode) || secondsNode.ValueKind != JsonValueKind.Number ||
                !secondsNode.TryGetDouble(out double seconds) || !double.IsFinite(seconds) || seconds <= 0)
            {
                return new VoiceTranscriptionResult(false, null, null, InvalidCloneResponseMessage, status,
                    VoiceCloneFailure.InvalidResponse);
            }

            return new VoiceTranscriptionResult(true, text, seconds, "录音识别成功。", status,
                VoiceCloneFailure.None);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            return new VoiceTranscriptionResult(false, null, null, InvalidCloneResponseMessage, status,
                VoiceCloneFailure.InvalidResponse);
        }
    }

    private static VoiceCloneUploadResult ParseUpload(byte[] payload, int status)
    {
        try
        {
            using var json = JsonDocument.Parse(payload);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("uri", out var uriNode) || uriNode.ValueKind != JsonValueKind.String)
            {
                return new VoiceCloneUploadResult(false, null, InvalidCloneResponseMessage, status,
                    VoiceCloneFailure.InvalidResponse);
            }

            string? uri = uriNode.GetString();
            if (uri is null)
            {
                return new VoiceCloneUploadResult(false, null, InvalidCloneResponseMessage, status,
                    VoiceCloneFailure.InvalidResponse);
            }

            return new VoiceCloneUploadResult(true, uri, "音色上传成功。", status, VoiceCloneFailure.None);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            return new VoiceCloneUploadResult(false, null, InvalidCloneResponseMessage, status,
                VoiceCloneFailure.InvalidResponse);
        }
    }

    private static string DescribeCloneHttpStatus(HttpStatusCode status) => (int)status switch
    {
        400 => "录音上传参数被服务拒绝（HTTP 400），请检查录音格式、模型 ID 和音色名称。",
        401 => "API 密钥未通过鉴权（HTTP 401），请检查密钥是否正确或已过期。",
        402 => "语音服务返回 HTTP 402：账户余额不足或所选模型需要付费额度，请检查账号余额或更换模型。",
        403 => "语音服务拒绝访问（HTTP 403），请检查密钥权限或账号是否已完成实名认证。",
        404 or 405 => $"语音克隆接口不可用（HTTP {(int)status}），请检查 API 基础地址或所选模型。",
        429 => "语音服务限流或额度不足（HTTP 429），请稍后重试或检查配额。",
        _ => $"语音服务返回 HTTP {(int)status}，请检查服务状态和配置。"
    };

    public void Dispose() => _injected?.Dispose();
}
