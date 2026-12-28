using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using LiKanhaiTools.Native.Bili;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using ComboBox = System.Windows.Controls.ComboBox;
using ListBox = System.Windows.Controls.ListBox;
using TextBox = System.Windows.Controls.TextBox;
using ContextMenu = System.Windows.Controls.ContextMenu;
using MenuItem = System.Windows.Controls.MenuItem;
using MessageBox = System.Windows.MessageBox;

namespace LiKanhaiTools.Native;

internal sealed partial class NativeBiliPreview
{
    internal RosterSource? PointRosterSource { get; init; }

    private readonly IPointStore _points;
    private readonly PointService _pointService;
    private readonly CommandQueue _pointQueue = new();
    private readonly Task _pointReady;
    private readonly Dictionary<string, string?> _observed = [];
    private readonly Dictionary<string, (Viewer Viewer, bool IdentityOnly)> _pendingPointNames = [];
    private readonly Dictionary<string, DateTimeOffset> _pointMembershipChangedAt = [];
    private readonly ObservableCollection<string> _unidentifiedPoints = [];
    private readonly TextBlock _pointRosterStatus = new() { TextWrapping = TextWrapping.Wrap, FontSize = 13 };
    private readonly TextBlock _pointBattleStatus = new() { TextWrapping = TextWrapping.Wrap, FontSize = 13, Visibility = Visibility.Collapsed };
    private bool _pointAccountsDirty, _pointRefreshQueued;
    private long _nextPointRefresh;
    private readonly CheckBox _pointEnabled = new() { Content = "启用积分" };
    private readonly Dictionary<string, ComboBox> _pointFields = [];
    private readonly Expander _pointAdvanced = new()
    {
        Header = "高级选项", IsExpanded = false, HorizontalContentAlignment = System.Windows.HorizontalAlignment.Stretch,
        FontSize = 14, Padding = new Thickness(6, 4, 6, 4)
    };
    private readonly CheckBox _giftEnabled = new() { Content = "启用礼物积分" };
    private readonly TextBlock _giftProgress = new() { TextWrapping = TextWrapping.Wrap, FontSize = 13 };
    private readonly ComboBox _giftMode = new() { Width = 112, ItemsSource = new[] { "按价值", "按件" } };
    private readonly ComboBox _linkPartner = new() { Width = 252, DisplayMemberPath = "Viewer.Label" };
    private readonly TextBox _linkShare = new() { Width = 86, Text = "0", MaxLength = 19 };
    private readonly ComboBox _pointOfficer = new() { Width = 210, IsEditable = true, DisplayMemberPath = "Label" };
    private long? _pointOfficerSourceVersion;
    private readonly DataGrid _accounts = new() { Height = 180, RowHeight = 30, FontSize = 14, GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
        IsReadOnly = true, AutoGenerateColumns = false,
        CanUserAddRows = false, SelectionMode = DataGridSelectionMode.Single, HeadersVisibility = DataGridHeadersVisibility.Column };
    private readonly ListBox _pointHistory = new() { Height = 138, FontSize = 13 };
    private readonly TextBlock _pointNote = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 2, 0, 2), FontSize = 12 };
    private readonly DockPanel _pointEditor = new() { IsEnabled = false, Margin = new Thickness(1, 4, 5, 6) };
    private PointRules _pointRules = new();
    private bool _pointBlocked, _polling;
    private bool _refreshingAccounts;
    private Action<bool>? _updatePointSelection;
    private DateTimeOffset _nextPoll;
    private int _historyRequest;

    private void AddPointTab(System.Windows.Controls.TabControl tabs)
    {
        var tab = new TabItem { Header = "水友积分", Content = _pointEditor };
        tabs.Items.Add(tab);
        tabs.SelectionChanged += (_, e) => { if (e.OriginalSource == tabs && tab.IsSelected && _pointEditor.IsEnabled) _ = RunPointsAsync(RefreshAccountsAsync); };
        ThemeBrush.Bind(_pointAdvanced, Expander.ForegroundProperty, "KanhaiTextBrush");
        ThemeBrush.Bind(_giftProgress, TextBlock.ForegroundProperty, "KanhaiTextSecondaryBrush");
        ThemeBrush.Bind(_pointNote, TextBlock.ForegroundProperty, "KanhaiAccentBrush");
        StyleBiliDataGrid(_accounts);
        ThemeBrush.Bind(_pointHistory, BackgroundProperty, "KanhaiCardBrush");
        ThemeBrush.Bind(_pointHistory, ForegroundProperty, "KanhaiTextBrush");
        ThemeBrush.Bind(_pointHistory, BorderBrushProperty, "KanhaiBorderBrush");
        var body = new StackPanel { VerticalAlignment = System.Windows.VerticalAlignment.Top };
        var scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        StackPanel Section(string backgroundKey, bool fixedHeader = false)
        {
            var section = new StackPanel();
            var frame = new Border
            {
                CornerRadius = new CornerRadius(11),
                BorderThickness = new Thickness(1), Padding = new Thickness(14, 10, 12, 10),
                Margin = new Thickness(0, fixedHeader ? 8 : 0, 0, 10), Child = section
            };
            ThemeBrush.Bind(frame, Border.BackgroundProperty, backgroundKey);
            ThemeBrush.Bind(frame, Border.BorderBrushProperty, "KanhaiBorderBrush");
            if (fixedHeader)
            {
                DockPanel.SetDock(frame, Dock.Top);
                _pointEditor.Children.Add(frame);
            }
            else body.Children.Add(frame);
            return section;
        }
        static WrapPanel Row(StackPanel section)
        {
            var row = new WrapPanel();
            section.Children.Add(row);
            return row;
        }
        static void Add(WrapPanel row, FrameworkElement control)
        {
            control.VerticalAlignment = VerticalAlignment.Center;
            control.Margin = new Thickness(0, 2, 7, 2);
            row.Children.Add(control);
        }
        static TextBlock Label(string text, bool title = false)
        {
            var block = new TextBlock
            {
                Text = text, FontSize = 13, FontWeight = title ? FontWeights.SemiBold : FontWeights.Normal,
                TextWrapping = TextWrapping.Wrap,
                MinWidth = title ? 66 : 0
            };
            ThemeBrush.Bind(block, TextBlock.ForegroundProperty, title ? "KanhaiTextBrush" : "KanhaiTextSecondaryBrush");
            return block;
        }
        WrapPanel? activeForm = null;
        string? activeKey = null;
        int formVersion = 0;
        async Task RunEditorActionAsync(Func<Task> action)
        {
            _pointEditor.IsEnabled = false;
            try { await RunPointsAsync(action); }
            finally { _pointEditor.IsEnabled = !_disposed; }
        }
        Button ActionButton(WrapPanel row, string label, Func<Task> action, CompactRole role)
        {
            var button = new Button { Content = label };
            CompactButton(button, role);
            button.Click += async (_, _) =>
            {
                bool editsAccount = ReferenceEquals(row, activeForm);
                if (!button.IsVisible || !button.IsEnabled) return;
                int version = formVersion;
                await RunEditorActionAsync(() =>
                {
                    if (editsAccount && (version != formVersion || !ReferenceEquals(activeForm, row) ||
                        activeKey == null || activeKey != SelectedAccount().Viewer.Key))
                        throw new InvalidOperationException("水友已切换，请重新选择操作。");
                    return action();
                });
            };
            Add(row, button);
            return button;
        }
        void Field(WrapPanel row, string label, string name, string? suffix = null)
        {
            var group = new WrapPanel();
            bool positive = name is "Soldiers" or "DouyinCoins" or "BiliCoins";
            Add(group, Label(label));
            var box = new ComboBox { Width = 80, MinWidth = 0, IsEditable = true, IsTextSearchEnabled = false,
                ItemsSource = new[] { "0", "1", "5", "10", "20", "50", "100", "500", "1000" }.Skip(positive ? 1 : 0).ToArray() };
            CompactInput(box);
            AutomationProperties.SetAutomationId(box, "Point" + name);
            AutomationProperties.SetName(box, name switch
            {
                "DouyinCoins" => "抖币数量", "BiliCoins" => "电池数量",
                "DouyinAward" => "抖音礼物加分", "BiliAward" => "B站礼物加分",
                "Soldiers" => "每杀敌（兵）", "Award" => "杀敌奖励积分", _ => label
            });
            _pointFields[name] = box;
            Add(group, box);
            if (suffix != null) Add(group, Label(suffix));
            row.Children.Add(group);
        }

        var rules = Section("KanhaiCardElevatedBrush", fixedHeader: true);
        _pointEditor.Children.Add(scroll);
        var header = Row(rules);
        Add(header, _pointEnabled);
        ActionButton(header, "保存规则", SavePointsAsync, CompactRole.Primary);
        Add(header, Label("查询免费 · 分值可自填，填 0 免扣或停发"));
        Add(header, _pointNote);

        var price = Row(rules);
        Add(price, Label("资源扣分", true));
        Field(price, "加兵", "Troops");
        Field(price, "加钱", "Gold");
        Field(price, "加粮", "Food");
        Add(price, Label("杀敌奖励", true));
        Field(price, "每", "Soldiers", "兵");
        Field(price, "加", "Award", "分");
        Field(price, "每阵斩 1 将加", "Slay", "分");
        _pointFields["Slay"].ToolTip = "请在战绩监控开启抓捕探针（含单挑），确认运行后在弹幕设置选择同一战绩库和局名。阵斩等待 15 秒以上复核。";

        var advanced = new StackPanel();
        _pointAdvanced.Content = advanced;
        AutomationProperties.SetAutomationId(_pointAdvanced, "PointAdvanced");
        AutomationProperties.SetAutomationId(_giftEnabled, "PointGiftEnabled");
        AutomationProperties.SetAutomationId(_giftProgress, "PointGiftProgress");
        AutomationProperties.SetName(_giftProgress, "所选账号礼物余值");
        var giftHeader = Row(advanced);
        Add(giftHeader, _giftEnabled);
        Add(giftHeader, Label("关闭后停止礼物加分，保留原兑换规则和余值。修改后请点顶部「保存规则」。"));
        var rewards = Row(advanced);
        rewards.SetBinding(IsEnabledProperty, new System.Windows.Data.Binding(nameof(CheckBox.IsChecked)) { Source = _giftEnabled });
        Add(rewards, Label("礼物兑换", true));
        CompactInput(_giftMode);
        AutomationProperties.SetAutomationId(_giftMode, "PointGiftMode");
        AutomationProperties.SetName(_giftMode, "礼物计分方式");
        Add(rewards, _giftMode);
        var value = new WrapPanel();
        var piece = new WrapPanel();
        rewards.Children.Add(value);
        rewards.Children.Add(piece);
        var douyin = new WrapPanel();
        var bili = new WrapPanel();
        value.Children.Add(douyin);
        value.Children.Add(bili);
        Field(douyin, "抖音每", "DouyinCoins", "抖币");
        Field(douyin, "加", "DouyinAward", "分");
        Field(bili, "B站每", "BiliCoins", "电池");
        Field(bili, "加", "BiliAward", "分");
        Field(piece, "每件礼物加分", "Gift");
        _giftMode.SelectionChanged += (_, _) =>
        {
            value.Visibility = _giftMode.SelectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
            piece.Visibility = _giftMode.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
        };
        _giftMode.SelectedIndex = 0;

        var list = Section("KanhaiCardBrush");
        var members = Row(list);
        var listTitle = new TextBlock { Text = "水友积分名单", FontSize = 16, FontWeight = FontWeights.SemiBold };
        ThemeBrush.Bind(listTitle, TextBlock.ForegroundProperty, "KanhaiTextBrush");
        Add(members, listTitle);
        ActionButton(members, "刷新名单", RefreshAccountsAsync, CompactRole.Secondary);
        var hint = Label("右键水友可管理积分、武将和关联账号");
        AutomationProperties.SetAutomationId(hint, "PointMenuHint");
        ThemeBrush.Bind(hint, TextBlock.ForegroundProperty, "KanhaiTextMutedBrush");
        hint.ToolTip = "选中名单中的水友后，也可以按 Shift+F10。主副账号共用积分和杀敌进度，发送「我的积分」可查余额。";
        Add(members, hint);
        var clearAll = ActionButton(members, "清除全部积分", () => ClearPointsAsync(), CompactRole.Danger);
        AutomationProperties.SetAutomationId(clearAll, "PointClearAll");
        var blacklist = new Button { Content = "黑名单" };
        CompactButton(blacklist, CompactRole.Secondary);
        AutomationProperties.SetAutomationId(blacklist, "PointBlacklist");
        blacklist.Click += async (_, _) => await ShowPointBlacklistAsync();
        Add(members, blacklist);
        ThemeBrush.Bind(_pointRosterStatus, TextBlock.ForegroundProperty, "KanhaiTextSecondaryBrush");
        AutomationProperties.SetAutomationId(_pointRosterStatus, "PointRosterStatus");
        list.Children.Add(_pointRosterStatus);
        ThemeBrush.Bind(_pointBattleStatus, TextBlock.ForegroundProperty, "KanhaiTextSecondaryBrush");
        AutomationProperties.SetAutomationId(_pointBattleStatus, "PointBattleStatus");
        list.Children.Add(_pointBattleStatus);
        foreach (var (label, field, width) in new[] { ("平台 · 水友（账号）", "Label", 300),
            ("可用积分", "Balance", 130), ("绑定武将 · 杀敌进度", "Officer", 340) })
        {
            var column = new DataGridTextColumn { Header = label, Binding = new System.Windows.Data.Binding(field),
                MinWidth = width * 0.86, Width = new DataGridLength(width, DataGridLengthUnitType.Star) };
            if (field == "Balance")
            {
                column.FontSize = 16;
                column.FontWeight = FontWeights.Bold;
            }
            _accounts.Columns.Add(column);
        }
        list.Children.Add(_accounts);
        var unidentifiedMessages = new ListBox { ItemsSource = _unidentifiedPoints, MaxHeight = 132 };
        var unidentified = new Expander { Header = "待识别（最近 50 条发言）", Content = unidentifiedMessages };
        AutomationProperties.SetAutomationId(unidentified, "PointUnidentified");
        AutomationProperties.SetAutomationId(unidentifiedMessages, "PointUnidentifiedMessages");
        list.Children.Add(unidentified);

        var actions = new DockPanel { Margin = new Thickness(0, 5, 0, 2), Visibility = Visibility.Collapsed };
        list.Children.Add(actions);
        var close = new Button { Content = "收起" };
        CompactButton(close, CompactRole.Ghost);
        AutomationProperties.SetAutomationId(close, "PointActionClose");
        DockPanel.SetDock(close, Dock.Right);
        actions.Children.Add(close);
        var caption = Label("", true);
        caption.VerticalAlignment = System.Windows.VerticalAlignment.Center;
        actions.Children.Add(caption);
        var target = new TextBlock
        {
            FontSize = 13, Margin = new Thickness(8, 0, 8, 0),
            VerticalAlignment = System.Windows.VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
        };
        ThemeBrush.Bind(target, TextBlock.ForegroundProperty, "KanhaiTextSecondaryBrush");
        AutomationProperties.SetAutomationId(target, "PointActionTarget");
        AutomationProperties.SetName(target, "当前操作水友");
        actions.Children.Add(target);
        void CloseForm()
        {
            ++formVersion;
            if (activeForm != null) activeForm.Visibility = Visibility.Collapsed;
            activeForm = null;
            activeKey = null;
            actions.Visibility = Visibility.Collapsed;
        }
        close.Click += (_, _) => CloseForm();

        var menu = new ContextMenu();
        _accounts.ContextMenu = menu;
        var options = new List<(string Title, string Id, string Help, WrapPanel Form)>();
        WrapPanel ActionForm(string title, string actionId, string formId, string help)
        {
            var form = Row(list);
            form.Visibility = Visibility.Collapsed;
            AutomationProperties.SetAutomationId(form, formId);
            options.Add((title, actionId, help, form));
            return form;
        }
        PointAccount? RowAccount(object source)
        {
            if (source is not DependencyObject origin ||
                ItemsControl.ContainerFromElement(_accounts, origin) is not DataGridRow row ||
                row.Item is not PointAccount account || !ReferenceEquals(row, _accounts.ItemContainerGenerator.ContainerFromItem(account)))
                return null;
            return account;
        }
        int menuVersion = 0;
        string? pressedKey = null;
        void InvalidateMenu()
        {
            ++menuVersion;
            pressedKey = null;
            menu.IsOpen = false;
        }
        menu.Closed += (_, _) => ++menuVersion;
        _accounts.Unloaded += (_, _) => InvalidateMenu();
        _accounts.PreviewMouseRightButtonDown += (_, e) =>
        {
            InvalidateMenu();
            if (RowAccount(e.OriginalSource) is not PointAccount account) return;
            _accounts.SelectedItem = account;
            pressedKey = account.Viewer.Key;
        };
        _accounts.ContextMenuOpening += (_, e) =>
        {
            bool keyboard = e.CursorLeft == -1 && e.CursorTop == -1;
            if (_disposed || !_accounts.IsEnabled || _accounts.SelectedItem is not PointAccount account ||
                !keyboard && (pressedKey != account.Viewer.Key || RowAccount(e.OriginalSource)?.Viewer.Key != pressedKey))
            {
                InvalidateMenu();
                e.Handled = true;
                return;
            }

            // Recreate entries for this opening so a delayed click cannot target a new menu.
            pressedKey = null;
            int version = ++menuVersion;
            menu.Items.Clear();
            void AddAccountMenuItem(string title, string id, string help, Func<PointAccount, Task> invoke)
            {
                var item = new MenuItem { Header = title, ToolTip = help, StaysOpenOnClick = true };
                AutomationProperties.SetAutomationId(item, id);
                menu.Items.Add(item);
                item.Click += async (_, _) =>
                {
                    if (_disposed || !menu.IsOpen || version != menuVersion || !_accounts.IsVisible || !_accounts.IsEnabled ||
                        _accounts.SelectedItem is not PointAccount current || current.Viewer.Key != account.Viewer.Key) return;
                    InvalidateMenu();
                    CloseForm();
                    await invoke(current);
                };
            }
            foreach (var option in options)
            {
                AddAccountMenuItem(option.Title, option.Id, option.Help, current =>
                {
                    activeKey = current.Viewer.Key;
                    activeForm = option.Form;
                    caption.Text = option.Title;
                    actions.Visibility = activeForm.Visibility = Visibility.Visible;
                    Dispatcher.InvokeAsync(() =>
                    {
                        if (!_disposed && option.Form.IsVisible) option.Form.BringIntoView();
                    }, System.Windows.Threading.DispatcherPriority.Loaded);
                    return Task.CompletedTask;
                });
            }
            AddAccountMenuItem("清除该水友积分", "PointClearAction", "清零该水友的可用积分，关联账号的共用余额也会清零。",
                current => RunEditorActionAsync(() => ClearPointsAsync(current)));
            AddAccountMenuItem("删除用户", "PointDeleteAction", "删除名单中的这个平台账号，保留其历史流水。",
                current => DeletePointUserAsync(current, RunEditorActionAsync));
            AddAccountMenuItem("加入黑名单", "PointBlockAction", "删除此平台账号，并停止该账号的积分登记。",
                current => DeletePointUserAsync(current, RunEditorActionAsync, block: true));
        };

        var adjust = ActionForm("调整积分", "PointAdjustAction", "PointAdjustForm", "输入正整数和可选备注。确认后加分或减分，余额不能为负。");
        var binding = ActionForm("绑定武将", "PointBindAction", "PointBindForm", "读取自建武将档可提前长期绑定。读取本局武将可绑定战绩局内的武将。");
        var links = ActionForm("跨平台关联", "PointLinkAction", "PointLinkForm", "选择另一平台的账号。关联后共用积分和武将，解除时可分配副账号的积分。");

        CompactInput(_linkPartner);
        CompactInput(_linkShare);
        AutomationProperties.SetAutomationId(_linkPartner, "PointLinkPartner");
        AutomationProperties.SetAutomationId(_linkShare, "PointLinkShare");
        AutomationProperties.SetName(_linkPartner, "另一平台账号");
        AutomationProperties.SetName(_linkShare, "解除关联时副账号分得积分");
        Add(links, _linkPartner);
        ActionButton(links, "关联账号", () => ChangeLinkAsync(false), CompactRole.Primary);
        Add(links, Label("解除时副账号分得"));
        Add(links, _linkShare);
        ActionButton(links, "解除关联", () => ChangeLinkAsync(true), CompactRole.Danger);
        UpdateLinkChoices();
        var amount = new TextBox { Width = 92, Text = "10" };
        var note = new TextBox { Width = 204, MaxLength = 100 };
        CompactInput(amount);
        CompactInput(note);
        Add(adjust, Label("分值"));
        Add(adjust, amount);
        Add(adjust, Label("备注"));
        Add(adjust, note);
        ActionButton(adjust, "加分", () => AdjustAsync(1), CompactRole.Primary);
        ActionButton(adjust, "减分", () => AdjustAsync(-1), CompactRole.Danger);
        async Task AdjustAsync(int sign)
        {
            var account = SelectedAccount();
            var viewer = account.Viewer;
            int value = PointRules.Number(amount.Text) * sign;
            if (value == 0) throw new InvalidOperationException("调整分值必须大于 0。");
            string comment = note.Text;
            if (MessageBox.Show(Window.GetWindow(this), $"确认给 {account.Scope} 调整 {value:+0;-0} 分？",
                "手动调整积分", MessageBoxButton.OKCancel) != MessageBoxResult.OK || _disposed) return;
            long left = await Task.Run(() => _points.Adjust(viewer, value, comment, account));
            _pointNote.Text = $"已调整 {value:+0;-0} 分，可用 {left} 分。";
            await RefreshAccountsAsync();
        }

        CompactInput(_pointOfficer);
        ActionButton(binding, "读取武将", () => ReadPointOfficersAsync(custom: true), CompactRole.Secondary)
            .ToolTip = "读取已配置游戏账号的 editdataexSC.s14。";
        ActionButton(binding, "选择自建档", () => ReadPointOfficersAsync(custom: true, pick: true), CompactRole.Secondary);
        ActionButton(binding, "读取本局武将", () => ReadPointOfficersAsync(custom: false), CompactRole.Secondary);
        async Task ReadPointOfficersAsync(bool custom, bool pick = false)
        {
            int request = formVersion;
            string? selectedFile = null;
            if (pick)
            {
                var dialog = new Microsoft.Win32.OpenFileDialog
                {
                    Title = "选择自建武将文件",
                    Filter = "自建武将档 (editdataexSC.s14)|editdataexSC.s14",
                    CheckFileExists = true
                };
                if (dialog.ShowDialog(Window.GetWindow(this)) != true || _disposed || request != formVersion) return;
                selectedFile = dialog.FileName;
            }
            var settings = _settings;
            var source = custom && !pick ? PointRosterSource : null;
            long? sourceVersion = source?.Version;
            var snapshot = source?.Snapshot();
            _pointOfficer.ItemsSource = null;
            _pointOfficer.Text = "";
            _pointOfficerSourceVersion = null;
            var officers = await Task.Run(() => custom
                ? _points.CustomOfficers(selectedFile ?? FindCustomPointOfficerPath(snapshot))
                : _points.Officers(settings.DatabasePath, settings.Campaign));
            if (_disposed || request != formVersion || (custom ? sourceVersion != source?.Version : settings != _settings)) return;
            _pointOfficer.ItemsSource = officers;
            _pointOfficerSourceVersion = sourceVersion;
            _pointNote.Text = custom
                ? officers.Count == 0 ? "自建武将档中没有可绑定的武将。" : $"已读取 {officers.Count} 名自建武将，请选择后点「长期绑定」。"
                : officers.Count == 0 ? "战绩局中还没有武将记录。" : $"已读取本局 {officers.Count} 名武将。";
        }
        Add(binding, _pointOfficer);
        ActionButton(binding, "绑定", () => BindAsync(true), CompactRole.Primary);
        ActionButton(binding, "长期绑定", () => BindAsync(true, permanent: true), CompactRole.Secondary)
            .ToolTip = "自建武将按编号和姓名核对战绩，确认后才累计奖励。刷新名单可查看上次核对状态。";
        ActionButton(binding, "解绑", () => BindAsync(false), CompactRole.Danger);
        _pointOfficer.ToolTip = "自建档武将可提前长期绑定。按局绑定请从「读取本局武将」选择。";
        _updatePointSelection = keepDraft =>
        {
            var account = _accounts.SelectedItem as PointAccount;
            InvalidateMenu();
            if (activeKey != account?.Viewer.Key) CloseForm();
            target.Text = account?.Label ?? "";
            target.ToolTip = account?.Scope;
            if (!keepDraft)
            {
                ++formVersion;
                amount.Text = "10";
                note.Clear();
                _pointOfficer.SelectedIndex = -1;
                _pointOfficer.Text = "";
            }
            UpdateLinkChoices(keepDraft);
            _ = ShowHistoryAsync();
        };
        _accounts.SelectionChanged += (_, _) =>
        {
            if (!_refreshingAccounts) _updatePointSelection(false);
        };
        Section("KanhaiCardElevatedBrush").Children.Add(_pointAdvanced);
        _giftProgress.Margin = new Thickness(0, 5, 0, 5);
        advanced.Children.Add(_giftProgress);
        Add(Row(advanced), Label("积分流水   ·   所选水友最近 100 笔，预留优先", true));
        advanced.Children.Add(_pointHistory);
        _pointAdvanced.Expanded += (_, _) =>
        {
            _ = ShowHistoryAsync();
            Dispatcher.InvokeAsync(() =>
            {
                if (!_disposed && _pointAdvanced.IsExpanded) scroll.ScrollToEnd();
            }, System.Windows.Threading.DispatcherPriority.Loaded);
        };
        _pointAdvanced.Collapsed += (_, _) =>
        {
            ++_historyRequest;
            _pointHistory.ItemsSource = null;
            scroll.ScrollToTop();
        };

        // Use measured content so unused viewport space belongs to the account grid.
        // The grid retains its own vertical scrollbar and the advanced panel can
        // scroll independently of the always-visible rule save button.
        void FitAccounts()
        {
            if (!body.IsVisible || scroll.ViewportHeight <= 0 || _accounts.DesiredSize.Height <= 0) return;
            double controlsHeight = body.DesiredSize.Height - _accounts.DesiredSize.Height;
            double height = Math.Max(180, Math.Floor(scroll.ViewportHeight - controlsHeight - 1));
            if (Math.Abs(_accounts.Height - height) >= 1) _accounts.Height = height;
        }
        body.Loaded += (_, _) => FitAccounts();
        body.SizeChanged += (_, _) => FitAccounts();
        scroll.ScrollChanged += (_, e) =>
        {
            if (e.OriginalSource == scroll && e.ViewportHeightChange != 0) FitAccounts();
        };
    }

    private void UpdateLinkChoices(bool keepDraft = false)
    {
        var account = _accounts.SelectedItem as PointAccount;
        var partnerKey = keepDraft ? (_linkPartner.SelectedItem as PointAccount)?.Viewer.Key : null;
        var choices = account == null ? Array.Empty<PointAccount>() : _accounts.Items.OfType<PointAccount>()
            .Where(other => account.Partner == null
                ? other.Viewer.Platform != account.Viewer.Platform && other.Partner == null
                : other.Viewer.Key == account.PartnerKey)
            .OrderBy(other => other.Viewer.Name, StringComparer.Ordinal)
            .ThenBy(other => other.Viewer.UserId, StringComparer.Ordinal).ToArray();
        _linkPartner.ItemsSource = choices;
        _linkPartner.SelectedItem = account?.Partner == null
            ? choices.FirstOrDefault(other => other.Viewer.Key == partnerKey) : choices.SingleOrDefault();
        _linkPartner.IsEnabled = account != null && account.Partner == null;
        _linkPartner.ToolTip = account?.Partner?.Label ?? "选择另一平台已登记、未关联的账号";
        if (!keepDraft) _linkShare.Text = "0";
        _linkShare.IsEnabled = account?.Partner != null;
    }

    private async Task ChangeLinkAsync(bool unlink)
    {
        var viewer = SelectedAccount().Viewer;
        var other = (_linkPartner.SelectedItem as PointAccount)?.Viewer
            ?? throw new InvalidOperationException(unlink ? "当前水友没有关联账号。" : "请先选择另一平台的账号。");
        long share = unlink ? PointRules.SplitAmount(_linkShare.Text) : 0;
        var plan = await Task.Run(() => unlink ? _points.PreviewUnlink(viewer, share) : _points.PreviewLink(viewer, other));
        if (unlink && other != plan.Main.Viewer && other != plan.Secondary.Viewer)
            throw new InvalidOperationException("关联已变化，请刷新名单。");
        if (_disposed || MessageBox.Show(Window.GetWindow(this), plan.Confirmation, unlink ? "解除关联" : "关联账号",
            MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK || _disposed) return;
        await Task.Run(() =>
        {
            if (unlink) _points.Unlink(plan);
            else _points.Link(plan);
        });
        _pointNote.Text = unlink ? $"已解除关联，副账号分得 {share} 分。" : $"已关联，双方共用 {plan.Total} 分。";
        await RefreshAccountsAsync();
    }

    private async Task ClearPointsAsync(PointAccount? account = null)
    {
        string title = account == null ? "清除全部积分" : "清除该水友积分";
        string message = account == null
            ? "将 B 站和抖音所有水友的可用积分、各战绩局的杀敌余数和礼物余值全部清零。关联账号的共用余额只清一次。\n\n保留账号关联、武将绑定和历史流水。"
            : $"将 {account.Scope} 的可用积分 {account.Balance} 分清零。\n\n保留流水、绑定和未兑换的累计进度。";
        if (MessageBox.Show(Window.GetWindow(this), message + "确定清零？",
            title, MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK || _disposed)
            return;

        if (account == null)
        {
            await Task.Run(_points.ClearAllBalances);
            _pointNote.Text = "所有可用积分、杀敌余数和礼物余值已清零。";
        }
        else
        {
            await Task.Run(() => _points.ClearBalance(account.Viewer, account));
            _pointNote.Text = $"已将 {account.Scope} 的可用积分清零。";
        }
        await RefreshAccountsAsync();
    }

    private async Task DeletePointUserAsync(PointAccount account, Func<Func<Task>, Task> run, bool block = false)
    {
        string key = account.Viewer.Key;
        if (PointPurchasePending(account))
        {
            _pointNote.Text = "此用户有积分消费或退款待结算，请结算后再删除。";
            return;
        }

        string assets = account.Partner is { } partner
            ? $"关联将解除。共用积分、武将绑定和战绩结算进度归 {partner.Label}。"
            : "此用户的积分余额、武将绑定和战绩结算进度将清除。";
        string action = block ? "加入黑名单" : "删除用户";
        string prompt = block ? $"将 {account.Viewer.Label} 加入积分黑名单？" : $"从名单删除 {account.Viewer.Label}？";
        string after = block ? "移出黑名单后，下一条有效弹幕将从 0 分重新登记。"
            : "下一条有效弹幕将从 0 分重新登记。";
        string message = $"{prompt}\n\n{assets}\n此用户的礼物余值会清除，历史流水保留。{after}";
        if (MessageBox.Show(Window.GetWindow(this), message, action, MessageBoxButton.YesNo,
            MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes || _disposed) return;

        await run(async () =>
        {
            if (PointPurchasePending(account))
                throw new InvalidOperationException("此用户有积分消费或退款待结算，请结算后再删除。");
            var removedAt = await Task.Run(() =>
            {
                if (block) _points.BlockUser(account.Viewer, account);
                else _points.DeleteUser(account.Viewer, account);
                return DateTimeOffset.Now;
            });
            _pointMembershipChangedAt[key] = removedAt;
            _observed.Remove(key);
            _pointNote.Text = block ? $"已将 {account.Viewer.Label} 加入积分黑名单。" : $"已删除 {account.Viewer.Label}。";
            await RefreshAccountsAsync();
        });
    }

    private bool PointPurchasePending(PointAccount account)
    {
        bool SameWallet(string key) => key == account.Viewer.Key || key == account.PartnerKey;
        return _quizPurchaseViewerKey is { } key && SameWallet(key) ||
            _quizRound is { Scoring: true } active && active.Winners.Any(winner => SameWallet(winner.Viewer.Key)) ||
            _quizPending is { } pending && pending.Credits.Any(credit => SameWallet(credit.Viewer.Key));
    }

    private bool IsStalePointUserMessage(Viewer viewer, DateTimeOffset observedAt) => viewer.Identified &&
        _pointMembershipChangedAt.TryGetValue(viewer.Key, out var changedAt) && observedAt < changedAt;

    private async Task ShowPointBlacklistAsync()
    {
        var list = new ListBox { DisplayMemberPath = nameof(Viewer.Label), Margin = new Thickness(0, 0, 0, 8) };
        AutomationProperties.SetAutomationId(list, "PointBlockedUsers");
        await RunPointsAsync(async () => list.ItemsSource = await Task.Run(_points.BlockedUsers));
        if (_disposed || list.ItemsSource is null) return;

        var dialog = new Window
        {
            Title = "积分黑名单", Owner = Window.GetWindow(this), Width = 460, Height = 330,
            MinWidth = 350, MinHeight = 240, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        ThemeBrush.ThemeWindow(dialog);
        var body = new DockPanel { Margin = new Thickness(12) };
        var controls = new WrapPanel { HorizontalAlignment = System.Windows.HorizontalAlignment.Right };
        DockPanel.SetDock(controls, Dock.Bottom);
        body.Children.Add(controls);
        body.Children.Add(list);
        dialog.Content = body;

        var remove = new Button { Content = "移出黑名单", IsEnabled = false, Margin = new Thickness(0, 0, 8, 0) };
        var close = new Button { Content = "关闭", IsCancel = true };
        CompactButton(remove, CompactRole.Secondary);
        CompactButton(close, CompactRole.Secondary);
        AutomationProperties.SetAutomationId(remove, "PointUnblockAction");
        AutomationProperties.SetAutomationId(close, "PointBlacklistClose");
        controls.Children.Add(remove);
        controls.Children.Add(close);
        list.SelectionChanged += (_, _) => remove.IsEnabled = list.SelectedItem is Viewer;
        close.Click += (_, _) => dialog.Close();
        remove.Click += async (_, _) =>
        {
            if (list.SelectedItem is not Viewer viewer ||
                MessageBox.Show(dialog, $"允许 {viewer.Label} 下次有效发言时从 0 分重新登记？",
                    "移出黑名单", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;

            remove.IsEnabled = false;
            await RunPointsAsync(async () =>
            {
                var changedAt = await Task.Run(() =>
                {
                    _points.UnblockUser(viewer);
                    return DateTimeOffset.Now;
                });
                _pointMembershipChangedAt[viewer.Key] = changedAt;
                _observed.Remove(viewer.Key);
                var blocked = await Task.Run(_points.BlockedUsers);
                if (dialog.IsVisible) list.ItemsSource = blocked;
                _pointNote.Text = $"已将 {viewer.Label} 移出积分黑名单。";
                await RefreshAccountsAsync();
            });
            remove.IsEnabled = list.SelectedItem is Viewer;
        };
        dialog.ShowDialog();
    }

    private PointAccount SelectedAccount() => _accounts.SelectedItem as PointAccount
        ?? throw new InvalidOperationException("请先在名单中选择水友。");

    private static string FindCustomPointOfficerPath(RosterSource? source)
    {
        const string message = "未找到唯一的自建武将档。请点「选择自建档」选择账号 Saves 中的 editdataexSC.s14。";
        if (source == null) throw new FileNotFoundException(message);
        string path;
        try { path = DesktopServices.PointCustomOfficerPath(source); }
        catch (FileNotFoundException error)
        {
            throw new FileNotFoundException(message, error);
        }
        return File.Exists(path) ? path : throw new FileNotFoundException(message);
    }

    private async Task BindAsync(bool bind, bool permanent = false)
    {
        var account = SelectedAccount();
        var viewer = account.Viewer;
        var officer = bind ? _pointOfficer.SelectedItem as PointOfficer : null;
        if (bind && (officer == null || _pointOfficer.Text != officer.Label))
            throw new InvalidOperationException("请先读取并选择武将。");
        var settings = _settings;
        if (!bind && MessageBox.Show(Window.GetWindow(this), $"确认解绑 {account.Scope}？将取消长期绑定、清除该水友各局的杀敌余数并暂停自动匹配，积分余额不变。",
            "解绑武将", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        if (_disposed || settings != _settings) return;
        if (officer?.CustomFile != null)
        {
            if (!permanent) throw new InvalidOperationException("已选自建档武将，请点「长期绑定」。");
            if (_pointOfficerSourceVersion is long version && PointRosterSource?.Version != version)
                throw new InvalidOperationException("游戏或账号配置已变化，请重新读取武将。");
            await Task.Run(() => _points.BindCustomPermanent(viewer, officer, account));
            _pointNote.Text = $"已长期绑定 {officer.Name} #{officer.Id}，等待战绩确认。";
        }
        else if (permanent && officer != null)
        {
            await Task.Run(() => _points.BindPermanent(viewer, settings.DatabasePath, settings.Campaign, officer, account));
            _pointNote.Text = $"已长期绑定 {officer.Name} #{officer.Id}。";
        }
        else
        {
            await Task.Run(() => _points.Bind(viewer, settings.DatabasePath, settings.Campaign, officer?.Id ?? 0, officer?.Source, account));
            _pointNote.Text = bind ? "本局绑定成功。" : "已解绑，请手动重新绑定。";
        }
        await RefreshAccountsAsync();
    }

    private Task RefreshAccountsAsync() => RefreshAccountsAsync(automatic: false);

    private async Task RefreshAccountsAsync(bool automatic)
    {
        var accounts = await Task.Run(_points.Accounts);
        if (_disposed || automatic && !CanAutoRefreshAccounts()) return;
        _pointAccountsDirty = false;
        var previous = _accounts.SelectedItem as PointAccount;
        var selected = previous == null ? null : accounts.FirstOrDefault(a => a.Viewer.Key == previous.Viewer.Key);
        // WPF may briefly clear selection or keep an equal row without firing SelectionChanged.
        _refreshingAccounts = true;
        try
        {
            _accounts.ItemsSource = accounts;
            _accounts.SelectedItem = selected;
        }
        finally { _refreshingAccounts = false; }
        _updatePointSelection?.Invoke(previous != null && selected != null &&
            previous.PartnerKey == selected.PartnerKey && previous.IsSecondary == selected.IsSecondary &&
            _accounts.SelectedItem is PointAccount current && current.Viewer.Key == previous.Viewer.Key);
    }

    private async Task ShowHistoryAsync()
    {
        int request = ++_historyRequest;
        _pointHistory.ItemsSource = null;
        _giftProgress.Text = "在名单中选择水友，查看该账号的礼物余值和积分流水。";
        if (!_pointAdvanced.IsExpanded || _accounts.SelectedItem is not PointAccount current) return;
        _giftProgress.Text = $"{current.Label}   ·   礼物余值 {current.GiftProgress}";
        await RunPointsAsync(async () =>
        {
            if (request != _historyRequest) return;
            var rows = await Task.Run(() => _points.History(current.Viewer));
            if (!_disposed && request == _historyRequest) _pointHistory.ItemsSource = rows;
        });
    }

    private async Task LoadPointsAsync()
    {
        try
        {
            _pointRules = await Task.Run(_points.Settings);
            if (_disposed) return;
            _pointEnabled.IsChecked = _pointRules.Enabled;
            _pointFields["Troops"].Text = _pointRules.Troops.ToString();
            _pointFields["Gold"].Text = _pointRules.Gold.ToString();
            _pointFields["Food"].Text = _pointRules.Food.ToString();
            LoadGiftFields();
            _pointFields["Soldiers"].Text = _pointRules.Soldiers.ToString();
            _pointFields["Award"].Text = _pointRules.Award.ToString();
            _pointFields["Slay"].Text = _pointRules.Slay.ToString();
            _pointNote.Text = _pointRules.Enabled ? "积分已开启。" : "积分已关闭，沿用原有弹幕指令。";
            UpdatePointRosterStatus();
            _pointEditor.IsEnabled = true;
            if (_pointEditor.IsVisible) await RunPointsAsync(RefreshAccountsAsync);
        }
        catch (Exception error)
        {
            _pointBlocked = true;
            _pointNote.Text = "积分库无法读取，已阻止弹幕资源指令。" + error.Message;
        }
    }

    private void LoadGiftFields()
    {
        _giftEnabled.IsChecked = _pointRules.GiftEnabled;
        _giftMode.SelectedIndex = _pointRules.ByValue ? 0 : 1;
        _pointFields["DouyinCoins"].Text = _pointRules.DouyinCoins.ToString();
        _pointFields["DouyinAward"].Text = _pointRules.DouyinAward.ToString();
        _pointFields["BiliCoins"].Text = _pointRules.BiliCoins.ToString();
        _pointFields["BiliAward"].Text = _pointRules.BiliAward.ToString();
        _pointFields["Gift"].Text = _pointRules.Gift.ToString();
    }

    private int PointValue(string name) => PointRules.Number(_pointFields[name].Text);

    private PointRules ReadGiftFields()
    {
        if (_giftEnabled.IsChecked != true) return _pointRules with { GiftEnabled = false };
        bool byValue = _giftMode.SelectedIndex == 0;
        try
        {
            return (_pointRules with
            {
                GiftEnabled = true,
                ByValue = byValue,
                DouyinCoins = byValue ? PointValue("DouyinCoins") : _pointRules.DouyinCoins,
                DouyinAward = byValue ? PointValue("DouyinAward") : _pointRules.DouyinAward,
                BiliCoins = byValue ? PointValue("BiliCoins") : _pointRules.BiliCoins,
                BiliAward = byValue ? PointValue("BiliAward") : _pointRules.BiliAward,
                Gift = byValue ? _pointRules.Gift : PointValue("Gift"),
            }).Validate();
        }
        catch (InvalidOperationException)
        {
            _pointAdvanced.IsExpanded = true;
            throw;
        }
    }

    private async Task SavePointsAsync()
    {
        var rules = (ReadGiftFields() with
        {
            Enabled = _pointEnabled.IsChecked == true,
            Troops = PointValue("Troops"), Gold = PointValue("Gold"), Food = PointValue("Food"),
            Soldiers = PointValue("Soldiers"), Award = PointValue("Award"), Slay = PointValue("Slay")
        }).Validate();
        _pointBlocked = true;
        _decisions.ChangeSettings();
        try
        {
            await Task.Run(() => _points.Save(rules));
            _pointRules = rules;
            LoadGiftFields();
            _observed.Clear();
            UpdatePointRosterStatus();
            _pointNote.Text = rules.Enabled ? "已保存并启用积分。" : "已保存，积分已关闭。";
        }
        finally
        {
            _decisions.ChangeSettings();
            InvalidatePendingResources();
            _pointBlocked = false;
        }
    }

    private async Task DrainPointsAsync()
    {
        // Finish accepted account and gift writes before stopping this queue.
        await _pointQueue.RunAsync(() => true, () => Task.CompletedTask);
        await _pointQueue.StopAsync();
    }

    private async Task RunPointsAsync(Func<Task> work, bool finishOnClose = false)
    {
        try { await _pointQueue.RunAsync(() => finishOnClose || !_disposed, work); }
        catch (Exception error)
        {
            if (_disposed) return;
            _pointNote.Text = "积分处理失败：" + error.Message;
            AppendLog("水友积分", error.GetType().Name + "，请查看积分页提示。", "【错误】");
        }
    }

    private void ObservePoints(Viewer viewer, BiliDanmakuMessage message)
    {
        bool query = PointService.IsQuery(message.Text);
        if (message.UnconfirmedHistory) return;
        if (!viewer.Identified)
        {
            if (query) _queryResult.Text = "未收到平台账号，无法查询个人积分。";
            string platform = viewer.Platform == "bili" ? "B站" : "抖音";
            string name = string.IsNullOrWhiteSpace(viewer.Name) ? "匿名用户" : viewer.Name;
            if (_unidentifiedPoints.Count == 50) _unidentifiedPoints.RemoveAt(49);
            _unidentifiedPoints.Insert(0, $"{message.ReceivedAt.ToOffset(TimeSpan.FromHours(8)):HH:mm:ss}  {platform}  {name}");
            if (_unidentifiedPoints.Count == 1) UpdatePointRosterStatus();
            return;
        }
        string key = viewer.Key;
        if (message.GiftId is null && IsStalePointUserMessage(viewer, message.ReceivedAt)) return;
        if (message.GiftId is null)
        {
            if (!query && (_pendingPointNames.TryGetValue(key, out var pending)
                ? message.IdentityOnly || !pending.IdentityOnly && pending.Viewer.Name == viewer.Name
                : _observed.TryGetValue(key, out var name) && (message.IdentityOnly || name == viewer.Name))) return;
            _pendingPointNames[key] = (viewer, message.IdentityOnly);
        }
        long version = _session.Version;
        _ = RunPointsAsync(async () =>
        {
            try
            {
                if (!_pointRules.Enabled) return;
                if (message.GiftId is null && IsStalePointUserMessage(viewer, message.ReceivedAt)) return;
                if (message.GiftId != null)
                {
                    // A gift can change name, balance or carry. A duplicate may leave all of them untouched.
                    bool recordOnly = IsStalePointUserMessage(viewer, message.ReceivedAt);
                    await Task.Run(() => _points.Reward(viewer, message.GiftId, message.GiftCount, message.Cumulative,
                        message.GiftValue, recordOnly));
                    _observed.Remove(key);
                    _pointAccountsDirty = true;
                }
                else if (!_observed.TryGetValue(key, out var knownName) || !message.IdentityOnly && knownName != viewer.Name)
                {
                    if (!await Task.Run(() => _points.Remember(viewer, refreshName: !message.IdentityOnly))) return;
                    // A missing timestamp cannot confirm the current nickname.
                    _observed[key] = message.IdentityOnly ? null : viewer.Name;
                    _pointAccountsDirty = true;
                }
            }
            finally
            {
                if (message.GiftId is null && _pendingPointNames.TryGetValue(key, out var pending) && ReferenceEquals(pending.Viewer, viewer))
                    _pendingPointNames.Remove(key);
            }
            if (!query || _disposed || version != _session.Version) return;
            long left = await Task.Run(() => _points.Balance(viewer));
            string name = viewer.Name;
            if (_quizWheel.HasTitles)
            {
                string owner = await Task.Run(() => QuizLedger.QuizOwner(viewer));
                if (_quizWheel.HasTitle(owner, DateTimeOffset.UtcNow)) name = QuizTitle(name, owner);
            }
            if (_disposed || version != _session.Version) return;
            _queryResult.Text = $"{name}  可用积分 {left} 分";
            AddOverlayResult(_queryResult.Text, _settings.Overlay.DurationSeconds);
        }, finishOnClose: true);
    }

    private void UpdatePointRosterStatus()
    {
        _pointRosterStatus.Text = !_pointRules.Enabled ? "保存并启用积分后，请让水友发送一条新弹幕。"
            : _unidentifiedPoints.Count > 0 ? "部分弹幕未收到可核实的平台账号，未加入名单。可在「待识别」查看，重发仍取决于平台是否提供账号。"
            : "启用前发言请重发。收到平台账号后，名单会自动更新。";
    }

    private void QueuePointRefresh()
    {
        if (!_pointAccountsDirty || _pointRefreshQueued || !CanAutoRefreshAccounts() ||
            Environment.TickCount64 < _nextPointRefresh) return;
        _pointRefreshQueued = true;
        _ = RefreshAsync();
        async Task RefreshAsync()
        {
            try
            {
                await RunPointsAsync(async () =>
                {
                    if (!_pointAccountsDirty || !CanAutoRefreshAccounts()) return;
                    _nextPointRefresh = Environment.TickCount64 + 3000;
                    await RefreshAccountsAsync(automatic: true);
                    _nextPointRefresh = Environment.TickCount64 + 500;
                });
            }
            finally { _pointRefreshQueued = false; }
        }
    }

    private bool CanAutoRefreshAccounts() => _accounts.IsVisible && _accounts.ContextMenu?.IsOpen != true;

    private void TickPoints()
    {
        QueuePointRefresh();
        if (!_pointRules.Enabled || _polling || DateTimeOffset.Now < _nextPoll) return;
        _nextPoll = DateTimeOffset.Now.AddSeconds(3);
        _polling = true;
        _ = PollAsync();
        async Task PollAsync()
        {
            try
            {
                await RunPointsAsync(async () =>
                {
                    var settings = _settings;
                    string status;
                    try
                    {
                        int awards = await Task.Run(() => _points.Poll(settings.DatabasePath, settings.Campaign));
                        status = awards > 0 ? $"本次结算了 {awards} 位水友的战绩奖励。" : "";
                    }
                    catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException)
                    {
                        status = "战绩奖励暂未结算：" + error.Message;
                        if (!_disposed && status != _pointBattleStatus.Text)
                            AppendLog("水友积分", error.GetType().Name + "，请查看战绩奖励状态。", "【错误】");
                    }
                    if (_disposed || settings != _settings) return;
                    _pointBattleStatus.Text = status;
                    _pointBattleStatus.Visibility = status.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
                });
            }
            finally { _polling = false; }
        }
    }
}
