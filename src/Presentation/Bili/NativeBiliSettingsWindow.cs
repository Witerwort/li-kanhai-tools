using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LiKanhaiTools.Native.Compatibility;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using ComboBox = System.Windows.Controls.ComboBox;
using Orientation = System.Windows.Controls.Orientation;
using Panel = System.Windows.Controls.Panel;
using Color = System.Windows.Media.Color;
using Brushes = System.Windows.Media.Brushes;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using MessageBox = System.Windows.MessageBox;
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
    private readonly TextBox _cooldown;
    private readonly CheckBox _cooldownEnabled;
    private readonly TextBox _database;
    private readonly TextBox _campaign;
    private readonly ComboBox _mode;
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
        var body = CreateBody();
        _troops = Text(body, "每次增加兵力", _original.TroopAmount.ToString(CultureInfo.InvariantCulture));
        _gold = Text(body, "每次增加金钱", _original.GoldAmount.ToString(CultureInfo.InvariantCulture));
        _food = Text(body, "每次增加粮草", _original.FoodAmount.ToString(CultureInfo.InvariantCulture));
        _cooldown = Text(body, "每城每项冷却（分钟）", _original.CooldownMinutes.ToString(CultureInfo.InvariantCulture));
        _cooldownEnabled = new CheckBox
        {
            Content = "启用城市冷却", IsChecked = _original.CooldownEnabled,
            Margin = new Thickness(0, 6, 0, 2),
        };
        body.Children.Add(_cooldownEnabled);
        body.Children.Add(Hint("关闭城市冷却并保存后，会清除已保存的城市冷却计时。"));

        Section(body, "战绩弹幕查询");
        var databaseRow = Row(body, "战绩数据库");
        _database = new TextBox { Text = _original.DatabasePath, MinWidth = 310 };
        AddDatabaseBrowser(databaseRow);
        _campaign = Text(body, "存档名称", _original.Campaign);
        body.Children.Add(Hint("数据库留空时沿用自动查找；存档名留空时查询最新存档。战绩查询只读。"));

        Section(body, "悬浮字幕");
        _mode = Choice(body, "窗口模式",
            ["桌面透明悬浮", "直播姬透明捕获", "直播姬实底捕获"], _original.Overlay.Mode);
        _duration = Choice(body, "结果停留",
            ["15秒", "30秒", "45秒", "1分钟"], _original.Overlay.DurationSeconds switch
            { 15 => "15秒", 45 => "45秒", 60 => "1分钟", _ => "30秒" });
        _width = Text(body, "字幕宽度（像素）", _original.Overlay.Width.ToString(CultureInfo.InvariantCulture));
        _height = Text(body, "字幕高度（像素）", _original.Overlay.Height.ToString(CultureInfo.InvariantCulture));
        _font = Choice(body, "字体", FontChoices.Prepend(_original.Overlay.Font).Distinct().ToArray(),
            _original.Overlay.Font);
        _font.IsEditable = true;
        _headerSize = Text(body, "提示字号", _original.Overlay.HeaderSize.ToString(CultureInfo.InvariantCulture));
        _resultSize = Text(body, "结果字号", _original.Overlay.ResultSize.ToString(CultureInfo.InvariantCulture));
        _rows = Text(body, "显示行数", _original.Overlay.Rows.ToString(CultureInfo.InvariantCulture));
        _topGap = Text(body, "提示与结果间距", _original.Overlay.TopGap.ToString(CultureInfo.InvariantCulture));
        _lineGap = Text(body, "结果行距", _original.Overlay.LineGap.ToString(CultureInfo.InvariantCulture));
        _twoColumns = new CheckBox
        {
            Content = "分两栏显示", IsChecked = _original.Overlay.Columns == 2,
            Margin = new Thickness(0, 6, 0, 6),
        };
        body.Children.Add(_twoColumns);
        _headerColor = ColorRow(body, "提示颜色", _original.Overlay.HeaderColor);
        _resultColor = ColorRow(body, "结果颜色", _original.Overlay.ResultColor);
        body.Children.Add(Hint("颜色使用 #RRGGBB 格式；大小与间距保存后在下次打开字幕时应用。"));
    }

    private StackPanel CreateBody()
    {
        Title = "弹幕功能设置";
        Width = 670;
        Height = 760;
        MinWidth = 570;
        MinHeight = 570;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ThemeBrush.ThemeWindow(this);

        var root = new DockPanel { LastChildFill = true, Margin = new Thickness(18) };
        Content = root;
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0),
        };
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        var cancel = new Button { Content = "取消", Width = 82, Margin = new Thickness(0, 0, 8, 0) };
        ThemeBrush.ApplyStyle(cancel, "KanhaiSecondaryButton");
        cancel.Click += (_, _) => Close();
        buttons.Children.Add(cancel);
        var save = new Button { Content = "保存设置", Width = 100 };
        ThemeBrush.ApplyStyle(save, "KanhaiPrimaryButton");
        save.Click += (_, _) => Save();
        buttons.Children.Add(save);

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        root.Children.Add(scroll);
        var body = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
        scroll.Content = body;
        AddFeatureChecks(body);
        Section(body, "城市资源与冷却");
        return body;
    }

    private void AddFeatureChecks(StackPanel body)
    {
        Section(body, "弹幕功能");
        foreach (var (key, label) in FeatureLabels)
        {
            var check = new CheckBox
            {
                Content = label,
                IsChecked = BiliTargets.Feature(_original.Features, key),
                Margin = new Thickness(0, 2, 0, 6),
            };
            _features[key] = check;
            body.Children.Add(check);
        }
    }

    private void AddDatabaseBrowser(StackPanel databaseRow)
    {
        databaseRow.Children.Add(_database);
        var browse = new Button { Content = "浏览…", Margin = new Thickness(8, 0, 0, 0) };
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
                BiliInput.LineGap(_lineGap.Text), _twoColumns.IsChecked == true ? 2 : 1);
            var features = new Dictionary<string, bool>(_original.Features, StringComparer.Ordinal);
            foreach (var (key, check) in _features) features[key] = check.IsChecked == true;
            var settings = _original with
            {
                TroopAmount = BiliInput.Amount(_troops.Text, "每次增加兵力"),
                GoldAmount = BiliInput.Amount(_gold.Text, "每次增加金钱"),
                FoodAmount = BiliInput.Amount(_food.Text, "每次增加粮草"),
                CooldownMinutes = BiliInput.Minutes(_cooldown.Text),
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

    private static void Section(Panel parent, string title)
    {
        var heading = new TextBlock
        {
            Text = title, FontSize = 17, FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 16, 0, 8),
        };
        ThemeBrush.Bind(heading, TextBlock.ForegroundProperty, "KanhaiAccentBrush");
        parent.Children.Add(heading);
    }

    private static TextBlock Hint(string text)
    {
        var hint = new TextBlock
        {
            Text = text, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 3, 0, 5),
        };
        ThemeBrush.Bind(hint, TextBlock.ForegroundProperty, "KanhaiTextSecondaryBrush");
        return hint;
    }

    private static StackPanel Row(Panel parent, string label)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 4) };
        row.Children.Add(new TextBlock { Text = label, Width = 165, VerticalAlignment = VerticalAlignment.Center });
        parent.Children.Add(row);
        return row;
    }

    private static TextBox Text(Panel parent, string label, string value)
    {
        var field = new TextBox { Text = value, Width = 230, VerticalContentAlignment = VerticalAlignment.Center };
        Row(parent, label).Children.Add(field);
        return field;
    }

    private static ComboBox Choice(Panel parent, string label, string[] choices, string selected)
    {
        var combo = new ComboBox { Width = 230, ItemsSource = choices, IsEditable = false,
            SelectedItem = selected };
        Row(parent, label).Children.Add(combo);
        return combo;
    }

    private static TextBox ColorRow(Panel parent, string label, string value)
    {
        var row = Row(parent, label);
        var field = new TextBox { Text = value, Width = 125 };
        row.Children.Add(field);
        var picker = new Button { Content = "选择…", Margin = new Thickness(8, 0, 0, 0) };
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
