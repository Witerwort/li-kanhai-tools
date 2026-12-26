using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LiKanhaiTools;

internal sealed partial class ModelCatalogClient
{
    public async Task<string?> GenerateAsync(ModelProfile profile, string? key, string system, string prompt,
        CancellationToken token) =>
        (await GenerateDetailedAsync(profile, key, system, prompt, token).ConfigureAwait(false)).Content;

    public Task<ModelGenerationResult> GenerateDetailedAsync(ModelProfile profile, string? key, string system,
        string prompt, CancellationToken token) =>
        GenerateCoreAsync(profile, key, system, prompt, expectJson: true, token);

    public Task<ModelGenerationResult> GeneratePlainTextDetailedAsync(ModelProfile profile, string? key, string system,
        string prompt, CancellationToken token) =>
        GenerateCoreAsync(profile, key, system, prompt, expectJson: false, token);

    private async Task<ModelGenerationResult> GenerateCoreAsync(ModelProfile profile, string? key, string system,
        string prompt, bool expectJson, CancellationToken token)
    {
        var watch = Stopwatch.StartNew();
        int? status = null;
        string? finish = null;
        ModelGenerationResult Result(ModelGenerationFailure failure, string? content = null, string? preview = null) =>
            new(content, preview, status, finish, watch.Elapsed, failure);
        bool claude = profile.Provider == ModelProvider.Anthropic;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(_generationTimeout);
        try
        {
            var messages = new[] { new { role = "system", content = system }, new { role = "user", content = prompt } };
            var uri = MakeUri(profile, claude ? "messages" : "chat/completions");
            var transport = _injected ?? (ModelEndpoint.IsLoopback(uri) ? Local : Remote);
            using var request = new HttpRequestMessage(HttpMethod.Post, uri);
            ApplyAuthentication(request, profile.Provider, key);
            if (claude)
            {
                using var capability = new HttpRequestMessage(HttpMethod.Get,
                    MakeUri(profile, "models/" + Uri.EscapeDataString(profile.ModelId)));
                ApplyAuthentication(capability, profile.Provider, key);
                using var model = await transport.SendAsync(capability, HttpCompletionOption.ResponseHeadersRead, deadline.Token)
                    .ConfigureAwait(false);
                status = (int)model.StatusCode;
                if (!model.IsSuccessStatusCode) return Result(ModelGenerationFailure.ProviderLimitUnavailable);
                using var metadata = await ReadGenerationJsonAsync(model.Content, deadline.Token).ConfigureAwait(false);
                if (metadata is null || metadata.RootElement.ValueKind != JsonValueKind.Object ||
                    !metadata.RootElement.TryGetProperty("max_tokens", out var max) || max.ValueKind != JsonValueKind.Number ||
                    !max.TryGetInt32(out int supportedOutput) || supportedOutput <= 0)
                    return Result(ModelGenerationFailure.ProviderLimitUnavailable);
                // Claude Messages requires this field. Use the chosen model's advertised maximum.
                request.Content = JsonContent.Create(new { model = profile.ModelId, max_tokens = supportedOutput, system, messages = messages[1..] });
            }
            else if (uri.Scheme == Uri.UriSchemeHttps && uri.IdnHost.Equals("api.deepseek.com", StringComparison.OrdinalIgnoreCase))
            {
                request.Content = expectJson
                    ? JsonContent.Create(new
                    {
                        model = profile.ModelId,
                        messages,
                        thinking = new { type = "disabled" },
                        response_format = new { type = "json_object" }
                    })
                    : JsonContent.Create(new
                    {
                        model = profile.ModelId,
                        messages,
                        thinking = new { type = "disabled" }
                    });
            }
            else request.Content = JsonContent.Create(new { model = profile.ModelId, messages });

            status = null;
            using var response = await transport.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token)
                .ConfigureAwait(false);
            status = (int)response.StatusCode;
            if (!response.IsSuccessStatusCode) return Result(ModelGenerationFailure.Http);
            using var json = await ReadGenerationJsonAsync(response.Content, deadline.Token).ConfigureAwait(false);
            if (json is null) return Result(ModelGenerationFailure.ResponseTooLarge);
            var root = json.RootElement;
            var block = claude ? root : root.GetProperty("choices")[0];
            if (block.TryGetProperty(claude ? "stop_reason" : "finish_reason", out var reason) && reason.ValueKind == JsonValueKind.String)
                finish = StandardFinishReason(reason.GetString());
            string? output = claude
                ? string.Concat(block.GetProperty("content").EnumerateArray()
                    .Where(item => item.GetProperty("type").GetString() == "text").Select(item => item.GetProperty("text").GetString()))
                : block.GetProperty("message").GetProperty("content").GetString();
            if (string.IsNullOrWhiteSpace(output)) return Result(ModelGenerationFailure.Empty);
            if (!string.IsNullOrEmpty(key) && ContainsCredential(output, key))
                return Result(ModelGenerationFailure.CredentialsInContent);
            return Result(ModelGenerationFailure.None, output, RedactAssistantText(output));
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return Result(ModelGenerationFailure.Timeout); }
        catch (Exception error) when (error is HttpRequestException or IOException)
        {
            token.ThrowIfCancellationRequested();
            return Result(ModelGenerationFailure.Network);
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException
            or IndexOutOfRangeException or ArgumentException)
        {
            token.ThrowIfCancellationRequested();
            return Result(ModelGenerationFailure.InvalidEnvelope);
        }
    }

    private static string StandardFinishReason(string? reason) => reason switch
    {
        "stop" or "length" or "content_filter" or "tool_calls" or "function_call" or "insufficient_system_resource" or
        "end_turn" or "max_tokens" or "stop_sequence" or "refusal" or "pause_turn" => reason,
        _ => "unknown"
    };

    private static async Task<JsonDocument?> ReadGenerationJsonAsync(HttpContent content, CancellationToken token)
    {
        if (content.Headers.ContentLength > MaxResponseBytes) return null;
        using var stream = await content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int count;
        while ((count = await stream.ReadAsync(chunk.AsMemory(), token).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + count > MaxResponseBytes) return null;
            buffer.Write(chunk, 0, count);
        }
        return JsonDocument.Parse(buffer.GetBuffer().AsMemory(0, checked((int)buffer.Length)));
    }

    private static bool ContainsCredential(string output, string key)
    {
        if (output.Contains(key, StringComparison.Ordinal)) return true;

        string decodedOutput = output;
        string decodedKey = DecodeCredentialText(key);
        for (int depth = 0; depth < 3; depth++)
        {
            string next = DecodeCredentialText(decodedOutput);
            if (next.Contains(key, StringComparison.Ordinal) || next.Contains(decodedKey, StringComparison.Ordinal))
                return true;
            if (next == decodedOutput) break;
            decodedOutput = next;
        }

        // Provider text can itself contain JSON text with an extra layer of string escaping.
        return output.Contains(JsonEncodedText.Encode(key).ToString(), StringComparison.Ordinal) ||
            output.Contains(JsonEncodedText.Encode(key, System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping)
                .ToString(), StringComparison.Ordinal);
    }

    private static string DecodeCredentialText(string text) =>
        Regex.Replace(text, """\\(?:u([0-9a-fA-F]{4})|([\\/"]))""",
            match => match.Groups[1].Success
                ? ((char)Convert.ToInt32(match.Groups[1].Value, 16)).ToString()
                : match.Groups[2].Value);

    private static string DiagnosticText(string output) =>
        Regex.Replace(output.Replace(@"\/", "/"), @"\\u([A-Fa-f0-9]{4})",
            match => ((char)Convert.ToInt32(match.Groups[1].Value, 16)).ToString());

    private static string RedactAssistantText(string output)
    {
        string text = DiagnosticText(output);
        // Redact before truncating so a cutoff cannot expose the first half of a secret.
        text = Regex.Replace(text,
            """
                (?ix) (?:https?://|www\.)[^\s"'<>]+ | (?:[a-z]:[\\/]|\\\\)[^\r\n,"'<>]+
                | [a-z0-9._%+\-]+@[a-z0-9.\-]+\.[a-z]{2,} | \b(?:bearer\s+)?(?:sk-|pk-|rk-|gh[pousr]_|xox[a-z]-)[a-z0-9_\-]{6,}
                | \beyJ[a-z0-9_-]+\.[a-z0-9_-]+(?:\.[a-z0-9_-]+)? | \b[a-z0-9_\-]{32,}\b
                | \b(?:\d{1,3}\.){3}\d{1,3}\b | (?<!\d)\d{7,}(?!\d)
                | (?:token|api[_ -]?key|password|secret|uid|cookie|authorization|密钥|密码|账号)["'\s]*[:=]["'\s]*[^\s"',}\]]+
                """, "[已脱敏]", RegexOptions.CultureInvariant);
        text = new string(text.Where(character => !char.IsControl(character) || character is '\r' or '\n' or '\t')
            .Where(character => char.GetUnicodeCategory(character) != System.Globalization.UnicodeCategory.Format).ToArray());
        return text.Length <= 10000 ? text : text[..10000] + "\n[预览已截短]";
    }
}
