using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using LiKanhaiTools.Native.Game;
using Wpf.Ui.Controls;
using static LiKanhaiTools.Native.Game.NativeGameReader;
using Binding = System.Windows.Data.Binding;
using ComboBox = System.Windows.Controls.ComboBox;
using Control = System.Windows.Controls.Control;
using DataGrid = System.Windows.Controls.DataGrid;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Orientation = System.Windows.Controls.Orientation;
using ProgressBar = System.Windows.Controls.ProgressBar;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = System.Windows.Controls.TextBox;

namespace LiKanhaiTools;

internal sealed partial class Helper106Page
{
    private sealed record SettingSlot(string Name, FrameworkElement Editor, TextBlock CurrentLabel, Border Container);

    private readonly DataGrid _deathGrid = CreateDataGrid(("槽号", "Slot", 64), ("武将", "Name", 118), ("统率", "Leadership", 58),
        ("武力", "Strength", 58), ("分类", "Group", 90));
    private readonly DataGrid _forceGrid = CreateDataGrid(("势力", "Name", 136), ("武将", "Count", 58), ("城市", "Cities", 56));
    private readonly TextBlock _deathSummary = Label("尚未开始统计", muted: true);
    private readonly TextBlock _forceSummary = Label("尚未开始统计", muted: true);
    private readonly TextBlock _kpiAlive = new() { Text = "—", FontSize = 22, FontWeight = FontWeights.Bold };
    private readonly TextBlock _kpiDead = new() { Text = "—", FontSize = 22, FontWeight = FontWeights.Bold };
    private readonly TextBlock _kpiNotable = new() { Text = "—", FontSize = 22, FontWeight = FontWeights.Bold };
    private readonly TextBlock _trackBadgeText = new() { Text = "○ 未启动", FontSize = 11.5, FontWeight = FontWeights.SemiBold };
    private readonly Border _trackBadge = new();
    private readonly TextBox _threshold = Input("90", 62);

    private readonly Dictionary<string, Dictionary<string, SettingSlot>> _settingSlots = new();
    private readonly Dictionary<string, Dictionary<string, string>> _settingOriginals = new();
    private readonly Dictionary<string, HelperSettings> _settingsByGroup = new();
    private readonly Dictionary<string, (Border Pill, TextBlock Text)> _groupBadges = new();
    private readonly Dictionary<string, (string Path, HelperSettingUndo Undo)> _settingUndo = new();

    private HelperObsOverlayWindow? _deathOverlay;
    private HelperObsOverlayWindow? _powerOverlay;
    private LiveBattle? _trackingBattle;
    private ushort? _trackingTurn;
    private long _trackingGeneration;

    private sealed record DeathRow(int Slot, string Name, int Leadership, int Strength, string Group);
    private sealed record ForceRank(string Name, int Count, int Cities, int Maximum);

    private FrameworkElement RulesWorkspace()
    {
        var container = new StackPanel();

        // 上排双列：看海设置 + 游戏设置
        var topGrid = new Grid();
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var lookCard = BuildLookSettingsCard();
        var gameCard = BuildGameSettingsCard();
        Grid.SetColumn(lookCard, 0);
        Grid.SetColumn(gameCard, 2);
        topGrid.Children.Add(lookCard);
        topGrid.Children.Add(gameCard);
        container.Children.Add(topGrid);

        // 下排通栏：剧本设定（4 列扁平表单）
        container.Children.Add(BuildScenarioSettingsCard());

        return Scrolling(container);
    }

