namespace LiKanhaiTools;

internal enum ModelProfileKind
{
    Text,
    Voice
}

internal enum ModelProvider
{
    OpenAI,
    Anthropic,
    Gemini,
    DeepSeek,
    SiliconFlow,
    Custom
}

internal enum VoiceProvider
{
    OpenAI,
    SiliconFlow,
    Volcengine,
    MiniMax,
    DashScope,
    Custom
}

internal enum VoiceAudioFormat
{
    Mp3,
    Wav
}

internal sealed record ModelProviderInfo(ModelProvider Id, string Name, string BaseUrl);

internal sealed record VoiceProviderInfo(VoiceProvider Id, string Name, string BaseUrl,
    string DefaultModel, string DefaultVoice);

/// <summary>
/// Voice synthesis profile options. Speed is in range [0.5, 2.0].
/// </summary>
internal sealed record VoiceProfileOptions(VoiceProvider Provider, string VoiceId,
    double Speed = 1.0, VoiceAudioFormat Format = VoiceAudioFormat.Mp3);

internal sealed record ModelProfile(Guid Id, string Name, ModelProvider Provider, string BaseUrl,
    string ModelId, bool HasKey, ModelProfileKind Kind = ModelProfileKind.Text,
    VoiceProfileOptions? Voice = null);

internal sealed record ModelProfileSnapshot(long Revision, Guid? DefaultId,
    IReadOnlyList<ModelProfile> Profiles, Guid? DefaultVoiceId = null);

internal sealed record ModelProfileSaveResult(ModelProfileSnapshot Snapshot, Guid SavedProfileId);

internal sealed class ModelProfileDraft
{
    public Guid? Id { get; init; }
    public string Name { get; init; } = "";
    public ModelProvider Provider { get; init; }
    public string BaseUrl { get; init; } = "";
    public string ModelId { get; init; } = "";
    public string NewKey { get; init; } = "";
    public bool ClearKey { get; init; }
    public ModelProfileKind Kind { get; init; } = ModelProfileKind.Text;
    public VoiceProfileOptions? Voice { get; init; }
}

internal sealed record ModelListResult(bool Success, string Message, IReadOnlyList<string> Models, bool HasMore = false);

internal enum ModelGenerationFailure
{
    None, MissingProfile, MissingCredential, Timeout, Http, InvalidEnvelope, Empty,
    ResponseTooLarge, CredentialsInContent, Network, ProviderLimitUnavailable
}

internal sealed record ModelGenerationResult(string? Content, string? RedactedContent, int? HttpStatus,
    string? FinishReason, TimeSpan Elapsed, ModelGenerationFailure Failure)
{
    public static ModelGenerationResult Unavailable(ModelGenerationFailure reason) =>
        new(null, null, null, null, TimeSpan.Zero, reason);
}

/// <summary>
/// Voice synthesis request. Speed, when provided, must be in [0.5, 2.0].
/// </summary>
internal sealed record VoiceSynthesisRequest(string Text, double? Speed = null,
    VoiceAudioFormat? Format = null);

internal enum VoiceSynthesisFailure
{
    None,
    MissingProfile,
    MissingCredential,
    ClientUnavailable,
    InvalidInput,
    Timeout,
    Http,
    InvalidEnvelope,
    Empty,
    ResponseTooLarge,
    Network,
    RedirectRejected
}

/// <summary>
/// Result of an in-memory voice synthesis operation. AudioBytes is never written to disk.
/// </summary>
internal sealed record VoiceSynthesisResult(bool Success, byte[]? AudioBytes, VoiceAudioFormat Format,
    string Message, int? HttpStatus, TimeSpan Elapsed, VoiceSynthesisFailure Failure)
{
    public static VoiceSynthesisResult Unavailable(VoiceSynthesisFailure failure, string message,
        VoiceAudioFormat format = VoiceAudioFormat.Mp3, int? httpStatus = null, TimeSpan elapsed = default) =>
        new(false, null, format, message, httpStatus, elapsed, failure);
}

