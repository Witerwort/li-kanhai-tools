using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LiKanhaiTools;

internal sealed class ModelProfileStore(string directory) : IModelProfileStore
{
    private const int MaxProfiles = 256;
    private const long MaxConfigBytes = 16 * 1024 * 1024;
    private readonly string _path = Path.GetFullPath(Path.Combine(directory, "features", "model-connections", "profiles.json"));

    public Task<ModelProfileStoreSnapshot> ReadAsync(CancellationToken token) => Task.Run(() => Read().Snapshot, token);

    public Task<ModelProfileStoreSnapshot> UpdateAsync(long expectedRevision,
        Func<ModelProfileStoreSnapshot, ModelProfileStoreSnapshot> change, CancellationToken token) => Task.Run(() =>
    {
        string name = "Global\\Kanhai.ModelConnections." + Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(_path.ToUpperInvariant())));
        try
        {
            using var mutex = new Mutex(false, name);
            if (!Acquire(mutex, token))
                throw new ModelConnectionException("模型配置正被其他窗口保存，请稍候重试。");
            try
            {
                token.ThrowIfCancellationRequested();
                var (document, nodes, current) = Read();
                if (current.Revision != expectedRevision)
                    throw new ModelConnectionException("模型配置已在另一窗口修改，请重新读取后再操作。");
                if (current.Revision == long.MaxValue)
                    throw new ModelConnectionException("模型配置的修订号超出可保存范围，已保留原文件。");
                var updated = change(current) with { Revision = checked(current.Revision + 1) };
                if (updated.Profiles.Count > MaxProfiles)
                    throw new ModelConnectionException($"最多可保存 {MaxProfiles} 组模型配置。");
                try
                {
                    WriteDocument(document, nodes, updated);
                    if (Encoding.UTF8.GetByteCount(document.ToJsonString(new JsonSerializerOptions { WriteIndented = true })) > MaxConfigBytes)
                        throw new ModelConnectionException("模型配置文件超出大小限制，已保留原文件。");
                }
                catch (Exception error) when (error is JsonException or ArgumentException or InvalidOperationException)
                {
                    throw InvalidFile();
                }
                token.ThrowIfCancellationRequested();
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                JsonObjectFile.Save(_path, document);
                return updated;
            }
            finally { mutex.ReleaseMutex(); }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new ModelConnectionException("无法保存模型配置，请检查工具目录的写入权限或文件占用。");
        }
    }, token);

    private static bool Acquire(Mutex mutex, CancellationToken token)
    {
        try
        {
            int result = WaitHandle.WaitAny([mutex, token.WaitHandle], TimeSpan.FromSeconds(5));
            if (result == 1) token.ThrowIfCancellationRequested();
            return result == 0;
        }
        catch (AbandonedMutexException) { return true; }
    }

    private (JsonObject Document, Dictionary<Guid, JsonObject> Nodes, ModelProfileStoreSnapshot Snapshot) Read()
    {
        try
        {
            using var file = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (file.Length > MaxConfigBytes || JsonNode.Parse(file) is not JsonObject document ||
                document["profiles"] is not JsonArray entries || entries.Count > MaxProfiles ||
                document["revision"] is not JsonValue version || !version.TryGetValue<long>(out long revision) ||
                revision < 0)
                throw InvalidFile();

            var profiles = new List<StoredModelProfile>(entries.Count);
            var nodes = new Dictionary<Guid, JsonObject>(entries.Count);
            var kinds = new Dictionary<Guid, ModelProfileKind>(entries.Count);
            foreach (var entry in entries)
            {
                if (entry is not JsonObject item || !Guid.TryParseExact(RequiredText(item, "id", 36), "D", out Guid id) ||
                    id == Guid.Empty || !nodes.TryAdd(id, item))
                    throw InvalidFile();

                string? kindText = OptionalText(item, "kind", 16);
                ModelProfileKind kind = ModelProfileKind.Text;
                if (kindText is not null)
                {
                    if (!Enum.TryParse(kindText, out kind) || kindText != kind.ToString() || !Enum.IsDefined(kind))
                        throw InvalidFile();
                }

                ModelProvider provider;
                if (kind == ModelProfileKind.Voice && item["provider"] is null)
                {
                    provider = ModelProvider.Custom;
                }
                else
                {
                    string providerText = RequiredText(item, "provider", 32);
                    if (!Enum.TryParse(providerText, out provider) || providerText != provider.ToString() || !Enum.IsDefined(provider))
                        throw InvalidFile();
                }

                string name = RequiredText(item, "name", 80);
                string baseUrl = RequiredText(item, "baseUrl", 2048);
                string model = RequiredText(item, "modelId", 256, canBeEmpty: true);
                string? protectedKey = OptionalText(item, "protectedKey", 32768);
                if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out Uri? address) || address.Host.Length == 0 ||
                    address.UserInfo.Length > 0 || address.Query.Length > 0 || address.Fragment.Length > 0 ||
                    (address.Scheme != Uri.UriSchemeHttps && !(address.Scheme == Uri.UriSchemeHttp && ModelEndpoint.IsLoopback(address))))
                    throw InvalidFile();

                VoiceProfileOptions? voice = null;
                if (kind == ModelProfileKind.Voice)
                {
                    string voiceProviderText = RequiredText(item, "voiceProvider", 32);
                    if (!Enum.TryParse(voiceProviderText, out VoiceProvider voiceProvider) ||
                        voiceProviderText != voiceProvider.ToString() || !Enum.IsDefined(voiceProvider))
                        throw InvalidFile();
                    string voiceId = RequiredText(item, "voiceId", 128);
                    double voiceSpeed = RequiredSpeed(item, "voiceSpeed");
                    string formatText = RequiredText(item, "voiceFormat", 16);
                    if (!Enum.TryParse(formatText, out VoiceAudioFormat format) ||
                        formatText != format.ToString() || !Enum.IsDefined(format))
                        throw InvalidFile();
                    voice = new(voiceProvider, voiceId, voiceSpeed, format);
                }

                kinds[id] = kind;
                profiles.Add(new(new(id, name, provider, baseUrl, model, protectedKey is not null, kind, voice), protectedKey));
            }

            string? defaultValue = OptionalText(document, "defaultId", 36);
            Guid? defaultId = null;
            if (defaultValue is not null)
            {
                if (!Guid.TryParseExact(defaultValue, "D", out Guid parsed) ||
                    !kinds.TryGetValue(parsed, out var defaultKind) || defaultKind != ModelProfileKind.Text)
                    throw InvalidFile();
                defaultId = parsed;
            }

            string? defaultVoiceValue = OptionalText(document, "defaultVoiceId", 36);
            Guid? defaultVoiceId = null;
            if (defaultVoiceValue is not null)
            {
                if (!Guid.TryParseExact(defaultVoiceValue, "D", out Guid parsedVoice) ||
                    !kinds.TryGetValue(parsedVoice, out var voiceKind) || voiceKind != ModelProfileKind.Voice)
                    throw InvalidFile();
                defaultVoiceId = parsedVoice;
            }

            return (document, nodes, new(revision, defaultId, profiles.AsReadOnly(), defaultVoiceId));
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return (new JsonObject(), new Dictionary<Guid, JsonObject>(), new(0, null, Array.Empty<StoredModelProfile>(), null));
        }
        catch (Exception error) when (error is JsonException or ArgumentException or InvalidOperationException)
        {
            throw InvalidFile();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new ModelConnectionException("无法读取模型配置，请检查工具目录权限或文件占用。");
        }
    }

    private static void WriteDocument(JsonObject document, Dictionary<Guid, JsonObject> nodes,
        ModelProfileStoreSnapshot snapshot)
    {
        var entries = new JsonArray();
        foreach (var (profile, protectedKey) in snapshot.Profiles)
        {
            var entry = nodes.TryGetValue(profile.Id, out var existing) ? (JsonObject)existing.DeepClone() : new JsonObject();
            entry["id"] = profile.Id.ToString("D");
            entry["name"] = profile.Name;
            entry["kind"] = profile.Kind.ToString();
            entry["provider"] = profile.Provider.ToString();
            entry["baseUrl"] = profile.BaseUrl;
            entry["modelId"] = profile.ModelId;
            entry["protectedKey"] = protectedKey;
            if (profile.Kind == ModelProfileKind.Voice && profile.Voice is { } voice)
            {
                entry["voiceProvider"] = voice.Provider.ToString();
                entry["voiceId"] = voice.VoiceId;
                entry["voiceSpeed"] = voice.Speed;
                entry["voiceFormat"] = voice.Format.ToString();
            }
            else
            {
                entry.Remove("voiceProvider");
                entry.Remove("voiceId");
                entry.Remove("voiceSpeed");
                entry.Remove("voiceFormat");
            }
            entries.Add(entry);
        }
        document["revision"] = snapshot.Revision;
        document["defaultId"] = snapshot.DefaultId?.ToString("D");
        document["defaultVoiceId"] = snapshot.DefaultVoiceId?.ToString("D");
        document["profiles"] = entries;
    }

    private static double RequiredSpeed(JsonObject value, string property) =>
        value[property] is JsonValue node && node.TryGetValue<double>(out double speed) &&
        double.IsFinite(speed) && speed is >= 0.5 and <= 2.0 ? speed : throw InvalidFile();

    private static string? OptionalText(JsonObject value, string property, int maxLength) =>
        value[property] is null ? null : RequiredText(value, property, maxLength);

    private static string RequiredText(JsonObject value, string property, int maxLength, bool canBeEmpty = false) =>
        value[property] is JsonValue node && node.TryGetValue<string>(out var text) && text is not null &&
        (canBeEmpty || text.Length > 0) && text.Length <= maxLength && !text.Any(char.IsControl) ? text : throw InvalidFile();

    private static ModelConnectionException InvalidFile() => new("模型配置文件格式无效，已保留原文件。请恢复配置后重新读取。");
}