    private Border BuildLookSettingsCard()
    {
        const string group = "看海设置";
        var card = CreateCard(padding: new Thickness(16, 14, 16, 12));
        var body = new StackPanel();
        body.Children.Add(BuildGroupHeader(group));

        var presetRow = Row(
            Label("预设", muted: true),
            Action("全景看海", (_, _) => ApplyLookPreset("5", "5", "5", "5", null, null), "KanhaiSecondaryButton", compact: true),
            Action("显示部队", (_, _) => ApplyLookPreset("4", "4", "2.5", "3.5", null, null), "KanhaiSecondaryButton", compact: true),
            Action("原版默认", (_, _) => ApplyLookPreset("3", null, "2.5", "3.5", "2", "100"), "KanhaiGhostButton", compact: true));
        presetRow.Margin = new Thickness(0, 0, 0, 10);
        body.Children.Add(presetRow);

        var grid = new UniformGrid { Columns = 2 };
        var slots = new Dictionary<string, SettingSlot>();
        (string Name, string Placeholder, string Tip)[] defs =
        [
            ("视角上限", "3", "原版 3，全景看海用 5；同步调整主滤镜"),
            ("当前视角", "3", "全景用 5，显示部队用 4"),
            ("地图滤镜一", "2.5", "原值 2.5，全景看海用 5"),
            ("地图滤镜二", "3.5", "原值 3.5，全景看海用 5"),
            ("死亡播报", "2", "原值 2，改为 10 时无名小将死亡也播报"),
            ("征兵系数", "100", "全局征兵百分比 (%)")
        ];
        foreach (var (name, def, tip) in defs)
        {
            var box = Input(def, double.NaN);
            box.HorizontalAlignment = HorizontalAlignment.Stretch;
            box.ToolTip = tip;
            var slot = CreateFlatField(name, tip, box);
            slots[name] = slot;
            grid.Children.Add(slot.Container);
        }
        _settingSlots[group] = slots;
        _settingOriginals[group] = new();
        body.Children.Add(grid);
        card.Child = body;
        return card;
    }

    private Border BuildGameSettingsCard()
    {
        const string group = "游戏设置";
        var card = CreateCard(padding: new Thickness(16, 14, 16, 10));
        var body = new StackPanel();
        body.Children.Add(BuildGroupHeader(group));

        var slots = new Dictionary<string, SettingSlot>();
        (string Name, string Desc, bool Warn)[] toggles =
        [
            ("能力上限突破", "武将五维基础上限（非能力成长）", false),
            ("新武将能力上限", "新武将五维基础上限（非能力成长）", false),
            ("武将个性上限（9 个）", "超 5 个性时读档前也须保持开启", false),
            ("编辑武将个性上限", "副作用：搜索、移动时选人数可超命令书", true)
        ];

        for (int i = 0; i < toggles.Length; i++)
        {
            var (name, desc, warn) = toggles[i];
            var sw = new ToggleSwitch { IsChecked = false, VerticalAlignment = VerticalAlignment.Center };
            ThemeBrush.ApplyStyle(sw, "CompactFeatureSwitch");
            var slot = CreateFlatSwitchRow(name, desc, sw, warn, divider: true);
            slots[name] = slot;
            body.Children.Add(slot.Container);
        }

        var colorChoice = Choice(["2 · 红色", "3 · 金色", "5 · 蓝色"], 124);
        colorChoice.SelectedIndex = 2;
        var colorSlot = CreateFlatSwitchRow("新个性颜色", "编辑新个性时的显示颜色", colorChoice, false, divider: false);
        slots["新个性颜色"] = colorSlot;
        body.Children.Add(colorSlot.Container);

        _settingSlots[group] = slots;
        _settingOriginals[group] = new();
        card.Child = body;
        return card;
    }

    private Border BuildScenarioSettingsCard()
    {
        const string group = "剧本设定";
        var card = CreateCard(padding: new Thickness(16, 14, 16, 10), margin: new Thickness(0));
        var body = new StackPanel();
        body.Children.Add(BuildGroupHeader(group));

        var grid = new UniformGrid { Columns = 4 };
        var slots = new Dictionary<string, SettingSlot>();
        (string Name, string[] Choices, int DefaultIdx)[] defs =
        [
            ("战死", ["少", "标准", "多", "无"], 1),
            ("单挑", ["有", "无"], 0),
            ("包围占领", ["有", "无"], 0),
            ("显示敌部队情报", ["全部", "部分"], 0),
            ("合并势力", ["有", "无"], 1),
            ("敌势力的计略执行", ["有", "无"], 0),
            ("敌势力的摒弃执行", ["标准", "多"], 0)
        ];
        foreach (var (name, choices, defIdx) in defs)
        {
            var cb = Choice(choices, double.NaN);
            cb.SelectedIndex = defIdx;
            cb.HorizontalAlignment = HorizontalAlignment.Stretch;
            var slot = CreateFlatField(name, null, cb);
            slots[name] = slot;
            grid.Children.Add(slot.Container);
        }
        _settingSlots[group] = slots;
        _settingOriginals[group] = new();
        body.Children.Add(grid);
        card.Child = body;
        return card;
    }

