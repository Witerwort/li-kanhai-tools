using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using LiKanhaiTools.Native.Bili;
using LiKanhaiTools.Native.Compatibility;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using ComboBox = System.Windows.Controls.ComboBox;
using Panel = System.Windows.Controls.Panel;
using TabControl = System.Windows.Controls.TabControl;
using TextBox = System.Windows.Controls.TextBox;

namespace LiKanhaiTools.Native;

internal sealed partial class NativeBiliPreview
{
    private sealed record QuizModelChoice(Guid? Id, string Name);
    private sealed record PendingQuizAward(string Id, IReadOnlyList<QuizCredit> Credits, IReadOnlyList<QuizWinner> Winners,
        int RoundNumber, string Result, string? Explanation);

    public ModelConnectionService? QuizModels { get; init; }
    public Func<string?>? QuizGamePath { get; init; }
    public QuizGameWheel? QuizGame { get; init; }
    public Func<int, int>? QuizPrizeIndex { get; init; }
    private readonly ComboBox _quizVersion = new() { Width = 120, ItemsSource = new[] { "自动", "2.7", "2.8" } };
    private readonly ComboBox _quizDifficulty = new() { Width = 100, ItemsSource = QuizDifficulties.Labels };
    private readonly ComboBox _quizInterval = new() { Width = 100, ItemsSource = new[] { 1, 2, 3, 4, 5 } };
    private readonly ComboBox _quizModel = new() { Width = 180, DisplayMemberPath = "Name" };
    private readonly CheckBox _quizShareScenario = new() { Content = "授权模型读取所选剧本的候选武将姓名与五维条件" };
    private readonly TextBlock _quizStatus = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _quizScenarioName = new() { TextWrapping = TextWrapping.Wrap, Text = "未选本地剧本" };
    private readonly TextBlock _quizUnavailable = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBox _quizDebug = new()
    {
        IsReadOnly = true, Height = 148, TextWrapping = TextWrapping.Wrap,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto
    };
    private readonly TextBox _quizRaw = new()
    {
        IsReadOnly = true, Height = 158, TextWrapping = TextWrapping.Wrap,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto
    };
    private readonly Queue<string> _quizDiagnostics = new();
    private readonly Button _quizStart = new() { Content = "开始问答" };
    private readonly Button _quizStop = new() { Content = "停止问答", IsEnabled = false };
    private readonly Button _quizNext = new() { Content = "手动下一题", IsEnabled = false };
    private readonly Button _quizSkip = new() { Content = "跳过本题", IsEnabled = false };
    private readonly Button _quizRetry = new() { Content = "重试奖励", IsEnabled = false };
    private readonly Button _quizRetryModel = new() { Content = "重试出题", IsEnabled = false };
    private readonly Button _quizPause = new() { Content = "暂停自动出题", IsEnabled = false };
    private readonly Button _quizHint = new() { Content = "提前提示", IsEnabled = false };
    private readonly Button _quizReveal = new() { Content = "立即揭晓", IsEnabled = false };
    private readonly Button _quizDisable = new() { Content = "停用本题", IsEnabled = false };
    private readonly TextBlock _quizAnswerPreview = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _quizParticipation = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _quizBoard = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    private readonly Dictionary<string, (string Name, int Total)> _quizScores = new(StringComparer.Ordinal);
    private readonly HashSet<string> _quizDisabledCards = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CheckBox> _quizTypes = new(StringComparer.Ordinal);
    private readonly Queue<DateTimeOffset> _quizRequests = new();
    private readonly CommandQueue _quizAnswers = new(128);
    private readonly CommandQueue _quizPurchases = new(16);
    private readonly QuizWheel _quizWheel = new();
    private IQuizLedger QuizLedger => (IQuizLedger)_points;
    private QuizScenario? _quizScenario;
    private QuizDeck? _quizDeck;
    private QuizRound? _quizRound;
    private PendingQuizAward? _quizPending;
    private CancellationTokenSource? _quizRun;
    private CancellationTokenSource _quizResourceGuard = new();
    private Task? _quizLoading;
    private Task? _quizAward;
    private IReadOnlyList<QuizFactTable> _quizFactTables = [];
    private QuizDifficulty _quizRunDifficulty;
    private Guid _quizProfile;
    private int _quizTableOffset;
    private bool _quizModelFailed;
    private bool _quizStarting;
    private long _quizIntent;
    private string _quizSessionId = "";
    private string _quizVersionInUse = "";
    private string? _quizGamePathInUse;
    private string _quizModelNote = "等待模型备题";
    private string? _quizAnnouncement;
    private string? _quizDeferredPurchase;
    private string? _quizSpin;
    private DateTimeOffset _quizNextAt;
    private DateTimeOffset _quizAnnounceUntil;
    private DateTimeOffset _quizScenarioCheck;
    private DateTimeOffset _quizNextModelAt;
    private bool _quizPaused;
    private string? _quizCaptionKey;
    private int _quizCaptionStage = -1;
    private DateTimeOffset? _quizCaptionSample;
    private TimeSpan _quizCaptionVisible;
    private int _quizCaptionPage;
    private int _quizRoundNumber;
    private int _quizSolved;
    private bool _quizRestoringDifficulty;
    private int _quizAnswersPending;
    private long _quizScenarioRequest;
    private bool _quizLive;
    private bool _quizOpening;
    private bool _quizSpinBusy;

