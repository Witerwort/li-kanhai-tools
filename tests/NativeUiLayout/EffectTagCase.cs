using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using LiKanhaiTools;

namespace NativeUiLayout;

internal static class EffectTagCase
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly string[] BattleChoices =
        ["受击反弹兵损", "限制单段兵损", "兵力越少伤害越高", "受击损兵提高攻军", "普攻概率削减敌主将体力",
         "战法概率追加半威力伤害", "所受战法兵损转给其他敌军", "己方击破敌军后增伤", "部分兵损转为敌军士气损失",
         "被击破时使周围敌军混乱"];

    private static bool ChoicesMatch(ComboBox box, params string[] legacy) =>
        box.Items.Cast<object>().Select(o => (string)o.GetType().GetProperty("Name")!.GetValue(o)!)
            .SequenceEqual(legacy.Concat(BattleChoices));

    public static void Run(string output)
    {
        string root = Path.GetFullPath(output);
        for (var dir = new DirectoryInfo(root); dir != null; dir = dir.Parent)
            if (!dir.Exists || dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Expected a real fixture directory");
        if (Directory.EnumerateFileSystemEntries(root).Any()) throw new IOException("Output must be empty");
        var ctor = typeof(MainWindow).GetConstructors(Hidden).Single(c => c.GetParameters().Length == 8);
        var window = (MainWindow)ctor.Invoke([root,
            (Func<Task<(string?, bool)>>)(() => throw new InvalidOperationException("update")),
            (Func<string, int>)(_ => throw new InvalidOperationException("prompt")),
            (Action<string>)(_ => throw new InvalidOperationException("ignore")), (Func<bool>)(() => false),
            (Func<string, IProgress<int>, CancellationToken, Task<string>>)((_, _, _) => throw new InvalidOperationException("prepare")),
            (Action<string>)(_ => throw new InvalidOperationException("handoff")),
            (Action<string>)(_ => throw new InvalidOperationException("update error"))]);
        FieldInfo Field(string name) => typeof(MainWindow).GetField(name, Hidden)!;
        var source = Field("_source");
        source.SetValue(window, source.FieldType.GetConstructor(Hidden, null, [typeof(bool)], null)!.Invoke([true]));
        var bind = typeof(MainWindow).GetMethod("BindPersonalityEffects", Hidden)!;
        var type = bind.GetParameters().Single().ParameterType;
        var panel = (StackPanel)window.FindName("EffectPanel");
        var issue = (TextBlock)window.FindName("EffectIssue");
        void Bind(bool hasExe)
        {
            var availability = Activator.CreateInstance(type)!;
            type.GetProperty("HasExe")!.SetValue(availability, hasExe);
            type.GetProperty("Detail")!.SetValue(availability, "主程序版本不匹配");
            bind.Invoke(window, [availability]);
        }
        Bind(false);
        Require(!panel.IsEnabled && issue.Text.Contains("选择"), "no program selected");
        Bind(true);
        Require(panel.IsEnabled && string.IsNullOrEmpty(issue.Text), "selected host without a known version");
        var refs = Field("_effectSources");
        var fake = refs.FieldType.GetConstructors(Hidden).Single().Invoke([root, Path.Combine(root, "fixture"), Array.Empty<string>()]);
        var names = Enumerable.Range(0, 119).Select(i => $"占用{i}").ToArray();
        foreach (int i in new[] { 40, 41, 42, 51, 52, 89, 104, 105 }) names[i] = "";
        refs.FieldType.GetProperty("Table", BindingFlags.Public | Hidden)!.SetValue(fake, Array.AsReadOnly(names));
        refs.SetValue(window, fake);
        var rows = (System.Collections.IList)refs.FieldType.GetField("rows", Hidden)!.GetValue(fake)!;
        var row = rows.GetType().GetGenericArguments().Single();
        void Occupy(byte id) => rows.Add(Activator.CreateInstance(row, id, "自建", 128, "样例", 2, 0));
        rows.Add(Activator.CreateInstance(row, (byte)40, "固定", 128, "旧值", 2, 1));
        int refreshes = 0;
        Field("_refreshEffects").SetValue(window, (Func<Task>)(() =>
        {
            refreshes++;
            return Task.CompletedTask;
        }));
        try
        {
            window.ShowActivated = false;
            window.Show();
            Pump();
            var state = Field("_exeState").GetValue(window)!;
            var applied = Field("_appliedEffects");
            var effects = state.GetType().GetProperty("Effects")!;
            var detail = state.GetType().GetProperty("Detail")!;
            effects.SetValue(state, Enum.ToObject(effects.PropertyType, 8));
            detail.SetValue(state, "已应用个性效果补丁；缺少原版备份，无法继续切换。");
            Bind(true);
            Pump();
            Require(applied.GetValue(window) == null && !panel.IsEnabled &&
                !string.IsNullOrEmpty(issue.Text) && issue.IsVisible &&
                !((WrapPanel)window.FindName("EffectTags")).Children.OfType<Grid>().Any(),
                "unverified flags publish no F08 bindings and do not imply 041");
            var offline = state.GetType().GetProperty("RecognizedLayout")!;
            var empty = applied.FieldType.GetProperty("Empty")!.GetValue(null)!;
            var with = empty.GetType().GetMethod("With")!;
            var key = with.GetParameters()[1].ParameterType;
            var layout = with.Invoke(empty, [(byte)41, Enum.Parse(key, "TacticDamageReduction")])!;
            offline.SetValue(state, layout);
            detail.SetValue(state, "离线模板，只读。");
            Bind(true);
            Pump();
            Require(!panel.IsEnabled && Equals(applied.GetValue(window), layout) &&
                ((WrapPanel)window.FindName("EffectTags")).Children.OfType<Grid>().Count() == 1 &&
                issue.Text.Contains("只读"), "recognized offline layout remains visible and read only");
            offline.SetValue(state, null);
            effects.SetValue(state, Enum.ToObject(effects.PropertyType, 0));
            detail.SetValue(state, "");
            var upgrade = state.GetType().GetProperty("TraitTextUpgrade")!;
            var period = state.GetType().GetProperty("TraitPeriodUpgrade")!;
            upgrade.SetValue(state, true);
            period.SetValue(state, true);
            Bind(true);
            Pump();
            Require(panel.IsEnabled && issue.IsVisible && issue.Text.Contains("退出游戏") &&
                issue.Text.Contains("保存并应用") && issue.Text.Contains("无需解绑") && issue.Text.Contains("按旬") &&
                !((Button)window.FindName("EffectUndo")).IsEnabled, "legacy text upgrade without changing bindings");
            period.SetValue(state, false);
            Bind(true);
            Pump();
            Require(issue.IsVisible && issue.Text.Contains("每次普攻损兵") && issue.Text.Contains("保存并应用") &&
                !issue.Text.Contains("按旬"), "KHB3 upgrade only prompts about stamina");
            upgrade.SetValue(state, false);
            var native = state.GetType().GetProperty("NativeEffects", Hidden | BindingFlags.Public)!;
            native.SetValue(state, Enum.ToObject(native.PropertyType, 7));
            Bind(true);
            refs.SetValue(window, fake);
            Pump();
            var notice = (TextBlock)window.FindName("NativeEffectNotice");
            Require(panel.IsEnabled && notice.IsVisible && notice.Text.Contains("射程") &&
                !notice.Text.Contains("2.7") && !notice.Text.Contains("2.8"), "native effects explained without version");
            var create = (Button)window.FindName("EffectAdd");
            create.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, create));
            Pump();
            var number = (ComboBox)window.FindName("EffectNumber");
            var actions = (ComboBox)window.FindName("EffectBehavior");
            number.SelectedItem = "051";
            Require(actions.IsEnabled && ChoicesMatch(actions, "战法减伤", "受普攻使攻击者混乱"),
                "only unoccupied behaviors offered");
            actions.SelectedIndex = 2 + 3;
            Pump();
            Require(actions.ToolTip is string stacks && stacks.Contains("本旬") && !stacks.Contains("当日") &&
                stacks.Contains("4 层") && stacks.Contains("只计一次") && stacks.Contains("换旬清零"),
                "ten-day attack stacks and multi-hit limits");
            actions.SelectedIndex = 2 + 4;
            Pump();
            Require(actions.ToolTip is string cut && cut.Contains("1～99") && cut.Contains("100～9999") &&
                cut.Contains("00 必定") && cut.Contains("250") && !cut.Contains("每日"), "stamina probability encoding on demand");
            var stage = (Button)window.FindName("StageButton");
            var cancel = ((Panel)stage.Parent).Children.OfType<Button>().Single(b => Equals(b.Content, "取消"));
            cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, cancel));
            native.SetValue(state, Enum.ToObject(native.PropertyType, 0));
            Bind(true);
            refs.SetValue(window, fake);
            Pump();
            Require(!notice.IsVisible, "clear native notice after source change");
            Exercise(window, Occupy, () => ReferenceEquals(refs.GetValue(window), fake) &&
                Field("_rosterSource").GetValue(window) is null);
            Require(refreshes >= 3, "refresh existing sources");
            Field("_refreshEffects").SetValue(window, (Func<Task>)(() => Task.FromException(new IOException("来源变化"))));
            var add = (Button)window.FindName("EffectAdd");
            add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, add));
            Pump();
            var failure = (TextBlock)window.FindName("EffectIssue");
            Require(failure.IsVisible && failure.ActualHeight > 0 && failure.Text.Contains("来源变化"),
                "stale source error visible");
            Require(refs.GetValue(window) == null && !((FrameworkElement)window.FindName("EffectForm")).IsVisible &&
                !((Button)window.FindName("EffectUndo")).IsEnabled, "source change invalidates choices");
        }
        finally
        {
            if (window.IsVisible) window.Close();
            Pump();
        }
        Require(!window.IsVisible && Application.Current.Windows.Count == 0, "closed");
        Console.WriteLine("PASS effect-tags 1");
        Console.WriteLine("PASS B-E2E-01: effect-tags");
    }

    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static void Require(bool ok, string detail)
    {
        if (!ok) throw new InvalidOperationException(detail);
        Console.WriteLine("PASS " + detail);
    }

    private static void Exercise(MainWindow window, Action<byte> occupy, Func<bool> isolated)
    {
        var tags = (WrapPanel)window.FindName("EffectTags");
        var add = (Button)window.FindName("EffectAdd");
        var undo = (Button)window.FindName("EffectUndo");
        var number = (ComboBox)window.FindName("EffectNumber");
        var behavior = (ComboBox)window.FindName("EffectBehavior");
        var stage = (Button)window.FindName("StageButton");
        var panel = (StackPanel)window.FindName("EffectPanel");
        var issue = (TextBlock)window.FindName("EffectIssue");
        var form = (StackPanel)window.FindName("EffectForm");
        var group = (Panel)panel.Parent;
        Require(group.Children.OfType<TextBlock>().Any(label => label.Text == "个性效果") &&
            group.Children.OfType<TextBlock>().All(label => !label.Text.Contains("2.7 个性效果")), "unversioned effect title");
        Require(new[] { "EffectSlotSummary", "EffectStatus", "EffectReferences", "ReferenceSummary" }
            .All(key => window.FindName(key) == null), "compact section removes summaries and occupancy");
        Require(group.Children.OfType<TextBlock>().All(label => !label.Text.Contains("空槽按当前目录")) &&
            form.Children.OfType<TextBlock>().Count() == 0, "no permanent note or hint row");
        void Compact()
        {
            Pump();
            var host = (ScrollViewer)issue.Parent;
            Require(string.IsNullOrEmpty(issue.Text) && host.Visibility == Visibility.Collapsed &&
                host.DesiredSize.Height == 0, "no normal issue or blank row");
        }
        Compact();
        void Click(Button button)
        {
            button.BringIntoView();
            Pump();
            Require(isolated() && button.IsEnabled && button.IsVisible, "isolated click " + button.Content);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
            Pump();
        }
        Button Tag(byte id, bool remove = false)
        {
            var grid = tags.Children.OfType<Grid>().Single();
            var item = grid.Children.OfType<Button>().Single(b => Equals(b.Content, "×") == remove);
            Require(Equals(item.Tag, id) && item.Focusable && (remove ?
                item.HorizontalAlignment == HorizontalAlignment.Right && item.VerticalAlignment == VerticalAlignment.Top :
                item.Content.ToString()!.Contains(id.ToString("D3"))), "tag " + id);
            return item;
        }
        void Select(string slot)
        {
            if (tags.Children.Count == 1)
                Require(Equals(number.SelectedItem, "040") && number.Items.Count == 8 && behavior.IsEnabled &&
                    behavior.SelectedIndex == -1 && !stage.IsEnabled, "auto slot without effect");
            else Require(number.SelectedIndex == -1 && !behavior.IsEnabled && !stage.IsEnabled, "fresh choices");
            number.SelectedItem = slot;
            Require(number.SelectedIndex >= 0 && behavior.IsEnabled && behavior.SelectedIndex == -1 &&
                ChoicesMatch(behavior, "百分比减伤", "战法减伤", "受普攻使攻击者混乱", "普攻削士气", "射程增加") &&
                !stage.IsEnabled, "slot first " + slot);
            Compact();
            behavior.SelectedIndex = 1;
            Compact();
            Require(behavior.ToolTip is string hint && hint.Contains("30"), "selected value hint on demand");
            Require(stage.IsEnabled, "confirm available");
        }
        Click(add);
        Compact();
        Require(number.Items.Cast<string>().SequenceEqual(new[] { "040", "041", "042", "051", "052", "089", "104", "105" }),
            "detected slots offered");
        Select("051");
        Click(stage);
        Click(Tag(51));
        Select("104");
        Click(stage);
        Click(Tag(104, true));
        Require(tags.Children.Count == 1 && tags.Children.Contains(add), "deleted");
        Click(undo);
        Click(Tag(104));
        Select("051");
        Click(((Panel)stage.Parent).Children.OfType<Button>().Single(b => Equals(b.Content, "取消")));
        Tag(104);
        Click(undo);
        Tag(51);
        Click(undo);
        Require(!undo.IsEnabled && tags.Children.Count == 1, "clean draft");
        var cancel = ((Panel)stage.Parent).Children.OfType<Button>().Single(b => Equals(b.Content, "取消"));
        occupy(40);
        occupy(52);
        Click(add);
        Compact();
        Require(!number.Items.Contains("052") && number.Items.Contains("104"), "pending source refresh");
        Require(Equals(number.SelectedItem, "041") && number.Items.Count == 6 &&
            behavior.SelectedIndex == -1 && !stage.IsEnabled, "skip occupied first slot");
        Click(cancel);
        foreach (byte id in new byte[] { 41, 42, 51, 89, 104, 105 }) occupy(id);
        Click(add);
        Require(number.Items.Count == 0 && number.SelectedIndex == -1 && !stage.IsEnabled &&
            issue.IsVisible && issue.ActualHeight > 0 && !string.IsNullOrWhiteSpace(issue.Text), "exhausted slots");
        Click(cancel);
        Compact();
        Require(!undo.IsEnabled && tags.Children.Count == 1, "cancel leaves clean draft");
    }
}
