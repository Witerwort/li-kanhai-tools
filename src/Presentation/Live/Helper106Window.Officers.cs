using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using static LiKanhaiTools.Native.Game.NativeGameReader;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using ComboBox = System.Windows.Controls.ComboBox;
using Control = System.Windows.Controls.Control;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using ListBox = System.Windows.Controls.ListBox;
using Orientation = System.Windows.Controls.Orientation;
using SelectionMode = System.Windows.Controls.SelectionMode;
using TextBox = System.Windows.Controls.TextBox;

namespace LiKanhaiTools;

internal sealed partial class Helper106Page
{
    private readonly DataGrid _heartGrid = CreateDataGrid(("槽号", "Officer.Slot", 58), ("武将", "Officer.Name", 96),
        ("ID", "Officer.Id", 56), ("身份", "State", 68), ("势力", "Force", 98), ("所在", "Location", 82),
        ("忠诚", "Loyalty", 54), ("统率", "Officer.Leadership", 54), ("武力", "Officer.Strength", 54),
        ("智力", "Intelligence", 54), ("政治", "Politics", 54), ("魅力", "Charisma", 54), ("主义", "Doctrine", 68),
        ("好战", "Hearts[0]", 54), ("情义", "Hearts[1]", 54), ("名声", "Hearts[2]", 54), ("资金", "Hearts[3]", 54),
        ("军粮", "Hearts[4]", 54), ("士兵", "Hearts[5]", 54), ("能力倾向", "Hearts[6]", 74), ("外交", "Hearts[7]", 54),
        ("汉朝", "Hearts[8]", 54), ("野心", "Hearts[9]", 54), ("计策", "Hearts[10]", 54), ("建设", "Hearts[11]", 54));
    private readonly DataGrid _modelGrid = CreateDataGrid(("槽号", "Officer.Slot", 72), ("武将", "Officer.Name", 160),
        ("ID", "Officer.Id", 72), ("当前模型编号", "Model", 110));
    private readonly TextBox _heartSearch = Input("", 190);
    private readonly TextBox _modelSearch = Input("", 190);
    private readonly TextBlock _heartCountBadge = new() { Text = "未读取", FontSize = 11.5, FontWeight = FontWeights.SemiBold };
    private readonly ComboBox _rulerForce = new() { MinWidth = 200, MinHeight = 30, DisplayMemberPath = nameof(HelperForce.Label) };
    private readonly ComboBox _successor = new() { MinWidth = 220, MinHeight = 30, DisplayMemberPath = nameof(HelperOfficer.Label) };
    private readonly ListBox _randomForces = new()
    {
        DisplayMemberPath = nameof(HelperForce.Label), SelectionMode = SelectionMode.Extended, Height = 136,
        BorderThickness = new Thickness(1)
    };
    private readonly TextBox _randomPreview = new()
    {
        IsReadOnly = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        Height = 86, Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(8, 6, 8, 6)
    };
    private HelperRandomPlan? _preparedRandom;

