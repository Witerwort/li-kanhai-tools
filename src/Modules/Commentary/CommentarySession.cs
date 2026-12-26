namespace LiKanhaiTools;

/// <summary>
/// Coordinates the end-to-end F14 AI commentary pipeline:
/// Event -> CommentaryDirector -> CommentaryPromptBuilder -> LLM -> Sanitize -> TTS -> PlaybackQueue -> Subtitle + Audio.
/// Pure application-layer service with zero WPF dependencies.
/// </summary>
internal sealed class CommentarySession : IDisposable
{
    private const string FallbackPreviewLine =
        "哎哟喂，襄阳城下关二爷大军压境，结果连辆攻城车都没带，纯靠肉身撞墙啊？曹操在城头都要笑出声了！";

    private readonly object _sync = new();
    private readonly ModelConnectionService _models;
    private readonly ICommentaryAudioPlayer _audioPlayer;
    private readonly ICommentarySubtitleSink? _subtitleSink;
    private readonly ICommentaryLiveFeed? _liveFeed;
    private readonly CommentaryDirector _director;
    private readonly CommentaryPlaybackQueue _queue;
    private readonly Func<DateTimeOffset> _clock;
    private readonly SemaphoreSlim _signal = new(0);
    private readonly SemaphoreSlim _eventGate = new(1, 1);

    private CommentaryConfig _config = new();
    private CancellationTokenSource? _sessionCts;
    private CancellationTokenSource? _currentPlaybackCts;
    private Task? _playbackLoop;
    private Task? _idleLoop;
    private long _sessionVersion;
    private bool _disposed;

    public CommentarySession(
        ModelConnectionService models,
        ICommentaryAudioPlayer audioPlayer,
        ICommentarySubtitleSink? subtitleSink = null,
        CommentaryDirector? director = null,
        CommentaryPlaybackQueue? queue = null,
        Func<DateTimeOffset>? clock = null,
        ICommentaryLiveFeed? liveFeed = null)
    {
        _models = models;
        _audioPlayer = audioPlayer;
        _subtitleSink = subtitleSink;
        _liveFeed = liveFeed;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _director = director ?? new CommentaryDirector(clock: _clock);
        _queue = queue ?? new CommentaryPlaybackQueue(clock: _clock);

        if (_liveFeed is not null)
        {
            _liveFeed.StateChanged += OnLiveFeedStateChanged;
            _liveFeed.EventRaised += OnLiveFeedEventRaised;
        }
    }

    public CommentaryFeedState FeedState =>
        _liveFeed?.CurrentState ?? new CommentaryFeedState(true, "离线直连模式");

    public bool IsRunning
    {
        get { lock (_sync) return _sessionCts is not null && !_sessionCts.IsCancellationRequested; }
    }

    public bool IsPaused => _queue.IsPaused;

    public CommentaryConfig Config
    {
        get { lock (_sync) return _config; }
    }

    public string FocusRegion
    {
        get { lock (_sync) return _director.FocusRegion; }
    }

    public int HypeScore
    {
        get { lock (_sync) return _director.HypeScore; }
    }

    public CommentaryHypeBand HypeBand
    {
        get { lock (_sync) return _director.HypeBand; }
    }

    public int PendingCount => _queue.Count;

    public CommentaryDirector Director => _director;
    public CommentaryPlaybackQueue Queue => _queue;

    public event Action<CommentaryUtterance>? UtterancePublished;
    public event Action<string>? DiagnosticRaised;
    public event Action? StateChanged;

    public void UpdateConfig(CommentaryConfig config)
    {
        lock (_sync)
        {
            _config = config;
        }

        StateChanged?.Invoke();
    }

    public void Start()
    {
        if (!TryStart(out string error) && !string.IsNullOrEmpty(error))
        {
            DiagnosticRaised?.Invoke(error);
        }
    }

