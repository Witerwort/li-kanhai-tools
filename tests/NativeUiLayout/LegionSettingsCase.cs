using LiKanhaiTools;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using TextBox = System.Windows.Controls.TextBox;
using TextBlock = System.Windows.Controls.TextBlock;

namespace NativeUiLayout;

internal static class LegionSettingsCase
{
    internal static void Run()
    {
        var seed = new LegionOptions(234, -8, 3, 48, 2, 4, false, false);
        var window = new LegionSettingsWindow(seed);
        Exception? failure = null;
        int checks = 0;
        void Check(bool result, string description)
        {
            if (!result)
                throw new InvalidOperationException(description);
            checks++;
        }

        RunCompactCard();

        window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            try
            {
                var inputs = Children<TextBox>(window).OrderBy(AutomationProperties.GetAutomationId).ToArray();
                Check(inputs.Length == 6, "六个数值输入各有独立标识");
                var player = (CheckBox)window.FindName("LegionAllowPlayerBox");
                var relations = (CheckBox)window.FindName("LegionRelationsBox");
                var error = (TextBlock)window.FindName("ErrorText");
                var confirm = (Button)window.FindName("LegionConfirmButton");
                var reset = (Button)window.FindName("LegionResetButton");
                Check(inputs.Select(x => int.Parse(x.Text, CultureInfo.InvariantCulture)).SequenceEqual(seed.Numbers())
                    && player.IsChecked == false && relations.IsChecked == false, "八项草稿初始回读");
                for (int i = 0; i < inputs.Length; i++)
                {
                    var field = LegionOptions.Fields[i];
                    string[] invalid = [(field.Min - 1).ToString(CultureInfo.InvariantCulture),
                        (field.Max + 1).ToString(CultureInfo.InvariantCulture), "", "1.5", "abc"];
                    foreach (var text in invalid)
                    {
                        inputs[i].Text = text;
                        confirm.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, confirm));
                        Check(window.Result is null && error.Text.Contains(field.Label),
                            "非法值保留窗口并定位 " + field.Label);
                    }
                    inputs[i].Text = seed.Numbers()[i].ToString(CultureInfo.InvariantCulture);
                }

