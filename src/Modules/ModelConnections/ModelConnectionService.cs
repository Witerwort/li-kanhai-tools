using System.Globalization;
using System.Security.Cryptography;

namespace LiKanhaiTools;

internal sealed class ModelConnectionService(IModelProfileStore store, IModelKeyProtector keys,
    IModelCatalogClient client, IVoiceSynthesisClient? voiceClient, IVoiceCloneClient? cloneClient = null)
{
    public ModelConnectionService(IModelProfileStore store, IModelKeyProtector keys, IModelCatalogClient client)
        : this(store, keys, client, null)
    {
    }

    private readonly IVoiceCloneClient? _cloneClient = cloneClient ?? (voiceClient as IVoiceCloneClient);
    private const double MinVoiceSpeed = 0.5;
    private const double MaxVoiceSpeed = 2.0;
    private const int MaxVoiceIdLength = 128;
    private const int MaxSynthesisTextLength = 2000;
    private const string DefaultPreviewText = "栗子看海语音连接测试成功，欢迎来到三国志十四看海解说。";
    private const string CloneVoiceModel = "FunAudioLLM/CosyVoice2-0.5B";
    private const string CloneVoicePlaceholderId = "speech:clone-pending";
    private const string RevisionConflictMessage = "模型配置已在另一窗口修改，请重新读取后再操作。";
    private const string CloneSaveIncompatibleMessage =
        "该语音配置在另一窗口已改为其他服务商或模型，新音色 ID 未保存。请复制表单中的新音色 ID，再重新读取配置并重新设置。";

    internal bool SupportsVoiceClone => _cloneClient is not null;

    public static IReadOnlyList<ModelProviderInfo> Providers { get; } = Array.AsReadOnly<ModelProviderInfo>(
    [
        new(ModelProvider.OpenAI, "OpenAI", "https://api.openai.com/v1"),
        new(ModelProvider.Anthropic, "Anthropic · Claude", "https://api.anthropic.com/v1"),
        new(ModelProvider.Gemini, "Google · Gemini", "https://generativelanguage.googleapis.com/v1beta/openai"),
        new(ModelProvider.DeepSeek, "DeepSeek", "https://api.deepseek.com"),
        new(ModelProvider.SiliconFlow, "硅基流动", "https://api.siliconflow.cn/v1"),
        new(ModelProvider.Custom, "自定义 · OpenAI 兼容", "")
    ]);

    public static IReadOnlyList<VoiceProviderInfo> VoiceProviders { get; } = Array.AsReadOnly<VoiceProviderInfo>(
    [
        new(VoiceProvider.OpenAI, "OpenAI TTS", "https://api.openai.com/v1", "gpt-4o-mini-tts", "alloy"),
        new(VoiceProvider.SiliconFlow, "硅基流动 · SiliconFlow", "https://api.siliconflow.cn/v1",
            "FunAudioLLM/CosyVoice2-0.5B", "FunAudioLLM/CosyVoice2-0.5B:alex"),
        new(VoiceProvider.Volcengine, "火山引擎 · 豆包语音", "https://openspeech.bytedance.com/api/v3/tts",
            "seed-tts-2.0", "zh_female_shuangkuaisisi_moon_bigtts"),
        new(VoiceProvider.MiniMax, "MiniMax 语音", "https://api.minimaxi.com/v1", "speech-02-turbo", "male-qn-qingse"),
        new(VoiceProvider.DashScope, "阿里云百炼 · DashScope", "https://dashscope.aliyuncs.com/api/v1",
            "cosyvoice-v2", "longxiaochun_v2"),
        new(VoiceProvider.Custom, "自定义 · OpenAI 兼容 TTS", "", "tts-1", "alloy")
    ]);

    public static IReadOnlyList<string> GetSuggestedVoiceModels(VoiceProvider provider) => provider switch
    {
        VoiceProvider.OpenAI => Array.AsReadOnly(["gpt-4o-mini-tts", "tts-1", "tts-1-hd"]),
        VoiceProvider.SiliconFlow => Array.AsReadOnly(
            ["FunAudioLLM/CosyVoice2-0.5B", "IndexTeam/IndexTTS-2", "fishaudio/fish-speech-1.5"]),
        VoiceProvider.Volcengine => Array.AsReadOnly(["seed-tts-2.0", "volcano_tts"]),
        VoiceProvider.MiniMax => Array.AsReadOnly(["speech-02-turbo", "speech-02-hd"]),
        VoiceProvider.DashScope => Array.AsReadOnly(["cosyvoice-v2", "cosyvoice-v1"]),
        _ => Array.Empty<string>()
    };

    public async Task<ModelProfileSnapshot> LoadAsync(CancellationToken token = default) =>
        ToPublic(await store.ReadAsync(token).ConfigureAwait(false));

    public async Task<ModelProfile?> ResolveAsync(Guid? id = null, CancellationToken token = default)
    {
        var snapshot = await store.ReadAsync(token).ConfigureAwait(false);
        var entry = Find(snapshot, id ?? snapshot.DefaultId);
        return entry?.Profile.Kind == ModelProfileKind.Text ? entry.Profile : null;
    }

    public async Task<ModelProfile?> ResolveVoiceAsync(Guid? id = null, CancellationToken token = default)
    {
        var snapshot = await store.ReadAsync(token).ConfigureAwait(false);
        var entry = Find(snapshot, id ?? snapshot.DefaultVoiceId);
        return entry?.Profile.Kind == ModelProfileKind.Voice ? entry.Profile : null;
    }

    public async Task<string?> GenerateAsync(Guid? id, string system, string prompt, CancellationToken token = default) =>
        (await GenerateDetailedAsync(id, system, prompt, token).ConfigureAwait(false)).Content;

    public Task<ModelGenerationResult> GenerateDetailedAsync(Guid? id, string system, string prompt,
        CancellationToken token = default) =>
        GenerateInternalAsync(id, system, prompt, plainText: false, token);

    public Task<ModelGenerationResult> GeneratePlainTextDetailedAsync(Guid? id, string system, string prompt,
        CancellationToken token = default) =>
        GenerateInternalAsync(id, system, prompt, plainText: true, token);

    private async Task<ModelGenerationResult> GenerateInternalAsync(Guid? id, string system, string prompt,
        bool plainText, CancellationToken token)
    {
        var snapshot = await store.ReadAsync(token).ConfigureAwait(false);
        var entry = Find(snapshot, id ?? snapshot.DefaultId);
        if (entry is null || entry.Profile.Kind != ModelProfileKind.Text ||
            string.IsNullOrWhiteSpace(entry.Profile.ModelId))
            return ModelGenerationResult.Unavailable(ModelGenerationFailure.MissingProfile);
        string? key = entry.ProtectedKey is { } protectedKey ? keys.Unprotect(entry.Profile, protectedKey) : null;
        if (key is null && entry.Profile.Provider != ModelProvider.Custom)
            return ModelGenerationResult.Unavailable(ModelGenerationFailure.MissingCredential);
        return plainText
            ? await client.GeneratePlainTextDetailedAsync(entry.Profile, key, system, prompt, token).ConfigureAwait(false)
            : await client.GenerateDetailedAsync(entry.Profile, key, system, prompt, token).ConfigureAwait(false);
    }

    public async Task<VoiceSynthesisResult> SynthesizeAsync(Guid? id, VoiceSynthesisRequest request,
        CancellationToken token = default)
    {
        if (voiceClient is null)
            return VoiceSynthesisResult.Unavailable(VoiceSynthesisFailure.ClientUnavailable, "语音合成客户端未初始化。");
        string? inputError = ValidateSynthesisRequest(request);
        if (inputError is not null)
            return VoiceSynthesisResult.Unavailable(VoiceSynthesisFailure.InvalidInput, inputError);

        var snapshot = await store.ReadAsync(token).ConfigureAwait(false);
        var entry = Find(snapshot, id ?? snapshot.DefaultVoiceId);
        if (entry is null || entry.Profile.Kind != ModelProfileKind.Voice || entry.Profile.Voice is null ||
            string.IsNullOrWhiteSpace(entry.Profile.ModelId))
            return VoiceSynthesisResult.Unavailable(VoiceSynthesisFailure.MissingProfile, "未找到可用的语音模型配置。");

        string? key;
        try
        {
            key = entry.ProtectedKey is { } protectedKey ? keys.Unprotect(entry.Profile, protectedKey) : null;
        }
        catch (ModelConnectionException error)
        {
            return VoiceSynthesisResult.Unavailable(VoiceSynthesisFailure.MissingCredential, error.Message,
                request.Format ?? entry.Profile.Voice.Format);
        }

        if (key is null && !AllowsKeylessVoice(entry.Profile))
            return VoiceSynthesisResult.Unavailable(VoiceSynthesisFailure.MissingCredential,
                "所选语音配置未保存 API 密钥。本机回环自定义服务可不设密钥。",
                request.Format ?? entry.Profile.Voice.Format);

        var normalized = new VoiceSynthesisRequest(request.Text.Trim(),
            request.Speed ?? entry.Profile.Voice.Speed,
            request.Format ?? entry.Profile.Voice.Format);
        return await voiceClient.SynthesizeAsync(entry.Profile, key, normalized, token).ConfigureAwait(false);
    }

    public async Task<VoiceSynthesisResult> PreviewVoiceAsync(ModelProfileDraft draft, long expectedRevision,
        string? sampleText = null, CancellationToken token = default)
    {
        if (voiceClient is null)
            throw new ModelConnectionException("语音合成客户端未初始化。");
        if (draft.Kind != ModelProfileKind.Voice)
            throw new ModelConnectionException("仅语音模型配置支持试听测试。");
        var snapshot = await store.ReadAsync(token).ConfigureAwait(false);
        if (snapshot.Revision != expectedRevision)
            throw new ModelConnectionException("模型配置已在另一窗口修改，请重新读取后再操作。");
        var old = FindExisting(snapshot, draft.Id);
        var input = Validate(draft, old, requireName: false);
        if (string.IsNullOrWhiteSpace(input.Profile.ModelId))
            throw new ModelConnectionException("请先填写语音模型 ID。");

        string? key = input.NewKey.Length > 0 ? input.NewKey : null;
        if (key is null && !draft.ClearKey && old?.ProtectedKey is { } protectedKey)
            key = keys.Unprotect(input.Profile, protectedKey);
        if (key is null && !AllowsKeylessVoice(input.Profile))
            throw new ModelConnectionException("请先输入此语音服务商的 API 密钥。本机回环自定义服务可不设密钥。");

        string text = string.IsNullOrWhiteSpace(sampleText) ? DefaultPreviewText : sampleText.Trim();
        if (text.Length > MaxSynthesisTextLength)
            throw new ModelConnectionException($"试听文本不能超过 {MaxSynthesisTextLength} 个字符。");

        var voice = input.Profile.Voice!;
        return await voiceClient.SynthesizeAsync(input.Profile, key,
            new VoiceSynthesisRequest(text, voice.Speed, voice.Format), token).ConfigureAwait(false);
    }

    public async Task<ModelListResult> ListVoiceModelsAsync(ModelProfileDraft draft, long expectedRevision,
        CancellationToken token = default)
    {
        if (voiceClient is null)
            throw new ModelConnectionException("语音合成客户端未初始化。");
        if (draft.Kind != ModelProfileKind.Voice)
            throw new ModelConnectionException("仅语音模型配置支持获取语音模型列表。");
        var snapshot = await store.ReadAsync(token).ConfigureAwait(false);
        if (snapshot.Revision != expectedRevision)
            throw new ModelConnectionException("模型配置已在另一窗口修改，请重新读取后再操作。");
        var old = FindExisting(snapshot, draft.Id);
        var input = Validate(draft, old, requireName: false);

        string? key = input.NewKey.Length > 0 ? input.NewKey : null;
        if (key is null && !draft.ClearKey && old?.ProtectedKey is { } protectedKey)
            key = keys.Unprotect(input.Profile, protectedKey);
        if (key is null && !AllowsKeylessVoice(input.Profile))
            throw new ModelConnectionException("请先输入此语音服务商的 API 密钥。本机回环自定义服务可不设密钥。");

        return await voiceClient.ListModelsAsync(input.Profile, key, token).ConfigureAwait(false);
    }

    public async Task<VoiceCloneResult> CloneVoiceAsync(ModelProfileDraft draft, long expectedRevision,
        string audioPath, CancellationToken token = default)
    {
        if (draft.Kind != ModelProfileKind.Voice)
            throw new ModelConnectionException("仅语音模型配置支持上传录音克隆音色。");
        if (draft.Voice is not { Provider: VoiceProvider.SiliconFlow } voiceDraft)
            throw new ModelConnectionException("仅硅基流动语音配置支持上传录音克隆音色。");
        if (!string.Equals((draft.ModelId ?? "").Trim(), CloneVoiceModel, StringComparison.Ordinal))
            throw new ModelConnectionException("仅 FunAudioLLM/CosyVoice2-0.5B 模型支持上传录音克隆音色。");
        var clone = _cloneClient ?? throw new ModelConnectionException("语音克隆客户端未初始化。");

        var snapshot = await store.ReadAsync(token).ConfigureAwait(false);
        if (snapshot.Revision != expectedRevision)
            throw new ModelConnectionException("模型配置已在另一窗口修改，请重新读取后再操作。");
        var old = FindExisting(snapshot, draft.Id);

        string realVoiceId = (voiceDraft.VoiceId ?? "").Trim();
        ModelProfileDraft validationDraft = string.IsNullOrWhiteSpace(realVoiceId)
            ? WithVoiceId(draft, CloneVoicePlaceholderId)
            : draft;
        var input = Validate(validationDraft, old, requireName: true);

        string? key = input.NewKey.Length > 0 ? input.NewKey : null;
        if (key is null && !draft.ClearKey && old?.ProtectedKey is { } protectedKey)
            key = keys.Unprotect(input.Profile, protectedKey);
        if (key is null)
            throw new ModelConnectionException("请先输入此服务商的 API 密钥。");

        var profile = input.Profile;
        if (profile.Voice is { } voiceOptions && !string.Equals(voiceOptions.VoiceId, realVoiceId, StringComparison.Ordinal))
            profile = profile with { Voice = voiceOptions with { VoiceId = realVoiceId } };

        var transcription = await clone.TranscribeAsync(profile, key, audioPath, token).ConfigureAwait(false);
        if (!transcription.Success)
            return new VoiceCloneResult(false, null, null, null, transcription.AudioSeconds,
                string.IsNullOrWhiteSpace(transcription.Message) ? "录音识别失败。" : transcription.Message,
                transcription.HttpStatus, transcription.Failure);

        string transcript = (transcription.Text ?? "").Trim();
        if (transcription.AudioSeconds is not { } audioSeconds || !double.IsFinite(audioSeconds) || audioSeconds <= 0)
            return new VoiceCloneResult(false, null, null, transcript, transcription.AudioSeconds,
                "录音识别结果缺少有效的时长信息，请重新上传录音。", transcription.HttpStatus,
                VoiceCloneFailure.InvalidResponse);
        if (audioSeconds >= 30)
            return new VoiceCloneResult(false, null, null, transcript, audioSeconds,
                "录音时长须小于 30 秒（建议 8–10 秒），请缩短录音后重试。", transcription.HttpStatus,
                VoiceCloneFailure.AudioTooLong);
        if (transcript.Length == 0)
            return new VoiceCloneResult(false, null, null, null, transcription.AudioSeconds,
                "未识别到录音文字，请上传清晰的单人人声录音（建议 8–10 秒）。", transcription.HttpStatus,
                VoiceCloneFailure.EmptyTranscript);

        string customName = CreateCloneVoiceName();
        var upload = await clone.UploadVoiceAsync(profile, key, audioPath, transcript, customName, token)
            .ConfigureAwait(false);
        if (!upload.Success)
            return new VoiceCloneResult(false, null, customName, transcript, transcription.AudioSeconds,
                string.IsNullOrWhiteSpace(upload.Message) ? "音色上传失败。" : upload.Message,
                upload.HttpStatus, upload.Failure);
        if (!IsValidCloneVoiceId(upload.VoiceId))
            return new VoiceCloneResult(false, null, customName, transcript, transcription.AudioSeconds,
                "语音服务返回的音色 URI 无效，请重试。", upload.HttpStatus, VoiceCloneFailure.InvalidVoiceId);

        return new VoiceCloneResult(true, upload.VoiceId, customName, transcript, transcription.AudioSeconds,
            "音色克隆成功。", upload.HttpStatus, VoiceCloneFailure.None);
    }

    private static ModelProfileDraft WithVoiceId(ModelProfileDraft draft, string voiceId) => new()
    {
        Id = draft.Id,
        Name = draft.Name,
        Provider = draft.Provider,
        BaseUrl = draft.BaseUrl,
        ModelId = draft.ModelId,
        NewKey = draft.NewKey,
        ClearKey = draft.ClearKey,
        Kind = draft.Kind,
        Voice = draft.Voice is { } voice ? voice with { VoiceId = voiceId } : draft.Voice
    };

    private static bool IsValidCloneVoiceId(string? voiceId) =>
        !string.IsNullOrWhiteSpace(voiceId) && voiceId.StartsWith("speech:", StringComparison.Ordinal) &&
        voiceId.Length <= MaxVoiceIdLength && !voiceId.Any(char.IsControl);

    private static string CreateCloneVoiceName()
    {
        Span<byte> suffix = stackalloc byte[3];
        RandomNumberGenerator.Fill(suffix);
        return $"lizi-{DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}-{Convert.ToHexString(suffix).ToLowerInvariant()}";
    }

    public async Task<ModelProfileSaveResult> SaveClonedVoiceAsync(ModelProfileDraft draft, long expectedRevision,
        string voiceId, CancellationToken token = default)
    {
        string normalizedVoiceId = (voiceId ?? "").Trim();
        if (!IsValidCloneVoiceId(normalizedVoiceId))
            throw new ModelConnectionException("音色 ID 无效，未保存。请重新克隆或手动填写音色 ID。");

        try
        {
            return await SaveWithIdAsync(WithVoiceId(draft, normalizedVoiceId), expectedRevision, token)
                .ConfigureAwait(false);
        }
        catch (ModelConnectionException error) when (error.Message == RevisionConflictMessage)
        {
            // 修订冲突时读取最新快照，只把新音色 ID 合并到最新语音配置。
        }

        var latest = await store.ReadAsync(token).ConfigureAwait(false);
        if (!draft.Id.HasValue)
            return await SaveWithIdAsync(WithVoiceId(draft, normalizedVoiceId), latest.Revision, token)
                .ConfigureAwait(false);

        Guid id = draft.Id.Value;
        var existing = Find(latest, id) ?? throw new ModelConnectionException("该接入配置已不存在，请重新读取。");
        if (!IsCloneCompatible(existing.Profile))
            throw new ModelConnectionException(CloneSaveIncompatibleMessage);

        var saved = await store.UpdateAsync(latest.Revision, previous =>
        {
            var current = Find(previous, id) ?? throw new ModelConnectionException("该接入配置已不存在，请重新读取。");
            if (!IsCloneCompatible(current.Profile))
                throw new ModelConnectionException(CloneSaveIncompatibleMessage);
            var merged = current.Profile with
            {
                Voice = current.Profile.Voice! with { VoiceId = normalizedVoiceId }
            };
            var profiles = previous.Profiles
                .Select(item => item.Profile.Id == id ? new StoredModelProfile(merged, current.ProtectedKey) : item)
                .ToArray();
            return previous with { Profiles = Array.AsReadOnly(profiles) };
        }, token).ConfigureAwait(false);
        return new ModelProfileSaveResult(ToPublic(saved), id);
    }

    private static bool IsCloneCompatible(ModelProfile profile) =>
        profile.Kind == ModelProfileKind.Voice && profile.Voice?.Provider == VoiceProvider.SiliconFlow &&
        string.Equals(profile.ModelId, CloneVoiceModel, StringComparison.Ordinal);

    public async Task<ModelProfileSaveResult> SaveWithIdAsync(ModelProfileDraft draft, long expectedRevision,
        CancellationToken token = default)
    {
        Guid? savedId = null;
        var snapshot = await store.UpdateAsync(expectedRevision, previous =>
        {
            var old = FindExisting(previous, draft.Id);
            var input = Validate(draft, old, requireName: true);
            string? protectedKey = input.NewKey.Length > 0 ? keys.Protect(input.Profile, input.NewKey)
                : draft.ClearKey ? null : old?.ProtectedKey;
            var entry = new StoredModelProfile(input.Profile with { HasKey = protectedKey is not null }, protectedKey);
            savedId = entry.Profile.Id;
            var profiles = previous.Profiles.Where(item => item.Profile.Id != entry.Profile.Id).Append(entry);
            return previous with { Profiles = Array.AsReadOnly(profiles.ToArray()) };
        }, token).ConfigureAwait(false);
        if (savedId is not { } savedProfileId || savedProfileId == Guid.Empty)
            throw new ModelConnectionException("模型配置保存未返回配置 ID，请重新读取后再操作。");
        return new ModelProfileSaveResult(ToPublic(snapshot), savedProfileId);
    }

    public async Task<ModelProfileSnapshot> SaveAsync(ModelProfileDraft draft, long expectedRevision,
        CancellationToken token = default) =>
        (await SaveWithIdAsync(draft, expectedRevision, token).ConfigureAwait(false)).Snapshot;

    public async Task<ModelProfileSnapshot> DeleteAsync(Guid id, long expectedRevision, CancellationToken token = default)
    {
        var snapshot = await store.UpdateAsync(expectedRevision, previous =>
        {
            FindExisting(previous, id);
            return previous with
            {
                DefaultId = previous.DefaultId == id ? null : previous.DefaultId,
                DefaultVoiceId = previous.DefaultVoiceId == id ? null : previous.DefaultVoiceId,
                Profiles = Array.AsReadOnly(previous.Profiles.Where(item => item.Profile.Id != id).ToArray())
            };
        }, token).ConfigureAwait(false);
        return ToPublic(snapshot);
    }

    public async Task<ModelProfileSnapshot> SetDefaultAsync(Guid? id, long expectedRevision,
        CancellationToken token = default)
    {
        var snapshot = await store.UpdateAsync(expectedRevision, previous =>
        {
            var existing = FindExisting(previous, id);
            if (existing is not null && existing.Profile.Kind != ModelProfileKind.Text)
                throw new ModelConnectionException("只能将文本模型配置设为默认文本模型。");
            return previous with { DefaultId = id };
        }, token).ConfigureAwait(false);
        return ToPublic(snapshot);
    }

    public async Task<ModelProfileSnapshot> SetDefaultVoiceAsync(Guid? id, long expectedRevision,
        CancellationToken token = default)
    {
        var snapshot = await store.UpdateAsync(expectedRevision, previous =>
        {
            var existing = FindExisting(previous, id);
            if (existing is not null && existing.Profile.Kind != ModelProfileKind.Voice)
                throw new ModelConnectionException("只能将语音模型配置设为默认语音模型。");
            return previous with { DefaultVoiceId = id };
        }, token).ConfigureAwait(false);
        return ToPublic(snapshot);
    }

    public async Task<ModelListResult> CheckAsync(ModelProfileDraft draft, long expectedRevision,
        CancellationToken token = default)
    {
        if (draft.Kind != ModelProfileKind.Text)
            throw new ModelConnectionException("语音模型配置请使用“试听测试”。");
        var snapshot = await store.ReadAsync(token).ConfigureAwait(false);
        if (snapshot.Revision != expectedRevision)
            throw new ModelConnectionException("模型配置已在另一窗口修改，请重新读取后再操作。");
        var old = FindExisting(snapshot, draft.Id);
        var input = Validate(draft, old, requireName: false);
        string? key = input.NewKey.Length > 0 ? input.NewKey : null;
        if (key is null && !draft.ClearKey && old?.ProtectedKey is { } protectedKey)
            key = keys.Unprotect(input.Profile, protectedKey);
        if (key is null && input.Profile.Provider != ModelProvider.Custom)
            throw new ModelConnectionException("请先输入此服务商的 API 密钥。");
        return await client.ListAsync(input.Profile, key, token).ConfigureAwait(false);
    }

    private static ModelProfileSnapshot ToPublic(ModelProfileStoreSnapshot snapshot) => new(snapshot.Revision,
        snapshot.DefaultId, Array.AsReadOnly(snapshot.Profiles.Select(item => item.Profile)
            .OrderBy(item => item.Name, StringComparer.CurrentCulture).ThenBy(item => item.Id).ToArray()),
        snapshot.DefaultVoiceId);

    private static StoredModelProfile? Find(ModelProfileStoreSnapshot snapshot, Guid? id) =>
        id.HasValue ? snapshot.Profiles.FirstOrDefault(item => item.Profile.Id == id) : null;

    private static StoredModelProfile? FindExisting(ModelProfileStoreSnapshot snapshot, Guid? id) =>
        !id.HasValue ? null : Find(snapshot, id) ?? throw new ModelConnectionException("该接入配置已不存在，请重新读取。");

    private static bool AllowsKeylessVoice(ModelProfile profile) =>
        profile.Voice?.Provider == VoiceProvider.Custom &&
        Uri.TryCreate(profile.BaseUrl, UriKind.Absolute, out var uri) &&
        ModelEndpoint.IsLoopback(uri);

    private static string? ValidateSynthesisRequest(VoiceSynthesisRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Text))
            return "语音合成文本不能为空。";
        if (request.Text.Trim().Length > MaxSynthesisTextLength)
            return $"语音合成文本不能超过 {MaxSynthesisTextLength} 个字符。";
        if (request.Speed is { } speed && (!double.IsFinite(speed) || speed < MinVoiceSpeed || speed > MaxVoiceSpeed))
            return $"语速须在 {MinVoiceSpeed:0.0}–{MaxVoiceSpeed:0.0} 之间。";
        if (request.Format is { } format && !Enum.IsDefined(format))
            return "音频格式无效，请选择 MP3 或 WAV。";
        return null;
    }

    private static (ModelProfile Profile, string NewKey) Validate(ModelProfileDraft draft, StoredModelProfile? old,
        bool requireName)
    {
        if (!Enum.IsDefined(draft.Kind))
            throw new ModelConnectionException("模型配置类型无效。");
        if (old is not null && old.Profile.Kind != draft.Kind)
            throw new ModelConnectionException("不能更改已有配置的模型类型（文本/语音）。");

        string name = draft.Name.Trim();
        if ((requireName && name.Length == 0) || name.Length > 80 || name.Any(char.IsControl))
            throw new ModelConnectionException("请输入 1–80 个字符的配置名称。");

        string model = draft.ModelId.Trim();
        if (model.Length > 256 || model.Any(char.IsControl))
            throw new ModelConnectionException("模型 ID 最多 256 个字符，且不能含控制字符。");
        string newKey = draft.NewKey.Trim();
        if (newKey.Length > 4096 || newKey.Any(character => character is < '!' or > '~'))
            throw new ModelConnectionException("API 密钥格式无效，请复制完整密钥。");
        if (draft.ClearKey && newKey.Length > 0)
            throw new ModelConnectionException("清除密钥和输入新密钥只能选一项。");

        if (draft.Kind == ModelProfileKind.Voice)
            return ValidateVoice(draft, old, name, model, newKey);

        var provider = Providers.FirstOrDefault(item => item.Id == draft.Provider)
            ?? throw new ModelConnectionException("请选择服务商。");
        string url = provider.Id == ModelProvider.Custom ? NormalizeCustomUrl(draft.BaseUrl, isVoice: false) : provider.BaseUrl;
        if (old?.ProtectedKey is not null && newKey.Length == 0 && !draft.ClearKey &&
            (old.Profile.Provider != provider.Id || !string.Equals(old.Profile.BaseUrl, url, StringComparison.Ordinal)))
            throw new ModelConnectionException("服务商或 API 基础地址已改变，请输入新密钥，或勾选清除旧密钥。");

        return (new(draft.Id ?? Guid.NewGuid(), name, provider.Id, url, model, false, ModelProfileKind.Text, null), newKey);
    }

    private static (ModelProfile Profile, string NewKey) ValidateVoice(ModelProfileDraft draft, StoredModelProfile? old,
        string name, string model, string newKey)
    {
        var voiceDraft = draft.Voice ?? throw new ModelConnectionException("请填写语音配置选项。");
        var provider = VoiceProviders.FirstOrDefault(item => item.Id == voiceDraft.Provider)
            ?? throw new ModelConnectionException("请选择语音服务商。");
        string url = provider.Id == VoiceProvider.Custom ? NormalizeCustomUrl(draft.BaseUrl, isVoice: true) : provider.BaseUrl;
        string voiceId = (voiceDraft.VoiceId ?? "").Trim();
        if (voiceId.Length == 0 || voiceId.Length > MaxVoiceIdLength || voiceId.Any(char.IsControl))
            throw new ModelConnectionException($"请输入 1–{MaxVoiceIdLength} 个字符的音色 ID，且不能含控制字符。");
        if (!double.IsFinite(voiceDraft.Speed) || voiceDraft.Speed < MinVoiceSpeed || voiceDraft.Speed > MaxVoiceSpeed)
            throw new ModelConnectionException($"默认语速须在 {MinVoiceSpeed:0.0}–{MaxVoiceSpeed:0.0} 之间。");
        if (!Enum.IsDefined(voiceDraft.Format))
            throw new ModelConnectionException("请选择有效的音频格式（MP3 或 WAV）。");

        if (old?.ProtectedKey is not null && newKey.Length == 0 && !draft.ClearKey &&
            (old.Profile.Voice?.Provider != provider.Id ||
             !string.Equals(old.Profile.BaseUrl, url, StringComparison.Ordinal)))
            throw new ModelConnectionException("语音服务商或 API 基础地址已改变，请输入新密钥，或勾选清除旧密钥。");

        var voiceOptions = new VoiceProfileOptions(provider.Id, voiceId, Math.Round(voiceDraft.Speed, 2), voiceDraft.Format);
        return (new(draft.Id ?? Guid.NewGuid(), name, ModelProvider.Custom, url, model, false,
            ModelProfileKind.Voice, voiceOptions), newKey);
    }

    private static string NormalizeCustomUrl(string value, bool isVoice)
    {
        string input = value.Trim();
        if (input.Length > 2048 || input.IndexOfAny(['?', '#', '\\', '@']) >= 0 || input.Any(char.IsWhiteSpace) ||
            !Uri.TryCreate(input, UriKind.Absolute, out var uri) || uri.Host.Length == 0 || uri.UserInfo.Length != 0 ||
            (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && ModelEndpoint.IsLoopback(uri))))
            throw new ModelConnectionException("请输入 HTTPS 基础地址，本机回环服务也可使用 HTTP。地址不能含账号、参数或片段。");
        string path = uri.AbsolutePath.TrimEnd('/');
        string endpoint = Uri.UnescapeDataString(path).TrimEnd('/');
        if (endpoint.EndsWith("/models", StringComparison.OrdinalIgnoreCase) ||
            endpoint.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase) ||
            endpoint.EndsWith("/responses", StringComparison.OrdinalIgnoreCase) ||
            endpoint.EndsWith("/messages", StringComparison.OrdinalIgnoreCase) ||
            (isVoice && (
                endpoint.EndsWith("/audio/speech", StringComparison.OrdinalIgnoreCase) ||
                endpoint.EndsWith("/t2a_v2", StringComparison.OrdinalIgnoreCase) ||
                endpoint.EndsWith("/unidirectional", StringComparison.OrdinalIgnoreCase) ||
                endpoint.EndsWith("/services/aigc/multimodal-generation/generation", StringComparison.OrdinalIgnoreCase))))
            throw new ModelConnectionException(isVoice
                ? "请填写语音 API 基础地址，去掉末尾的接口路径，例如 /audio/speech 或 /t2a_v2。"
                : "请填写 API 基础地址，去掉末尾的接口路径，例如 /chat/completions 或 /models。");
        string normalized = uri.GetLeftPart(UriPartial.Authority) + path;
        if (normalized.Length > 2048)
            throw new ModelConnectionException("API 基础地址过长。");
        return normalized;
    }
}
