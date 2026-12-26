using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;

namespace LiKanhaiTools;

internal partial class ModelConnectionsPage : System.Windows.Controls.UserControl
{
    private sealed record ProfileRow(ModelProfile Profile, string Detail);
    private sealed record FormatOption(VoiceAudioFormat Value, string Name);
    private sealed record Fields(
        ModelProfileKind Kind,
        string Name,
        ModelProvider Provider,
        VoiceProvider VoiceProvider,
        string BaseUrl,
        string ModelId,
        string VoiceId,
        string VoiceSpeedText,
        VoiceAudioFormat VoiceFormat,
        bool ClearKey);

    private static readonly IReadOnlyList<FormatOption> VoiceFormats = Array.AsReadOnly<FormatOption>(
    [
        new(VoiceAudioFormat.Mp3, "MP3"),
        new(VoiceAudioFormat.Wav, "WAV")
    ]);

    private const string CloneVoiceModel = "FunAudioLLM/CosyVoice2-0.5B";
    private const string CloneVoiceHintText =
        "录音会上传到硅基流动用于识别文字和克隆音色：建议 8–10 秒、须小于 30 秒、无背景音乐、仅一人声，" +
        "仅支持 MP3/WAV，且账号需完成实名认证。工具不保留音频副本。克隆成功后会保存当前语音配置；" +
        "期间若另一窗口也修改了配置，以最新配置为准，只写入新音色 ID；保存失败时保留已填入的音色 ID 并显示原因。";

    private readonly ModelConnectionService _service;
    private readonly ICommentaryAudioPlayer _audioPlayer = DesktopServices.CreateAudioPlayer();
    private ModelProfileSnapshot? _snapshot;
    private ModelProfile? _editing;
    private ModelProfileKind _activeKind = ModelProfileKind.Text;
    private Fields? _clean;
    private bool _loadingForm = true;
    private bool _readFailed;
    private bool _closed;
    private CancellationTokenSource? _probe;
    private CancellationTokenSource? _clone;
    private long _probeSequence;
    private CancellationTokenSource? _playCts;
    private long _playSequence;

    public ModelConnectionsPage(ModelConnectionService service)
    {
        _service = service;
        InitializeComponent();
        ProviderBox.ItemsSource = ModelConnectionService.Providers;
        VoiceProviderBox.ItemsSource = ModelConnectionService.VoiceProviders;
        VoiceFormatBox.ItemsSource = VoiceFormats;
        ApplyModeVisuals();
        Edit(null);
        StatusText.Text = "正在准备模型配置…";
    }

    public bool IsBusy { get; private set; }

    internal Task ActivateAsync() => _snapshot is null && !IsBusy ? ReloadAsync() : Task.CompletedTask;

    internal void Deactivate()
    {
        ++_probeSequence;
        _probe?.Cancel();
        _clone?.Cancel();
        StopPlayback();
        RefreshControls();
    }

    internal bool ConfirmDiscard() => !IsDirty() ||
        Confirm("当前配置有未保存的修改。是否放弃这些修改？", "模型接入");

    internal void Close()
    {
        _closed = true;
        ++_probeSequence;
        _probe?.Cancel();
        _clone?.Cancel();
        StopPlayback();
        _audioPlayer.Dispose();
        KeyBox.Clear();
    }

    private Fields ReadFields() => new(
        _activeKind,
        NameBox.Text,
        ProviderBox.SelectedValue is ModelProvider provider ? provider : ModelProvider.OpenAI,
        VoiceProviderBox.SelectedValue is VoiceProvider voiceProvider ? voiceProvider : VoiceProvider.OpenAI,
        BaseUrlBox.Text,
        ModelBox.Text,
        VoiceIdBox.Text,
        VoiceSpeedBox.Text,
        VoiceFormatBox.SelectedValue is VoiceAudioFormat format ? format : VoiceAudioFormat.Mp3,
        ClearKeyBox.IsChecked == true);

    private bool IsDirty()
    {
        using var secret = KeyBox.SecurePassword;
        return _clean is not null && (ReadFields() != _clean || secret.Length > 0);
    }

