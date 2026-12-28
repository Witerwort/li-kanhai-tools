using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using LiKanhaiTools.Native.Game;
using Button = System.Windows.Controls.Button;
using ComboBox = System.Windows.Controls.ComboBox;
using TextBox = System.Windows.Controls.TextBox;

namespace LiKanhaiTools;

internal sealed partial class EntertainmentPage
{
    private const string RebirthHelp = "只处理启用后由本局战绩核实的战死或阵斩。到期后原武将在普通城市成为在野，每人每局至多一次。";
    private readonly BattlefieldRebirthSession _rebirth = DesktopServices.CreateRebirth();
    private readonly TextBlock _rebirthStatus = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 7, 0, 7) };
    private readonly DispatcherTimer _rebirthTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private Task? _rebirthWork;
    private Task? _rebirthPause;
    private bool _rebirthClosing;
    internal bool RebirthBusy => _rebirthWork != null || _rebirthPause != null;

    private sealed record RebirthRow(int Id, string Name, string Cause, string From, string Due, string State, string Notice);

    private FrameworkElement CreateRebirthSection()
    {
        var box = new StackPanel();
        box.Children.Add(new TextBlock
        {
            Text = RebirthHelp + " 请先开启战绩监控。只保存设置，关闭工具会清空本次排期。",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8)
        });
        var waitMode = new ComboBox { Width = 115, ItemsSource = new[] { "固定等待", "随机区间" }, SelectedIndex = 1 };
        bool settingsEdited = false, loadingSettings = false;
        AutomationProperties.SetAutomationId(waitMode, "BattlefieldRebirthWaitMode");
        var minimumYears = Number("等待下限年数", 0);
        var minimumMonths = Number("等待下限月数", 1);
        var maximumYears = Number("等待上限年数", 5);
        var maximumMonths = Number("等待上限月数", 0);
        var waitRow = new WrapPanel
        {
            Children = { waitMode, Caption("等待"), minimumYears, Caption("年"), minimumMonths, Caption("月") }
        };
        var maximum = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            Children = { Caption("至"), maximumYears, Caption("年"), maximumMonths, Caption("月") }
        };
        waitRow.Children.Add(maximum);
        waitMode.SelectionChanged += (_, _) => maximum.Visibility = waitMode.SelectedIndex == 0 ? Visibility.Collapsed : Visibility.Visible;
        box.Children.Add(waitRow);

        var editor = new StackPanel();
        var random = CreateSharedRandomControls(editor, () => new OfficerRandomOptions(), allowEmpty: true);
        var clear = new Button { Content = "全部保留原值", Margin = new Thickness(0, 3, 0, 4) };
        clear.Click += (_, _) => random.Fill(new OfficerRandomOptions());
        editor.Children.Add(clear);
        var advanced = new Expander { Header = "重抽项目与高级设置", Content = editor, Margin = new Thickness(0, 7, 0, 7) };
        AutomationProperties.SetAutomationId(advanced, "BattlefieldRebirthRandomOptions");
        box.Children.Add(advanced);

        var queue = new DataGrid
        {
            AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false, CanUserDeleteRows = false,
            EnableRowVirtualization = true, SelectionMode = DataGridSelectionMode.Single, MaxHeight = 285
        };
        AutomationProperties.SetAutomationId(queue, "BattlefieldRebirthQueue");
        AddColumn(queue, "武将 ID", nameof(RebirthRow.Id), 68, .7);
        AddColumn(queue, "武将", nameof(RebirthRow.Name), 82, 1.0);
        AddColumn(queue, "依据", nameof(RebirthRow.Cause), 74, .8);
        AddColumn(queue, "阵亡月", nameof(RebirthRow.From), 95, 1.1);
        AddColumn(queue, "到期月", nameof(RebirthRow.Due), 95, 1.1);
        AddColumn(queue, "状态", nameof(RebirthRow.State), 78, .9);
        AddColumn(queue, "记录", nameof(RebirthRow.Notice), 150, 2.2);

        var enable = new Button { Content = "启用阵亡重生", Margin = new Thickness(0, 4, 8, 0) };
        var pause = new Button { Content = "暂停", Margin = new Thickness(0, 4, 8, 0) };
        var read = new Button { Content = "读取本局设置", Margin = new Thickness(0, 4, 8, 0) };
        var save = new Button { Content = "保存重生设置", Margin = new Thickness(0, 4, 8, 0) };
        ThemeBrush.ApplyStyle(enable, "KanhaiPrimaryButton");
        AutomationProperties.SetAutomationId(enable, "BattlefieldRebirthEnable");
        AutomationProperties.SetAutomationId(pause, "BattlefieldRebirthPause");
        enable.Click += async (_, _) =>
        {
            if (RebirthBusy) return;
            _rebirthClosing = false;
            await RunAsync(async () =>
            {
                string path = configuredGameExe();
                if (!settingsEdited) Fill(await _rebirth.ReadOptionsAsync(path));
                await _rebirth.StartAsync(path, ReadSettings());
                settingsEdited = false;
            });
        };
        pause.Click += async (_, _) =>
        {
            if (_rebirthPause != null) return;
            _rebirthTimer.Stop();
            _rebirthPause = _rebirth.PauseAsync();
            Display();
            try { await _rebirthPause; }
            finally { _rebirthPause = null; Display(); }
        };
        save.Click += async (_, _) => await RunAsync(async () =>
        {
            await _rebirth.SaveOptionsAsync(configuredGameExe(), ReadSettings());
            settingsEdited = false;
        });
        read.Click += async (_, _) => await RunAsync(async () => Fill(await _rebirth.ReadOptionsAsync(configuredGameExe())));
        box.Children.Add(new WrapPanel { Children = { enable, pause, read, save } });
        box.Children.Add(_rebirthStatus);
        box.Children.Add(ConfigureGrid(queue, 285));
        void MarkEdited() { if (!loadingSettings) settingsEdited = true; }
        RoutedEventHandler changed = (_, args) =>
        {
            if (args.OriginalSource is System.Windows.Controls.CheckBox) MarkEdited();
        };
        box.AddHandler(TextBox.TextChangedEvent, new TextChangedEventHandler((_, _) => MarkEdited()));
        box.AddHandler(Selector.SelectionChangedEvent, new SelectionChangedEventHandler((_, args) =>
        {
            if (args.OriginalSource is ComboBox) MarkEdited();
        }));
        box.AddHandler(ToggleButton.CheckedEvent, changed);
        box.AddHandler(ToggleButton.UncheckedEvent, changed);
        Fill(RebirthSettings.Default);
        Display();

        _rebirthTimer.Tick += async (_, _) =>
        {
            if (RebirthBusy || !_rebirth.View.Running) return;
            _rebirthWork = _rebirth.ObserveAsync(configuredGameExe());
            try { await _rebirthWork; }
            finally { _rebirthWork = null; Display(); }
        };
        var frame = Section("阵亡重生", box, false, RebirthHelp);
        AutomationProperties.SetAutomationId(frame.Child, "BattlefieldRebirthSection");
        return frame;

        static TextBox Number(string label, int value)
        {
            var field = new TextBox { Width = 54, Text = value.ToString(), MaxLength = 3 };
            AutomationProperties.SetName(field, label);
            return field;
        }

        RebirthSettings ReadSettings()
        {
            int Parse(TextBox value) => int.TryParse(value.Text, out int number) ? number :
                throw new InvalidDataException($"{AutomationProperties.GetName(value)}须填写整数。");
            int min = RebirthRules.Months(Parse(minimumYears), Parse(minimumMonths));
            int max = waitMode.SelectedIndex == 0 ? min : RebirthRules.Months(Parse(maximumYears), Parse(maximumMonths));
            var settings = new RebirthSettings(new(min, max), random.Read().Options);
            settings.Validate();
            return settings;
        }

        void Fill(RebirthSettings settings)
        {
            loadingSettings = true;
            try
            {
                var delay = settings.Delay;
                waitMode.SelectedIndex = delay.MinimumMonths == delay.MaximumMonths ? 0 : 1;
                minimumYears.Text = (delay.MinimumMonths / 12).ToString();
                minimumMonths.Text = (delay.MinimumMonths % 12).ToString();
                maximumYears.Text = (delay.MaximumMonths / 12).ToString();
                maximumMonths.Text = (delay.MaximumMonths % 12).ToString();
                random.Fill(settings.Options);
                settingsEdited = false;
            }
            finally { loadingSettings = false; }
        }

        async Task RunAsync(Func<Task> action)
        {
            if (RebirthBusy) return;
            string? error = null;
            try
            {
                _rebirthWork = action();
                await _rebirthWork;
            }
            catch (Exception issue) when (issue is not OutOfMemoryException) { error = issue.Message; }
            finally { _rebirthWork = null; Display(); }
            if (error != null) _rebirthStatus.Text = error;
        }

        void Display()
        {
            var view = _rebirth.View;
            if (view.Running && _rebirthPause == null && !_rebirthClosing) _rebirthTimer.Start();
            else _rebirthTimer.Stop();
            enable.IsEnabled = !view.Running && !RebirthBusy;
            pause.IsEnabled = view.Running && _rebirthPause == null;
            enable.Content = view.Running ? "阵亡重生已启用" : view.Entries.Length == 0 ? "启用阵亡重生" : "启用或恢复阵亡重生";
            _rebirthStatus.Text = _rebirthPause != null ? "正在暂停 · 等待当前校验或结算安全结束。" : view.Status;
            queue.ItemsSource = view.Entries.OrderBy(item => item.Due.Index).ThenBy(item => item.Death.OfficerId).Select(item =>
                new RebirthRow(item.Death.OfficerId, item.Name, item.Death.DuelSlain ? "阵斩" : "战死", item.Death.Month.ToString(), item.Due.ToString(),
                    item.State switch
                    {
                        RebirthState.Pending when item.RetryTurn.HasValue => "挂起",
                        RebirthState.Pending => "待重生", RebirthState.Applying => "待核对",
                        RebirthState.Completed => "已重生", RebirthState.Cancelled => "已取消", _ => "结果不确定"
                    }, item.City is int city ? $"{item.Notice} · {NativeGameReader.DefaultCityName(city)}" : item.Notice)).ToArray();
        }
    }

    internal async Task CloseRebirthAsync()
    {
        _rebirthClosing = true;
        _rebirthTimer.Stop();
        await (_rebirthPause ?? _rebirth.PauseAsync());
    }
}