    public bool TryStart(out string error)
    {
        error = "";
        lock (_sync)
        {
            if (_disposed)
            {
                error = "解说会话已释放。";
                return false;
            }

            if (_sessionCts is not null)
            {
                return true;
            }

            if (_liveFeed is not null && !_liveFeed.CurrentState.IsAvailable)
            {
                error = "请先在「战绩监控」页开启采集，再启动 AI 解说。";
                return false;
            }

            _queue.Resume();
            _sessionVersion++;
            var cts = new CancellationTokenSource();
            _sessionCts = cts;
            _playbackLoop = Task.Run(() => PlaybackLoopAsync(cts.Token));
            if (_liveFeed is not null)
            {
                _idleLoop = Task.Run(() => IdleRecapLoopAsync(cts.Token));
            }
        }

        _liveFeed?.StartListening();
        StateChanged?.Invoke();
        return true;
    }

    public void Stop()
    {
        CancellationTokenSource? sessionCts;
        CancellationTokenSource? currentCts;
        lock (_sync)
        {
            _sessionVersion++;
            sessionCts = _sessionCts;
            _sessionCts = null;
            currentCts = _currentPlaybackCts;
            _currentPlaybackCts = null;
        }

        _liveFeed?.StopListening();
        try { currentCts?.Cancel(); } catch (ObjectDisposedException) { }
        try { sessionCts?.Cancel(); } catch (ObjectDisposedException) { }
        _audioPlayer.Stop();
        _queue.Clear();
        _subtitleSink?.Clear();
        ReleaseSignal();
        try { sessionCts?.Dispose(); } catch (ObjectDisposedException) { }
        StateChanged?.Invoke();
    }

    public void Pause()
    {
        _queue.Pause();
        CancelCurrentPlaybackOnly();
        StateChanged?.Invoke();
    }

    public void Resume()
    {
        _queue.Resume();
        ReleaseSignal();
        StateChanged?.Invoke();
    }

    public void SkipCurrent()
    {
        CancelCurrentPlaybackOnly();
        ReleaseSignal();
        StateChanged?.Invoke();
    }

    public void ClearQueue()
    {
        _queue.Clear();
        CancelCurrentPlaybackOnly();
        _subtitleSink?.Clear();
        StateChanged?.Invoke();
    }

    public async Task<CommentaryUtterance?> SubmitEventAsync(CommentaryEvent gameEvent,
        CancellationToken token = default)
    {
        if (!TryCaptureRunContext(out long version, out CommentaryConfig config, out CancellationToken sessionToken))
        {
            return null;
        }

        DirectorCue cue;
        lock (_sync)
        {
            cue = _director.Evaluate(gameEvent, config.MinCooldownSeconds);
        }

        if (!cue.ShouldBroadcast)
        {
            StateChanged?.Invoke();
            return null;
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, sessionToken);
        return await ProduceAndEnqueueAsync(cue, config, version, linked.Token).ConfigureAwait(false);
    }

