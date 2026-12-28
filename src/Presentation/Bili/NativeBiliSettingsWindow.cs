using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LiKanhaiTools.Native.Compatibility;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using ComboBox = System.Windows.Controls.ComboBox;
using Control = System.Windows.Controls.Control;
using FontFamily = System.Windows.Media.FontFamily;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using MessageBox = System.Windows.MessageBox;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using Orientation = System.Windows.Controls.Orientation;
using Panel = System.Windows.Controls.Panel;
using TextBox = System.Windows.Controls.TextBox;

namespace LiKanhaiTools.Native;

/// <summary>Edit the existing Python assistant's settings.json in the native UI.</summary>
internal sealed class NativeBiliSettingsWindow : Window
{
    private static readonly (string Key, string Label)[] FeatureLabels =
    [
        ("officer", "武将所在地、五维与关系网查询"),
        ("record", "战绩弹幕查询"),
        ("troops", "增加兵力"),
        ("gold", "增加金钱"),
        ("food", "增加粮草"),
    ];

    private static readonly string[] FontChoices =
    ["Microsoft YaHei UI", "Microsoft YaHei", "SimHei", "KaiTi", "FangSong", "SimSun", "Segoe UI"];

    private readonly LegacySettingsReader.BiliSettings _original;
    private readonly Dictionary<string, CheckBox> _features = new(StringComparer.Ordinal);
    private readonly TextBox _troops;
    private readonly TextBox _gold;
    private readonly TextBox _food;
    private readonly TextBox _troopCooldown;
    private readonly TextBox _goldCooldown;
    private readonly TextBox _foodCooldown;
    private readonly CheckBox _cooldownEnabled;
    private readonly TextBox _database;
    private readonly TextBox _campaign;
    private readonly ComboBox _mode;
    private readonly ComboBox _overlayLayout;
    private readonly TextBox _overlayVerticalRules;
    private readonly TextBox _overlayVerticalBackgroundColor;
    private readonly Slider _overlayVerticalBackgroundOpacity;
    private readonly ComboBox _duration;
    private readonly TextBox _width;
    private readonly TextBox _height;
    private readonly ComboBox _font;
    private readonly TextBox _headerSize;
    private readonly TextBox _resultSize;
    private readonly TextBox _rows;
    private readonly TextBox _topGap;
    private readonly TextBox _lineGap;
    private readonly CheckBox _twoColumns;
    private readonly TextBox _headerColor;
    private readonly TextBox _resultColor;

    internal LegacySettingsReader.BiliSettings? Result { get; private set; }

