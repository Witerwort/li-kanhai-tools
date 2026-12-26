using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace LiKanhaiTools;

internal partial class CommentaryPage : System.Windows.Controls.UserControl
{
    private const string FollowDefaultKey = "__default__";
    private const string SubtitleOnlyKey = "__subtitle_only__";

    private sealed record ModelChoice(string Key, string Label, Guid? ProfileId, bool IsSubtitleOnly = false);

    private readonly ModelConnectionService _models;
    private readonly CommentarySession _session;
    private readonly CommentaryViewModel _viewModel;
    private bool _loading = true;
    private bool _activated;
    private bool _closed;
    private CancellationTokenSource? _previewCts;
    private long _previewSequence;

    public CommentaryPage(ModelConnectionService models, CommentarySession session, CommentaryViewModel viewModel)
    {
        _models = models;
        _session = session;
        _viewModel = viewModel;
        InitializeComponent();

        StyleCombo.ItemsSource = CommentaryStyleCatalog.Presets;
        _session.UtterancePublished += OnUtterancePublished;
        _session.DiagnosticRaised += OnDiagnosticRaised;
        _session.StateChanged += OnSessionStateChanged;

        LoadSettingsIntoForm();
        RefreshSessionIndicators();
    }

    internal async Task ActivateAsync()
    {
        if (_closed)
        {
            return;
        }

        if (!_activated)
        {
            _activated = true;
            LoadSettingsIntoForm();
        }

        await RefreshModelsAsync();
    }

    internal void Deactivate()
    {
        ++_previewSequence;
        _previewCts?.Cancel();
        RefreshPreviewButtons();
    }

    internal void Close()
    {
        if (_closed)
        {
            return;
        }

        _closed = true;
        ++_previewSequence;
        _previewCts?.Cancel();
        _session.UtterancePublished -= OnUtterancePublished;
        _session.DiagnosticRaised -= OnDiagnosticRaised;
        _session.StateChanged -= OnSessionStateChanged;
        _session.Dispose();
    }

    private void LoadSettingsIntoForm()
    {
        _loading = true;
        try
        {
            bool loaded = _viewModel.TryLoadSettings(out string status);
            ApplyConfigToControls(_viewModel.Config);
            _session.UpdateConfig(_viewModel.Config);
            StatusText.Text = status;
            SaveSettingsButton.IsEnabled = loaded;
        }
        finally
        {
            _loading = false;
        }
    }

    private void ApplyConfigToControls(CommentaryConfig config)
    {
        StyleCombo.SelectedValue = config.Style;
        StyleDescriptionText.Text = CommentaryStyleCatalog.Get(config.Style).Description;
        CustomPromptBox.Text = config.CustomStylePrompt;
        MinCooldownBox.Text = config.MinCooldownSeconds.ToString(CultureInfo.InvariantCulture);
        IdleWarmupBox.Text = config.IdleWarmupSeconds.ToString(CultureInfo.InvariantCulture);
        VolumeSlider.Value = config.Volume;
        VolumeValueText.Text = $"{config.Volume}%";
        SyncSubtitleCheck.IsChecked = config.SyncOverlaySubtitle;

        SelectModelKey(TextModelCombo, config.TextModelProfileId?.ToString("D") ?? FollowDefaultKey);
        string voiceKey = config.SubtitleOnly
            ? SubtitleOnlyKey
            : config.VoiceModelProfileId?.ToString("D") ?? FollowDefaultKey;
        SelectModelKey(VoiceModelCombo, voiceKey);
    }

    private static void SelectModelKey(System.Windows.Controls.ComboBox combo, string key)
    {
        if (combo.ItemsSource is IEnumerable<ModelChoice> choices && choices.Any(item => item.Key == key))
        {
            combo.SelectedValue = key;
        }
        else if (combo.Items.Count > 0)
        {
            combo.SelectedIndex = 0;
        }
    }

    private async Task<bool> RefreshModelsAsync()
    {
        try
        {
            var snapshot = await _models.LoadAsync();
            if (_closed)
            {
                return false;
            }

            var textChoices = new List<ModelChoice>
            {
                new(FollowDefaultKey, "跟随 F13 默认文本模型", null)
            };
            foreach (var profile in snapshot.Profiles.Where(item => item.Kind == ModelProfileKind.Text))
            {
                string suffix = snapshot.DefaultId == profile.Id ? "（默认）" : "";
                textChoices.Add(new(profile.Id.ToString("D"), $"{profile.Name}{suffix}", profile.Id));
            }

            var voiceChoices = new List<ModelChoice>
            {
                new(FollowDefaultKey, "跟随 F13 默认语音模型", null),
                new(SubtitleOnlyKey, "仅字幕不发声", null, IsSubtitleOnly: true)
            };
            foreach (var profile in snapshot.Profiles.Where(item => item.Kind == ModelProfileKind.Voice))
            {
                string suffix = snapshot.DefaultVoiceId == profile.Id ? "（默认）" : "";
                voiceChoices.Add(new(profile.Id.ToString("D"), $"{profile.Name}{suffix}", profile.Id));
            }

            _loading = true;
            try
            {
                TextModelCombo.ItemsSource = textChoices;
                VoiceModelCombo.ItemsSource = voiceChoices;
                ApplyConfigToControls(_viewModel.Config);
            }
            finally
            {
                _loading = false;
            }

            return true;
        }
        catch (ModelConnectionException error)
        {
            if (!_closed)
            {
                StatusText.Text = "读取 F13 模型列表失败：" + error.Message;
            }

            return false;
        }
    }