    public async Task<CommentaryUtterance?> TriggerIdleRecapAsync(string gameDate = "",
        CancellationToken token = default, string? worldSummary = null)
    {
        if (!TryCaptureRunContext(out long version, out CommentaryConfig config, out CancellationToken sessionToken))
        {
            return null;
        }

        DirectorCue? cue;
        lock (_sync)
        {
            cue = _director.TryBuildIdleCue(config.IdleWarmupSeconds, gameDate);
        }

        if (cue is null || !cue.ShouldBroadcast)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(worldSummary) && cue.PrimaryEvent is not null)
        {
            cue = cue with { PrimaryEvent = cue.PrimaryEvent with { Detail = worldSummary.Trim() } };
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, sessionToken);
        return await ProduceAndEnqueueAsync(cue, config, version, linked.Token).ConfigureAwait(false);
    }

    public async Task<CommentaryUtterance?> PreviewSampleAsync(CancellationToken token = default)
    {
        if (_disposed)
        {
            return null;
        }

        CommentaryConfig config = Config;
        var sampleEvent = new CommentaryEvent(
            Timestamp: _clock(),
            Kind: CommentaryEventKind.SiegeStart,
            Region: "襄阳",
            GameDate: "211年3月",
            AttackerFaction: "刘备",
            DefenderFaction: "曹操",
            KeyOfficers: ["关羽", "曹仁"],
            AttackerTroops: 18000,
            DefenderTroops: 12000,
            HasSiegeWeapon: false);

        var cue = new DirectorCue(
            ShouldBroadcast: true,
            Priority: CommentaryPriority.P1Major,
            FocusRegion: "襄阳",
            ArcStage: CommentaryArcStage.Tension,
            HypeScore: 56,
            HypeBand: CommentaryHypeBand.Heated,
            RecommendedSpeed: CommentaryDirector.MapSpeed(CommentaryHypeBand.Heated),
            IsUrgentCut: false,
            IsAfterglow: false,
            BackfireSignal: null,
            LoreHints: HistoricalLoreCatalog.FindHints(sampleEvent),
            ViewerCallout: null,
            PrimaryEvent: sampleEvent,
            AbsorbedEvents: Array.Empty<CommentaryEvent>());

        CommentaryPrompt prompt;
        lock (_sync)
        {
            prompt = CommentaryPromptBuilder.Build(cue, config, _director.Memory);
        }
        string? line = null;
        var generation = await _models.GeneratePlainTextDetailedAsync(config.TextModelProfileId,
            prompt.SystemPrompt, prompt.UserPrompt, token).ConfigureAwait(false);
        if (generation.Failure == ModelGenerationFailure.None)
        {
            line = CommentaryPromptBuilder.SanitizeOutput(generation.Content);
        }
        else if (generation.Failure != ModelGenerationFailure.MissingProfile)
        {
            DiagnosticRaised?.Invoke($"试听文本生成降级（{DescribeGenerationFailure(generation)}），已改用示例解说台词。");
        }

        line ??= FallbackPreviewLine;
        byte[]? audioBytes = null;
        VoiceAudioFormat format = VoiceAudioFormat.Wav;
        if (!config.SubtitleOnly)
        {
            var speech = await _models.SynthesizeAsync(config.VoiceModelProfileId,
                new VoiceSynthesisRequest(line, cue.RecommendedSpeed), token).ConfigureAwait(false);
            if (speech.Success && speech.AudioBytes is { Length: > 0 })
            {
                audioBytes = speech.AudioBytes;
                format = speech.Format;
            }
            else if (speech.Failure != VoiceSynthesisFailure.MissingProfile)
            {
                DiagnosticRaised?.Invoke($"试听语音合成降级：{speech.Message}");
            }
        }

        var utterance = new CommentaryUtterance(
            Guid.NewGuid(),
            _clock(),
            line,
            cue.HypeScore,
            cue.HypeBand,
            cue.RecommendedSpeed,
            cue.FocusRegion,
            cue.Priority,
            IsIdleRecap: false,
            IsBackfire: false);

        if (config.SyncOverlaySubtitle)
        {
            _subtitleSink?.ShowLine(utterance.Text, utterance.HypeBand);
        }

        UtterancePublished?.Invoke(utterance);
        if (!config.SubtitleOnly && audioBytes is { Length: > 0 })
        {
            await _audioPlayer.PlayAsync(audioBytes, format, config.Volume, token).ConfigureAwait(false);
        }

        StateChanged?.Invoke();
        return utterance;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_liveFeed is not null)
        {
            _liveFeed.StateChanged -= OnLiveFeedStateChanged;
            _liveFeed.EventRaised -= OnLiveFeedEventRaised;
        }

        Stop();
        _liveFeed?.Dispose();
        _audioPlayer.Dispose();
        _signal.Dispose();
        _eventGate.Dispose();
    }

    private void OnLiveFeedStateChanged(CommentaryFeedState state)
    {
        if (_disposed)
        {
            return;
        }

        if (!state.IsAvailable && IsRunning)
        {
            Stop();
            DiagnosticRaised?.Invoke("战绩监控已停止，AI 解说已自动停止。");
            return;
        }

        StateChanged?.Invoke();
    }

    private void OnLiveFeedEventRaised(CommentaryEvent gameEvent)
    {
        if (_disposed || !IsRunning)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            bool acquired = false;
            try
            {
                acquired = await _eventGate.WaitAsync(0).ConfigureAwait(false);
                if (!acquired)
                {
                    return;
                }

                await SubmitEventAsync(gameEvent).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
            catch (Exception error)
            {
                DiagnosticRaised?.Invoke($"实时战局解说处理异常：{error.Message}");
            }
            finally
            {
                if (acquired)
                {
                    try { _eventGate.Release(); } catch (ObjectDisposedException) { }
                }
            }
        });
    }

    private async Task IdleRecapLoopAsync(CancellationToken sessionToken)
    {
        try
        {
            while (!sessionToken.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), sessionToken).ConfigureAwait(false);
                if (IsPaused || PendingCount > 0)
                {
                    continue;
                }

                if (!await _eventGate.WaitAsync(0, sessionToken).ConfigureAwait(false))
                {
                    continue;
                }

                try
                {
                    string? summary = _liveFeed?.BuildWorldRecapSummary();
                    await TriggerIdleRecapAsync("", sessionToken, summary).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (sessionToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception)
                {
                }
                finally
                {
                    try { _eventGate.Release(); } catch (ObjectDisposedException) { }
                }
            }
        }
        catch (OperationCanceledException) when (sessionToken.IsCancellationRequested)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private bool TryCaptureRunContext(out long version, out CommentaryConfig config, out CancellationToken token)
    {
        lock (_sync)
        {
            if (_disposed || _sessionCts is null || _sessionCts.IsCancellationRequested)
            {
                version = 0;
                config = _config;
                token = CancellationToken.None;
                return false;
            }

            version = _sessionVersion;
            config = _config;
            token = _sessionCts.Token;
            return true;
        }
    }

    private async Task<CommentaryUtterance?> ProduceAndEnqueueAsync(DirectorCue cue, CommentaryConfig config,
        long version, CancellationToken token)
    {
        CommentaryPrompt prompt;
        lock (_sync)
        {
            prompt = CommentaryPromptBuilder.Build(cue, config, _director.Memory);
        }

        var generation = await _models.GeneratePlainTextDetailedAsync(config.TextModelProfileId,
            prompt.SystemPrompt, prompt.UserPrompt, token).ConfigureAwait(false);
        if (!IsVersionCurrent(version))
        {
            return null;
        }

        if (generation.Failure != ModelGenerationFailure.None)
        {
            DiagnosticRaised?.Invoke($"解说文本生成失败（{DescribeGenerationFailure(generation)}），已跳过本轮。");
            return null;
        }

        string? cleanLine = CommentaryPromptBuilder.SanitizeOutput(generation.Content);
        if (cleanLine is null)
        {
            DiagnosticRaised?.Invoke("模型返回内容为空或无效，已跳过本轮。");
            return null;
        }

        byte[]? audioBytes = null;
        VoiceAudioFormat audioFormat = VoiceAudioFormat.Mp3;
        if (!config.SubtitleOnly)
        {
            var speech = await _models.SynthesizeAsync(config.VoiceModelProfileId,
                new VoiceSynthesisRequest(cleanLine, cue.RecommendedSpeed), token).ConfigureAwait(false);
            if (!IsVersionCurrent(version))
            {
                return null;
            }

            if (speech.Success && speech.AudioBytes is { Length: > 0 })
            {
                audioBytes = speech.AudioBytes;
                audioFormat = speech.Format;
            }
            else
            {
                DiagnosticRaised?.Invoke($"语音合成失败，已降级为仅字幕：{speech.Message}");
            }
        }

        if (!IsVersionCurrent(version))
        {
            return null;
        }

        lock (_sync)
        {
            _director.Memory.AddRecent(cleanLine);
        }

        DateTimeOffset now = _clock();
        var utterance = new CommentaryUtterance(
            Guid.NewGuid(),
            now,
            cleanLine,
            cue.HypeScore,
            cue.HypeBand,
            cue.RecommendedSpeed,
            cue.FocusRegion,
            cue.Priority,
            IsIdleRecap: cue.PrimaryEvent?.Kind == CommentaryEventKind.IdleRecap,
            IsBackfire: cue.BackfireSignal is not null);

        var playbackItem = new CommentaryPlaybackItem(utterance, audioBytes, audioFormat, now);
        bool shouldInterrupt = _queue.Enqueue(playbackItem);
        if (shouldInterrupt)
        {
            CancelCurrentPlaybackOnly();
        }

        ReleaseSignal();
        StateChanged?.Invoke();
        return utterance;
    }

    private async Task PlaybackLoopAsync(CancellationToken sessionToken)
    {
        try
        {
            while (!sessionToken.IsCancellationRequested)
            {
                await _signal.WaitAsync(sessionToken).ConfigureAwait(false);
                while (!sessionToken.IsCancellationRequested && _queue.TryDequeue(out var item) && item is not null)
                {
                    try
                    {
                        await PlayItemAsync(item, sessionToken).ConfigureAwait(false);
                    }
                    finally
                    {
                        _queue.MarkCompleted(item);
                    }

                    StateChanged?.Invoke();
                }
            }
        }
        catch (OperationCanceledException) when (sessionToken.IsCancellationRequested)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private async Task PlayItemAsync(CommentaryPlaybackItem item, CancellationToken sessionToken)
    {
        CommentaryConfig config = Config;
        using var itemCts = CancellationTokenSource.CreateLinkedTokenSource(sessionToken);
        lock (_sync)
        {
            _currentPlaybackCts = itemCts;
        }

        try
        {
            if (config.SyncOverlaySubtitle)
            {
                _subtitleSink?.ShowLine(item.Utterance.Text, item.Utterance.HypeBand);
            }

            UtterancePublished?.Invoke(item.Utterance);

            if (!config.SubtitleOnly && item.AudioBytes is { Length: > 0 })
            {
                bool playbackFailed;
                try
                {
                    await _audioPlayer.PlayAsync(item.AudioBytes, item.AudioFormat, config.Volume, itemCts.Token)
                        .ConfigureAwait(false);
                    playbackFailed = !string.IsNullOrWhiteSpace(_audioPlayer.LastDiagnostic);
                }
                catch (OperationCanceledException) when (itemCts.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    playbackFailed = true;
                }

                if (playbackFailed && !itemCts.IsCancellationRequested)
                {
                    DiagnosticRaised?.Invoke("当前解说音频播放失败，后续解说将继续播报。");
                }
            }
        }
        finally
        {
            lock (_sync)
            {
                if (ReferenceEquals(_currentPlaybackCts, itemCts))
                {
                    _currentPlaybackCts = null;
                }
            }
        }
    }

    private bool IsVersionCurrent(long version)
    {
        lock (_sync)
        {
            return !_disposed && _sessionCts is not null && _sessionVersion == version;
        }
    }

    private void CancelCurrentPlaybackOnly()
    {
        CancellationTokenSource? current;
        lock (_sync)
        {
            current = _currentPlaybackCts;
        }

        try { current?.Cancel(); } catch (ObjectDisposedException) { }
        _audioPlayer.Stop();
    }

    private static string DescribeGenerationFailure(ModelGenerationResult generation)
    {
        if (generation.Failure == ModelGenerationFailure.Http && generation.HttpStatus is int status)
        {
            return status switch
            {
                400 => "HTTP 400：请求参数或模型 ID 无效，请检查模型设置",
                401 => "HTTP 401：API 密钥无效或已过期",
                402 => "HTTP 402：账户余额不足或模型需付费额度",
                403 => "HTTP 403：服务拒绝访问，请检查密钥权限",
                404 => "HTTP 404：模型或接口地址不存在",
                429 => "HTTP 429：请求过于频繁或额度受限",
                _ => $"HTTP {status}"
            };
        }

        return generation.Failure switch
        {
            ModelGenerationFailure.MissingProfile => "未配置可用的文本模型",
            ModelGenerationFailure.MissingCredential => "未配置文本模型 API 密钥",
            ModelGenerationFailure.Timeout => "请求超时",
            ModelGenerationFailure.Network => "网络连接失败",
            ModelGenerationFailure.Empty => "模型返回空内容",
            ModelGenerationFailure.ResponseTooLarge => "响应体过大",
            ModelGenerationFailure.InvalidEnvelope => "返回格式不兼容",
            ModelGenerationFailure.CredentialsInContent => "返回内容触发凭据脱敏拦截",
            _ => generation.Failure.ToString()
        };
    }

    private void ReleaseSignal()
    {
        try
        {
            if (!_disposed)
            {
                _signal.Release();
            }
        }
        catch (ObjectDisposedException)
        {
        }
    }
}