    private void AddQuizTab(TabControl tabs)
    {
        var box = new StackPanel { Margin = new Thickness(0, 10, 6, 10) };
        var tab = new TabItem { Header = "曲海问答", Content = new ScrollViewer
            { Content = box, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled } };
        AddQuizId(tab, "QuhaiQuizTab");
        AddQuizId(_quizStart, "QuhaiQuizStart");
        AddQuizId(_quizStop, "QuhaiQuizStop");
        AddQuizId(_quizNext, "QuhaiQuizNext");
        AddQuizId(_quizSkip, "QuhaiQuizSkip");
        AddQuizId(_quizStatus, "QuhaiQuizStatus");
        AddQuizId(_quizPause, "QuhaiQuizPause");
        AddQuizId(_quizHint, "QuhaiQuizHint");
        AddQuizId(_quizReveal, "QuhaiQuizReveal");
        AddQuizId(_quizDisable, "QuhaiQuizDisable");
        AddQuizId(_quizBoard, "QuhaiQuizLeaderboard");
        AddQuizId(_quizVersion, "QuhaiQuizVersion");
        AddQuizId(_quizDifficulty, "QuhaiQuizDifficulty");
        AddQuizId(_quizRetryModel, "QuhaiQuizRetryModel");
        AddQuizId(_quizShareScenario, "QuhaiQuizShareScenario");
        AddQuizId(_quizDebug, "QuhaiQuizModelDiagnostics");
        AddQuizId(_quizRaw, "QuhaiQuizModelPreview");
        AddQuizId(_quizInterval, "QuhaiQuizInterval");
        _quizVersion.SelectedIndex = 0;
        _quizDifficulty.SelectedItem = QuizDifficulties.Label(QuizDifficulties.FromStorage(_settings.QuizDifficulty));
        _quizInterval.SelectedItem = 3;
        _quizModel.ItemsSource = new[] { new QuizModelChoice(null, "模型接入默认配置") };
        _quizModel.SelectedIndex = 0;
        CompactInput(_quizVersion);
        CompactInput(_quizDifficulty);
        CompactInput(_quizInterval);
        CompactInput(_quizModel);

        // 卡片 1：出题配置
        var configCard = ClassicalCard();
        var configBody = new StackPanel();
        configBody.Children.Add(ClassicalHeading("出题配置", "设定曲海版本、难度、间隔与题库分类"));
        var settings = new WrapPanel();
        AddQuizField(settings, "曲海版本", _quizVersion);
        AddQuizField(settings, "题目难度", _quizDifficulty);
        AddQuizField(settings, "开题间隔（分钟）", _quizInterval);
        AddQuizField(settings, "模型", _quizModel);
        configBody.Children.Add(settings);

        var types = new WrapPanel { Margin = new Thickness(0, 4, 0, 6) };
        foreach (string name in QuizDeck.TopicCategories)
        {
            var check = new CheckBox { Content = name, IsChecked = true, Margin = new Thickness(0, 2, 14, 2) };
            _quizTypes.Add(name, check);
            types.Children.Add(check);
            check.Click += (_, _) => QuizInputsChanged();
        }
        configBody.Children.Add(types);

        var advanced = new Expander { Header = "本地剧本与模型授权", Margin = new Thickness(0, 4, 0, 6) };
        var extra = new StackPanel { Margin = new Thickness(0, 6, 0, 2) };
        var scenarioButtons = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        var pick = new Button { Content = "选择本地剧本" };
        var clear = new Button { Content = "清除剧本", Margin = new Thickness(8, 0, 0, 0) };
        CompactButton(pick, CompactRole.Secondary);
        CompactButton(clear, CompactRole.Ghost);
        pick.Click += async (_, _) => await SelectQuizScenarioAsync();
        clear.Click += (_, _) =>
        {
            ++_quizScenarioRequest;
            QuizInputsChanged();
            _quizScenario = null;
            _quizShareScenario.IsChecked = false;
            _quizScenarioName.Text = "未选本地剧本";
        };
        scenarioButtons.Children.Add(pick);
        scenarioButtons.Children.Add(clear);
        extra.Children.Add(scenarioButtons);
        ThemeBrush.Bind(_quizScenarioName, TextBlock.ForegroundProperty, "KanhaiTextSecondaryBrush");
        _quizScenarioName.Margin = new Thickness(0, 0, 0, 4);
        extra.Children.Add(_quizScenarioName);
        extra.Children.Add(_quizShareScenario);
        advanced.Content = extra;
        configBody.Children.Add(advanced);

        var wheelInfo = new TextBlock
        {
            Text = "指定城市转盘常开，独立于问答启停。发「转盘 成都」，中奖后按已设数量加兵或加粮，遵守城市冷却。",
            TextWrapping = TextWrapping.Wrap, FontSize = 12
        };
        ThemeBrush.Bind(wheelInfo, TextBlock.ForegroundProperty, "KanhaiTextMutedBrush");
        AddQuizId(wheelInfo, "QuhaiQuizBattleWheel");
        configBody.Children.Add(wheelInfo);
        configCard.Child = configBody;
        box.Children.Add(configCard);

        // 卡片 2：导播控制台
        var controlCard = ClassicalCard();
        var controlBody = new StackPanel();
        controlBody.Children.Add(ClassicalHeading("导播控制", "连接直播间并打开悬浮字幕后即可开始问答"));

        var controls = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        CompactButton(_quizStart, CompactRole.Primary);
        CompactButton(_quizStop, CompactRole.Danger);
        CompactButton(_quizDisable, CompactRole.Danger);
        foreach (var button in new[] { _quizNext, _quizPause, _quizHint, _quizReveal, _quizSkip, _quizRetry, _quizRetryModel })
            CompactButton(button, CompactRole.Secondary);
        foreach (var button in new[] { _quizStart, _quizStop, _quizNext, _quizPause, _quizHint, _quizReveal,
            _quizSkip, _quizDisable, _quizRetry, _quizRetryModel })
        {
            button.Margin = new Thickness(0, 0, 8, 6);
            controls.Children.Add(button);
        }
        _quizStart.Click += async (_, _) => await StartQuizAsync();
        _quizStop.Click += (_, _) => StopQuiz("已停止问答。");
        _quizNext.Click += (_, _) => { _quizNextAt = DateTimeOffset.UtcNow; TickQuiz(); };
        _quizSkip.Click += (_, _) => SkipQuiz();
        _quizRetry.Click += (_, _) => BeginQuizSettlement();
        _quizRetryModel.Click += (_, _) =>
        {
            _quizModelFailed = false;
            _quizNextModelAt = DateTimeOffset.UtcNow;
            TickQuiz();
        };
        _quizDisable.Click += (_, _) =>
        {
            if (_quizRound is not { } active) return;
            _quizDisabledCards.Add($"{active.Question.Version}:{active.Question.Id}");
            _quizDeck?.Disable(active.Question.Id);
            SkipQuiz();
            _quizStatus.Text = "本题已停用，本次打开工具期间不会再次播出。";
        };
        _quizPause.Click += (_, _) => ToggleQuizPause();
        _quizHint.Click += (_, _) =>
        {
            _quizRound?.NextHint(DateTimeOffset.UtcNow);
            TickQuiz();
        };
        _quizReveal.Click += (_, _) =>
        {
            if (_quizAnswersPending == 0 && _quizRound is { } active)
                RevealQuiz(active);
        };
        _quizVersion.SelectionChanged += (_, _) =>
        {
            ++_quizScenarioRequest;
            QuizInputsChanged();
            _quizScenario = null;
            _quizShareScenario.IsChecked = false;
            _quizScenarioName.Text = "未选本地剧本";
        };
        _quizInterval.SelectionChanged += (_, _) => QuizInputsChanged();
        _quizDifficulty.SelectionChanged += (_, _) => SaveQuizDifficulty();
        _quizModel.SelectionChanged += (_, _) => QuizInputsChanged();
        _quizModel.DropDownOpened += async (_, _) => await LoadQuizProfilesAsync();
        _quizShareScenario.Click += (_, _) => QuizInputsChanged();
        controlBody.Children.Add(controls);

        ThemeBrush.Bind(_quizStatus, TextBlock.ForegroundProperty, "KanhaiAccentBrush");
        _quizStatus.FontWeight = FontWeights.SemiBold;
        controlBody.Children.Add(_quizStatus);
        ThemeBrush.Bind(_quizUnavailable, TextBlock.ForegroundProperty, "KanhaiTextSecondaryBrush");
        controlBody.Children.Add(_quizUnavailable);
        controlCard.Child = controlBody;
        box.Children.Add(controlCard);

        // 卡片 3：战况、排行与调试
        var boardCard = ClassicalCard(margin: new Thickness(0));
        var boardBody = new StackPanel();
        boardBody.Children.Add(ClassicalHeading("战况与排行"));
        boardBody.Children.Add(_quizParticipation);
        boardBody.Children.Add(_quizBoard);
        boardBody.Children.Add(new Expander { Header = "仅主播查看答案与出处", Content = _quizAnswerPreview, Margin = new Thickness(0, 8, 0, 4) });
        var diagnostics = new StackPanel();
        diagnostics.Children.Add(_quizDebug);
        diagnostics.Children.Add(new Expander { Header = "最新模型回答（脱敏）", Content = _quizRaw });
        boardBody.Children.Add(new Expander { Header = "模型出题调试日志", Content = diagnostics, Margin = new Thickness(0, 2, 0, 6) });
        var ruleFoot = new TextBlock
        {
            Text = "弹幕：答 武将名／答案，出现选项后也可答 A–D。积分开启后可发「点题 战法」「兑换 军师」「转盘」或「转盘 成都」。",
            TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 4, 0, 0)
        };
        ThemeBrush.Bind(ruleFoot, TextBlock.ForegroundProperty, "KanhaiTextMutedBrush");
        boardBody.Children.Add(ruleFoot);
        boardCard.Child = boardBody;
        box.Children.Add(boardCard);