    private bool TryReadConfigFromControls(out CommentaryConfig config, out string error)
    {
        error = "";
        config = _viewModel.Config;
        if (MinCooldownBox is null || IdleWarmupBox is null || CustomPromptBox is null ||
            VolumeSlider is null || SyncSubtitleCheck is null || StyleCombo is null ||
            TextModelCombo is null || VoiceModelCombo is null)
        {
            return false;
        }

        if (!int.TryParse(MinCooldownBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int cooldown) ||
            cooldown is < 0 or > 120)
        {
            error = "最小播报冷却秒数须为 0–120 的整数。";
            return false;
        }

        if (!int.TryParse(IdleWarmupBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int warmup) ||
            warmup is < 5 or > 300)
        {
            error = "冷场暖场秒数须为 5–300 的整数。";
            return false;
        }

        var style = StyleCombo.SelectedValue is CommentaryStylePreset preset ? preset : CommentaryStylePreset.LiziCasual;
        var textChoice = TextModelCombo.SelectedItem as ModelChoice;
        var voiceChoice = VoiceModelCombo.SelectedItem as ModelChoice;
        bool subtitleOnly = voiceChoice?.IsSubtitleOnly == true;

        config = new CommentaryConfig(
            Style: style,
            CustomStylePrompt: CustomPromptBox.Text.Trim(),
            MinCooldownSeconds: cooldown,
            IdleWarmupSeconds: warmup,
            TextModelProfileId: textChoice?.ProfileId,
            VoiceModelProfileId: subtitleOnly ? null : voiceChoice?.ProfileId,
            SubtitleOnly: subtitleOnly,
            Volume: (int)Math.Round(VolumeSlider.Value),
            SyncOverlaySubtitle: SyncSubtitleCheck.IsChecked == true);
        return true;
    }

    private void SyncLiveConfigIfValid()
    {
        if (_loading || _closed)
        {
            return;
        }

        if (TryReadConfigFromControls(out var config, out _))
        {
            _session.UpdateConfig(config);
        }
    }

    private void RefreshSessionIndicators()
    {
        if (_closed)
        {
            return;
        }

        bool running = _session.IsRunning;
        bool paused = _session.IsPaused;
        var feedState = _session.FeedState;
        ToggleCommentaryButton.Content = running ? "停止 AI 解说" : "启动 AI 解说";
        RunStateText.Text = running
            ? (paused ? "状态：运行中（已暂停播报）" : "状态：运行中")
            : "状态：未启动";
        MonitorStateText.Text = feedState.Summary;
        FocusRegionText.Text = string.IsNullOrWhiteSpace(_session.FocusRegion)
            ? "焦点战区：等待战事"
            : $"焦点战区：{_session.FocusRegion}";
        int hype = _session.HypeScore;
        HypeProgressBar.Value = hype;
        HypeScoreText.Text = $"燃值：{hype} / 100 · {CommentaryViewModel.DescribeHypeBand(_session.HypeBand)}";
        QueueCountText.Text = $"待播：{_session.PendingCount}";
        PauseResumeButton.Content = paused ? "恢复播报" : "暂停播报";
        PauseResumeButton.IsEnabled = running;
        SkipButton.IsEnabled = running;
        ClearQueueButton.IsEnabled = running || _session.PendingCount > 0;
        RefreshPreviewButtons();
    }

    private void RefreshPreviewButtons()
    {
        bool previewing = _previewCts is not null;
        PreviewSampleButton.IsEnabled = !previewing;
        CancelPreviewButton.Visibility = previewing ? Visibility.Visible : Visibility.Collapsed;
        CancelPreviewButton.IsEnabled = _previewCts is { IsCancellationRequested: false };
    }

    private void OnUtterancePublished(CommentaryUtterance utterance)
    {
        if (_closed)
        {
            return;
        }

        _ = Dispatcher.BeginInvoke(() =>
        {
            if (_closed)
            {
                return;
            }

            _viewModel.AppendUtterance(utterance);
            LogList.ItemsSource = null;
            LogList.ItemsSource = _viewModel.Logs;
            RefreshSessionIndicators();
        });
    }