    private Grid BuildGroupHeader(string group)
    {
        var pill = new Border { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 1, 0, 0) };
        var pillText = new TextBlock { Text = "未同步", FontSize = 11.5 };
        ThemeBrush.Bind(pillText, TextBlock.ForegroundProperty, "KanhaiTextMutedBrush");
        pill.Child = pillText;
        _groupBadges[group] = (pill, pillText);

        var grid = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var titleBlock = new TextBlock { Text = group, FontSize = 15.5, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
        ThemeBrush.Bind(titleBlock, TextBlock.ForegroundProperty, "KanhaiTextBrush");
        titleRow.Children.Add(titleBlock);
        titleRow.Children.Add(pill);
        grid.Children.Add(titleRow);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        actions.Children.Add(Action("刷新", async (_, _) => await LoadSettingsGroupAsync(group), "KanhaiGhostButton", compact: true));
        actions.Children.Add(Action("恢复", async (_, _) => await UndoSettingsGroupAsync(group), "KanhaiGhostButton", compact: true));
        var applyBtn = Action("应用", async (_, _) => await ApplySettingsGroupAsync(group), "KanhaiPrimaryButton", compact: true);
        applyBtn.Margin = new Thickness(6, 0, 0, 0);
        actions.Children.Add(applyBtn);
        Grid.SetColumn(actions, 1);
        grid.Children.Add(actions);

        return grid;
    }

    private static SettingSlot CreateFlatField(string name, string? tooltip, FrameworkElement editor)
    {
        var wrap = new Border { Margin = new Thickness(0, 0, 12, 10), ToolTip = tooltip };
        var stack = new StackPanel();
        var head = new Grid { Margin = new Thickness(0, 0, 0, 4) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var title = new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, FontSize = 12.5 };
        ThemeBrush.Bind(title, TextBlock.ForegroundProperty, "KanhaiTextBrush");
        head.Children.Add(title);

        var current = new TextBlock { Text = "", FontSize = 11 };
        ThemeBrush.Bind(current, TextBlock.ForegroundProperty, "KanhaiTextMutedBrush");
        Grid.SetColumn(current, 1);
        head.Children.Add(current);

        stack.Children.Add(head);
        editor.MinHeight = 30;
        stack.Children.Add(editor);

        wrap.Child = stack;
        return new SettingSlot(name, editor, current, wrap);
    }

    private static SettingSlot CreateFlatSwitchRow(string name, string desc, FrameworkElement editor, bool warn, bool divider)
    {
        var row = new Border
        {
            BorderThickness = divider ? new Thickness(0, 0, 0, 1) : new Thickness(0),
            Padding = new Thickness(0, 7, 0, 7)
        };
        ThemeBrush.Bind(row, Border.BorderBrushProperty, "KanhaiBorderBrush");

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        var topLine = new StackPanel { Orientation = Orientation.Horizontal };
        var title = new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, FontSize = 13 };
        ThemeBrush.Bind(title, TextBlock.ForegroundProperty, "KanhaiTextBrush");
        var current = new TextBlock { Text = "", FontSize = 11, Margin = new Thickness(8, 2, 0, 0) };
        ThemeBrush.Bind(current, TextBlock.ForegroundProperty, "KanhaiTextMutedBrush");
        topLine.Children.Add(title);
        topLine.Children.Add(current);
        info.Children.Add(topLine);