    private ModelProfileDraft ReadDraft()
    {
        var fields = ReadFields();
        if (fields.Kind == ModelProfileKind.Voice)
        {
            double speed = double.TryParse(fields.VoiceSpeedText.Trim(), NumberStyles.Float,
                CultureInfo.InvariantCulture, out double parsed)
                ? parsed
                : double.NaN;
            return new()
            {
                Id = _editing?.Id,
                Kind = ModelProfileKind.Voice,
                Name = fields.Name,
                Provider = ModelProvider.Custom,
                BaseUrl = fields.BaseUrl,
                ModelId = fields.ModelId,
                NewKey = KeyBox.Password,
                ClearKey = fields.ClearKey,
                Voice = new VoiceProfileOptions(fields.VoiceProvider, fields.VoiceId, speed, fields.VoiceFormat)
            };
        }

        return new()
        {
            Id = _editing?.Id,
            Kind = ModelProfileKind.Text,
            Name = fields.Name,
            Provider = fields.Provider,
            BaseUrl = fields.BaseUrl,
            ModelId = fields.ModelId,
            NewKey = KeyBox.Password,
            ClearKey = fields.ClearKey
        };
    }

    private void Edit(ProfileRow? row)
    {
        _loadingForm = true;
        try
        {
            _editing = row?.Profile;
            ProfileList.SelectedItem = row;
            NameBox.Text = _editing?.Name ?? "";
            ModelBox.ItemsSource = null;

            if (_activeKind == ModelProfileKind.Voice)
            {
                var voice = _editing?.Voice;
                var voiceProvider = voice?.Provider ?? VoiceProvider.OpenAI;
                VoiceProviderBox.SelectedValue = voiceProvider;
                var info = SetVoiceProvider(_editing?.BaseUrl ?? "");
                ModelBox.ItemsSource = ModelConnectionService.GetSuggestedVoiceModels(info.Id);
                ModelBox.Text = _editing?.ModelId ?? info.DefaultModel;
                VoiceIdBox.Text = voice?.VoiceId ?? info.DefaultVoice;
                VoiceSpeedBox.Text = (voice?.Speed ?? 1.0).ToString("0.##", CultureInfo.InvariantCulture);
                VoiceFormatBox.SelectedValue = voice?.Format ?? VoiceAudioFormat.Mp3;
                FormTitle.Text = row is null ? "新增语音配置" : "编辑语音配置";
            }
            else
            {
                ProviderBox.SelectedValue = _editing?.Provider ?? ModelProvider.OpenAI;
                SetProvider(_editing?.BaseUrl ?? "");
                ModelBox.Text = _editing?.ModelId ?? "";
                FormTitle.Text = row is null ? "新增配置" : "编辑配置";
            }

            ClearKeyBox.IsChecked = false;
            KeyBox.Clear();
            ApplyModeVisuals();
            _clean = ReadFields();
        }
        finally
        {
            _loadingForm = false;
        }

        RefreshControls();
    }

    private void ApplyModeVisuals()
    {
        bool voice = _activeKind == ModelProfileKind.Voice;
        TextProviderSection.Visibility = voice ? Visibility.Collapsed : Visibility.Visible;
        VoiceProviderSection.Visibility = voice ? Visibility.Visible : Visibility.Collapsed;
        VoiceOptionsSection.Visibility = voice ? Visibility.Visible : Visibility.Collapsed;
        TextProbeSection.Visibility = voice ? Visibility.Collapsed : Visibility.Visible;
        ModelLabel.Text = voice ? "语音模型 ID" : "模型 ID（可选）";
        ModelHint.Text = voice
            ? "可从下拉预设选择、点击“获取语音模型”按 API 拉取，或手动输入模型 ID。"
            : "可手动填写，也可检测连接后从服务商返回的列表中选择。";
        if (TryFindResource(voice ? "KanhaiSecondaryButton" : "KanhaiPrimaryButton") is Style textStyle)
        {
            TextModeButton.Style = textStyle;
        }

        if (TryFindResource(voice ? "KanhaiPrimaryButton" : "KanhaiSecondaryButton") is Style voiceStyle)
        {
            VoiceModeButton.Style = voiceStyle;
        }
    }

    private void ApplySnapshot(ModelProfileSnapshot snapshot, Guid? selectedId)
    {
        _snapshot = snapshot;
        _readFailed = false;
        var rows = snapshot.Profiles
            .Where(profile => profile.Kind == _activeKind)
            .Select(profile => new ProfileRow(profile, DescribeProfileDetail(profile, snapshot)))
            .ToArray();

        _loadingForm = true;
        ProfileList.ItemsSource = rows;
        EmptyText.Text = _activeKind == ModelProfileKind.Voice ? "暂无语音配置" : "暂无配置";
        EmptyText.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Edit(rows.FirstOrDefault(row => row.Profile.Id == selectedId));
    }