    internal NativeBiliSettingsWindow(LegacySettingsReader.BiliSettings current)
    {
        _original = current;
        var rootStack = CreateShell();

        // 卡片 1：弹幕功能总开关
        var featCard = CardSection(rootStack, "弹幕功能", "控制观众可触发的查询与城池资源指令");
        var featWrap = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
        foreach (var (key, label) in FeatureLabels)
        {
            var check = new CheckBox
            {
                Content = label,
                IsChecked = BiliTargets.Feature(_original.Features, key),
                Margin = new Thickness(0, 4, 20, 6),
                FontSize = 13
            };
            _features[key] = check;
            featWrap.Children.Add(check);
        }
        featCard.Children.Add(featWrap);

        // 卡片 2：城市资源与冷却
        var resCard = CardSection(rootStack, "城市资源与冷却", "分别设定每次加兵、加钱、加粮的数量与独立冷却秒数");
        var headings = Row(resCard, "资源项");
        var h1 = new TextBlock { Text = "增加数量", Width = 120, FontWeight = FontWeights.SemiBold, FontSize = 12 };
        var h2 = new TextBlock { Text = "冷却（秒）", Width = 120, FontWeight = FontWeights.SemiBold, FontSize = 12 };
        ThemeBrush.Bind(h1, TextBlock.ForegroundProperty, "KanhaiTextSecondaryBrush");
        ThemeBrush.Bind(h2, TextBlock.ForegroundProperty, "KanhaiTextSecondaryBrush");
        headings.Children.Add(h1);
        headings.Children.Add(h2);

        (_troops, _troopCooldown) = ResourceRow(resCard, "加兵", "兵力", "Troop", _original.TroopAmount,
            _original.CooldownSecondsFor("troops"));
        (_gold, _goldCooldown) = ResourceRow(resCard, "加钱", "金钱", "Gold", _original.GoldAmount,
            _original.CooldownSecondsFor("gold"));
        (_food, _foodCooldown) = ResourceRow(resCard, "加粮", "粮草", "Food", _original.FoodAmount,
            _original.CooldownSecondsFor("food"));

        var preset = new Button { Content = "常用预设：30 / 10 / 20 秒", Padding = new Thickness(10, 4, 10, 4), MinHeight = 28 };
        ThemeBrush.ApplyStyle(preset, "KanhaiSecondaryButton");
        System.Windows.Automation.AutomationProperties.SetAutomationId(preset, "BiliCooldownPreset");
        preset.Click += (_, _) => { _troopCooldown.Text = "30"; _goldCooldown.Text = "10"; _foodCooldown.Text = "20"; };
        Row(resCard, "冷却示例").Children.Add(preset);

        _cooldownEnabled = new CheckBox
        {
            Content = "启用城市冷却", IsChecked = _original.CooldownEnabled,
            Margin = new Thickness(0, 6, 0, 2), FontSize = 13
        };
        resCard.Children.Add(_cooldownEnabled);
        resCard.Children.Add(Hint("数量 1–100000，冷却 0–86400 整秒。填 0 清除该项计时，关闭总开关并保存会清除全部计时。"));

        // 卡片 3：战绩弹幕查询
        var recCard = CardSection(rootStack, "战绩弹幕查询", "留空时自动查找最新战绩数据库与最新存档（只读）");
        var databaseRow = Row(recCard, "战绩数据库");
        _database = new TextBox { Text = _original.DatabasePath, MinWidth = 310, MinHeight = 30, VerticalContentAlignment = VerticalAlignment.Center };
        StyleInput(_database);
        AddDatabaseBrowser(databaseRow);
        _campaign = Text(recCard, "存档名称", _original.Campaign);

        // 卡片 4：悬浮字幕外观与布局
        var ovCard = CardSection(rootStack, "悬浮字幕", "调整捕获模式、横版／竖向长条布局、字号、间距与配色");
        _mode = Choice(ovCard, "窗口模式",
            ["桌面透明悬浮", "直播姬透明捕获", "直播姬实底捕获"], _original.Overlay.Mode);
        _overlayLayout = Choice(ovCard, "字幕布局", ["原有布局", "竖向长条"], _original.Overlay.Layout);
        System.Windows.Automation.AutomationProperties.SetAutomationId(_overlayLayout, "BiliOverlayLayout");
        _overlayVerticalRules = Text(ovCard, "竖条补充规则", _original.Overlay.VerticalRules);
        _overlayVerticalRules.AcceptsReturn = true;
        _overlayVerticalRules.TextWrapping = TextWrapping.Wrap;
        _overlayVerticalRules.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        _overlayVerticalRules.Height = 72;
        _overlayVerticalRules.MaxLength = 2048;
        System.Windows.Automation.AutomationProperties.SetAutomationId(_overlayVerticalRules, "BiliOverlayVerticalRules");

        _overlayVerticalBackgroundColor = ColorRow(ovCard, "竖条背景颜色", _original.Overlay.VerticalBackgroundColor);
        System.Windows.Automation.AutomationProperties.SetAutomationId(_overlayVerticalBackgroundColor, "BiliOverlayVerticalBackgroundColor");
        _overlayVerticalBackgroundOpacity = new Slider
        {
            Minimum = 0, Maximum = 100, TickFrequency = 1, IsSnapToTickEnabled = true, Width = 170,
            Value = _original.Overlay.VerticalBackgroundOpacity,
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(_overlayVerticalBackgroundOpacity, "BiliOverlayVerticalBackgroundOpacity");
        System.Windows.Automation.AutomationProperties.SetName(_overlayVerticalBackgroundOpacity, "竖条背景不透明度");
        var opacityRow = Row(ovCard, "竖条背景不透明度");
        var opacityPercent = new TextBlock
        {
            Text = $"{_overlayVerticalBackgroundOpacity.Value:0}%", Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        _overlayVerticalBackgroundOpacity.ValueChanged += (_, e) => opacityPercent.Text = $"{e.NewValue:0}%";
        opacityRow.Children.Add(_overlayVerticalBackgroundOpacity);
        opacityRow.Children.Add(opacityPercent);
        ovCard.Children.Add(Hint("0% 透明，100% 实色；文字始终清晰。拖动竖条中间分隔条可调比例，拖动右下角可调尺寸。"));

        _duration = Choice(ovCard, "结果停留",
            ["15秒", "30秒", "45秒", "1分钟"], _original.Overlay.DurationSeconds switch
            { 15 => "15秒", 45 => "45秒", 60 => "1分钟", _ => "30秒" });
        _width = Text(ovCard, "横版宽度（像素）", _original.Overlay.Width.ToString(CultureInfo.InvariantCulture));
        _height = Text(ovCard, "横版高度（像素）", _original.Overlay.Height.ToString(CultureInfo.InvariantCulture));
        _font = Choice(ovCard, "字体", FontChoices.Prepend(_original.Overlay.Font).Distinct().ToArray(),
            _original.Overlay.Font);
        _font.IsEditable = true;
        _headerSize = Text(ovCard, "提示字号", _original.Overlay.HeaderSize.ToString(CultureInfo.InvariantCulture));
        _resultSize = Text(ovCard, "结果字号", _original.Overlay.ResultSize.ToString(CultureInfo.InvariantCulture));
        _rows = Text(ovCard, "显示行数", _original.Overlay.Rows.ToString(CultureInfo.InvariantCulture));
        _topGap = Text(ovCard, "提示与结果间距", _original.Overlay.TopGap.ToString(CultureInfo.InvariantCulture));
        _lineGap = Text(ovCard, "结果行距", _original.Overlay.LineGap.ToString(CultureInfo.InvariantCulture));
        _twoColumns = new CheckBox
        {
            Content = "分两栏显示", IsChecked = _original.Overlay.Columns == 2,
            Margin = new Thickness(0, 6, 0, 6), FontSize = 13
        };
        ovCard.Children.Add(_twoColumns);
        _headerColor = ColorRow(ovCard, "提示颜色", _original.Overlay.HeaderColor);
        _resultColor = ColorRow(ovCard, "结果颜色", _original.Overlay.ResultColor);
        ovCard.Children.Add(Hint("颜色使用 #RRGGBB 格式；大小与间距保存后在下次打开字幕时生效。"));
    }

    private StackPanel CreateShell()
    {
        Title = "弹幕功能设置";
        Width = 720;
        Height = Math.Min(780, Math.Max(340, SystemParameters.WorkArea.Height - 36));
        MinWidth = 600;
        MinHeight = Math.Min(580, Height);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        FontFamily = new FontFamily("Microsoft YaHei UI");
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        ThemeBrush.ThemeWindow(this);

        var root = new DockPanel { LastChildFill = true, Margin = new Thickness(18, 14, 18, 14) };
        Content = root;

        var titleStack = new StackPanel { Margin = new Thickness(2, 0, 0, 12) };
        var h = new TextBlock { Text = "弹幕功能与字幕设置", FontSize = 20, FontWeight = FontWeights.Bold };
        ThemeBrush.Bind(h, TextBlock.ForegroundProperty, "KanhaiTextBrush");
        var sub = new TextBlock { Text = "保存后自动生效并写入配置文件，保留原有未知字段", FontSize = 12, Margin = new Thickness(0, 2, 0, 0) };
        ThemeBrush.Bind(sub, TextBlock.ForegroundProperty, "KanhaiTextSecondaryBrush");
        titleStack.Children.Add(h);
        titleStack.Children.Add(sub);
        DockPanel.SetDock(titleStack, Dock.Top);
        root.Children.Add(titleStack);

        var footerBorder = new Border
        {
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(0, 12, 0, 0),
            Margin = new Thickness(0, 10, 0, 0)
        };
        ThemeBrush.Bind(footerBorder, Border.BorderBrushProperty, "KanhaiBorderBrush");
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "取消", Width = 88, Margin = new Thickness(0, 0, 8, 0) };
        ThemeBrush.ApplyStyle(cancel, "KanhaiSecondaryButton");
        cancel.Click += (_, _) => Close();
        buttons.Children.Add(cancel);
        var save = new Button { Content = "保存设置", Width = 104 };
        ThemeBrush.ApplyStyle(save, "KanhaiPrimaryButton");
        save.Click += (_, _) => Save();
        buttons.Children.Add(save);
        footerBorder.Child = buttons;
        DockPanel.SetDock(footerBorder, Dock.Bottom);
        root.Children.Add(footerBorder);

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 6, 0) };
        root.Children.Add(scroll);
        var body = new StackPanel();
        scroll.Content = body;
        return body;
    }

    private static StackPanel CardSection(Panel parent, string title, string subtitle)
    {
        var card = NativeBiliPreview.ClassicalCard(padding: new Thickness(16, 13, 16, 13), margin: new Thickness(0, 0, 0, 12));
        var inner = new StackPanel();
        inner.Children.Add(NativeBiliPreview.ClassicalHeading(title, subtitle));
        card.Child = inner;
        parent.Children.Add(card);
        return inner;
    }

    private static void StyleInput(Control control)
    {
        ThemeBrush.Bind(control, Control.BackgroundProperty, "KanhaiInputBgBrush");
        ThemeBrush.Bind(control, Control.ForegroundProperty, "KanhaiTextBrush");
        ThemeBrush.Bind(control, Control.BorderBrushProperty, "KanhaiBorderBrush");
    }

    private void AddDatabaseBrowser(StackPanel databaseRow)
    {
        databaseRow.Children.Add(_database);
        var browse = new Button { Content = "浏览…", Margin = new Thickness(8, 0, 0, 0), MinHeight = 30 };
        ThemeBrush.ApplyStyle(browse, "KanhaiSecondaryButton");
        browse.Click += (_, _) =>
        {
            var picker = new OpenFileDialog
            {
                Title = "选择战绩数据库", Filter = "SQLite 数据库 (*.sqlite3)|*.sqlite3|所有文件 (*.*)|*.*",
            };
            if (picker.ShowDialog(this) == true) _database.Text = picker.FileName;
        };
        databaseRow.Children.Add(browse);
    }

    private void Save()
    {
        try
        {
            string database = _database.Text.Trim();
            var overlay = new LegacySettingsReader.LegacyOverlaySettings(
                _mode.SelectedItem?.ToString() ?? "桌面透明悬浮",
                BiliInput.Seconds(_duration.SelectedItem?.ToString()),
                BiliInput.Width(_width.Text), BiliInput.Height(_height.Text),
                BiliInput.Font(_font.Text),
                BiliInput.HeaderSize(_headerSize.Text), BiliInput.ResultSize(_resultSize.Text),
                BiliInput.Color(_headerColor.Text, "提示颜色"), BiliInput.Color(_resultColor.Text, "结果颜色"),
                BiliInput.Rows(_rows.Text), BiliInput.TopGap(_topGap.Text),
                BiliInput.LineGap(_lineGap.Text), _twoColumns.IsChecked == true ? 2 : 1)
            {
                Layout = _overlayLayout.SelectedItem as string ?? "原有布局",
                VerticalRules = _overlayVerticalRules.Text.Trim(),
                VerticalWidth = _original.Overlay.VerticalWidth,
                VerticalHeight = _original.Overlay.VerticalHeight,
                VerticalBackgroundColor = BiliInput.Color(_overlayVerticalBackgroundColor.Text, "竖条背景颜色"),
                VerticalBackgroundOpacity = (int)Math.Round(_overlayVerticalBackgroundOpacity.Value),
                VerticalSplitPercent = _original.Overlay.VerticalSplitPercent,
            };
            var features = new Dictionary<string, bool>(_original.Features, StringComparer.Ordinal);
            foreach (var (key, check) in _features) features[key] = check.IsChecked == true;
            var settings = _original with
            {
                TroopAmount = BiliInput.Amount(_troops.Text, "每次增加兵力"),
                GoldAmount = BiliInput.Amount(_gold.Text, "每次增加金钱"),
                FoodAmount = BiliInput.Amount(_food.Text, "每次增加粮草"),
                TroopCooldownSeconds = BiliInput.CooldownSeconds(_troopCooldown.Text),
                GoldCooldownSeconds = BiliInput.CooldownSeconds(_goldCooldown.Text),
                FoodCooldownSeconds = BiliInput.CooldownSeconds(_foodCooldown.Text),
                CooldownEnabled = _cooldownEnabled.IsChecked == true,
                DatabasePath = database,
                Campaign = _campaign.Text.Trim(),
                Features = features,
                Overlay = overlay,
                CityCooldowns = _cooldownEnabled.IsChecked == true
                    ? _original.CityCooldowns : new Dictionary<string, double>(),
            };
            Result = settings;
            DialogResult = true;
        }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException
            or System.Text.Json.JsonException)
        {
            MessageBox.Show(this, error.Message, "设置未保存", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static TextBlock Hint(string text)
    {
        var hint = new TextBlock
        {
            Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 11.5,
            Margin = new Thickness(0, 4, 0, 4),
        };
        ThemeBrush.Bind(hint, TextBlock.ForegroundProperty, "KanhaiTextMutedBrush");
        return hint;
    }

    private static StackPanel Row(Panel parent, string label)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 5) };
        var lbl = new TextBlock { Text = label, Width = 148, VerticalAlignment = VerticalAlignment.Center, FontSize = 13 };
        ThemeBrush.Bind(lbl, TextBlock.ForegroundProperty, "KanhaiTextSecondaryBrush");
        row.Children.Add(lbl);
        parent.Children.Add(row);
        return row;
    }

    private static TextBox Text(Panel parent, string label, string value)
    {
        var field = new TextBox { Text = value, Width = 240, MinHeight = 30, VerticalContentAlignment = VerticalAlignment.Center };
        StyleInput(field);
        Row(parent, label).Children.Add(field);
        return field;
    }

    private static (TextBox Amount, TextBox Cooldown) ResourceRow(Panel parent, string label, string resource,
        string key, int amount, int seconds)
    {
        var row = Row(parent, label);
        var quantity = new TextBox
        {
            Width = 104, MinHeight = 30, Margin = new Thickness(0, 0, 16, 0),
            VerticalContentAlignment = VerticalAlignment.Center,
            Text = amount.ToString(CultureInfo.InvariantCulture)
        };
        var cooldown = new TextBox
        {
            Width = 104, MinHeight = 30,
            VerticalContentAlignment = VerticalAlignment.Center,
            Text = seconds.ToString(CultureInfo.InvariantCulture)
        };
        StyleInput(quantity);
        StyleInput(cooldown);
        System.Windows.Automation.AutomationProperties.SetName(quantity, $"每次增加{resource}");
        System.Windows.Automation.AutomationProperties.SetName(cooldown, $"{label}冷却（秒）");
        System.Windows.Automation.AutomationProperties.SetAutomationId(quantity, $"Bili{key}Amount");
        System.Windows.Automation.AutomationProperties.SetAutomationId(cooldown, $"Bili{key}CooldownSeconds");
        row.Children.Add(quantity);
        row.Children.Add(cooldown);
        return (quantity, cooldown);
    }

    private static ComboBox Choice(Panel parent, string label, string[] choices, string selected)
    {
        var combo = new ComboBox
        {
            Width = 240, MinHeight = 30, ItemsSource = choices, IsEditable = false,
            SelectedItem = selected, VerticalContentAlignment = VerticalAlignment.Center
        };
        Row(parent, label).Children.Add(combo);
        return combo;
    }

    private static TextBox ColorRow(Panel parent, string label, string value)
    {
        var row = Row(parent, label);
        var field = new TextBox { Text = value, Width = 132, MinHeight = 30, VerticalContentAlignment = VerticalAlignment.Center };
        StyleInput(field);
        row.Children.Add(field);
        var picker = new Button { Content = "选择…", Margin = new Thickness(8, 0, 0, 0), MinHeight = 30 };
        ThemeBrush.ApplyStyle(picker, "KanhaiSecondaryButton");
        picker.Click += (_, _) =>
        {
            using var dialog = new System.Windows.Forms.ColorDialog { FullOpen = true };
            try { dialog.Color = System.Drawing.ColorTranslator.FromHtml(field.Text.Trim()); }
            catch (Exception) { dialog.Color = System.Drawing.Color.White; }
            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                field.Text = $"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}";
        };
        row.Children.Add(picker);
        return field;
    }
}