        var sub = new TextBlock { Text = desc, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 0) };
        ThemeBrush.Bind(sub, TextBlock.ForegroundProperty, warn ? "KanhaiWarningTextBrush" : "KanhaiTextMutedBrush");
        info.Children.Add(sub);
        grid.Children.Add(info);

        editor.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(editor, 1);
        grid.Children.Add(editor);

        row.Child = grid;
        return new SettingSlot(name, editor, current, row);
    }

    private void SetGroupBadge(string group, string text, bool ok)
    {
        if (!_groupBadges.TryGetValue(group, out var badge)) return;
        badge.Text.Text = text;
        ThemeBrush.Bind(badge.Text, TextBlock.ForegroundProperty, ok ? "KanhaiTealBrush" : "KanhaiTextMutedBrush");
    }

    private void ResetRulesDisplay()
    {
        foreach (var (group, slots) in _settingSlots)
        {
            SetGroupBadge(group, "未同步", ok: false);
            foreach (var slot in slots.Values)
            {
                slot.CurrentLabel.Text = "";
                slot.Editor.IsEnabled = true;
            }
        }
        foreach (var originals in _settingOriginals.Values) originals.Clear();
    }

    private async Task TryAutoLoadRulesAsync(bool quiet)
    {
        if (_commands.IsBusy) return;
        RefreshGameBadge();
        string path = _gamePath();
        if (string.IsNullOrWhiteSpace(path))
        {
            if (!quiet) SetStatus("请先在「游戏主程序」选择游戏 EXE。");
            return;
        }
        int okCount = 0;
        _suppressErrorClear = true;
        try
        {
            foreach (string group in new[] { "游戏设置", "看海设置", "剧本设定" })
            {
                if (_activeView != "规则") return;
                bool loaded = false;
                await _commands.ReadScopeAsync(_gamePath, game => game.LoadHelperSettings(group), snapshot =>
                {
                    ShowSettings(group, snapshot, silent: true);
                    loaded = true;
                });
                if (loaded) okCount++;
                else SetGroupBadge(group, "○ 待载入", ok: false);
            }
        }
        finally { _suppressErrorClear = false; }
        if (okCount == 3)
            SetStatus("已自动同步「看海设置」「游戏设置」「剧本设定」全部实时值。");
        else if (okCount > 0)
            SetStatus($"已同步 {okCount}/3 组规则（其余项需进入战局后点「一键读取全部规则」）。");
        else if (quiet)
            SetStatus("未检测到运行中的游戏或战局，已展示全部规则项；启动游戏后点「一键读取全部规则」同步实时值。");
    }

    private void ApplyLookPreset(string? maxCam, string? curCam, string? filter1, string? filter2, string? deathCast, string? recruit)
    {
        if (!_settingSlots.TryGetValue("看海设置", out var slots)) return;
        SetField("视角上限", maxCam);
        SetField("当前视角", curCam);
        SetField("地图滤镜一", filter1);
        SetField("地图滤镜二", filter2);
        SetField("死亡播报", deathCast);
        SetField("征兵系数", recruit);
        SetStatus(_settingsByGroup.ContainsKey("看海设置")
            ? "已填入看海预设参数，核对后点击「应用已改项」生效。"
            : "已填入看海预设参数；请先点「刷新」连接游戏后，再点击「应用已改项」。");

        void SetField(string name, string? value)
        {
            if (value is not null && slots.TryGetValue(name, out var slot) && slot.Editor is TextBox box)
                box.Text = value;
        }
    }

    private async Task LoadSettingsGroupAsync(string group)
    {
        RefreshGameBadge();
        await _commands.ReadScopeAsync(_gamePath, game => game.LoadHelperSettings(group), snapshot => ShowSettings(group, snapshot, silent: false));
    }

    private async Task ApplySettingsGroupAsync(string group)
    {
        if (!_settingsByGroup.TryGetValue(group, out var expected) || expected.Group != group)
        {
            SetStatus($"请先点击「{group}」的「刷新」按钮同步当前游戏值。");
            return;
        }
        var input = new Dictionary<string, string>();
        var originals = _settingOriginals[group];
        foreach (var (name, slot) in _settingSlots[group])
        {
            if (!originals.TryGetValue(name, out var original)) continue;
            string? text = slot.Editor switch
            {
                TextBox field => field.Text.Trim(),
                ComboBox choice => choice.SelectedItem as string,
                ToggleSwitch toggle => toggle.IsChecked == true ? "开启" : "关闭",
                _ => null
            };
            if (text != null && text != original) input.Add(name, text);
        }
        if (input.Count == 0)
        {
            SetStatus($"「{group}」没有待应用的修改项。");
            return;
        }
        string preview = string.Join("\n", input.Select(pair => $"{pair.Key} → {pair.Value}"));
        string path = _gamePath();
        HelperSettingUndo? undo = null;
        await WriteGuardedAsync(preview, game => IdentifySettings(game, expected), game =>
        {
            undo = game.ApplyHelperSettingsWithUndo(expected, input);
            return undo.Reverse.Length;
        }, () =>
        {
            if (undo is { Reverse.Length: > 0 }) _settingUndo[group] = (path, undo);
            _ = LoadSettingsGroupAsync(group);
        });
    }

    private async Task UndoSettingsGroupAsync(string group)
    {
        if (!_settingUndo.TryGetValue(group, out var previous))
        {
            SetStatus($"「{group}」当前没有可恢复的设置记录。");
            return;
        }
        await WriteGuardedAsync($"恢复「{group}」最近一次应用之前的设置？", game => IdentifySettings(game, previous.Undo.Target),
            game => game.UndoHelperSettings(previous.Undo), () =>
            {
                _settingUndo.Remove(group);
                _ = LoadSettingsGroupAsync(group);
            }, previous.Path);
    }

    private static SessionKey IdentifySettings(NativeGameReader game, HelperSettings expected)
    {
        game.ValidateHelperSettingsTarget(expected);
        return new(expected.ProcessId, $"{expected.ModuleBase:X}:{expected.ProcessStarted}", "Helper106Settings");
    }

    private void ShowSettings(string group, HelperSettings snapshot, bool silent)
    {
        _settingsByGroup[group] = snapshot;
        _snapshotPath = _gamePath();
        var slots = _settingSlots[group];
        var originals = _settingOriginals[group];
        originals.Clear();

        foreach (var item in snapshot.Items)
        {
            if (!slots.TryGetValue(item.Name, out var slot)) continue;
            if (item.Issue is { } issue)
            {
                slot.CurrentLabel.Text = $"⚠ {item.Value} · {issue}";
                slot.Editor.IsEnabled = false;
                continue;
            }
            slot.Editor.IsEnabled = true;
            slot.CurrentLabel.Text = $"当前：{item.Value}";
            originals[item.Name] = item.Value;
            switch (slot.Editor)
            {
                case TextBox box:
                    box.Text = item.Value;
                    break;
                case ComboBox cb when item.Choices is not null:
                    cb.SelectedIndex = Array.IndexOf(item.Choices, item.Value);
                    break;
                case ToggleSwitch sw:
                    sw.IsChecked = item.Value == "开启";
                    break;
            }
        }
        SetGroupBadge(group, "● 已同步", ok: true);
        if (!silent) SetStatus($"已同步「{group}」共 {snapshot.Items.Length} 项。修改后点「应用已改项」生效。");
    }

    private FrameworkElement LiveDashboardWorkspace()
    {
        var bar = new FrameworkElementFactory(typeof(ProgressBar));
        bar.SetValue(FrameworkElement.HeightProperty, 11d);
        bar.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        bar.SetResourceReference(Control.ForegroundProperty, "KanhaiAccentBrush");
        bar.SetResourceReference(Control.BackgroundProperty, "KanhaiSubtleBgBrush");
        bar.SetBinding(System.Windows.Controls.Primitives.RangeBase.ValueProperty, new Binding(nameof(ForceRank.Count)));
        bar.SetBinding(System.Windows.Controls.Primitives.RangeBase.MaximumProperty, new Binding(nameof(ForceRank.Maximum)));
        _forceGrid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "武将规模", Width = new DataGridLength(1, DataGridLengthUnitType.Star),
            CellTemplate = new DataTemplate { VisualTree = bar }
        });
        _deathGrid.Height = 310;
        _forceGrid.Height = 385;

        var layout = new DockPanel { LastChildFill = true };

        var toolbarCard = CreateCard(padding: new Thickness(14, 10, 14, 10), margin: new Thickness(0, 0, 0, 12));
        var toolGrid = new Grid();
        toolGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        toolGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var leftTools = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        var startBtn = Action("开始实时统计", async (_, _) => await StartTrackingAsync(), "KanhaiPrimaryButton", compact: true);
        startBtn.Margin = new Thickness(0, 0, 6, 0);
        var stopBtn = Action("停止", (_, _) => { StopTracking(); SetStatus("已停止实时统计。"); }, "KanhaiSecondaryButton", compact: true);
        stopBtn.Margin = new Thickness(0, 0, 6, 0);
        var clearBtn = Action("清除", (_, _) => { StopTracking(); ClearData(); SetStatus("已清空实时看板统计。"); }, "KanhaiGhostButton", compact: true);
        clearBtn.Margin = new Thickness(0, 0, 10, 0);

        _trackBadge.CornerRadius = new CornerRadius(999);
        _trackBadge.Padding = new Thickness(9, 3, 9, 3);
        _trackBadge.VerticalAlignment = VerticalAlignment.Center;
        _trackBadge.Child = _trackBadgeText;
        SetTrackingBadge(false);

        leftTools.Children.Add(startBtn);
        leftTools.Children.Add(stopBtn);
        leftTools.Children.Add(clearBtn);
        leftTools.Children.Add(_trackBadge);
        toolGrid.Children.Add(leftTools);

        var rightTools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var thLabel = Label("名将阈值（统/武≥）", muted: true);
        thLabel.Margin = new Thickness(0, 0, 6, 0);
        _threshold.Margin = new Thickness(0, 0, 10, 0);
        _threshold.LostFocus += (_, _) => PersistThresholdIfValid();

        var deathObsBtn = Action("弹出死亡 OBS 浮窗", (_, _) => ToggleOverlay(deaths: true), "KanhaiSecondaryButton", compact: true);
        deathObsBtn.Margin = new Thickness(0, 0, 6, 0);
        var powerObsBtn = Action("弹出势力 OBS 浮窗", (_, _) => ToggleOverlay(deaths: false), "KanhaiSecondaryButton", compact: true);

        rightTools.Children.Add(thLabel);
        rightTools.Children.Add(_threshold);
        rightTools.Children.Add(deathObsBtn);
        rightTools.Children.Add(powerObsBtn);
        Grid.SetColumn(rightTools, 1);
        toolGrid.Children.Add(rightTools);
        toolbarCard.Child = toolGrid;

        DockPanel.SetDock(toolbarCard, Dock.Top);
        layout.Children.Add(toolbarCard);

        var cols = new Grid();
        cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var deathCard = CreateCard(margin: new Thickness(0));
        var deathBody = new DockPanel { LastChildFill = true };
        var deathTop = new StackPanel();
        deathTop.Children.Add(CardHeader("名将死亡统计", "范围：VAN 槽号 1–1000 历史武将 · 阈值自动保存，暂停后重启自动重算", "2s 轮询", "KanhaiDangerSoftBrush", "KanhaiDangerBrush"));

        var kpiGrid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        kpiGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        kpiGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        kpiGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        kpiGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        kpiGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var k1 = KpiCard("现有武将数", _kpiAlive, "KanhaiTealBrush");
        var k2 = KpiCard("死亡武将数", _kpiDead, "KanhaiDangerBrush");
        var k3 = KpiCard("死亡名单 (名将)", _kpiNotable, "KanhaiAccentBrush");
        Grid.SetColumn(k1, 0);
        Grid.SetColumn(k2, 2);
        Grid.SetColumn(k3, 4);
        kpiGrid.Children.Add(k1);
        kpiGrid.Children.Add(k2);
        kpiGrid.Children.Add(k3);
        deathTop.Children.Add(kpiGrid);
        _deathSummary.FontSize = 11.5;
        _deathSummary.Margin = new Thickness(0, 0, 0, 6);
        deathTop.Children.Add(_deathSummary);

        DockPanel.SetDock(deathTop, Dock.Top);
        deathBody.Children.Add(deathTop);
        deathBody.Children.Add(_deathGrid);
        deathCard.Child = deathBody;
        Grid.SetColumn(deathCard, 0);
        cols.Children.Add(deathCard);

        var forceCard = CreateCard(margin: new Thickness(0));
        var forceBody = new DockPanel { LastChildFill = true };
        var forceTop = new StackPanel();
        forceTop.Children.Add(CardHeader("势力情报 · 武将数 Top 10", "实时统计在位势力的拥有武将数与城市规模（可独立弹出 OBS 柱状图浮窗）", "Top 10", "KanhaiAccentSoftBrush", "KanhaiAccentBrush"));
        _forceSummary.FontSize = 11.5;
        _forceSummary.Margin = new Thickness(0, 0, 0, 6);
        forceTop.Children.Add(_forceSummary);

        DockPanel.SetDock(forceTop, Dock.Top);
        forceBody.Children.Add(forceTop);
        forceBody.Children.Add(_forceGrid);
        forceCard.Child = forceBody;
        Grid.SetColumn(forceCard, 2);
        cols.Children.Add(forceCard);

        layout.Children.Add(cols);
        return layout;
    }

    private void PersistThresholdIfValid()
    {
        if (int.TryParse(_threshold.Text, out int threshold) && threshold is >= 0 and <= 255 && threshold != _prefs.DeathThreshold)
        {
            _prefs = _prefs with { DeathThreshold = threshold };
            SavePrefs();
        }
    }

    private void ToggleOverlay(bool deaths)
    {
        if (deaths && _deathOverlay is { IsVisible: true }) { _deathOverlay.Activate(); return; }
        if (!deaths && _powerOverlay is { IsVisible: true }) { _powerOverlay.Activate(); return; }

        double width = deaths ? _prefs.DeathOverlayWidth : _prefs.PowerOverlayWidth;
        var overlay = new HelperObsOverlayWindow(
            deaths, width, _prefs.OverlayOpacity, _prefs.OverlayTopmost,
            () => _ = StartTrackingAsync(),
            () => { StopTracking(); SetStatus("已停止实时统计。"); },
            () => { StopTracking(); ClearData(); SetStatus("已清空实时看板统计。"); },
            (w, op, top) =>
            {
                _prefs = deaths
                    ? _prefs with { DeathOverlayWidth = w, OverlayOpacity = op, OverlayTopmost = top }
                    : _prefs with { PowerOverlayWidth = w, OverlayOpacity = op, OverlayTopmost = top };
                SavePrefs();
            });
        overlay.SetRunning(_timer.IsEnabled);
        overlay.Closed += (_, _) =>
        {
            if (deaths) _deathOverlay = null;
            else _powerOverlay = null;
        };
        if (deaths) _deathOverlay = overlay;
        else _powerOverlay = overlay;
        overlay.Show();
        SetStatus(deaths ? "已弹出名将死亡统计 OBS 浮窗（右键可调宽度/半透明/置顶）。" : "已弹出势力情报 Top 10 OBS 浮窗（右键可调宽度/半透明/置顶）。");
    }

    private void CloseOverlays()
    {
        _deathOverlay?.Close();
        _deathOverlay = null;
        _powerOverlay?.Close();
        _powerOverlay = null;
    }

    private async Task StartTrackingAsync()
    {
        StopTracking();
        if (!int.TryParse(_threshold.Text, out int threshold) || threshold is < 0 or > 255)
        {
            SetStatus("名将死亡阈值须为 0–255 的整数。");
            return;
        }
        PersistThresholdIfValid();
        SetTrackingBadge(true);
        _timer.Start();
        await TrackAsync();
    }

    private static Border KpiCard(string title, TextBlock valueBlock, string valueBrushKey)
    {
        var box = new Border
        {
            CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 8, 10, 8)
        };
        ThemeBrush.Bind(box, Border.BackgroundProperty, "KanhaiCardElevatedBrush");
        ThemeBrush.Bind(box, Border.BorderBrushProperty, "KanhaiBorderBrush");
        ThemeBrush.Bind(valueBlock, TextBlock.ForegroundProperty, valueBrushKey);

        var stack = new StackPanel();
        var label = new TextBlock { Text = title, FontSize = 11.5 };
        ThemeBrush.Bind(label, TextBlock.ForegroundProperty, "KanhaiTextSecondaryBrush");
        stack.Children.Add(label);
        valueBlock.Margin = new Thickness(0, 2, 0, 0);
        stack.Children.Add(valueBlock);
        box.Child = stack;
        return box;
    }

    private void SetTrackingBadge(bool running)
    {
        ThemeBrush.Bind(_trackBadge, Border.BackgroundProperty, running ? "KanhaiTealSoftBrush" : "KanhaiSubtleBgBrush");
        ThemeBrush.Bind(_trackBadgeText, TextBlock.ForegroundProperty, running ? "KanhaiTealBrush" : "KanhaiTextMutedBrush");
        _trackBadgeText.Text = running ? "● 统计中" : "○ 未启动";
        _deathOverlay?.SetRunning(running);
        _powerOverlay?.SetRunning(running);
    }

    private void StopTracking()
    {
        _timer.Stop();
        _trackingBattle = null;
        _trackingTurn = null;
        _trackingGeneration++;
        SetTrackingBadge(false);
    }

    private async Task TrackAsync()
    {
        if (!_timer.IsEnabled || _commands.IsBusy) return;
        long generation = _trackingGeneration;
        if (!int.TryParse(_threshold.Text, out int threshold) || threshold is < 0 or > 255)
        {
            SetStatus("名将死亡阈值须为 0–255 的整数。");
            StopTracking();
            return;
        }
        await _commands.ReadScopeAsync(_gamePath, game => game.LoadHelper106(), snapshot =>
        {
            if (!_timer.IsEnabled || generation != _trackingGeneration) return;
            if (_trackingBattle is { } expected && !SameHelperTrackingBattle(expected, snapshot.Battle, _trackingTurn, snapshot.Turn))
                throw new InvalidOperationException("战局已变化，统计已停止。请重新开始统计。");
            _trackingBattle = snapshot.Battle;
            _trackingTurn = snapshot.Turn;
            var people = snapshot.People.Select(person => person.Officer).ToArray();

            var all = Helper106Rules.Deaths(people);
            var notable = Helper106Rules.NotableDeaths(people, threshold).Select(officer => officer.Slot).ToHashSet();
            int remaining = people.Count(officer => officer.Slot <= 1000 && officer.Status is >= 1 and <= 8);
            _kpiAlive.Text = remaining.ToString();
            _kpiDead.Text = all.Length.ToString();
            _kpiNotable.Text = notable.Count.ToString();
            _deathSummary.Text = $"死亡名单 {notable.Count} 人 · 其他死亡 {all.Length - notable.Count} 人";
            var deathRows = all.OrderByDescending(officer => notable.Contains(officer.Slot))
                .Select(officer => new DeathRow(officer.Slot, officer.Name, officer.Leadership, officer.Strength,
                    notable.Contains(officer.Slot) ? "死亡名单" : "其他死亡")).ToArray();
            _deathGrid.ItemsSource = deathRows;
            _deathOverlay?.UpdateDeaths(remaining, all.Length, notable.Count,
                deathRows.Select(r => new HelperObsOverlayWindow.DeathOverlayItem(r.Name, r.Leadership, r.Strength, r.Group == "死亡名单")).ToArray());

            var live = snapshot.Forces.ToDictionary(force => force.Id);
            var ranks = Helper106Rules.TopForces(people.Where(officer => live.ContainsKey(officer.ForceId)));
            int maximum = ranks.Length == 0 ? 1 : ranks[0].Count;
            var forceRows = ranks.Select(rank => new ForceRank(live[rank.ForceId].Name, rank.Count,
                live[rank.ForceId].Cities, maximum)).ToArray();
            _forceGrid.ItemsSource = forceRows;
            _forceSummary.Text = $"当前在位势力排行，共显示前 {ranks.Length} 位。";
            _powerOverlay?.UpdatePowers(forceRows.Select((r, i) => new HelperObsOverlayWindow.PowerOverlayItem(i + 1, r.Name, r.Count, r.Maximum)).ToArray());

            SetStatus("实时看板运行中 · 上次更新 " + DateTime.Now.ToString("HH:mm:ss"));
        });
    }
}