    private void OnDiagnosticRaised(string message)
    {
        if (_closed)
        {
            return;
        }

        _ = Dispatcher.BeginInvoke(() =>
        {
            if (_closed)
            {
                return;
            }

            _viewModel.AppendDiagnostic(message);
            LogList.ItemsSource = null;
            LogList.ItemsSource = _viewModel.Logs;
            StatusText.Text = message;
        });
    }

    private void OnSessionStateChanged()
    {
        if (_closed)
        {
            return;
        }

        _ = Dispatcher.BeginInvoke(RefreshSessionIndicators);
    }

    private void ToggleCommentary_Click(object sender, RoutedEventArgs e)
    {
        if (_session.IsRunning)
        {
            _session.Stop();
            StatusText.Text = "AI 解说已停止。";
        }
        else
        {
            if (!TryReadConfigFromControls(out var config, out string error))
            {
                StatusText.Text = error;
                return;
            }

            _session.UpdateConfig(config);
            if (!_session.TryStart(out string startError))
            {
                StatusText.Text = startError;
                RefreshSessionIndicators();
                return;
            }

            StatusText.Text = "AI 解说已启动，正在监听 F03 战绩监控实时战局态势。";
        }

        RefreshSessionIndicators();
    }

    private async void RefreshModels_Click(object sender, RoutedEventArgs e)
    {
        StatusText.Text = "正在刷新 F13 模型列表…";
        bool ok = await RefreshModelsAsync();
        if (ok && !_closed)
        {
            StatusText.Text = "已刷新 F13 模型列表。";
        }
    }

    private void StyleCombo_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || StyleCombo is null)
        {
            return;
        }

        var preset = StyleCombo.SelectedValue is CommentaryStylePreset selected ? selected : CommentaryStylePreset.LiziCasual;
        if (StyleDescriptionText is not null)
        {
            StyleDescriptionText.Text = CommentaryStyleCatalog.Get(preset).Description;
        }
        SyncLiveConfigIfValid();
    }

    private void SettingControl_Changed(object sender, RoutedEventArgs e) => SyncLiveConfigIfValid();

    private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (VolumeValueText is not null)
        {
            VolumeValueText.Text = $"{(int)Math.Round(e.NewValue)}%";
        }

        SyncLiveConfigIfValid();
    }

    private void PauseResume_Click(object sender, RoutedEventArgs e)
    {
        if (_session.IsPaused)
        {
            _session.Resume();
            StatusText.Text = "已恢复播报。";
        }
        else
        {
            _session.Pause();
            StatusText.Text = "已暂停播报。";
        }

        RefreshSessionIndicators();
    }

    private void Skip_Click(object sender, RoutedEventArgs e)
    {
        _session.SkipCurrent();
        StatusText.Text = "已跳过当前播报。";
    }

    private void ClearQueue_Click(object sender, RoutedEventArgs e)
    {
        _session.ClearQueue();
        StatusText.Text = "已清空待播队列。";
    }

    private async void PreviewSample_Click(object sender, RoutedEventArgs e)
    {
        if (_previewCts is not null || _closed)
        {
            return;
        }

        if (!TryReadConfigFromControls(out var config, out string error))
        {
            StatusText.Text = error;
            return;
        }

        _session.UpdateConfig(config);
        using var cts = new CancellationTokenSource();
        long requestId = ++_previewSequence;
        _previewCts = cts;
        StatusText.Text = "正在生成并试听示例解说…";
        RefreshPreviewButtons();

        try
        {
            var utterance = await _session.PreviewSampleAsync(cts.Token);
            if (_closed || requestId != _previewSequence || !ReferenceEquals(_previewCts, cts))
            {
                return;
            }

            StatusText.Text = utterance is not null
                ? "示例解说试听完成。"
                : "示例解说未返回内容。";
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            if (!_closed && ReferenceEquals(_previewCts, cts))
            {
                StatusText.Text = "已取消示例试听。";
            }
        }
        catch (Exception ex)
        {
            if (!_closed && ReferenceEquals(_previewCts, cts))
            {
                StatusText.Text = "示例试听失败：" + ex.Message;
            }
        }
        finally
        {
            if (ReferenceEquals(_previewCts, cts))
            {
                _previewCts = null;
                RefreshPreviewButtons();
            }
        }
    }

    private void CancelPreview_Click(object sender, RoutedEventArgs e) => Deactivate();

    private void SaveSettings_Click(object sender, RoutedEventArgs e)
    {
        if (!TryReadConfigFromControls(out var config, out string error))
        {
            StatusText.Text = error;
            return;
        }

        if (_viewModel.TrySaveSettings(config, out string status))
        {
            _session.UpdateConfig(config);
        }

        StatusText.Text = status;
    }

    private void ReloadSettings_Click(object sender, RoutedEventArgs e) => LoadSettingsIntoForm();

    private void ClearLog_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.ClearLogs();
        LogList.ItemsSource = null;
        StatusText.Text = "已清空实时台词日志。";
    }
}