    private FrameworkElement HeartTab()
    {
        var layout = new StackPanel();
        var start = Input("1", 68);
        var end = Input("1550", 72);
        var rulers = new CheckBox { Content = "仅君主", VerticalAlignment = VerticalAlignment.Center };
        var selectAll = new CheckBox { Content = "全选当前表", VerticalAlignment = VerticalAlignment.Center };

        var itemsMeta = new (string Name, string Tip)[]
        {
            ("好战", "范围 1–5"),
            ("情义", "范围 1–5"),
            ("名声", "范围 1–5 · 名声属于野心的隐藏属性"),
            ("能力倾向", "范围 1–5 · 对他人能力的看法，越低越容易砍俘虏"),
            ("外交", "范围 1–5"),
            ("汉朝", "范围 1–5"),
            ("野心", "范围 1–5"),
            ("计策", "范围 1–5 · 计略直接影响 AI 强度"),
            ("建设", "范围 1–5")
        };
        var levels = itemsMeta.Select(_ => Choice(["保留", "1", "2", "3", "4", "5"], 76)).ToArray();
        var supply = Choice(["保留", "无", "资金", "军粮", "士兵"], 76);

        _heartGrid.SelectionMode = DataGridSelectionMode.Extended;
        _heartGrid.FrozenColumnCount = 2;
        _heartGrid.Height = 250;

        // 上卡：范围筛选与武将表
        var tableCard = CreateCard();
        var tableBody = new StackPanel();

        var countPill = new Border { CornerRadius = new CornerRadius(999), Padding = new Thickness(9, 3, 9, 3), Margin = new Thickness(0, 0, 8, 0) };
        ThemeBrush.Bind(countPill, Border.BackgroundProperty, "KanhaiTealSoftBrush");
        ThemeBrush.Bind(_heartCountBadge, TextBlock.ForegroundProperty, "KanhaiTealBrush");
        countPill.Child = _heartCountBadge;

        var headRight = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        headRight.Children.Add(countPill);
        headRight.Children.Add(Action("读取武将", async (_, _) => await ReadRosterAsync(_ => UpdateRange()), "KanhaiPrimaryButton", compact: true));
        tableBody.Children.Add(CardHeader("一键内心 · 武将范围与检索", "按 VAN 物理槽号定位：1–1000 历史 · 1001–1100 古将 · 1101–1300 异族 · 1401–1550 自建", rightElement: headRight));

        Button PresetChip(string label, int a, int b) => Action(label, (_, _) =>
        {
            start.Text = a.ToString();
            end.Text = b.ToString();
            UpdateRange();
        }, "KanhaiGhostButton", compact: true);

        tableBody.Children.Add(Row(
            Label("槽号从", muted: true), start, Label("到", muted: true), end,
            Action("筛选", (_, _) => UpdateRange(), "KanhaiSecondaryButton", compact: true),
            PresetChip("历史 1–1000", 1, 1000),
            PresetChip("古将 1001–1100", 1001, 1100),
            PresetChip("异族 1101–1300", 1101, 1300),
            PresetChip("自建 1401–1550", 1401, 1550),
            PresetChip("全部", 1, 1650)));

        tableBody.Children.Add(Row(
            rulers, selectAll,
            Label("查找", muted: true), _heartSearch,
            Action("下一项 (F3)", (_, _) => SelectNext(_heartGrid, _heartSearch.Text), "KanhaiSecondaryButton", compact: true)));

        tableBody.Children.Add(_heartGrid);
        tableCard.Child = tableBody;
        layout.Children.Add(tableCard);

        // 下卡：10 项批量内心设置
        var batchCard = CreateCard(margin: new Thickness(0));
        var batchBody = new StackPanel();
        var batchActions = new StackPanel { Orientation = Orientation.Horizontal };
        var fillBtn = Action("全选默认 (3 档)", (_, _) =>
        {
            foreach (var level in levels.Where(level => level.SelectedIndex == 0)) level.SelectedIndex = 3;
            if (supply.SelectedIndex == 0) supply.SelectedIndex = 1;
        }, "KanhaiSecondaryButton", compact: true);
        var clearBtn = Action("全部保留", (_, _) =>
        {
            foreach (var level in levels) level.SelectedIndex = 0;
            supply.SelectedIndex = 0;
        }, "KanhaiGhostButton", compact: true);
        clearBtn.Margin = new Thickness(6, 0, 8, 0);
        var applyHeartBtn = Action("应用所选武将", async (_, _) =>
        {
            if (_snapshot is not { } snapshot) { SetStatus("请先读取武将。"); return; }
            int[] chosen = _heartGrid.SelectedItems.OfType<HelperPerson>().Select(row => row.Officer.Slot).ToArray();
            var grades = levels.Select(control => control.SelectedIndex).ToArray();
            int preference = supply.SelectedIndex - 1;
            if (chosen.Length == 0 || grades.All(grade => grade == 0) && preference == -1)
            {
                SetStatus("请在表格中选中至少一名武将，并选择至少一项内心修改。");
                return;
            }
            await WriteAsync(snapshot, $"将修改 {chosen.Length} 名武将的选定内心。是否继续？",
                game => game.ApplyHelperHeart(snapshot, chosen, grades, preference));
        }, "KanhaiPrimaryButton", compact: true);

        batchActions.Children.Add(fillBtn);
        batchActions.Children.Add(clearBtn);
        batchActions.Children.Add(applyHeartBtn);
        batchBody.Children.Add(CardHeader("批量设置目标内心", "选择「保留」的项目不会修改；悬停项目可查看 AI 机制说明", rightElement: batchActions));

        var heartGridPanel = new UniformGrid { Columns = 5 };
        for (int i = 0; i < itemsMeta.Length; i++)
            heartGridPanel.Children.Add(HeartPill(itemsMeta[i].Name, itemsMeta[i].Tip, levels[i]));
        heartGridPanel.Children.Add(HeartPill("物资倾向", "设置 AI 优先囤积的资源类型", supply));

        batchBody.Children.Add(heartGridPanel);
        batchCard.Child = batchBody;
        layout.Children.Add(batchCard);

        rulers.Checked += (_, _) => UpdateRange();
        rulers.Unchecked += (_, _) => UpdateRange();
        selectAll.Checked += (_, _) => _heartGrid.SelectAll();
        selectAll.Unchecked += (_, _) => _heartGrid.UnselectAll();

        return Scrolling(layout);

        void UpdateRange()
        {
            _heartGrid.ItemsSource = null;
            if (_snapshot is not { } snapshot) return;
            if (!int.TryParse(start.Text, out int low) || !int.TryParse(end.Text, out int high) ||
                low < 1 || high > 1650 || low > high)
            {
                SetStatus("请输入 1–1650 范围内的有效起止槽号。");
                return;
            }
            var selected = Helper106Rules.HeartTargets(snapshot.People.Select(person => person.Officer), low, high)
                .Where(officer => rulers.IsChecked != true || officer.Status == 1).Select(officer => officer.Slot).ToHashSet();
            _heartGrid.ItemsSource = snapshot.People.Where(person => selected.Contains(person.Officer.Slot)).ToArray();
            if (selectAll.IsChecked == true) _heartGrid.SelectAll();
            _heartCountBadge.Text = $"命中 {_heartGrid.Items.Count} 人";
            SetStatus($"已筛选 {_heartGrid.Items.Count} 名武将（槽号 {low}–{high}）。");
        }
    }