    private static string DescribeProfileDetail(ModelProfile profile, ModelProfileSnapshot snapshot)
    {
        if (profile.Kind == ModelProfileKind.Voice)
        {
            string providerName = ModelConnectionService.VoiceProviders
                .FirstOrDefault(item => item.Id == profile.Voice?.Provider)?.Name ?? "语音服务";
            return providerName + (snapshot.DefaultVoiceId == profile.Id ? " · 默认语音" : "");
        }

        return ModelConnectionService.Providers.Single(item => item.Id == profile.Provider).Name +
               (snapshot.DefaultId == profile.Id ? " · 默认" : "");
    }

    private void SetProvider(string customUrl)
    {
        var provider = ProviderBox.SelectedItem as ModelProviderInfo ?? ModelConnectionService.Providers[0];
        bool custom = provider.Id == ModelProvider.Custom;
        BaseUrlBox.IsReadOnly = !custom;
        BaseUrlBox.Text = custom ? customUrl : provider.BaseUrl;
        ProviderHint.Text = provider.Id switch
        {
            ModelProvider.Anthropic => "使用 Claude 工作区的 API 密钥。",
            ModelProvider.Custom => "使用兼容 OpenAI 的地址。远程地址需为 HTTPS，本机回环可用 HTTP，接口可不设密钥。",
            _ => ""
        };
        ProviderHint.Visibility = ProviderHint.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private VoiceProviderInfo SetVoiceProvider(string customUrl)
    {
        var provider = VoiceProviderBox.SelectedItem as VoiceProviderInfo ?? ModelConnectionService.VoiceProviders[0];
        bool custom = provider.Id == VoiceProvider.Custom;
        BaseUrlBox.IsReadOnly = !custom;
        BaseUrlBox.Text = custom ? customUrl : provider.BaseUrl;
        ProviderHint.Text = provider.Id switch
        {
            VoiceProvider.Volcengine => "火山引擎密钥支持填写 AppId:AccessToken 格式或直接填写 AccessToken。",
            VoiceProvider.MiniMax => "使用 MiniMax T2A v2 接口，需填写对应的 API 密钥与音色 ID。",
            VoiceProvider.DashScope => "使用阿里云百炼 DashScope API 密钥与语音合成模型。",
            VoiceProvider.Custom => "使用兼容 OpenAI /audio/speech 的基础地址（不含末尾路径）。远程需 HTTPS，本机回环可用 HTTP 且可免密。",
            _ => ""
        };
        ProviderHint.Visibility = ProviderHint.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        return provider;
    }

    private void RefreshControls()
    {
        if (_loadingForm || _closed)
        {
            return;
        }

        bool idle = !IsBusy && _probe is null && _clone is null;
        bool available = _snapshot is not null && !_readFailed;
        bool dirty = IsDirty();
        bool hasKey = _editing?.HasKey == true;
        bool clearing = ClearKeyBox.IsChecked == true;
        bool voiceMode = _activeKind == ModelProfileKind.Voice;
        bool siliconFlow = voiceMode && VoiceProviderBox.SelectedValue is VoiceProvider.SiliconFlow;
        bool cloneModel = string.Equals(ModelBox.Text.Trim(), CloneVoiceModel, StringComparison.Ordinal);
        bool cloneSupported = _service.SupportsVoiceClone;

        TextModeButton.IsEnabled = idle && available;
        VoiceModeButton.IsEnabled = idle && available;
        ProfileList.IsEnabled = idle && available;
        FormFields.IsEnabled = available;
        NameBox.IsEnabled = idle;
        ProviderBox.IsEnabled = idle;
        VoiceProviderBox.IsEnabled = idle;
        BaseUrlBox.IsEnabled = idle;
        ModelBox.IsEnabled = idle;
        VoiceIdBox.IsEnabled = idle;
        VoiceSpeedBox.IsEnabled = idle;
        VoiceFormatBox.IsEnabled = idle;
        NewButton.IsEnabled = idle && available;
        ReloadButton.IsEnabled = idle;
        SaveButton.IsEnabled = idle && available && dirty;
        DeleteButton.IsEnabled = idle && available && _editing is not null;
        DefaultButton.IsEnabled = idle && available && _editing is not null && !dirty;
        bool isDefault = _editing is not null && (voiceMode
            ? _snapshot?.DefaultVoiceId == _editing.Id
            : _snapshot?.DefaultId == _editing.Id);
        DefaultButton.Content = voiceMode
            ? (isDefault ? "取消默认语音" : "设为默认语音")
            : (isDefault ? "取消默认" : "设为默认");

        TestButton.IsEnabled = idle && available && !voiceMode;
        CancelTestButton.Visibility = !voiceMode && _probe is not null ? Visibility.Visible : Visibility.Collapsed;
        CancelTestButton.IsEnabled = _probe is { IsCancellationRequested: false };
        FetchVoiceModelsButton.IsEnabled = idle && available && voiceMode;
        PreviewVoiceButton.IsEnabled = idle && available && voiceMode;
        CancelPreviewButton.Visibility = voiceMode && _probe is not null ? Visibility.Visible : Visibility.Collapsed;
        CancelPreviewButton.IsEnabled = _probe is { IsCancellationRequested: false };
        VoiceCloneSection.Visibility = siliconFlow ? Visibility.Visible : Visibility.Collapsed;
        CloneVoiceButton.IsEnabled = idle && available && siliconFlow && cloneModel && cloneSupported;
        CancelCloneButton.Visibility = _clone is not null ? Visibility.Visible : Visibility.Collapsed;
        CancelCloneButton.IsEnabled = _clone is { IsCancellationRequested: false };
        VoiceCloneHint.Text = !cloneSupported
            ? "当前语音客户端不支持上传录音克隆音色。"
            : cloneModel
                ? CloneVoiceHintText
                : $"当前模型不支持上传录音克隆音色，请选择 {CloneVoiceModel}。{CloneVoiceHintText}";

        ClearKeyBox.Visibility = hasKey ? Visibility.Visible : Visibility.Collapsed;
        ClearKeyBox.IsEnabled = idle;
        KeyBox.IsEnabled = idle && !clearing;
        KeyStatusText.Text = hasKey
            ? "已保存密钥。留空保留，输入新密钥可替换。更换服务商或地址时需处理旧密钥。"
            : voiceMode
                ? "可在此输入语音服务 API 密钥，保存后由当前 Windows 用户保护；本机回环自定义地址可不设密钥。"
                : "可在此输入密钥，保存后由当前 Windows 用户保护。";
    }

    private bool Confirm(string text, string title)
    {
        var owner = Window.GetWindow(this);
        var answer = owner is null
            ? System.Windows.MessageBox.Show(text, title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No)
            : System.Windows.MessageBox.Show(owner, text, title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        return answer == MessageBoxResult.Yes;
    }

    private void TextMode_Click(object sender, RoutedEventArgs e) => SwitchMode(ModelProfileKind.Text);

    private void VoiceMode_Click(object sender, RoutedEventArgs e) => SwitchMode(ModelProfileKind.Voice);

    private void SwitchMode(ModelProfileKind target)
    {
        if (_activeKind == target || IsBusy || _probe is not null || _clone is not null || _snapshot is null)
        {
            return;
        }

        if (!ConfirmDiscard())
        {
            return;
        }

        StopPlayback();
        _activeKind = target;
        Guid? selected = target == ModelProfileKind.Voice
            ? _snapshot.DefaultVoiceId ?? _snapshot.Profiles.FirstOrDefault(item => item.Kind == target)?.Id
            : _snapshot.DefaultId ?? _snapshot.Profiles.FirstOrDefault(item => item.Kind == target)?.Id;
        ApplySnapshot(_snapshot, selected);
        StatusText.Text = "";
    }

    private void Field_Changed(object sender, RoutedEventArgs e) => RefreshControls();

    private void Provider_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingForm || ProviderBox.SelectedItem is not ModelProviderInfo)
        {
            return;
        }

        _loadingForm = true;
        try
        {
            SetProvider(_editing?.Provider == ModelProvider.Custom ? _editing.BaseUrl : "");
        }
        finally
        {
            _loadingForm = false;
        }

        InvalidateEndpoint();
    }

