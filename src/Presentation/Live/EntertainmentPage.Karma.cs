using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Automation;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using TextBox = System.Windows.Controls.TextBox;
using ComboBox = System.Windows.Controls.ComboBox;
using MessageBox = System.Windows.MessageBox;

namespace LiKanhaiTools;

internal sealed partial class EntertainmentPage
{
    private const string KarmaTip = "按启用后的战绩调整亲爱和厌恶，读档前请暂停。";
    private readonly KarmaSession _karma = DesktopServices.CreateKarma();
    private readonly DispatcherTimer _heartbeat = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly StackPanel _karmaCard = new();
    private readonly TextBlock _karmaStatus = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, FontSize = 12, FontWeight = FontWeights.SemiBold };
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    private readonly CheckBox _enable = Choice("启用因果与复仇", KarmaTip, false);
    private readonly CheckBox _cooperate = Choice("并肩作战", "主将直接配合或共同助攻获得共享情义，同时控制「同袍」「协力」「君臣」加分。");
    private readonly CheckBox _defeat = Choice("击破结仇", "败将对击破者产生仇恨，连续败北有额外加值。败军归途按「牵连 → 投奔后记仇」结算，同人只计一次。分值大于零时启用能力奖励。主将全额，助攻逐项减半四舍五入，攻灭仇国时同势力其他归途旧臣五维各 +2。三事俱成再各 +3，最高 120。");
    private readonly CheckBox _assist = Choice("助攻结怨", "败将记住战绩监控确认的每一名助攻者。");
    private readonly CheckBox _friends = Choice("为友复仇", "控制好友和战友连带、助友雪耻及击破、单挑、抓捕代友奖励。");
    private readonly CheckBox _reverse = Choice("关系反转", "仇敌配合先减仇，动态亲爱为敌先减情义。");
    private readonly CheckBox _replace = Choice("动态替换", "每月比较，双向亲爱两端都能进入才替换，旧情义保留。");
    private readonly CheckBox _decay = Choice("自然消退", "推荐前 12 个月不扣分，之后按月消退，监控空白不计入。");
    private readonly CheckBox _full = Choice("满值允许替换", "同为 100 分时比较近期互动及次数。");
    private readonly CheckBox _dead = Choice("死亡释放动态位置", "不影响原有关系。");
    private readonly Dictionary<string, TextBox> _numbers = [];
    private readonly HashSet<string> _manualReleases = [];
    private readonly HashSet<string> _editedOptions = [];
    private readonly ComboBox _preset = new()
    {
        ItemsSource = new[] { "轻易", "中等", "困难", "自定义" }, FontSize = 12, Width = 106,
        Margin = new Thickness(4, 2, 10, 2)
    };
    private readonly HashSet<string> _eventNames = KarmaSettings.Events.Select(x => x.Property.Name).ToHashSet();
    private Dictionary<string, string>? _customScores;
    private HashSet<string>? _customEdits;
    private string? _optionsScope;
    private bool _resetOptions, _following;
    private Button _fresh = null!;
    private Action? _clearKarmaRows, _reloadKarmaRows;
    private KarmaState? _lastDisplayed;
    private bool _dirty, _loadingOptions, _observing;
    internal bool KarmaBusy { get; private set; }

    private static readonly System.Windows.Media.Brush Accent = System.Windows.Media.Brushes.DarkSlateGray;
    private static readonly System.Windows.Media.Brush Ink = System.Windows.Media.Brushes.MidnightBlue;

    private static Button KarmaButton(string title, Action execute, string tip = "")
    {
        var button = new Button
        {
            Content = title, FontSize = 12, Foreground = Accent, FontWeight = FontWeights.SemiBold,
            MinHeight = 24, Padding = new Thickness(9, 3, 9, 3), Margin = new Thickness(0, 2, 6, 2)
        };
        button.Click += (_, _) => execute();
        return tip.Length > 0 ? Hint(button, tip) : button;
    }

    private static void Highlight(Button button, bool active)
    {
        button.Background = active ? Accent : System.Windows.Media.Brushes.White;
        button.Foreground = active ? System.Windows.Media.Brushes.White : Accent;
        button.BorderBrush = active ? Accent : System.Windows.Media.Brushes.LightSlateGray;
        button.FontWeight = active ? FontWeights.Bold : FontWeights.Normal;
    }

    private FrameworkElement KarmaCard()
    {
        _enable.FontWeight = FontWeights.Bold;
        _enable.Foreground = Ink;
        var controls = new WrapPanel();
        controls.Children.Add(_enable);
        var settings = Options();
        controls.Children.Add(KarmaButton("暂停", () => RunKarma(_karma.PauseAsync), "暂停并保留已形成的关系"));
        Button? advanced = null;
        advanced = KarmaButton("高级", ToggleAdvanced);
        void ToggleAdvanced()
        {
            settings.Visibility = settings.IsVisible ? Visibility.Collapsed : Visibility.Visible;
            Highlight(advanced!, settings.Visibility == Visibility.Visible);
        }
        controls.Children.Add(advanced);
        _fresh = KarmaButton("另立起点", () => RunKarma(() => BeginAsync(true)), "请先暂停，旧分数不带入新进度");
        _fresh.Foreground = System.Windows.Media.Brushes.Maroon;
        controls.Children.Add(_fresh);
        controls.Children.Add(_karmaStatus);
        _karmaCard.Children.Add(controls);
        _karmaCard.Children.Add(settings);

        var tabs = new WrapPanel { Margin = new Thickness(0, 3, 0, 3) };
        var query = Queries(tabs);
        tabs.Children.Add(_summary);
        _karmaCard.Children.Add(tabs);
        _karmaCard.Children.Add(query);
        _enable.Click += (_, _) => RunKarma(() => _enable.IsChecked == true ? BeginAsync(false) : _karma.PauseAsync());
        foreach (var (check, name) in new[]
        {
            (_cooperate, nameof(KarmaSettings.Cooperate)), (_defeat, nameof(KarmaSettings.Defeat)),
            (_assist, nameof(KarmaSettings.Assist)), (_friends, nameof(KarmaSettings.Friends)),
            (_reverse, nameof(KarmaSettings.Reverse)), (_replace, nameof(KarmaSettings.Replace)),
            (_decay, nameof(KarmaSettings.Decay)), (_full, nameof(KarmaSettings.Full)), (_dead, nameof(KarmaSettings.ReleaseDead))
        }) check.Click += (_, _) => Dirty(name);
        _heartbeat.Tick += async (_, _) =>
        {
            if (_observing || KarmaBusy) return;
            _observing = true;
            try
            {
                await _karma.ObserveAsync(configuredGameExe());
                if (!KarmaBusy && !ReferenceEquals(_lastDisplayed, _karma.State)) Display();
            }
            finally { _observing = false; }
        };
        Fill(new());
        Display();
        return _karmaCard;
    }

    private void Display()
    {
        var state = _lastDisplayed = _karma.State;
        _enable.IsChecked = state.Running;
        _fresh.IsEnabled = !state.Running;
        _karmaStatus.Text = state.Status + (_dirty ? " · 设置待应用" : "");
        _karmaStatus.Foreground = state.Running ? System.Windows.Media.Brushes.DarkGreen : System.Windows.Media.Brushes.Maroon;
        _summary.Text = state.View == null ? "" : KarmaQuery.Summary(state.View);
        if (state.Running) _heartbeat.Start();
        else _heartbeat.Stop();
    }

    private async void RunKarma(Func<Task> action)
    {
        if (KarmaBusy) return;
        KarmaBusy = true;
        _karmaCard.IsEnabled = false;
        try
        {
            await action();
            Display();
        }
        catch (Exception e)
        {
            Display();
            var state = _karma.State;
            string mode = state.Running ? "运行中" : state.View == null ? "未启用" : "已暂停";
            _karmaStatus.Text = $"{mode} · {e.Message}";
            _karmaStatus.Foreground = System.Windows.Media.Brushes.Maroon;
        }
        finally
        {
            _karmaCard.IsEnabled = true;
            KarmaBusy = false;
        }
    }

    private bool Confirm(string text) => MessageBox.Show(Window.GetWindow(this), text, "因果与复仇",
        MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    private async Task BeginAsync(bool fresh)
    {
        if (fresh && _karma.State.Running) throw new InvalidOperationException("请先暂停再更改起点");
        var feed = KarmaSession.Target(configuredGameExe());
        string scope = KarmaSession.Scope(feed);
        bool switching = _optionsScope != null && _optionsScope != scope;
        if (!Confirm($"战绩档案「{feed.Name}」 · PID {feed.Pid}\n{feed.Exe}\n\n" +
            (switching && _dirty ? "切换档案将放弃原档案未应用的草稿。\n" : "") +
            (fresh ? "另立起点会保护当前名单，旧关系无法再自动还原，旧分数不再参与。\n" : "请确认仍为同一战局。若旧进度通过连续性核对，将保留原分数，停用期间不补算。\n") +
            "确认已进入目标战局？启用时会解除达到解除值的未锁定动态关系，之后按战绩、势力变化和月结调整亲爱、厌恶。\n新版败军归途开启「击破结仇」且投奔后记仇大于零时，主将故国雪恨加武力 5、统率 3，收复故城加统率 5、智力和魅力各 3，大仇得报五维各加 5。助攻逐项减半四舍五入，灭国时同势力其他归途旧臣五维各加 2。每类只领一次，三事俱成再五维各加 3，最高 120。升级败军归途后，游戏左下角履历先讲故国故事，再另列实际加点。还原名单不会撤销能力。请在读档前暂停。")) return;
        _clearKarmaRows?.Invoke();
        await _karma.StartAsync(feed, _dirty && !switching ? ReadOptions() : null, fresh,
            _resetOptions ? null : _editedOptions.ToHashSet());
        if (switching) { _customScores = null; _customEdits = null; }
        _optionsScope = scope;
        Fill(_karma.State.View!.Settings);
        _reloadKarmaRows?.Invoke();
    }

    private async Task RestoreAsync()
    {
        var plan = await _karma.PreviewAsync(KarmaSession.Target(configuredGameExe()));
        if (!Confirm($"已暂停。预计撤销 {plan.Count} 项动态关系，恢复原有项 0，冲突 {plan.Conflicts} 项将跳过。\n" +
            "还原包括手动锁定的动态关系，保留战绩、已发放的能力奖励和外部修改。重新开启将从当前名单开始。确认还原？"))
        {
            await _karma.PauseAsync();
            return;
        }
        _clearKarmaRows?.Invoke();
        await _karma.RestoreAsync(plan);
        _reloadKarmaRows?.Invoke();
    }

    private void Dirty(string? field = null)
    {
        if (_loadingOptions || _following) return;
        if (field != null)
        {
            _editedOptions.Add(field);
            if (_eventNames.Contains(field))
            {
                _loadingOptions = true;
                _preset.SelectedIndex = (int)KarmaPreset.Custom;
                _loadingOptions = false;
            }
        }
        _dirty = true;
        Display();
    }

    private void RememberCustom()
    {
        // 连同未输完的文本保留，切换不会触发提交或校验。
        _customScores = _eventNames.ToDictionary(name => name, name => _numbers[name].Text);
        _customEdits = _editedOptions.Where(_eventNames.Contains).ToHashSet();
    }

    private void ChangePreset(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingOptions || _preset.SelectedIndex < 0) return;
        if (e.RemovedItems.Contains("自定义")) RememberCustom();
        var mode = (KarmaPreset)_preset.SelectedIndex;
        if (mode == KarmaPreset.Custom && _customScores == null) return;
        _loadingOptions = true;
        try
        {
            var values = mode == KarmaPreset.Custom ? null : KarmaSettings.Preset(mode);
            foreach (var (property, _) in KarmaSettings.Events)
                _numbers[property.Name].Text = values == null ? _customScores![property.Name] : property.GetValue(values)!.ToString();
            _editedOptions.ExceptWith(_eventNames);
            _editedOptions.UnionWith(values == null && _optionsScope == null ? _customEdits! : _eventNames);
        }
        finally { _loadingOptions = false; }
        Dirty();
    }

    private void Fill(KarmaSettings s)
    {
        _loadingOptions = true;
        _cooperate.IsChecked = s.Cooperate;
        _defeat.IsChecked = s.Defeat;
        _assist.IsChecked = s.Assist;
        _friends.IsChecked = s.Friends;
        _reverse.IsChecked = s.Reverse;
        _replace.IsChecked = s.Replace;
        _decay.IsChecked = s.Decay;
        _full.IsChecked = s.Full;
        _dead.IsChecked = s.ReleaseDead;
        foreach (var (property, _) in KarmaSettings.Fields) _numbers[property.Name].Text = property.GetValue(s)!.ToString();
        _manualReleases.Clear();
        if (s.UnlikeAt != s.LikeAt - 1) _manualReleases.Add(nameof(s.UnlikeAt));
        if (s.UnhateAt != s.HateAt - 1) _manualReleases.Add(nameof(s.UnhateAt));
        _preset.SelectedIndex = (int)s.IdentifyPreset();
        _editedOptions.Clear();
        _loadingOptions = _dirty = _resetOptions = false;
    }

    private KarmaSettings ReadOptions()
    {
        var options = new KarmaSettings
        {
            Cooperate = _cooperate.IsChecked == true, Defeat = _defeat.IsChecked == true, Assist = _assist.IsChecked == true,
            Friends = _friends.IsChecked == true, Reverse = _reverse.IsChecked == true, Replace = _replace.IsChecked == true,
            Decay = _decay.IsChecked == true, Full = _full.IsChecked == true, ReleaseDead = _dead.IsChecked == true
        };
        foreach (var (property, range) in KarmaSettings.Fields)
        {
            if (!int.TryParse(_numbers[property.Name].Text, out int n)) throw new ArgumentException($"{range.Title} 请输入整数");
            property.SetValue(options, n);
        }
        options.Validate();
        return options;
    }

    private async Task ApplyOptionsAsync()
    {
        var settings = ReadOptions();
        await _karma.ChangeAsync(KarmaSession.Target(configuredGameExe()), g => g.Settings = settings);
        Fill(settings);
        _reloadKarmaRows?.Invoke();
    }

    private FrameworkElement Options()
    {
        var box = new StackPanel { Visibility = Visibility.Collapsed };
        var tabs = new System.Windows.Controls.TabControl();
        // 只在用户改动解除值或整组回填时判断是否跟随，避免输入多位数时中间值覆盖手动档。
        void Threshold(string field, string at, string release)
        {
            if (_loadingOptions || field != at && field != release) return;
            if (!int.TryParse(_numbers[at].Text, out int threshold) || threshold is < 1 or > 100) return;
            var input = _numbers[release];
            if (field == release)
            {
                if (int.TryParse(input.Text, out int value) && value == threshold - 1) _manualReleases.Remove(release);
                else _manualReleases.Add(release);
            }
            else if (!_manualReleases.Contains(release))
            {
                _following = true;
                try { input.Text = (threshold - 1).ToString(); }
                finally { _following = false; }
            }
        }
        foreach (var group in KarmaSettings.Fields.GroupBy(x => x.Range.Group))
        {
            var wrap = new WrapPanel();
            foreach (var (property, range) in group)
            {
                var value = new TextBox { Width = 60, FontSize = 12, MaxLength = 3, Margin = new Thickness(0, 3, 10, 3) };
                AutomationProperties.SetName(value, range.Title);
                value.TextChanged += (_, _) =>
                {
                    Threshold(property.Name, nameof(KarmaSettings.LikeAt), nameof(KarmaSettings.UnlikeAt));
                    Threshold(property.Name, nameof(KarmaSettings.HateAt), nameof(KarmaSettings.UnhateAt));
                    Dirty(property.Name);
                };
                var slot = new DockPanel();
                slot.Children.Add(Caption(range.Title));
                string help = property.Name switch
                {
                    nameof(KarmaSettings.DuelLoss) or nameof(KarmaSettings.Captured) => "只认已核实的胜负或抓捕。独立计分，设 0 关闭此项。",
                    nameof(KarmaSettings.Homecoming) => "投奔后对灭国君主与攻城主将分别记仇，同人只计一次。关闭击破结仇或设 0 同时停用归途事件。开启并肩作战另有收留之恩与旧部重聚。主将全额、助攻半额，同势力旧臣也可因灭国获奖。三事俱成另有奖励。",
                    nameof(KarmaSettings.Emperor) => "仅限明确称帝公告，由已有敌对关系的君主记仇。设 0 关闭。",
                    nameof(KarmaSettings.Independence) => "原属武将另立势力时，旧主对新君主记仇。设 0 关闭。",
                    _ when group.Key is "交锋" or "牵连" => "独立调整此项加分，设 0 关闭。",
                    nameof(KarmaSettings.Consecutive) => "与上月的直接搭档再配合。每月每对只计首场，设 0 关闭。",
                    nameof(KarmaSettings.Reunion) => "距上次直接配合至少 6 个月，再度并肩。设 0 关闭。",
                    nameof(KarmaSettings.HelpRevenge) => "助主将击破曾打败他的对手。每对每月首场，额外分取最高，设 0 关闭。",
                    nameof(KarmaSettings.SharedDefeat) => "同旬败给同一敌将的两位同势力武将，每人每旬限一次。设 0 关闭。",
                    nameof(KarmaSettings.DuelAvenge) or nameof(KarmaSettings.CaptureAvenge) => "战胜或抓住战友的仇敌。与击破代友共用同一笔败绩和同对同旬名额，设 0 关闭。",
                    nameof(KarmaSettings.RepeatDirect) => "同一对主将和助攻者在本旬第二次配合击破。额外分取最高，设 0 关闭。",
                    nameof(KarmaSettings.FifthDirect) => "资料完整的直接合作累计第 5 场。额外分取最高，设 0 关闭。",
                    nameof(KarmaSettings.DefeatRuler) => "两人协力击破敌方君主。额外分取最高，设 0 关闭。",
                    nameof(KarmaSettings.CommonFoe) => "击破双方都已结仇的敌将。额外分取最高，设 0 关闭。",
                    nameof(KarmaSettings.FormerRival) => "曾互为交战主将，首次同势力直接合作。额外分取最高，设 0 关闭。",
                    nameof(KarmaSettings.CityMerit) or nameof(KarmaSettings.DestroyMerit) => "破城主将与本势力君主增加情义。同一场攻城、灭国取高，设 0 关闭。",
                    nameof(KarmaSettings.Recruit) or nameof(KarmaSettings.Promote) => "入仕当时或升任太守持续到下一旬时，与在位君主增加情义。每对每类一次，设 0 关闭。",
                    nameof(KarmaSettings.PartnerHate) => "曾配合且仍有情义的同势力战友战败，情义最高的一人记仇。设 0 关闭。",
                    nameof(KarmaSettings.AvengeBond) => "击破战友曾败给的敌人，与仇恨最高的一名未参战战友增加情义。设 0 关闭。",
                    nameof(KarmaSettings.UnhateAt) or nameof(KarmaSettings.UnlikeAt) => "分数等于或低于此值时解除动态关系。",
                    _ => ""
                };
                slot.Children.Add(Hint(value, $"{range.Min}–{range.Max} {help}".TrimEnd()));
                wrap.Children.Add(slot);
                _numbers.Add(property.Name, value);
            }
            if (group.Key == "名单") { wrap.Children.Add(_full); wrap.Children.Add(_dead); }
            tabs.Items.Add(new TabItem { Header = group.Key, Content = wrap });
        }
        var features = new WrapPanel();
        foreach (var option in new[] { _cooperate, _defeat, _assist, _friends, _reverse, _replace, _decay })
            features.Children.Add(option);
        var combat = Choice("仇敌交战微调", "指定对手的攻防调整尚未通过隔离验证。", false);
        combat.IsEnabled = false;
        ToolTipService.SetShowOnDisabled(combat, true);
        features.Children.Add(combat);
        var presets = new WrapPanel();
        AutomationProperties.SetName(_preset, "分值预设");
        _preset.SelectionChanged += ChangePreset;
        presets.Children.Add(Caption("分值预设"));
        presets.Children.Add(_preset);
        presets.Children.Add(Caption("只改事件加减分，应用或确认启用后生效"));
        box.Children.Add(presets);
        box.Children.Add(features);
        box.Children.Add(tabs);
        var actions = new WrapPanel();
        actions.Children.Add(KarmaButton("应用设置", () => RunKarma(ApplyOptionsAsync), "不重算旧分数。运行时立即解除低分动态关系，暂停时下次启用再处理。"));
        actions.Children.Add(KarmaButton("恢复推荐值", () =>
        {
            if (_preset.SelectedIndex == (int)KarmaPreset.Custom) RememberCustom();
            Fill(new());
            _resetOptions = true;
            Dirty();
        }, "重置全部设置草稿，包括阈值、名单和开关。应用后生效"));
        var restore = KarmaButton("还原", () => RunKarma(RestoreAsync), "暂停并预览可撤销的动态关系");
        restore.Foreground = System.Windows.Media.Brushes.Maroon;
        actions.Children.Add(restore);
        box.Children.Add(actions);
        return box;
    }

    private static void StyleScore(Style style)
    {
        foreach (bool like in new[] { true, false })
        {
            var trigger = new DataTrigger { Binding = new System.Windows.Data.Binding(nameof(KarmaRow.ScoreLike)), Value = like };
            trigger.Setters.Add(new Setter(TextBlock.ForegroundProperty, like
                ? System.Windows.Media.Brushes.DarkSlateGray : System.Windows.Media.Brushes.DarkRed));
            style.Triggers.Add(trigger);
        }
    }

    private FrameworkElement Queries(WrapPanel actions)
    {
        var box = new StackPanel();
        var tools = new WrapPanel { Margin = new Thickness(0, 0, 0, 5) };
        var searchBox = new TextBox { Width = 120, FontSize = 12, MinHeight = 26, Padding = new Thickness(6, 2, 6, 2) };
        var month = new ComboBox { Width = 120, FontSize = 12, MinHeight = 26, Margin = new Thickness(5, 0, 5, 0) };
        var original = Choice("原有关系", "显示原有名单，按姓名或编号查找时也会显示。", false);
        var table = new DataGrid { IsReadOnly = true, AutoGenerateColumns = false,
            CanUserAddRows = false, SelectionMode = DataGridSelectionMode.Single, HeadersVisibility = DataGridHeadersVisibility.Column };
        string page = "人物恩怨";
        KarmaEngine? published = null;
        IReadOnlyList<KarmaRow> rows = [];
        var details = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12,
            Foreground = Accent, Margin = new Thickness(0, 4, 0, 0) };
        var buttons = new List<Button>();
        Button TabButton(string name) => KarmaButton(name, () => Open(name));
        buttons.Add(TabButton("人物恩怨"));
        buttons.Add(TabButton("搭档榜"));
        buttons.Add(TabButton("宿敌榜"));
        buttons.Add(TabButton("关系动态"));
        foreach (var button in buttons) actions.Children.Add(button);
        void Filter()
        {
            string term = searchBox.Text.Trim();
            bool showAll = original.IsChecked == true || term.Length > 0;
            var filtered = rows.Where(x => (showAll || !x.Original) && x.Matches(term) &&
                (month.SelectedIndex <= 0 || x.时间 == month.SelectedItem as string)).ToArray();
            table.ItemsSource = filtered;
            details.Text = filtered.Length == 0 ? "资料不足" : $"共 {filtered.Length} 条 · 选择一行查看详情";
        }
        void Open(string name)
        {
            string? selected = name == page ? month.SelectedItem as string : null;
            page = name;
            foreach (var button in buttons) Highlight(button, Equals(button.Content, name));
            original.Visibility = name == "人物恩怨" ? Visibility.Visible : Visibility.Collapsed;
            published = _karma.State.View;
            rows = published is {} game ? KarmaQuery.Rows(game, name) : [];
            var months = rows.Select(x => x.时间).Where(x => x != "—").Distinct().Prepend("全部月份").ToArray();
            month.ItemsSource = months;
            month.SelectedIndex = Math.Max(0, Array.IndexOf(months, selected));
            table.Columns.Clear();
            AddColumn(table, "主将", nameof(KarmaRow.主将), 84, 1.05);
            AddColumn(table, "主将势力", nameof(KarmaRow.主将势力), 96, 1.1);
            AddColumn(table, "对方", nameof(KarmaRow.对方), 84, 1.05);
            AddColumn(table, "对方势力", nameof(KarmaRow.对方势力), 96, 1.1);
            AddColumn(table, "详情", nameof(KarmaRow.详情), 162, 2.3);
            AddColumn(table, "状态", nameof(KarmaRow.状态), 168, 1.95, StyleScore);
            AddColumn(table, "时间", nameof(KarmaRow.时间), 92, 1);
            box.Visibility = Visibility.Visible;
            Filter();
        }
        tools.Children.Add(Caption("姓名 / 编号"));
        tools.Children.Add(searchBox);
        tools.Children.Add(month);
        tools.Children.Add(original);
        tools.Children.Add(KarmaButton("刷新", () => Open(page)));
        tools.Children.Add(KarmaButton("收起查询", () =>
        {
            box.Visibility = Visibility.Collapsed;
            foreach (var button in buttons) Highlight(button, false);
        }));
        var toggleLock = KarmaButton("锁定 / 解锁", () => RunKarma(async () =>
        {
            if (table.SelectedItem is not KarmaRow { CanLock: true } row) throw new InvalidOperationException("请选择生效中的动态关系");
            if (!ReferenceEquals(_karma.State.View, published)) throw new InvalidOperationException("战绩已有变化，请刷新");
            await _karma.ChangeAsync(KarmaSession.Target(configuredGameExe()), engine =>
            {
                KarmaLink link = row.Like ? engine.Pair(row.A, row.B) : engine.Hate(row.A, row.B);
                if (!link.Active || !engine.Present(link)) throw new InvalidOperationException("关系已变化，请刷新");
                link.Locked = !link.Locked;
            });
            Open(page);
        }), "锁定可阻止自动解除与轮换。运行中解锁将立即核对分数。");
        toggleLock.Visibility = Visibility.Collapsed;
        tools.Children.Add(toggleLock);
        table.SelectionChanged += (_, _) =>
        {
            var x = table.SelectedItem as KarmaRow;
            toggleLock.Visibility = x?.CanLock == true ? Visibility.Visible : Visibility.Collapsed;
            if (x != null && published != null) details.Text = KarmaQuery.Details(published, x);
        };
        searchBox.TextChanged += (_, _) => Filter();
        month.SelectionChanged += (_, _) => Filter();
        original.Click += (_, _) => Filter();
        _clearKarmaRows = () =>
        {
            published = null;
            rows = [];
            searchBox.Clear();
            month.ItemsSource = null;
            Filter();
        };
        _reloadKarmaRows = () => Open(page);
        box.Children.Add(tools);
        box.Children.Add(ConfigureGrid(table, 320));
        box.Children.Add(details);
        Open(page);
        return box;
    }
}
