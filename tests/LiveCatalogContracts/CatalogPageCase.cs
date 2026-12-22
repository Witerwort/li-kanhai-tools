using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using LiKanhaiTools;
using R = LiKanhaiTools.Native.Game.NativeGameReader;
using Category = LiKanhaiTools.Native.Game.NativeGameReader.LiveCategory;

internal sealed class CatalogPageCase(string id, int ordinal, Category category, string name, string group)
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private readonly SyntheticSession session = new();
    private readonly R.LiveBattle battle = new(100 + ordinal, ordinal, 10, 20, 30, 40, 200);
    private UserControl page = null!;
    private int assertions;
    private int navigations;

    private T Field<T>(string key) => (T)page.GetType().GetField(key, Members)!.GetValue(page)!;
    private ListBox Records => Field<ListBox>("records");
    private Button Save => Field<Button>("save");
    private TextBlock Status => Field<TextBlock>("status");
    private Dictionary<string, Func<string>> Inputs => Field<Dictionary<string, Func<string>>>("inputs");

    private void Check(bool passed, string label)
    {
        if (!passed) throw new InvalidOperationException($"{id} {category} {label}");
        assertions++;
    }

    internal int Run()
    {
        var type = typeof(TacticMakerPage).Assembly.GetType("LiKanhaiTools.LiveRecordsPage", throwOnError: true)!;
        Func<ushort, Task> open = _ => { navigations++; return Task.CompletedTask; };
        page = (UserControl)Activator.CreateInstance(type, Members, null, [battle, open, session], null)!;
        var edit = new R.LiveRecordRow(category, ordinal, name + "甲", ordinal, 0,
            [new("兵力", "123", 1), new("势力", "77", 2) { Choices = [new(1, "一"), new(2, "二")] }]);
        var view = new R.LiveRecordRow(category, ordinal + 100, name + "乙", ordinal + 100, 0,
            [new("只读", "保留内容")]);

        SwitchToCase(edit, view);
        CheckEditor(edit);
        if (category is Category.Trait or Category.RegisteredTrait) CheckProtectedEffects();
        CheckReadOnly(view);
        CheckRejectedResults(edit);
        Check(session.ProcessIds.All(pid => pid == battle.ProcessId), "all reads target the synthetic battle");
        Check(session.ForbiddenCalls == 0, "no writes or external game access");
        Check(navigations == 0, "no officer navigation");
        Check(!page.IsLoaded && Application.Current.Windows.Count == 0, "detached controls");
        return assertions;
    }

    private Button[] Buttons(string bar) => Field<WrapPanel>(bar).Children.Cast<Button>().ToArray();

    private static void Click(Button button) =>
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));

    private void SwitchToCase(R.LiveRecordRow edit, R.LiveRecordRow view)
    {
        var modules = Field<Array>("modules");
        Check(modules.Length == 31, "catalog size");
        var module = modules.GetValue(ordinal - 1)!;
        Check(Equals(module.GetType().GetProperty("Category")!.GetValue(module), category), "category and order");
        Check(Equals(module.GetType().GetProperty("Name")!.GetValue(module), name), "catalog label");
        Check(Equals(module.GetType().GetProperty("Group")!.GetValue(module), group), "catalog group");
        Check(Buttons("groupBar").Length == 5, "group count");
        Click(Buttons("groupBar").Single(button => Equals(button.Content, group)));
        if (ReferenceEquals(Field<object>("activeModule"), module))
            Click(Buttons("moduleBar").First(button => !Equals(button.Content, name)));
        Check(!ReferenceEquals(Field<object>("activeModule"), module), "different starting module");

        int previous = session.ProcessIds.Count;
        session.Rows = [edit, view];
        Click(Buttons("moduleBar").Single(button => Equals(button.Content, name)));
        Check(session.ProcessIds.Count == previous + 1, "one read on switch");
        Check(ReferenceEquals(Field<object>("activeModule"), module), "active category");
        Check(ReferenceEquals(Field<R.LiveBattle>("battle"), battle), "current battle");
        Check(session.Captured.Contains(module, ReferenceEqualityComparer.Instance), "read captures selected module");
        Check(session.Captured.Contains(page, ReferenceEqualityComparer.Instance), "read captures battle owner");
        Check(Equals(Buttons("groupBar").Single(b => b.FontWeight == FontWeights.Bold).Content, group), "highlight group");
        Check(Equals(Buttons("moduleBar").Single(b => b.FontWeight == FontWeights.Bold).Content, name), "highlight category");
        Check(Field<TextBlock>("tableTitle").Text == name.Split('·')[^1].Trim(), "table heading");
        Check(Status.Text == $"已读取 2 条{name}记录。修改后可应用到当前战局。", "loaded state");
        Check(Records.Items.Count == 2, "only supplied records");
        Check(ReferenceEquals(Records.Items[1], view), "second row identity");
    }

    private IEnumerable<UIElement> Editors() =>
        Field<StackPanel>("fields").Children.OfType<UniformGrid>()
            .SelectMany(grid => grid.Children.OfType<StackPanel>())
            .SelectMany(panel => panel.Children.Cast<UIElement>());

    private void CheckProtectedEffects()
    {
        var blocked = Field<HashSet<byte>>("protectedEffects");
        blocked.Add(52);
        var guard = page.GetType().GetMethod("UnconfirmedEffectChanged", Members)!;
        foreach (var key in new[] { "效果 1", "效果 2" })
        {
            string number = key + " 数值";
            bool Reject(string before, string after, string value)
            {
                var row = new R.LiveRecordRow(category, 1, "合成", 1, 0,
                    [new(key, before, 1), new(number, "7", 2)]);
                var values = new Dictionary<string, string> { [key] = after, [number] = value };
                return (bool)guard.Invoke(page, [row, values])!;
            }
            Check(Reject("1", "52", "7"), "dynamic candidate rejected");
            Check(Reject("52", "52", "8"), "dynamic value protected");
            Check(!Reject("52", "52", "7"), "unchanged protected value");
            Check(Reject("1", "41", "7"), "legacy protected");
            Check(!Reject("1", "1", "8"), "native field available");
        }
        blocked.Clear();
    }

    private void CheckEditor(R.LiveRecordRow edit)
    {
        Check(ReferenceEquals(Records.SelectedItem, edit), "first row selected");
        Check(Save.IsEnabled, "editable state");
        Check(Inputs.Count == 2, "editable field count");
        var text = Editors().OfType<TextBox>().Single();
        var choice = Editors().OfType<ComboBox>().Single();
        Check(text.Text == "123", "numeric field");
        Check(choice.SelectedItem is R.LiveRecordOption { Id: 77 }, "unknown option retained");
        Check(Field<Button>("openOfficer").Visibility ==
            (category == Category.RegisteredOfficer ? Visibility.Visible : Visibility.Collapsed), "officer link");
        text.Text = "456";
        choice.SelectedIndex = 2;
        Check(Inputs["兵力"]() == "456", "text input binding");
        Check(Inputs["势力"]() == "2", "choice input binding");
    }

    private void CheckReadOnly(R.LiveRecordRow view)
    {
        Records.SelectedIndex = 1;
        Check(ReferenceEquals(Records.SelectedItem, view), "second row selected");
        Check(!Save.IsEnabled, "read-only state");
        Check(Inputs.Count == 0, "previous inputs removed");
        Check(!Editors().Any(control => control is TextBox or ComboBox), "no stale editors");
        Check(Editors().OfType<TextBlock>().Any(block => block.Text == "保留内容"), "read-only value");
        Field<TextBox>("search").Text = " 甲 ";
        Check(Records.Items.Count == 1 && Records.SelectedIndex == 0 && Save.IsEnabled, "filter and reselect");
        Field<TextBox>("search").Clear();
    }

    private void CheckRejectedResults(R.LiveRecordRow edit)
    {
        var refresh = ((DockPanel)page.Content).Children.OfType<WrapPanel>()
            .SelectMany(panel => panel.Children.OfType<Button>()).Single(b => Equals(b.Content, "重新读取"));
        int before = session.ProcessIds.Count;
        var other = category == Category.City ? Category.Army : Category.City;
        session.Rows = [edit, edit with { Category = other, Id = 999 }];
        Click(refresh);
        Check(session.ProcessIds.Count == before + 1, "mixed-category response received");
        Check(Records.Items.Count == 0 && Records.SelectedItem is null, "mixed categories rejected");
        Check(Status.Text == "读取的战局数据表类别不符，请重新读取当前表。" &&
            !Save.IsEnabled && Inputs.Count == 0, "mixed results rejected with current error");

        session.Rows = [edit];
        session.BeforeReply = () =>
        {
            var activate = page.GetType().GetMethod("Activate", Members)!;
            activate.Invoke(page, [false]);
            activate.Invoke(page, [true]);
        };
        Click(refresh);
        Check(session.ProcessIds.Count == before + 2, "invalidated request issued");
        Check(session.Invalidations == 1, "deactivated and reactivated during read");
        Check(Records.Items.Count == 0 && Records.SelectedItem is null, "stale rows discarded");
        Check(!Save.IsEnabled && Inputs.Count == 0 && Status.Text.Length == 0, "stale editor discarded");
        Click(refresh);
        Check(session.ProcessIds.Count == before + 3 && ReferenceEquals(Records.SelectedItem, edit),
            "fresh request accepted after invalidation");
        Check(Save.IsEnabled && Inputs.Count == 2, "fresh editor restored");
    }

    private sealed class SyntheticSession : ILiveSession<R>
    {
        internal List<int> ProcessIds { get; } = [];
        internal R.LiveRecordRow[] Rows { get; set; } = [];
        internal Action? BeforeReply { get; set; }
        internal object?[] Captured { get; private set; } = [];
        internal int Invalidations { get; private set; }
        internal int ForbiddenCalls { get; private set; }

        public Task<T> ReadAsync<T>(int processId, Func<R, T> read)
        {
            // Inspect only the closure references. Never construct a reader or execute the supplied delegate.
            ProcessIds.Add(processId);
            var target = read.Target!;
            Captured = target.GetType().GetFields(Members).Select(field => field.GetValue(target)).ToArray();
            if (BeforeReply is { } invalidate)
            {
                BeforeReply = null;
                invalidate();
                Invalidations++;
            }
            return Task.FromResult((T)(object)Rows);
        }

        public Task<T> WriteAsync<T>(int processId, Func<R, T> write) => Reject<T>();
        public Task<T> ForGameAsync<T>(string preferredExe, bool writable, Func<R, T> apply) => Reject<T>();

        private Task<T> Reject<T>()
        {
            ForbiddenCalls++;
            throw new InvalidOperationException("Unexpected game access");
        }
    }
}