    private void VoiceProvider_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingForm || VoiceProviderBox.SelectedItem is not VoiceProviderInfo)
        {
            return;
        }

        var previous = e.RemovedItems.OfType<VoiceProviderInfo>().FirstOrDefault();
        _loadingForm = true;
        try
        {
            var current = SetVoiceProvider(_editing?.Voice?.Provider == VoiceProvider.Custom ? _editing.BaseUrl : "");
            ModelBox.ItemsSource = ModelConnectionService.GetSuggestedVoiceModels(current.Id);
            if (string.IsNullOrWhiteSpace(ModelBox.Text) ||
                (previous is not null && string.Equals(ModelBox.Text.Trim(), previous.DefaultModel, StringComparison.Ordinal)))
            {
                ModelBox.Text = current.DefaultModel;
            }

            if (string.IsNullOrWhiteSpace(VoiceIdBox.Text) ||
                (previous is not null && string.Equals(VoiceIdBox.Text.Trim(), previous.DefaultVoice, StringComparison.Ordinal)))
            {
                VoiceIdBox.Text = current.DefaultVoice;
            }
        }
        finally
        {
            _loadingForm = false;
        }

        InvalidateEndpoint();
    }

    private void Endpoint_Changed(object sender, RoutedEventArgs e)
    {
        if (!_loadingForm)
        {
            InvalidateEndpoint();
        }
    }

    private void InvalidateEndpoint()
    {
        using var secret = KeyBox.SecurePassword;
        bool hadKey = secret.Length > 0;
        if (hadKey)
        {
            KeyBox.Clear();
        }

        ResetProbeResults(hadKey ? "服务商或地址已修改，请按当前接入地址重新输入密钥。" : "");
    }

    private void Key_Changed(object sender, RoutedEventArgs e)
    {
        if (!_loadingForm)
        {
            ResetProbeResults("");
        }
    }

    private void ClearKey_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingForm)
        {
            return;
        }

        if (ClearKeyBox.IsChecked == true)
        {
            KeyBox.Clear();
        }

        ResetProbeResults("");
    }

    private void ResetProbeResults(string status)
    {
        ClearModelList();
        StatusText.Text = status;
        RefreshControls();
    }

    private void ClearModelList()
    {
        string model = ModelBox.Text;
        if (_activeKind == ModelProfileKind.Voice && VoiceProviderBox.SelectedValue is VoiceProvider voiceProvider)
        {
            ModelBox.ItemsSource = ModelConnectionService.GetSuggestedVoiceModels(voiceProvider);
        }
        else
        {
            ModelBox.ItemsSource = null;
        }
        ModelBox.Text = model;
    }

    private void Profile_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingForm || IsBusy || _probe is not null || _clone is not null)
        {
            return;
        }

        var requested = ProfileList.SelectedItem as ProfileRow;
        var previous = e.RemovedItems.OfType<ProfileRow>().FirstOrDefault();
        if (!ConfirmDiscard())
        {
            _loadingForm = true;
            ProfileList.SelectedItem = previous;
            _loadingForm = false;
            return;
        }

        StopPlayback();
        Edit(requested);
        StatusText.Text = "";
    }

    private void New_Click(object sender, RoutedEventArgs e)
    {
        if (!NewButton.IsEnabled || !ConfirmDiscard())
        {
            return;
        }

        StopPlayback();
        Edit(null);
        StatusText.Text = "";
        NameBox.Focus();
    }

    private async void Reload_Click(object sender, RoutedEventArgs e)
    {
        if (ReloadButton.IsEnabled && ConfirmDiscard())
        {
            await ReloadAsync();
        }
    }

    private Task ReloadAsync()
    {
        ++_probeSequence;
        StopPlayback();
        return RunLocalAsync("正在读取模型配置…", async () =>
        {
            _readFailed = true;
            var snapshot = await _service.LoadAsync();
            Guid? selected = _editing?.Kind == _activeKind
                ? _editing.Id
                : _activeKind == ModelProfileKind.Voice
                    ? snapshot.DefaultVoiceId ?? snapshot.Profiles.FirstOrDefault(item => item.Kind == ModelProfileKind.Voice)?.Id
                    : snapshot.DefaultId ?? snapshot.Profiles.FirstOrDefault(item => item.Kind == ModelProfileKind.Text)?.Id;
            ApplySnapshot(snapshot, selected);
            StatusText.Text = snapshot.Profiles.Count == 0 ? "填写服务商和配置名称即可新增接入。" : "已读取模型配置。";
        });
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!SaveButton.IsEnabled || _snapshot is not { } snapshot)
        {
            return;
        }

        var draft = ReadDraft();
        await RunLocalAsync("正在保存配置…", async () =>
        {
            var saved = await _service.SaveWithIdAsync(draft, snapshot.Revision);
            ApplySnapshot(saved.Snapshot, saved.SavedProfileId);
            StatusText.Text = _activeKind == ModelProfileKind.Voice ? "语音配置已保存。" : "模型配置已保存。";
        });
    }

    private async void Default_Click(object sender, RoutedEventArgs e)
    {
        if (!DefaultButton.IsEnabled || _snapshot is not { } snapshot || _editing is not { } selected)
        {
            return;
        }

        if (_activeKind == ModelProfileKind.Voice)
        {
            Guid? defaultVoiceId = selected.Id == snapshot.DefaultVoiceId ? null : selected.Id;
            await RunLocalAsync("正在保存默认语音配置…", async () =>
            {
                var saved = await _service.SetDefaultVoiceAsync(defaultVoiceId, snapshot.Revision);
                ApplySnapshot(saved, selected.Id);
                StatusText.Text = defaultVoiceId.HasValue ? "已设为默认语音配置。" : "已取消默认语音配置。";
            });
            return;
        }

        Guid? defaultId = selected.Id == snapshot.DefaultId ? null : selected.Id;
        await RunLocalAsync("正在保存默认配置…", async () =>
        {
            var saved = await _service.SetDefaultAsync(defaultId, snapshot.Revision);
            ApplySnapshot(saved, selected.Id);
            StatusText.Text = defaultId.HasValue ? "已设为默认配置。" : "已取消默认配置。";
        });
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (!DeleteButton.IsEnabled || _snapshot is not { } snapshot || _editing is not { } selected ||
            !Confirm("删除此配置及其已保存的密钥？", "删除模型配置"))
        {
            return;
        }

        StopPlayback();
        await RunLocalAsync("正在删除配置…", async () =>
        {
            var saved = await _service.DeleteAsync(selected.Id, snapshot.Revision);
            Guid? nextSelected = _activeKind == ModelProfileKind.Voice
                ? saved.DefaultVoiceId ?? saved.Profiles.FirstOrDefault(item => item.Kind == ModelProfileKind.Voice)?.Id
                : saved.DefaultId ?? saved.Profiles.FirstOrDefault(item => item.Kind == ModelProfileKind.Text)?.Id;
            ApplySnapshot(saved, nextSelected);
            StatusText.Text = _activeKind == ModelProfileKind.Voice ? "语音配置已删除。" : "模型配置已删除。";
        });
    }

    private async Task RunLocalAsync(string status, Func<Task> action)
    {
        if (IsBusy || _probe is not null || _clone is not null || _closed)
        {
            return;
        }

        IsBusy = true;
        StatusText.Text = status;
        RefreshControls();
        try
        {
            await action();
        }
        catch (ModelConnectionException error)
        {
            StatusText.Text = error.Message;
        }
        finally
        {
            IsBusy = false;
            RefreshControls();
        }
    }

    private async void CloneVoice_Click(object sender, RoutedEventArgs e)
    {
        if (!CloneVoiceButton.IsEnabled || _snapshot is not { } snapshot || _clone is not null)
        {
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = "选择用于克隆音色的录音",
            Filter = "MP3/WAV 录音 (*.mp3;*.wav)|*.mp3;*.wav|MP3 录音 (*.mp3)|*.mp3|WAV 录音 (*.wav)|*.wav",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true)
        {
            return;
        }

        StopPlayback();
        var draft = ReadDraft();
        using var cancellation = new CancellationTokenSource();
        long requestId = ++_probeSequence;
        _clone = cancellation;
        StatusText.Text = "正在识别录音文字并上传克隆音色…";
        RefreshControls();
        try
        {
            var result = await _service.CloneVoiceAsync(draft, snapshot.Revision, dialog.FileName, cancellation.Token);
            if (_closed || requestId != _probeSequence || !ReferenceEquals(_clone, cancellation))
            {
                return;
            }

            cancellation.Token.ThrowIfCancellationRequested();
            string? clonedVoiceId = result.VoiceId;
            if (!result.Success || string.IsNullOrWhiteSpace(clonedVoiceId))
            {
                StatusText.Text = string.IsNullOrWhiteSpace(result.Message) ? "音色克隆失败，请重试。" : result.Message;
                return;
            }

            _loadingForm = true;
            try
            {
                VoiceIdBox.Text = clonedVoiceId;
            }
            finally
            {
                _loadingForm = false;
            }

            var saveDraft = ReadDraft();
            try
            {
                var saved = await _service.SaveClonedVoiceAsync(saveDraft, snapshot.Revision, clonedVoiceId,
                    cancellation.Token);
                if (_closed || !ReferenceEquals(_clone, cancellation))
                {
                    return;
                }

                ApplySnapshot(saved.Snapshot, saved.SavedProfileId);
                StatusText.Text = "已克隆音色并自动保存，可点「试听测试」。";
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                throw;
            }
            catch (ModelConnectionException error)
            {
                if (!_closed && ReferenceEquals(_clone, cancellation))
                {
                    StatusText.Text = $"音色已克隆并填入音色 ID，但自动保存失败：{error.Message}";
                }
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            if (!_closed && ReferenceEquals(_clone, cancellation))
            {
                StatusText.Text = "已取消克隆音色。";
            }
        }
        catch (ModelConnectionException error)
        {
            if (!_closed && ReferenceEquals(_clone, cancellation))
            {
                StatusText.Text = cancellation.IsCancellationRequested ? "已取消克隆音色。" : error.Message;
            }
        }
        finally
        {
            if (ReferenceEquals(_clone, cancellation))
            {
                _clone = null;
                RefreshControls();
            }
        }
    }

    private void CancelClone_Click(object sender, RoutedEventArgs e) => _clone?.Cancel();

    private async void Test_Click(object sender, RoutedEventArgs e)
    {
        if (!TestButton.IsEnabled || _snapshot is not { } snapshot)
        {
            return;
        }

        var draft = ReadDraft();
        using var cancellation = new CancellationTokenSource();
        long requestId = ++_probeSequence;
        _probe = cancellation;
        ClearModelList();
        StatusText.Text = "正在获取模型列表…";
        RefreshControls();
        try
        {
            var result = await _service.CheckAsync(draft, snapshot.Revision, cancellation.Token);
            if (_closed || requestId != _probeSequence || !ReferenceEquals(_probe, cancellation))
            {
                return;
            }

            cancellation.Token.ThrowIfCancellationRequested();
            if (result.Success)
            {
                ModelBox.ItemsSource = result.Models;
                ModelBox.Text = draft.ModelId;
                StatusText.Text = result.HasMore
                    ? $"已取得首批 {result.Models.Count} 个模型，其他模型可手动输入。"
                    : $"已取得 {result.Models.Count} 个模型。";
            }
            else
            {
                StatusText.Text = result.Message;
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            if (!_closed && ReferenceEquals(_probe, cancellation))
            {
                StatusText.Text = "已取消连接检测。";
            }
        }
        catch (ModelConnectionException error)
        {
            if (!_closed && ReferenceEquals(_probe, cancellation))
            {
                StatusText.Text = cancellation.IsCancellationRequested ? "已取消连接检测。" : error.Message;
            }
        }
        finally
        {
            if (ReferenceEquals(_probe, cancellation))
            {
                _probe = null;
                RefreshControls();
            }
        }
    }

    private async void FetchVoiceModels_Click(object sender, RoutedEventArgs e)
    {
        if (!FetchVoiceModelsButton.IsEnabled || _snapshot is not { } snapshot)
        {
            return;
        }

        StopPlayback();
        var draft = ReadDraft();
        using var cancellation = new CancellationTokenSource();
        long requestId = ++_probeSequence;
        _probe = cancellation;
        StatusText.Text = "正在获取语音模型列表…";
        RefreshControls();
        try
        {
            var result = await _service.ListVoiceModelsAsync(draft, snapshot.Revision, cancellation.Token);
            if (_closed || requestId != _probeSequence || !ReferenceEquals(_probe, cancellation))
            {
                return;
            }

            cancellation.Token.ThrowIfCancellationRequested();
            if (result.Success)
            {
                _loadingForm = true;
                try
                {
                    ModelBox.ItemsSource = result.Models;
                    if (string.IsNullOrWhiteSpace(draft.ModelId) && result.Models.Count > 0)
                    {
                        ModelBox.Text = result.Models[0];
                    }
                    else
                    {
                        ModelBox.Text = draft.ModelId;
                    }
                }
                finally
                {
                    _loadingForm = false;
                }

                StatusText.Text = result.Models.Count == 0
                    ? "接口可访问但未返回语音模型，请手动填写模型 ID。"
                    : result.HasMore
                        ? $"已获取首批 {result.Models.Count} 个语音模型，可在下拉框自选或手动输入。"
                        : $"{result.Message}（共 {result.Models.Count} 个可选）";
            }
            else
            {
                StatusText.Text = result.Message;
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            if (!_closed && ReferenceEquals(_probe, cancellation))
            {
                StatusText.Text = "已取消获取语音模型。";
            }
        }
        catch (ModelConnectionException error)
        {
            if (!_closed && ReferenceEquals(_probe, cancellation))
            {
                StatusText.Text = cancellation.IsCancellationRequested ? "已取消获取语音模型。" : error.Message;
            }
        }
        finally
        {
            if (ReferenceEquals(_probe, cancellation))
            {
                _probe = null;
                RefreshControls();
            }
        }
    }

    private async void PreviewVoice_Click(object sender, RoutedEventArgs e)
    {
        if (!PreviewVoiceButton.IsEnabled || _snapshot is not { } snapshot)
        {
            return;
        }

        StopPlayback();
        var draft = ReadDraft();
        using var cancellation = new CancellationTokenSource();
        long requestId = ++_probeSequence;
        _probe = cancellation;
        StatusText.Text = "正在合成试听语音…";
        RefreshControls();
        try
        {
            var result = await _service.PreviewVoiceAsync(draft, snapshot.Revision, token: cancellation.Token);
            if (_closed || requestId != _probeSequence || !ReferenceEquals(_probe, cancellation))
            {
                return;
            }

            cancellation.Token.ThrowIfCancellationRequested();
            if (result.Success && result.AudioBytes is { Length: > 0 } audio)
            {
                _ = PlayInMemoryAsync(audio, result.Format);
            }
            else
            {
                StatusText.Text = result.Message;
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            if (!_closed && ReferenceEquals(_probe, cancellation))
            {
                StatusText.Text = "已取消试听测试。";
            }
        }
        catch (ModelConnectionException error)
        {
            if (!_closed && ReferenceEquals(_probe, cancellation))
            {
                StatusText.Text = cancellation.IsCancellationRequested ? "已取消试听测试。" : error.Message;
            }
        }
        finally
        {
            if (ReferenceEquals(_probe, cancellation))
            {
                _probe = null;
                RefreshControls();
            }
        }
    }

    private async Task PlayInMemoryAsync(byte[] audioBytes, VoiceAudioFormat format)
    {
        StopPlayback();
        if (_closed)
        {
            return;
        }

        string formatLabel = format.ToString().ToUpperInvariant();
        var playCts = new CancellationTokenSource();
        long playId = ++_playSequence;
        _playCts = playCts;
        StatusText.Text = $"试听成功，正在播放内存 {formatLabel} 音频流（{audioBytes.Length} 字节）…";

        try
        {
            await _audioPlayer.PlayAsync(audioBytes, format, 100, playCts.Token);
            if (_closed || playId != _playSequence || !ReferenceEquals(_playCts, playCts) ||
                playCts.IsCancellationRequested)
            {
                return;
            }

            string diagnostic = _audioPlayer.LastDiagnostic;
            StatusText.Text = string.IsNullOrWhiteSpace(diagnostic)
                ? $"试听播放完成（{audioBytes.Length} 字节 {formatLabel}）。"
                : $"试听已返回 {audioBytes.Length} 字节 {formatLabel} 音频流（{diagnostic}）";
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
            if (!_closed && playId == _playSequence && ReferenceEquals(_playCts, playCts))
            {
                StatusText.Text = $"试听已返回 {audioBytes.Length} 字节 {formatLabel} 音频流（本机音频播放暂不可用）。";
            }
        }
        finally
        {
            if (ReferenceEquals(_playCts, playCts))
            {
                _playCts = null;
            }

            playCts.Dispose();
        }
    }

    private void StopPlayback()
    {
        ++_playSequence;
        var cts = _playCts;
        _playCts = null;
        try
        {
            cts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        try
        {
            _audioPlayer.Stop();
        }
        catch (Exception)
        {
        }
    }

    private void CancelTest_Click(object sender, RoutedEventArgs e) => Deactivate();
}