internal sealed class ModelConnectionException(string message) : Exception(message);

internal static class ModelEndpoint
{
    public static bool IsLoopback(Uri uri) => uri.IsLoopback &&
        (uri.HostNameType is UriHostNameType.IPv4 or UriHostNameType.IPv6 || uri.IdnHost == "localhost");
}

internal sealed record StoredModelProfile(ModelProfile Profile, string? ProtectedKey);

internal sealed record ModelProfileStoreSnapshot(long Revision, Guid? DefaultId,
    IReadOnlyList<StoredModelProfile> Profiles, Guid? DefaultVoiceId = null);

internal interface IModelProfileStore
{
    Task<ModelProfileStoreSnapshot> ReadAsync(CancellationToken token);
    Task<ModelProfileStoreSnapshot> UpdateAsync(long expectedRevision,
        Func<ModelProfileStoreSnapshot, ModelProfileStoreSnapshot> change, CancellationToken token);
}

internal interface IModelKeyProtector
{
    string Protect(ModelProfile profile, string key);
    string Unprotect(ModelProfile profile, string protectedKey);
}

internal interface IModelCatalogClient
{
    Task<ModelListResult> ListAsync(ModelProfile profile, string? key, CancellationToken token);
    Task<string?> GenerateAsync(ModelProfile profile, string? key, string system, string prompt, CancellationToken token)
        => Task.FromResult<string?>(null);

    async Task<ModelGenerationResult> GenerateDetailedAsync(ModelProfile profile, string? key, string system, string prompt,
        CancellationToken token)
    {
        string? content = await GenerateAsync(profile, key, system, prompt, token).ConfigureAwait(false);
        return new(content, null, null, null, TimeSpan.Zero,
            content is not null ? ModelGenerationFailure.None : ModelGenerationFailure.Empty);
    }

    Task<ModelGenerationResult> GeneratePlainTextDetailedAsync(ModelProfile profile, string? key, string system,
        string prompt, CancellationToken token) =>
        GenerateDetailedAsync(profile, key, system, prompt, token);
}

/// <summary>
/// Synthesizes speech audio bytes in memory from a configured voice profile. Thread-safe.
/// </summary>
internal interface IVoiceSynthesisClient
{
    Task<VoiceSynthesisResult> SynthesizeAsync(ModelProfile profile, string? key,
        VoiceSynthesisRequest request, CancellationToken token);

    Task<ModelListResult> ListModelsAsync(ModelProfile profile, string? key, CancellationToken token) =>
        Task.FromResult(new ModelListResult(false, "当前客户端不支持获取语音模型列表。", Array.Empty<string>()));
}

internal enum VoiceCloneFailure
{
    None,
    InvalidAudio,
    MissingProfile,
    MissingCredential,
    Timeout,
    Http,
    Network,
    RedirectRejected,
    InvalidResponse,
    EmptyTranscript,
    AudioTooLong,
    InvalidVoiceId
}

internal sealed record VoiceTranscriptionResult(bool Success, string? Text, double? AudioSeconds, string Message,
    int? HttpStatus, VoiceCloneFailure Failure);

internal sealed record VoiceCloneUploadResult(bool Success, string? VoiceId, string Message, int? HttpStatus,
    VoiceCloneFailure Failure);

internal sealed record VoiceCloneResult(bool Success, string? VoiceId, string? CustomName, string? Transcript,
    double? AudioSeconds, string Message, int? HttpStatus, VoiceCloneFailure Failure);

/// <summary>
/// Records the spoken text of one local MP3/WAV file and registers it as a SiliconFlow voice.
/// Implementations must not upload the user's original file name or path.
/// </summary>
internal interface IVoiceCloneClient
{
    Task<VoiceTranscriptionResult> TranscribeAsync(ModelProfile profile, string? key, string audioPath,
        CancellationToken token);

    Task<VoiceCloneUploadResult> UploadVoiceAsync(ModelProfile profile, string? key, string audioPath,
        string text, string customName, CancellationToken token);
}