    private static Border HeartPill(string name, string tooltip, ComboBox selector)
    {
        var pill = new Border
        {
            CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1),
            Padding = new Thickness(9, 6, 9, 6), Margin = new Thickness(0, 0, 8, 8),
            ToolTip = tooltip
        };
        ThemeBrush.Bind(pill, Border.BackgroundProperty, "KanhaiCardElevatedBrush");
        ThemeBrush.Bind(pill, Border.BorderBrushProperty, "KanhaiBorderBrush");

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var label = new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
        ThemeBrush.Bind(label, TextBlock.ForegroundProperty, "KanhaiTextBrush");
        grid.Children.Add(label);

        selector.MinHeight = 26;
        selector.FontSize = 12;
        Grid.SetColumn(selector, 1);
        grid.Children.Add(selector);

        pill.Child = grid;
        return pill;
    }

    private FrameworkElement RulerAndModelWorkspace()
    {
        var stack = new StackPanel();

        var topRow = new Grid();
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var changeCard = BuildChangeRulerCard();
        var randomCard = BuildRandomRulerCard();
        Grid.SetColumn(changeCard, 0);
        Grid.SetColumn(randomCard, 2);
        topRow.Children.Add(changeCard);
        topRow.Children.Add(randomCard);
        stack.Children.Add(topRow);

        stack.Children.Add(BuildModelCard());

        return Scrolling(stack);
    }

    private Border BuildChangeRulerCard()
    {
        var card = CreateCard();
        var body = new StackPanel();

        var headActions = new StackPanel { Orientation = Orientation.Horizontal };
        if (_openLiveEditor is not null)
        {
            var foreignBtn = Action("外国科技 ↗", (_, _) =>
            {
                _openLiveEditor();
                SetStatus("已跳转至「战局实时编辑」：可在战局数据表 → 势力与外交 → 外国与势力交易进度中查看或调整。");
            }, "KanhaiGhostButton", compact: true);
            foreignBtn.Margin = new Thickness(0, 0, 6, 0);
            foreignBtn.ToolTip = "跳转至 F11 战局实时编辑查看外国与势力交易进度";
            headActions.Children.Add(foreignBtn);
        }
        headActions.Children.Add(Action("重读势力与武将", async (_, _) => await ReadRosterAsync(snapshot =>
        {
            _rulerForce.ItemsSource = snapshot.Forces;
            _rulerForce.SelectedIndex = snapshot.Forces.Length > 0 ? 0 : -1;
            _randomForces.ItemsSource = snapshot.Forces;
            SetStatus($"已读取 {snapshot.Forces.Length} 个势力。");
        }), "KanhaiSecondaryButton", compact: true));

        body.Children.Add(CardHeader("变更君主", "安全替换指定势力君主，同步武将身份与军团都督", "同军团保护", "KanhaiTealSoftBrush", "KanhaiTealBrush", headActions));
        body.Children.Add(WarningBanner("继任者仅限同军团自势力武将。身份与军团都督将同步更新，防止多军团换君后无法出征；城市太守保留。操作前请先暂停游戏。"));

        var formGrid = new Grid { Margin = new Thickness(0, 2, 0, 12) };
        formGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        formGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        formGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var leftCol = new StackPanel();
        var l1 = Label("目标势力 / 原君主");
        l1.FontSize = 12;
        l1.FontWeight = FontWeights.SemiBold;
        l1.Margin = new Thickness(0, 0, 0, 4);
        leftCol.Children.Add(l1);
        _rulerForce.HorizontalAlignment = HorizontalAlignment.Stretch;
        leftCol.Children.Add(_rulerForce);
        Grid.SetColumn(leftCol, 0);
        formGrid.Children.Add(leftCol);

        var rightCol = new StackPanel();
        var l2 = Label("继任新君主（限同军团）");
        l2.FontSize = 12;
        l2.FontWeight = FontWeights.SemiBold;
        l2.Margin = new Thickness(0, 0, 0, 4);
        rightCol.Children.Add(l2);
        _successor.HorizontalAlignment = HorizontalAlignment.Stretch;
        rightCol.Children.Add(_successor);
        Grid.SetColumn(rightCol, 2);
        formGrid.Children.Add(rightCol);
        body.Children.Add(formGrid);

        _rulerForce.SelectionChanged += (_, _) =>
        {
            _successor.ItemsSource = _snapshot is { } snapshot && _rulerForce.SelectedItem is HelperForce force
                ? Candidates(snapshot, force) : [];
            _successor.SelectedIndex = -1;
        };

        var applyBtn = Action("应用君主交接", async (_, _) =>
        {
            if (_snapshot is not { } snapshot) { SetStatus("请先读取战局。"); return; }
            if (_rulerForce.SelectedItem is not HelperForce force || _successor.SelectedItem is not HelperOfficer successor)
            {
                SetStatus("请选择目标势力和继任武将。");
                return;
            }
            await WriteAsync(snapshot, $"{force.Name} → {successor.Name}", game => game.ApplyHelperSuccession(snapshot,
                new Dictionary<int, int> { [force.Id] = successor.Id }, HelperFormerRulerPolicy.Succession));
        }, "KanhaiPrimaryButton");
        applyBtn.HorizontalAlignment = HorizontalAlignment.Left;
        body.Children.Add(applyBtn);

        card.Child = body;
        return card;
    }

    private Border BuildRandomRulerCard()
    {
        var card = CreateCard();
        var body = new StackPanel();
        var policy = Choice(["留在势力，忠诚 120", "转为在野"], 168);

        ThemeBrush.Bind(_randomForces, Control.BackgroundProperty, "KanhaiCardElevatedBrush");
        ThemeBrush.Bind(_randomForces, Control.BorderBrushProperty, "KanhaiBorderBrush");
        ThemeBrush.Bind(_randomPreview, Control.BackgroundProperty, "KanhaiInputBgBrush");
        ThemeBrush.Bind(_randomPreview, Control.ForegroundProperty, "KanhaiTextBrush");
        ThemeBrush.Bind(_randomPreview, Control.BorderBrushProperty, "KanhaiBorderBrush");

        var selectAllBtn = Action("全选势力", (_, _) => _randomForces.SelectAll(), "KanhaiGhostButton", compact: true);
        body.Children.Add(CardHeader("随机君主", "为所选势力各抽选一名不同历史武将；支持先预览后写入", "高危写操作", "KanhaiDangerSoftBrush", "KanhaiDangerBrush", selectAllBtn));

        body.Children.Add(Row(Label("原君主与军师", muted: true), policy));
        body.Children.Add(_randomForces);

        _randomForces.SelectionChanged += (_, _) => ClearRandomPreview();
        policy.SelectionChanged += (_, _) => ClearRandomPreview();

        var actions = Row(
            Action("抽选并预览君主", async (_, _) =>
            {
                if (_snapshot is not { } snapshot) { SetStatus("请先点左侧「重读势力与武将」加载战局。"); return; }
                int[] forces = _randomForces.SelectedItems.OfType<HelperForce>().Select(force => force.Id).ToArray();
                if (forces.Length == 0) { SetStatus("请先在列表中选择至少一个势力。"); return; }
                ClearRandomPreview();
                var mode = RandomPolicy();
                await _commands.ReadScopeAsync(_gamePath, game => game.PrepareHelperRandom(snapshot, forces, mode, Random.Shared), plan =>
                {
                    _preparedRandom = plan;
                    var names = snapshot.Forces.ToDictionary(force => force.Id, force => force.Name);
                    var people = snapshot.People.ToDictionary(person => person.Officer.Id, person => person.Officer.Name);
                    var lines = plan.Selections.Select(pair => $"{names[pair.Key]} → {people[pair.Value]}" +
                        (plan.GovernorTransfers.Contains(pair.Key) ? "（同时承接原君主驻城太守）" : ""));
                    var skipped = plan.Skipped.Select(item => $"跳过 {names.GetValueOrDefault(item.ForceId, item.ForceId.ToString())}：{item.Reason}");
                    _randomPreview.Text = string.Join("\n", lines.Concat(skipped));
                    SetStatus($"已抽选 {plan.Selections.Count} 个势力，跳过 {plan.Skipped.Length} 个。核对预览后点击「应用预览结果」。");
                });
            }, "KanhaiSecondaryButton", compact: true),
            Action("应用预览结果", async (_, _) =>
            {
                if (_snapshot is not { } snapshot || _preparedRandom is not { Selections.Count: > 0 } plan)
                {
                    SetStatus("请先抽选并预览至少一个合格势力。");
                    return;
                }
                var mode = RandomPolicy();
                await WriteAsync(snapshot, $"将应用已预览的 {plan.Selections.Count} 个君主交接。\n原君主和军师：{policy.SelectedItem}",
                    game => game.ApplyHelperSuccession(snapshot, plan.Selections, mode, historicalPool: true,
                        expectedTransfers: plan.GovernorTransfers));
            }, "KanhaiDangerButton", compact: true));
        actions.Margin = new Thickness(0, 8, 0, 0);
        body.Children.Add(actions);
        body.Children.Add(_randomPreview);

        card.Child = body;
        return card;

        HelperFormerRulerPolicy RandomPolicy() => policy.SelectedIndex == 0 ?
            HelperFormerRulerPolicy.Loyal : HelperFormerRulerPolicy.Independent;
    }

    private Border BuildModelCard()
    {
        string[] names = ["夏侯惇", "关羽", "甘宁", "周瑜", "曹操", "赵云", "张飞", "张辽", "刘备", "吕布", "孙尚香", "马超", "太史慈", "黄忠", "徐晃"];
        string[] choices = ["0 · 默认模型", .. Enumerable.Range(1, 9).Select(index => $"{index} · 未知"),
            .. names.Select((name, index) => $"{index + 10} · {name}")];
        var selected = Choice(choices, 168);

        _modelGrid.Height = 200;

        var card = CreateCard(margin: new Thickness(0));
        var body = new StackPanel();
        var readBtn = Action("读取武将", async (_, _) => await ReadRosterAsync(snapshot =>
        {
            _modelGrid.ItemsSource = snapshot.People;
            SetStatus($"已读取 {snapshot.People.Length} 名武将及其 3D 模型编号。");
        }), "KanhaiSecondaryButton", compact: true);

        body.Children.Add(CardHeader("武将 3D 模型", "将任意武将战场建模替换为名将专属模型（0 恢复默认模型）", "曲海 2.7/2.8", "KanhaiTealSoftBrush", "KanhaiTealBrush", readBtn));
        body.Children.Add(Row(
            Label("查找武将", muted: true), _modelSearch,
            Action("下一项 (F3)", (_, _) => SelectNext(_modelGrid, _modelSearch.Text), "KanhaiSecondaryButton", compact: true),
            Label("目标 3D 模型", muted: true), selected,
            Action("应用模型", async (_, _) =>
            {
                if (_snapshot is not { } snapshot || _modelGrid.SelectedItem is not HelperPerson person || selected.SelectedIndex < 0)
                {
                    SetStatus("请先读取并选中目标武将与模型。");
                    return;
                }
                int model = selected.SelectedIndex;
                await WriteAsync(snapshot, $"将把 {person.Officer.Name} 的 3D 模型改为 {choices[model]}。是否继续？", game =>
                {
                    game.ApplyHelperModel(snapshot.Battle, person, model, snapshot.Turn);
                    return person.Model == model ? 0 : 1;
                });
            }, "KanhaiPrimaryButton", compact: true)));

        body.Children.Add(_modelGrid);
        _modelGrid.SelectionChanged += (_, _) =>
            selected.SelectedIndex = _modelGrid.SelectedItem is HelperPerson row && row.Model <= 24 ? row.Model : -1;

        card.Child = body;
        return card;
    }

    private void ClearRandomPreview()
    {
        _preparedRandom = null;
        _randomPreview.Clear();
    }

    private static HelperOfficer[] Candidates(HelperSnapshot snapshot, HelperForce force)
    {
        var former = snapshot.People.Single(person => person.Officer.Id == force.Ruler).Officer;
        return snapshot.People.Select(person => person.Officer).Where(person => Helper106Rules.CanSucceed(former, person)).ToArray();
    }

    private void FindNext(object sender, System.Windows.Input.KeyEventArgs args)
    {
        bool hearts = _activeView == "内心";
        bool models = _activeView == "君主";
        if (!hearts && !models) return;
        var input = hearts ? _heartSearch : _modelSearch;
        if (args.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { input.Focus(); args.Handled = true; }
        if (args.Key == Key.F3) { SelectNext(hearts ? _heartGrid : _modelGrid, input.Text); args.Handled = true; }
    }

    private void SelectNext(DataGrid grid, string text)
    {
        if (string.IsNullOrWhiteSpace(text) || grid.Items.Count == 0) return;
        string term = text.Trim();
        int start = grid.SelectedIndex;
        for (int offset = 1; offset <= grid.Items.Count; offset++)
        {
            int index = (start + offset) % grid.Items.Count;
            if (grid.Items[index] is not HelperPerson item || !SearchTerms.Contains(item.Officer.Label, term)) continue;
            grid.SelectedIndex = index;
            grid.ScrollIntoView(item);
            return;
        }
        SetStatus("没有符合查找内容的武将。");
    }
}