        _quizStatus.Text = "连接直播间并打开悬浮字幕后开始问答。";
        tabs.Items.Add(tab);
    }

    private static void AddQuizId(FrameworkElement element, string name)
    {
        element.Name = name;
        AutomationProperties.SetAutomationId(element, name);
    }

    private static void AddQuizField(Panel panel, string name, FrameworkElement field)
    {
        var pair = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal,
            Margin = new Thickness(0, 0, 14, 8) };
        pair.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0) });
        pair.Children.Add(field);
        panel.Children.Add(pair);
    }

    private async Task LoadQuizProfilesAsync()
    {
        if (QuizModels is not { } models || _quizRun is not null) return;
        try
        {
            var profiles = await models.LoadAsync();
            if (_disposed || _quizRun is not null) return;
            var selected = (_quizModel.SelectedItem as QuizModelChoice)?.Id;
            var choices = profiles.Profiles.Select(profile => new QuizModelChoice(profile.Id, profile.Name))
                .Prepend(new(null, "模型接入默认配置")).ToArray();
            _quizModel.ItemsSource = choices;
            _quizModel.SelectedItem = choices.FirstOrDefault(choice => choice.Id == selected) ?? choices[0];
        }
        catch (Exception error) when (QuizRecoverable(error)) { _quizStatus.Text = "模型配置读取失败，请在「模型接入」核对配置。"; }
    }

    private string ResolveQuizVersion()
    {
        if (_quizVersion.SelectedItem is "2.7" or "2.8") return (string)_quizVersion.SelectedItem;
        string? path = QuizGamePath?.Invoke();
        if (string.IsNullOrWhiteSpace(path)) return _start is null ? "" : "2.7";
        return path.Contains("2.8", StringComparison.Ordinal) ? "2.8" :
            path.Contains("2.7", StringComparison.Ordinal) ? "2.7" : "";
    }

    private async Task SelectQuizScenarioAsync()
    {
        var version = ResolveQuizVersion();
        if (version.Length == 0) { _quizStatus.Text = "请选择曲海 2.7 或 2.8。"; return; }
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "曲海剧本 (scedaex*.s14)|scedaex*.s14",
            Title = "选择武将剧本（只读）" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        long request = ++_quizScenarioRequest;
        QuizInputsChanged();
        _quizShareScenario.IsChecked = false;
        try
        {
            var layout = new OfficerLayout(false, 0, false);
            var scenario = await QuizScenarioReader.ReadAsync(dialog.FileName, version,
                OfficerLayout.Abilities.Select(name => layout[name].Offset).ToArray(), CancellationToken.None);
            if (_disposed || request != _quizScenarioRequest || version != ResolveQuizVersion()) return;
            QuizInputsChanged();
            _quizScenario = scenario;
            _quizScenarioName.Text = $"{scenario.Title} · {scenario.ModelFacts?.Subjects.Count ?? 0} 位候选武将";
        }
        catch (Exception error) when (QuizRecoverable(error))
        {
            if (!_disposed && request == _quizScenarioRequest) _quizStatus.Text = "剧本读取失败，标准资料仍可用于模型出题。";
        }
    }

    private async Task StartQuizAsync()
    {
        if (_disposed || _quizStarting || _quizRun is not null || _quizPending is not null ||
            _quizAward is { IsCompleted: false }) return;
        await _pointReady;
        if (_disposed || _quizStarting || _quizRun is not null) return;
        if (!_quizLive || !_session.CanDisconnect || _overlay is not { IsVisible: true })
        {
            _quizStatus.Text = "请先连接直播间并打开悬浮字幕。";
            return;
        }
        string version = ResolveQuizVersion();
        if (version.Length == 0) { _quizStatus.Text = "未识别曲海版本，请选择 2.7 或 2.8。"; return; }
        if (QuizModels is not { } models)
        {
            _quizStatus.Text = "请先在「模型接入」配置用于出题的模型。";
            return;
        }
        long intent = _quizIntent;
        long connection = _session.Version;
        _quizStarting = true;
        UpdateQuizButtons();
        ModelProfile? profile;
        try { profile = await models.ResolveAsync((_quizModel.SelectedItem as QuizModelChoice)?.Id); }
        catch (Exception error) when (QuizRecoverable(error))
        {
            if (_quizIntent == intent && !_disposed) _quizStatus.Text = "模型配置读取失败，请核对后重试。";
            return;
        }
        finally
        {
            _quizStarting = false;
            if (!_disposed) UpdateQuizButtons();
        }
        if (_disposed || _quizIntent != intent || !_quizLive || !_session.Current(connection) ||
            _overlay is not { IsVisible: true } || ResolveQuizVersion() != version) return;
        if (profile is null || string.IsNullOrWhiteSpace(profile.ModelId) || !profile.HasKey && profile.Provider != ModelProvider.Custom)
        {
            _quizStatus.Text = "请在「模型接入」选好配置，填写模型 ID 和所需密钥。";
            return;
        }
        var difficulty = QuizDifficulties.FromStorage(_settings.QuizDifficulty);
        var local = _quizShareScenario.IsChecked == true && _quizScenario?.ModelFacts is { } facts && facts.Version == version
            ? new[] { facts } : Array.Empty<QuizFactTable>();
        var chosen = QuizFactBuilder.Standard(version).Concat(local)
            .Where(table => _quizTypes[table.Category].IsChecked == true).ToArray();
        var tables = chosen.Where(table => QuizModel.CanGenerate(table, difficulty))
            .ToArray();
        var unavailable = difficulty == QuizDifficulty.Expert
            ? _quizTypes.Where(entry => entry.Value.IsChecked == true).Select(entry => entry.Key)
                .Except(tables.Select(table => table.Category)).ToList()
            : chosen.Where(table => table.Mastery is null).Select(table => table.Category)
                .Except(tables.Select(table => table.Category)).ToList();
        if (difficulty != QuizDifficulty.Expert && _quizTypes["武将"].IsChecked == true && local.Length == 0 && _quizScenario is not null)
            unavailable.Add("武将（未授权发送）");
        _quizUnavailable.Text = unavailable.Count == 0 ? "" : $"本档暂不可用：{string.Join("、", unavailable)}";
        if (tables.Length == 0)
        {
            _quizStatus.Text = difficulty == QuizDifficulty.Expert
                ? "所选题型没有可验算的极难机制。请选择归途、个性、战法、地图或政策。"
                : "所选题型没有足够的本档出题资料。使用本地武将题需先选剧本并授权发送。";
            return;
        }
        _quizRun = new();
        _quizVersionInUse = version;
        _quizGamePathInUse = QuizGamePath?.Invoke();
        _quizSessionId = Guid.NewGuid().ToString("N");
        _quizRoundNumber = _quizSolved = 0;
        _quizScores.Clear();
        _quizBoard.Text = "";
        _quizWheel.ResetRounds();
        _quizFactTables = tables;
        _quizRaw.Clear();
        _quizRunDifficulty = difficulty;
        _quizProfile = profile.Id;
        _quizTableOffset = 0;
        _quizModelFailed = false;
        _quizDeck = QuizDeck.ForGeneration(tables.Select(table => table.Category).Distinct().ToArray());
        foreach (var disabled in _quizDisabledCards.Where(id => id.StartsWith(version + ":", StringComparison.Ordinal)))
            _quizDeck.Disable(disabled[(version.Length + 1)..]);
        _quizModelNote = "正在由模型出题…";
        _quizStatus.Text = _quizModelNote;
        _quizNextModelAt = DateTimeOffset.UtcNow;
        _quizNextAt = DateTimeOffset.UtcNow;
        TickQuiz();
    }

    private void QuizInputsChanged()
    {
        ++_quizIntent;
        _quizUnavailable.Text = "";
        if (_quizRun is not null) StopQuiz("设置已变化，请重新开始问答。");
    }

    private void SaveQuizDifficulty()
    {
        if (_quizRestoringDifficulty || _disposed || _quizDifficulty.SelectedItem is not string label) return;
        var difficulty = QuizDifficulties.Storage(QuizDifficulties.FromLabel(label));
        if (difficulty == _settings.QuizDifficulty) return;
        try
        {
            LegacySettingsWriter.SaveBiliQuizDifficulty(_installDirectory, difficulty);
            _settings = _settings with { QuizDifficulty = difficulty };
            QuizInputsChanged();
        }
        catch (Exception error) when (QuizRecoverable(error))
        {
            _quizRestoringDifficulty = true;
            try { _quizDifficulty.SelectedItem = QuizDifficulties.Label(QuizDifficulties.FromStorage(_settings.QuizDifficulty)); }
            finally { _quizRestoringDifficulty = false; }
            _quizStatus.Text = "难度保存失败，仍使用原难度。";
        }
    }

    private void SkipQuiz()
    {
        if (_quizRound is null || _quizAward is { IsCompleted: false }) return;
        _quizRound = null;
        _quizAnswerPreview.Text = "";
        _quizParticipation.Text = "";
        _quizAnnouncement = null;
        _overlay?.ShowCompactResult(null);
        _quizStatus.Text = "本题已跳过，无奖励。";
        UpdateQuizButtons();
    }

    private void ToggleQuizPause()
    {
        if (_quizRun is null || _quizOpening || _quizSpinBusy || _quizAward is { IsCompleted: false }) return;
        _quizPaused = !_quizPaused;
        _quizStatus.Text = _quizPaused ? "已暂停自动出题，当前题照常结束。" : "已继续自动出题。";
        UpdateQuizButtons();
    }

    private void StopQuiz(string status)
    {
        if (_quizRun is null) return;
        _quizRun.Cancel();
        _quizRun.Dispose();
        _quizRun = null;
        _quizDeck = null;
        _quizFactTables = [];
        _quizModelFailed = false;
        _quizPaused = false;
        _quizRound = null;
        _quizAnswerPreview.Text = "";
        _quizParticipation.Text = "";
        _quizAnnouncement = _quizSpin = null;
        _quizDeferredPurchase = null;
        _overlay?.ShowCompactResult(null);
        _quizStatus.Text = status;
        if (_quizWheel.Topic is { } topic)
        {
            _quizWheel.SetTopic(null);
            if (topic.HoldId > 0) _ = ReleaseQuizTopicAsync(topic.HoldId);
        }
        UpdateQuizButtons();
    }

    private void SetQuizConnection(bool live)
    {
        if (_quizLive && !live)
        {
            _quizWheel.ResetRoom();
            InvalidateQuizResource();
        }
        _quizLive = live;
        if (!live) StopQuiz("直播连接已中断，请重连后重新开始问答。");
    }

    private void TickQuiz()
    {
        if (_disposed || _quizRun is null || _quizDeck is null) return;
        var now = DateTimeOffset.UtcNow;
        if (!_quizLive || _overlay is not { IsVisible: true } || ResolveQuizVersion() != _quizVersionInUse ||
            !string.Equals(QuizGamePath?.Invoke(), _quizGamePathInUse, StringComparison.OrdinalIgnoreCase))
        {
            StopQuiz("直播、字幕或曲海版本已变化，请重新开始问答。");
            return;
        }
        if (_quizScenario is { } scene && now >= _quizScenarioCheck)
        {
            _quizScenarioCheck = now.AddSeconds(1);
            if (!scene.IsCurrent())
            {
                _quizScenario = null;
                _quizScenarioName.Text = "剧本已变化，请重新选择";
                StopQuiz("本地剧本来源变化，已撤下本题。");
                return;
            }
        }
        if (_quizRound is { } active)
        {
            _quizParticipation.Text = $"有效作答 {active.AttemptCount} 次" +
                (active.HasAnonymousGuess ? " · 有匿名补读参与" : "");
            if (!_pointRules.Enabled && active.Scoring) active.DisableScoring();
            if (active.Ready(now) && _quizAnswersPending == 0 && _quizAward is not { IsCompleted: false })
                RevealQuiz(active);
        }
        if (_quizAnnouncement is not null && now >= _quizAnnounceUntil) _quizAnnouncement = null;
        if (_quizRound is null && _quizAnnouncement is null && _quizDeferredPurchase is { } purchase)
        {
            _quizDeferredPurchase = null;
            _quizAnnouncement = purchase;
            _quizAnnounceUntil = now.AddSeconds(4);
        }
        if (!_quizPaused && _quizRound is null && _quizAnnouncement is null && !_quizOpening && !_quizSpinBusy &&
            _quizPending is null && _quizAward is not { IsCompleted: false } && now >= _quizNextAt &&
            QuizHasCaptionSlot(now) && _quizDeck.Prepared(_quizWheel.Topic?.Category) is not null)
            _ = OpenQuizAsync(now);
        else if (_quizDeck.PreparedCount <= 1 || _quizWheel.Topic is { } queued && _quizDeck.Prepared(queued.Category) is null)
            PrepareQuizCards(now);
        RenderQuizCaption(now);
        UpdateQuizBoard();
        UpdateQuizButtons();
    }

    private bool QuizHasCaptionSlot(DateTimeOffset now)
    {
        var results = _overlayResults.Snapshot();
        // In a full grid, alternate with existing query output. The query keeps its
        // full frame in its turn, including in one-row mode.
        return _overlay is { CanShowCompactResult: true } overlay &&
            (results.Count == 0 || overlay.CanFitCompactResult() || now.ToUnixTimeSeconds() % 8 < 4);
    }

    private void RenderQuizCaption(DateTimeOffset now)
    {
        if (_overlay is not { IsVisible: true } overlay) return;
        if (_quizRun is null || !QuizHasCaptionSlot(now))
        {
            _quizCaptionSample = null;
            overlay.ShowCompactResult(null);
            return;
        }
        var caption = _quizSpin ?? _quizAnnouncement;
        var active = _quizRound;
        int stage = active is null || caption is not null ? -1 : Math.Min(3, active.Stage(now));
        string? key = caption ?? active?.Question.Id;
        if (key != _quizCaptionKey || stage != _quizCaptionStage)
        {
            _quizCaptionKey = key;
            _quizCaptionStage = stage;
            _quizCaptionPage = 0;
            _quizCaptionSample = null;
            _quizCaptionVisible = TimeSpan.Zero;
        }
        string prefix = "";
        if (caption is null && active is not null)
        {
            bool following = active.Winners.Count > 0;
            string reward = active.Scoring ? $" · {(following ? 1 : active.FirstAnswerPoints)}分" : "";
            string timing = active.PromptRead ? $"{active.SecondsLeft(now):D2}秒" : "题设轮播中";
            prefix = $"{QuizCaptionLabel(active.Question)} · {timing}{reward} · ";
            caption = active.CaptionText(stage);
            if (following) caption = $"已有人命中，还可跟答｜{caption}";
        }
        if (caption is null) { overlay.ShowCompactResult(null); return; }
        var page = overlay.CompactPage(prefix + caption, _quizCaptionPage);
        if (overlay.ShowCompactResult(page.Text, !overlay.CanFitCompactResult()))
        {
            if (_quizCaptionSample is { } previous && now > previous) _quizCaptionVisible += now - previous;
            _quizCaptionSample = now;
            if (_quizCaptionVisible >= TimeSpan.FromSeconds(2))
            {
                if (page.Last && stage >= 0) active?.ShowStage(stage, now);
                else if (page.Last && _quizRunDifficulty == QuizDifficulty.Expert && _quizSpin is null &&
                    _quizAnnouncement?.StartsWith("答案 · ", StringComparison.Ordinal) == true)
                    _quizAnnounceUntil = now;
                _quizCaptionPage = page.Last ? 0 : _quizCaptionPage + 1;
                _quizCaptionVisible = TimeSpan.Zero;
                _quizCaptionSample = null;
            }
        }
        else _quizCaptionSample = null;
    }

    private static string QuizCaptionLabel(QuizQuestion question) => question.IsLocal
        ? "问答 · 本地剧本"
        : $"问答 · {question.Version}{(question.Mastery is not null ? "极难" : "标准")}";

    private async Task OpenQuizAsync(DateTimeOffset now)
    {
        if (_quizDeck is not { } deck || _quizRun is not { } run || _quizOpening) return;
        var topic = _quizWheel.Topic;
        var question = deck.Prepared(topic?.Category);
        if (question is null) return;
        _quizOpening = true;
        try
        {
            if (topic is { HoldId: > 0 } && !_pointRules.Enabled)
            {
                _quizWheel.SetTopic(null);
                await ReleaseQuizTopicAsync(topic.HoldId);
                return;
            }
            if (topic is not null) _quizWheel.SetTopic(null);
            var card = deck.Play(question) with { Sponsor = topic?.Name };
            ++_quizRoundNumber;
            _quizRound = new(card, now, !_pointBlocked && _pointRules.Enabled);
            _quizRound.RequireVisibleChoices();
            _quizCaptionKey = null;
            _quizNextAt = now.AddMinutes(_quizInterval.SelectedItem is int minutes ? minutes : 3);
            _quizStatus.Text = $"本场第 {_quizRoundNumber} 题 · {QuizDifficulties.Label(card.Difficulty)} · 答出 {_quizSolved} 题 · {_quizModelNote}\n{card.Prompt}\n来源 · {card.Source}";
            _quizAnswerPreview.Text = $"{card.Answer} · {card.Source}\n{card.Explanation}";
            if (topic is not null) _quizStatus.Text += $" · {ShortViewer(topic.Name)} 点题";
            RenderQuizCaption(now);
            if (topic is { HoldId: > 0 })
                await Task.Run(() => QuizLedger.FinishQuiz(topic.HoldId, true));
        }
        catch (Exception error) when (QuizRecoverable(error))
        {
            _quizStatus.Text = $"点题预留 #{topic?.HoldId} 结算待核对。";
            _quizNextAt = DateTimeOffset.UtcNow.AddSeconds(5);
        }
        finally { _quizOpening = false; }
    }

    private void PrepareQuizCards(DateTimeOffset now)
    {
        if (_quizRun is not { } run || _quizDeck is not { } deck || QuizModels is not { } models ||
            _quizModelFailed || _quizLoading is { IsCompleted: false } || now < _quizNextModelAt) return;
        while (_quizRequests.TryPeek(out var oldest) && now - oldest >= TimeSpan.FromHours(1))
            _quizRequests.Dequeue();
        if (_quizRequests.Count >= 10)
        {
            if (_quizRound is null && deck.PreparedCount == 0) _quizStatus.Text = "已到本小时模型请求上限，稍候自动继续。";
            return;
        }
        var topic = _quizWheel.Topic?.Category;
        var candidates = topic is null ? _quizFactTables : _quizFactTables.Where(table => table.Category == topic).ToArray();
        if (candidates.Count == 0) return;
        var tables = new List<QuizFactTable>();
        int start = _quizTableOffset++ % candidates.Count;
        int maxTables = _quizRunDifficulty == QuizDifficulty.Expert ? 1 : 3;
        for (int offset = 0; offset < Math.Min(maxTables, candidates.Count); offset++)
        {
            var table = candidates[(start + offset) % candidates.Count];
            if (tables.Count != 0 && QuizModel.Prompt(tables.Append(table).ToArray(), _quizRunDifficulty).Length > 15000)
                break;
            tables.Add(table);
        }
        _quizNextModelAt = now.AddSeconds(10);
        _quizLoading = GenerateQuizCardsAsync(models, _quizProfile, deck, tables, _quizRunDifficulty, run.Token);
    }

    private async Task GenerateQuizCardsAsync(ModelConnectionService models, Guid id, QuizDeck deck,
        IReadOnlyList<QuizFactTable> tables, QuizDifficulty difficulty, CancellationToken token)
    {
        string prompt = difficulty == QuizDifficulty.Expert
            ? QuizModel.MasteryPrompt(tables, deck.RecentMasteryPlans)
            : QuizModel.Prompt(tables, difficulty);
        bool Current() => !token.IsCancellationRequested && ReferenceEquals(deck, _quizDeck) && !_disposed;
        string failure = "未返回可播出的题目";
        bool accepted = false;
        bool hasLocalData = tables.Any(table => table.IsLocal);
        for (int attempt = 1; attempt <= QuizModel.MaximumAttempts && Current(); attempt++)
        {
            var now = DateTimeOffset.UtcNow;
            while (_quizRequests.TryPeek(out var oldest) && now - oldest >= TimeSpan.FromHours(1))
                _quizRequests.Dequeue();
            if (_quizRequests.Count >= 10)
            {
                failure = "已达本小时模型请求次数上限";
                break;
            }
            _quizRequests.Enqueue(now);
            if (_quizRound is null) _quizStatus.Text = $"正在由模型出题（{attempt}/{QuizModel.MaximumAttempts}）…";
            ModelGenerationResult result;
            try
            {
                string instructions = QuizModel.Instructions(difficulty);
                if (difficulty == QuizDifficulty.Expert && deck.RecentMasteryPlans is { Count: > 0 } recent)
                    instructions += $"\n本场已使用的计划：{string.Join("、", recent)}。如有其他匹配计划优先另选。";
                string system = attempt == 1 ? instructions : instructions + (difficulty == QuizDifficulty.Expert
                    ? "\n请重新生成完整 questions JSON 对象。先写一道有把握的题，选择一个 planId，依次检查 values 和题干，写好一道完整题。"
                    : "\n请重新生成一个完整 questions JSON 对象，短题干，逐条检查事实 ID、唯一答案和出处。");
                result = await models.GenerateDetailedAsync(id, system, prompt, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            catch (Exception error) when (QuizRecoverable(error))
            {
                if (!Current()) return;
                failure = "模型配置读取或鉴权失败";
                RecordQuizModelAttempt(attempt, ModelGenerationResult.Unavailable(ModelGenerationFailure.MissingCredential),
                    new([], []), hasLocalData, count: 0);
                break;
            }
            if (!Current()) return;
            var parsed = result.Failure == ModelGenerationFailure.None
                ? QuizModel.ApplyDetailed(tables, difficulty, result.Content) : new QuizModelParseResult([], []);
            int previous = deck.PreparedCount;
            deck.Prepare(parsed.Questions);
            int queued = deck.PreparedCount - previous;
            RecordQuizModelAttempt(attempt, result, parsed, hasLocalData, queued);
            if (queued > 0)
            {
                accepted = true;
                break;
            }
            failure = ExplainQuizModelFailure(result, parsed);
            if (!QuizModel.ShouldRetry(result) || attempt == QuizModel.MaximumAttempts) break;
            try { await Task.Delay(TimeSpan.FromSeconds(attempt), token); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        }
        if (!Current()) return;
        _quizModelFailed = !accepted;
        _quizModelNote = _quizModelFailed ? $"{failure}。请检查模型配置或重试出题。" : $"模型备题 {deck.PreparedCount} 道";
        if (_quizRound is null) _quizStatus.Text = _quizModelNote;
        if (_quizModelFailed && _quizWheel.Topic is { } topic && deck.Prepared(topic.Category) is null)
        {
            _quizWheel.SetTopic(null);
            if (topic.HoldId > 0) await ReleaseQuizTopicAsync(topic.HoldId);
        }
    }

    private void RecordQuizModelAttempt(int attempt, ModelGenerationResult result, QuizModelParseResult parsed,
        bool hasLocalData, int count)
    {
        string rejected = parsed.Rejections.Count == 0 ? "—" :
            string.Join("、", parsed.Rejections.Select(item => $"{item.Item}:{item.Reason}"));
        string repaired = parsed.Repairs.Count == 0 ? "—" :
            string.Join("、", parsed.Repairs.Select(item => $"{item.Item}:{item.Reason}"));
        string note = $"第 {attempt} 次 · HTTP {result.HttpStatus?.ToString() ?? "—"} · " +
            $"结束 {result.FinishReason ?? "—"} · {result.Elapsed.TotalSeconds:0.0}s · {result.Failure} · " +
            $"入队 {count} · 拒绝 {rejected} · 依据回填 {repaired}";
        _quizDiagnostics.Enqueue($"{DateTime.Now:HH:mm:ss} {note}");
        if (_quizDiagnostics.Count > 16) _quizDiagnostics.Dequeue();
        _quizDebug.Text = string.Join(Environment.NewLine, _quizDiagnostics);
        _quizDebug.ScrollToEnd();
        _quizRaw.Text = hasLocalData ? "本次包含授权的本地资料，未保留模型回答文本。" :
            result.RedactedContent ?? "本次没有可显示的模型回答文本。";
        AppendLog("模型出题", note, count > 0 ? "【通过】" : "【未入队】");
    }

    private static string ExplainQuizModelFailure(ModelGenerationResult result, QuizModelParseResult parsed)
    {
        if (result.Failure == ModelGenerationFailure.Http && result.HttpStatus is { } status)
            return status switch
            {
                401 or 403 => $"模型服务拒绝鉴权（HTTP {status}）",
                429 => "模型服务请求过多或额度不足（HTTP 429）",
                _ => $"模型服务返回 HTTP {status}"
            };
        return result.Failure switch
        {
            ModelGenerationFailure.Timeout => "模型生成超时",
            ModelGenerationFailure.Network => "模型请求网络异常",
            ModelGenerationFailure.Empty => result.FinishReason is "length" or "max_tokens" ? "模型回复提前截断" : "模型回复为空",
            ModelGenerationFailure.MissingProfile or ModelGenerationFailure.MissingCredential => "未选定有效模型或密钥",
            ModelGenerationFailure.ProviderLimitUnavailable => "无法取得 Claude 模型的供应商输出上限",
            ModelGenerationFailure.InvalidEnvelope => "模型接口回包格式不兼容",
            ModelGenerationFailure.ResponseTooLarge => "模型接口回包体积异常",
            ModelGenerationFailure.CredentialsInContent => "模型回答含鉴权信息，已丢弃",
            _ when parsed.Rejections.Any(item => item.Reason == "invalid-json") => "模型题稿不是可解析的 JSON",
            _ => "模型未生成可核对的新题"
        };
    }

    private void UpdateQuizButtons()
    {
        bool active = _quizRun is not null;
        bool settling = _quizAward is { IsCompleted: false };
        _quizStart.IsEnabled = !active && !_quizStarting && !settling && _quizPending is null;
        _quizStop.IsEnabled = active;
        _quizPause.IsEnabled = active && !settling && !_quizOpening && !_quizSpinBusy;
        _quizPause.Content = _quizPaused ? "继续自动出题" : "暂停自动出题";
        _quizNext.IsEnabled = active && _quizRound is null && _quizAnnouncement is null && !settling &&
            _quizPending is null && !_quizPaused && _quizDeck?.Prepared(_quizWheel.Topic?.Category) is not null;
        _quizSkip.IsEnabled = active && _quizRound is not null && !settling;
        _quizDisable.IsEnabled = _quizSkip.IsEnabled;
        _quizHint.IsEnabled = _quizSkip.IsEnabled && _quizRound?.Stage(DateTimeOffset.UtcNow) < 3;
        _quizReveal.IsEnabled = _quizSkip.IsEnabled && _quizAnswersPending == 0;
        _quizRetry.IsEnabled = !settling && _quizPending is not null;
        _quizRetryModel.IsEnabled = active && _quizModelFailed && _quizLoading is not { IsCompleted: false };
    }

    private void UpdateQuizBoard()
    {
        var now = DateTimeOffset.UtcNow;
        var leaders = _quizScores.OrderByDescending(item => item.Value.Total).ThenBy(item => item.Key, StringComparer.Ordinal)
            .Take(8).Select(item =>
                $"{(_pointRules.Enabled && _quizWheel.HasTitle(item.Key, now) ? "军师 · " : "")}{ShortViewer(item.Value.Name)} {item.Value.Total}分");
        _quizBoard.Text = _quizScores.Count > 0 ? "本场答题榜 · " + string.Join("　", leaders) : "";
    }

    private static bool QuizRecoverable(Exception error) => error is IOException or UnauthorizedAccessException or
        InvalidOperationException or ArgumentException or NotSupportedException or ModelConnectionException or
        System.Text.Json.JsonException or System.ComponentModel.Win32Exception;
}