                reset.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, reset));
                Check(inputs.Select(x => int.Parse(x.Text, CultureInfo.InvariantCulture))
                    .SequenceEqual(new LegionOptions().Numbers()) && player.IsChecked == true
                    && relations.IsChecked == true && window.Result is null, "恢复默认只改草稿");
                inputs[0].Text = "300";
                inputs[1].Text = "-20";
                relations.IsChecked = false;
                confirm.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, confirm));
            }
            catch (Exception error)
            {
                failure = error;
                window.Close();
            }
        }));

        bool? accepted = window.ShowDialog();
        if (failure is not null)
            throw new InvalidOperationException("军团叛乱窗口验证失败", failure);
        Check(accepted == true && window.Result == new LegionOptions(300, -20, Relations: false),
            "有效设置经确认回传");
        Console.WriteLine($"PASS legion-settings {checks} assertions");
    }

    internal static void RunCompactCard()
    {
        const System.Reflection.BindingFlags hidden = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var rules = new LegionOptions(234, -8, 3, 48, 2, 4, false, false);
        var applied = new LegionSettings(true, true, rules, Observe: true);
        var writes = new List<LegionSettings>();
        Action reload = () => { };
        var shell = new MainWindow(AppContext.BaseDirectory, _ => true,
            draft =>
            {
                writes.Add((LegionSettings)draft.GetType().GetProperty("Legion")!.GetValue(draft)!);
                return Task.FromResult("合成设置已保存");
            },
            () => false, () => false, () => { }, () => reload());
        void Check(bool result, string description)
        {
            if (!result)
                throw new InvalidOperationException(description);
        }
        try
        {
            var card = (FrameworkElement)shell.FindName("LegionCard");
            var toggle = (Wpf.Ui.Controls.ToggleSwitch)shell.FindName("LegionSwitch");
            var bind = typeof(MainWindow).GetMethod("BindLegion", hidden)!;
            var snapshot = typeof(MainWindow).GetMethod("SnapshotSettings", hidden)!;
            LegionSettings Draft()
            {
                var state = snapshot.Invoke(shell, [])!;
                return (LegionSettings)state.GetType().GetProperty("Legion")!.GetValue(state)!;
            }
            var metadataType = bind.GetParameters().Single().ParameterType;
            var constructor = metadataType.GetConstructors().Single(candidate =>
                candidate.GetParameters().FirstOrDefault()?.ParameterType == typeof(bool));
            var arguments = constructor.GetParameters().Select(parameter => parameter.HasDefaultValue
                ? parameter.DefaultValue : parameter.ParameterType == typeof(string) ? "" : (object)false).ToArray();
            var state = constructor.Invoke(arguments);
            metadataType.GetProperty("Legion")!.SetValue(state, applied);
            foreach (string flag in new[] { "SupportsLegion", "SupportsLegionHistory", "SupportsLegionObservation", "LegionNeedsMigration" })
                metadataType.GetProperty(flag)!.SetValue(state, true);
            reload = () =>
            {
                metadataType.GetProperty("Legion")!.SetValue(state, writes.Last());
                bind.Invoke(shell, [state]);
            };
            Check(!toggle.IsEnabled && toggle.IsChecked == false, "军团未选择目标时关闭且不可操作");
            bind.Invoke(shell, [state]);
            Check(toggle.IsEnabled && toggle.IsChecked == true && Draft() == applied && writes.Count == 0,
                "当前实装及全部不可见设置完整回读");
            foreach (var size in new[] { new Size(1280, 850), new Size(960, 650) })
            {
                var content = (FrameworkElement)shell.Content;
                content.Measure(size);
                content.Arrange(new Rect(size));
                content.UpdateLayout();
                var labels = Children<TextBlock>(card)
                    .Where(text => text.TemplatedParent is null)
                    .ToArray();
                Check(labels.Select(text => text.Text).SequenceEqual(["军团叛乱", "军团长可能率部自立，割据一方"]) &&
                    Children<CheckBox>(card).Count(box => box.TemplatedParent is null) == 0 &&
                    Children<Button>(card).Count(button => button.TemplatedParent is null) == 0 &&
                    card.ActualHeight is > 0 and <= 80 &&
                    labels[1].ActualHeight is > 0 and <= 34 && labels[1].ActualWidth > 0,
                    "军团卡在宽窄布局仅有标题、标准开关和一句静态说明");
                Console.WriteLine($"F01 Legion compact card={card.ActualWidth:F0}x{card.ActualHeight:F0}, description={labels[1].ActualHeight:F0}");
            }
            toggle.IsChecked = false;
            Check(Draft() == (applied with { Enabled = false }) && writes.Count == 0,
                "取消勾选只暂存，保留存档历史、自定义规则与观测");
            var save = Children<Button>((DependencyObject)shell.FindName("GamePage"))
                .Single(button => Equals(button.Content, "保存并应用"));
            save.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, save));
            shell.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
            Check(writes.SequenceEqual([applied with { Enabled = false }]) && Draft() == writes[0] &&
                toggle.IsEnabled && toggle.IsChecked == false,
                "真实保存入口收到全部隐藏值，保存后回读同一设置");
            toggle.IsChecked = true;
            Check(Draft() == applied, "重新勾选不重置三个隐藏选项");
            bind.Invoke(shell, [null]);
            Check(!toggle.IsEnabled && toggle.IsChecked == false && writes.Count == 1 &&
                Children<TextBlock>(card).Any(label => label.Text == "军团长可能率部自立，割据一方"),
                "取消目标后仍只有静态说明，无额外写入");
            Console.WriteLine("PASS legion compact card and hidden settings");
        }
        finally
        {
            typeof(MainWindow).GetField("_allowClose", hidden)!.SetValue(shell, true);
            shell.Close();
        }
    }

    private static IEnumerable<T> Children<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T value)
                yield return value;
            foreach (var nested in Children<T>(child))
                yield return nested;
        }
    }
}





