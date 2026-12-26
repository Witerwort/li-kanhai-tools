using System.Buffers.Binary;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using QuhaiSharedEditor;
using Choice = LiKanhaiTools.RosterPage.Choice;
using ComboBox = System.Windows.Controls.ComboBox;
using Control = System.Windows.Controls.Control;
using TextBox = System.Windows.Controls.TextBox;
using Point = System.Windows.Point;

namespace LiKanhaiTools;

internal sealed class RosterEditDialog : System.Windows.Controls.UserControl
{
    private StackPanel fields = new();
    private readonly System.Windows.Controls.TabControl sections = new();
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
    private readonly List<Func<Action<byte[]>>> changes = [];
    private readonly RosterEdits edits = new();
    private readonly List<ComboBox> personalityPickers = [];
    private readonly RosterDocument document;
    private readonly OfficerLayout _layout;
    internal Func<bool>? CanSubmit { get; init; }
    private Func<Func<byte[], byte[]>>? writeHeart;
    private int? resetCommon;

    public RosterEditDialog(RosterDocument document, RosterEntry entry, bool isNew, Choice[] personalities, Choice[] people, byte[] shared, Action saved, Action reset)
    {
        this.document = document;
        _layout = new OfficerLayout(document.Kind == RosterKind.CustomOfficer, entry.Offset, isNew, document.Kind == RosterKind.CommonOfficer);
        var body = new DockPanel { Margin = new Thickness(8, 8, 8, 0) };
        var footer = new StackPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        var actions = new WrapPanel();
        var save = RosterPage.CreateButton("保存到文件", () => Save(saved));
        ThemeBrush.ApplyStyle(save, "KanhaiPrimaryButton");
        var cancel = RosterPage.CreateButton("还原表单", reset);
        ThemeBrush.ApplyStyle(cancel, "KanhaiSecondaryButton");
        actions.Children.Add(save);
        actions.Children.Add(cancel);
        if (document.IsOverridden(entry.Id))
            actions.Children.Add(RosterPage.CreateButton("还原通用设置", () =>
            {
                resetCommon = entry.Id;
                IsDirty = true;
                sections.IsEnabled = false;
                status.Text = $"保存后将移除 {entry.Label} 的账号覆盖，各剧本恢复使用各自的设定。点「还原表单」可取消。";
            }));
        footer.Children.Add(status);
        footer.Children.Add(actions);
        body.Children.Add(footer);
        body.Children.Add(sections);
        Content = body;

        AddBasicSection(personalities, shared);
        AddPersonalSection(entry, people);
        AddAdvancedSection(people);
        if (_layout.New) changes.Add(() => RosterEdits.NewOfficer(entry.Offset, entry.Id));
        if (!_layout.Common) changes.Add(() => data => document.RequireOfficerName(data, entry.Offset));
        if (_layout.Common) status.Text = entry.Detail + " · " + entry.Label + "。保存只更新当前账号，不改参考剧本。";
        else if (_layout.Custom) status.Text = "五维保存范围 0–255";
    }

    private void AddBasicSection(Choice[] personalities, byte[] shared)
    {
        Section("基本");
        Group("姓名与人物");
        if (!_layout.Common)
        {
            TextField("姓");
            TextField("名");
            TextField("字");
        }
        ChoiceInput("性别", [new(0, "男"), new(1, "女")]);
        TypeField();
        Group("能力");
        AbilityFields(OfficerLayout.Abilities.ToArray());
        Group("个性");
        SlotFields("个性", personalities, personalityPickers);

        Group("主义与政策", right: true);
        ChoiceInput("主义", RosterPage.Doctrines);
        ChoiceInput("政策", RosterPage.PolicyChoices(shared));
        NumericField("施政等级");
        Group("战法", right: true);
        Choice[] tactics = [new(0, "无"), .. RosterResources.Tactics(shared).Select(t => new Choice(t.Id, t.Name))];
        SlotFields("战法", tactics);
        Group("阵型", right: true);
        FormationField(_layout["阵型"].Offset, _layout.New);
    }

    private void AddPersonalSection(RosterEntry entry, Choice[] people)
    {
        Section("个人");
        Group("生平与相性");
        NumericField("头像资源 ID");
        NumericField("相性");
        NumericField("生年");
        NumericField("卒年");
        if (_layout.Has("登场年")) NumericField("登场年");
        Group("人物关系");
        ChoiceInput("父亲", people);
        ChoiceInput("母亲", people);
        ChoiceInput("配偶", people);
        RelationGroup("亲爱武将", people);
        RelationGroup("厌恶武将", people);
        if (_layout.Common) return;
        Group("内心", right: true);
        if (_layout.Custom) AddCustomHeart(entry.Id);
        else
        {
            var heart = _layout["内心"];
            for (int i = 0; i < heart.Count; i++)
            {
                int offset = heart.Slot(i);
                short original = unchecked((short)document.ReadWord(offset));
                var grade = HeartGrade(RosterDocument.HeartNames[i], original);
                changes.Add(() => RosterEdits.HeartGrade(offset, SelectedHeart(grade, original)));
            }
        }
    }

    private void AddAdvancedSection(Choice[] people)
    {
        if (_layout.Common)
        {
            Group("家族关系", right: true);
            NumericField("家族／血缘组");
            NumericField("结义组编号");
            return;
        }
        Section(_layout.Custom ? "列传与高级" : "高级");
        if (_layout.Custom)
        {
            Group("列传");
            TextField("列传", multiline: true);
            Group("家族与导入设置", right: true);
            NumericField("家族／血缘组");
            NumericField("结义组编号");
            ChoiceInput("导入相性参考", people).ToolTip =
                "通过游戏导入武将文件时，部分导入流程可取该武将的相性。通常生效的是「个人」中的相性。";
            NumericField("记录格式版本");
        }
        else
        {
            Group("剧本身份");
            NumericField("家族组");
            NumericField("结义组编号");
            NumericField("身份码");
            NumericField("所属势力 ID");
            NumericField("所在城市 ID");
            NumericField("官职 ID");
            NumericField("忠诚字段");
            TextField("拼音名");
        }
    }

    public bool IsDirty { get; private set; }

    private void RelationGroup(string title, Choice[] people)
    {
        var field = _layout[title];
        int capacity = field.Count;
        int[] original = Enumerable.Range(0, capacity).Select(i => (int)document.ReadWord(field.Slot(i)))
            .Where(id => id != 0).ToArray();
        var known = people.Select(choice => choice.Id).ToHashSet();
        Choice[] options = [.. people, .. original.Distinct().Where(id => !known.Contains(id))
            .Select(id => new Choice(id, "存档原值"))];
        var names = options.ToDictionary(choice => choice.Id, choice => choice.Name);
        int[] selected = original;
        var summary = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(3, 3, 0, 8) };
        void ShowSelection() => summary.Text = selected.Length == 0 ? "无" :
            string.Join("、", selected.Select(id => $"{id:D4} {names[id]}"));
        fields.Children.Add(RosterPage.CreateButton($"选择{title}…", () =>
        {
            var picker = new RosterRelationsPicker(title, options, selected, capacity) { Owner = Window.GetWindow(this) };
            if (picker.ShowDialog() != true) return;
            int[] updated = picker.SelectedIds;
            if (selected.AsSpan().SequenceEqual(updated)) return;
            selected = updated;
            IsDirty = true;
            ShowSelection();
        }));
        fields.Children.Add(summary);
        ShowSelection();
        changes.Add(() => RosterEdits.Relations(field.Offset, original, selected.ToArray(), capacity));
    }

    private void TrackInput(Control input)
    {
        if (input is TextBox text) text.TextChanged += (_, _) => IsDirty = true;
        if (input is ComboBox choice) choice.SelectionChanged += (_, _) => IsDirty = true;
    }

    private void TextField(string label, bool multiline = false)
    {
        var field = _layout[label];
        string initial = document.ReadText(field.Offset, field.Size);
        var control = new TextBox { Text = initial, MaxLength = field.Size / 2 - 1, TextWrapping = TextWrapping.Wrap };
        if (multiline) control.MinHeight = 140;
        Add(label, control);
        changes.Add(() => RosterEdits.TextEdit(label, control.Text, initial, field.Required,
            field.Offset, field.Size, RosterDocument.PutText));
    }

    private void NumericField(string label)
    {
        var field = _layout[label];
        string initial = (field.Wide ? document.ReadWord(field.Offset) : document.Data[field.Offset]).ToString();
        var control = new TextBox { Text = field.DefaultValue?.ToString() ?? initial, IsReadOnly = field.ReadOnly };
        Add(label, control);
        if (!field.ReadOnly)
            changes.Add(() => RosterEdits.NumericEdit(label, control.Text, initial, field.Offset, 0, field.Max, field.Wide));
    }

    private ComboBox ChoiceInput(string label, Choice[] choices) =>
        ChoiceField(label, _layout[label].Offset, choices, _layout[label].Wide);

    private void TypeField()
    {
        int offset = _layout["人物类型"].Offset;
        byte initial = document.Data[offset];
        ChoiceInput("人物类型", OfficerLayout.Types.Select((name, id) => new Choice(id, name)).ToArray());
        if (_layout.Has("类型派生"))
            changes.Add(() => RosterEdits.DerivedType(offset, _layout["类型派生"].Offset, initial));
    }

    private void FormationField(int offset, bool isNew)
    {
        const int selectableCount = RosterEdits.FormationCount;
        uint original = BinaryPrimitives.ReadUInt32LittleEndian(document.Data.AsSpan(offset));
        var formations = RosterResources.Formations()
            .Where(formation => formation.Index < selectableCount)
            .OrderBy(formation => formation.Index);
        var options = new WrapPanel { Margin = new Thickness(0, 3, 0, 4) };
        var count = new TextBlock { Margin = new Thickness(0, 0, 0, 6) };
        fields.Children.Add(count);
        fields.Children.Add(options);
        uint selected = RosterEdits.InitialFormations(original, isNew);
        void UpdateCount() => count.Text = $"已选 {System.Numerics.BitOperations.PopCount(selected)} / {selectableCount}";
        foreach (var formation in formations)
        {
            uint bit = RosterEdits.FormationBit(formation.Index);
            var box = new System.Windows.Controls.CheckBox
            {
                Content = $"{formation.Id:D3}  {formation.Name}",
                IsChecked = (selected & bit) != 0,
                Margin = new Thickness(0, 3, 10, 5)
            };
            box.Checked += (_, _) =>
            {
                selected |= bit;
                IsDirty = true;
                UpdateCount();
            };
            box.Unchecked += (_, _) =>
            {
                selected &= ~bit;
                IsDirty = true;
                UpdateCount();
            };
            options.Children.Add(box);
        }
        UpdateCount();
        changes.Add(() => RosterEdits.Formations(offset, original, selected));
    }

    private StackPanel left = new(), right = new();

    private void Section(string title)
    {
        var board = new Grid { Margin = new Thickness(4, 8, 0, 0) };
        board.ColumnDefinitions.Add(new ColumnDefinition());
        board.ColumnDefinitions.Add(new ColumnDefinition());
        left = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
        right = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
        board.Children.Add(left);
        Grid.SetColumn(right, 1);
        board.Children.Add(right);
        sections.Items.Add(new TabItem
        {
            Header = title,
            Padding = new Thickness(14, 6, 14, 6),
            Content = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = board
            }
        });
    }

    private void Group(string title, bool right = false)
    {
        fields = new StackPanel { Margin = new Thickness(10, 7, 8, 4) };
        var panel = new DockPanel();
        var headingText = new TextBlock { Text = title, FontWeight = FontWeights.SemiBold };
        ThemeBrush.Bind(headingText, TextBlock.ForegroundProperty, "KanhaiAccentBrush");
        var heading = new Border
        {
            Padding = new Thickness(10, 6, 8, 6),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = headingText
        };
        ThemeBrush.Bind(heading, Border.BackgroundProperty, "KanhaiSubtleBgBrush");
        ThemeBrush.Bind(heading, Border.BorderBrushProperty, "KanhaiBorderBrush");
        DockPanel.SetDock(heading, Dock.Top);
        panel.Children.Add(heading);
        panel.Children.Add(fields);
        var card = new Border
        {
            CornerRadius = new CornerRadius(6), ClipToBounds = true,
            BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 8),
            Child = panel
        };
        ThemeBrush.Bind(card, Border.BorderBrushProperty, "KanhaiBorderBrush");
        ThemeBrush.Bind(card, Border.BackgroundProperty, "KanhaiCardElevatedBrush");
        (right ? this.right : left).Children.Add(card);
    }

    private void AbilityFields(string[] labels)
    {
        var radar = new Canvas { Height = 92, Width = 126, HorizontalAlignment = System.Windows.HorizontalAlignment.Center };
        Point Vertex(int i, double fraction)
        {
            double angle = Math.PI * (2.0 * i / labels.Length - 0.5);
            return new Point(63 + Math.Cos(angle) * 43 * fraction, 46 + Math.Sin(angle) * 43 * fraction);
        }
        for (int ring = 1; ring <= 3; ring++)
        {
            var points = new PointCollection();
            for (int i = 0; i < labels.Length; i++) points.Add(Vertex(i, ring / 3d));
            radar.Children.Add(new Polygon { Points = points, Stroke = System.Windows.Media.Brushes.Tan, StrokeThickness = 1 });
        }
        var fill = new Polygon
        {
            Stroke = System.Windows.Media.Brushes.Firebrick,
            Fill = new SolidColorBrush(System.Windows.Media.Color.FromArgb(125, 187, 97, 50)),
            StrokeThickness = 1.5
        };
        radar.Children.Add(fill);
        fields.Children.Add(radar);
        var sliders = new Slider[labels.Length];
        void Draw()
        {
            var points = new PointCollection();
            for (int i = 0; i < labels.Length; i++) points.Add(Vertex(i, sliders[i].Value / 255));
            fill.Points = points;
        }
        for (int i = 0; i < labels.Length; i++)
            AddAbilityRow(labels[i], sliders, i, Draw);
        Draw();
    }

    private void AddAbilityRow(string label, Slider[] sliders, int i, Action draw)
    {
        var field = _layout[label];
        int at = field.Offset;
        int initial = document.Data[at];
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        var caption = new TextBlock { Text = label, Width = 36, VerticalAlignment = VerticalAlignment.Center };
        var number = new TextBox { Width = 72, Text = initial.ToString(), VerticalContentAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(number, label);
        var slider = sliders[i] = new Slider
        {
            Minimum = 0, Maximum = field.Max, Value = initial, TickFrequency = 1, IsSnapToTickEnabled = true,
            SmallChange = 1, LargeChange = 10, VerticalAlignment = VerticalAlignment.Center
        };
        DockPanel.SetDock(number, Dock.Right);
        row.Children.Add(caption);
        row.Children.Add(number);
        row.Children.Add(slider);
        fields.Children.Add(row);
        bool syncing = false;
        slider.ValueChanged += (_, _) =>
        {
            if (!syncing) number.Text = ((int)slider.Value).ToString();
            draw();
        };
        number.TextChanged += (_, _) =>
        {
            IsDirty = true;
            if (byte.TryParse(number.Text, out byte value))
            {
                syncing = true;
                slider.Value = value;
                syncing = false;
            }
        };
        changes.Add(() => RosterEdits.NumericEdit(label, number.Text, initial.ToString(), at, 0, field.Max));
    }

    private ComboBox HeartGrade(string label, int original)
    {
        int[] levels = RosterEdits.HeartLevels.ToArray();
        var picker = new ComboBox { ItemsSource = levels.Select((_, i) => i + 1).ToArray(),
            SelectedIndex = Array.IndexOf(levels, original), ToolTip = "1–5 对应 -20、-10、0、+10、+20" };
        if (picker.SelectedIndex < 0)
            picker.ToolTip = $"原值 {original}。保留空白以保留原值，或选择 1–5。";
        Add(label, picker);
        return picker;
    }

    private static int SelectedHeart(ComboBox picker, int original) =>
        RosterEdits.HeartValue(picker.SelectedItem as int?, original);

    private void AddCustomHeart(int entryId)
    {
        int[]? saved = document.ReadCustomHeart(entryId);
        int[] values = saved ?? RosterEdits.HeartDefaults();
        var enable = new System.Windows.Controls.CheckBox
        {
            Content = "保存固定内心",
            ToolTip = "进入游戏后由固定内心功能读取",
            IsChecked = saved is not null,
            IsEnabled = saved is null,
            Margin = new Thickness(0, 0, 0, 8)
        };
        fields.Children.Add(enable);
        var material = new ComboBox { ItemsSource = new[] { "资金", "军粮", "士兵" },
            SelectedIndex = RosterEdits.HeartMaterial(values) };
        Add("物资偏好", material);
        var grades = new List<(int Index, ComboBox Picker)>();
        foreach (int i in RosterEdits.HeartSlots)
            grades.Add((i, HeartGrade(RosterDocument.HeartNames[i], values[i])));
        void UpdateEnabled()
        {
            material.IsEnabled = enable.IsChecked == true;
            foreach (var (_, picker) in grades) picker.IsEnabled = material.IsEnabled;
        }
        enable.Checked += (_, _) => { IsDirty = true; UpdateEnabled(); };
        enable.Unchecked += (_, _) => { IsDirty = true; UpdateEnabled(); };
        UpdateEnabled();
        writeHeart = () =>
        {
            var edited = new int[values.Length];
            foreach (var (i, picker) in grades) edited[i] = SelectedHeart(picker, values[i]);
            return RosterEdits.Heart(enable.IsChecked == true, material.SelectedIndex, saved, edited, entryId, document.WriteCustomHeart);
        };
    }

    private void SlotFields(string label, Choice[] choices,
        List<ComboBox>? trackedPickers = null)
    {
        var field = _layout[label];
        var slots = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
        fields.Children.Add(slots);
        for (int i = 0; i < field.Count; i++)
        {
            string title = label == "战法" && i == 0 ? "主战法" : $"{label} {i + 1}";
            var picker = ChoiceField(title, field.Slot(i), choices, field.Wide, inlineLabel: false);
            if (trackedPickers is not null)
            {
                TextSearch.SetTextPath(picker, nameof(Choice.Name));
                trackedPickers.Add(picker);
            }
            picker.ToolTip = title;
            picker.Margin = new Thickness(0, 0, 5, 4);
            slots.Children.Add(picker);
        }
    }

    internal bool UsesPersonality(int id) =>
        personalityPickers.Any(picker => picker.SelectedItem is Choice selected && selected.Id == id);

    internal void RefreshPersonalityChoices(Choice[] choices)
    {
        bool wasDirty = IsDirty;
        foreach (var picker in personalityPickers)
        {
            if (picker.SelectedItem is not Choice selected) continue;
            Choice match = choices.FirstOrDefault(choice => choice.Id == selected.Id) ?? new(selected.Id, "现有值");
            picker.ItemsSource = choices.Contains(match) ? choices : [.. choices, match];
            picker.SelectedItem = match;
        }
        IsDirty = wasDirty;
    }

    private ComboBox ChoiceField(string label, int offset, Choice[] choices, bool wide = false, bool inlineLabel = true)
    {
        int id = wide ? document.ReadWord(offset) : document.Data[offset];
        if (!choices.Any(c => c.Id == id)) choices = [.. choices, new(id, "现有值")];
        var control = new ComboBox
        {
            ItemsSource = choices, SelectedItem = choices.First(c => c.Id == id), IsTextSearchEnabled = true,
            Style = (Style)FindResource("RosterPicker")
        };
        if (inlineLabel) Add(label, control);
        else
        {
            control.MinHeight = 30;
            System.Windows.Automation.AutomationProperties.SetName(control, label);
            TrackInput(control);
        }
        changes.Add(() => RosterEdits.ChoiceEdit(label, (control.SelectedItem as Choice)?.Id, offset, wide));
        return control;
    }

    private void Add(string title, Control control)
    {
        var row = new DockPanel { Margin = new Thickness(0, 0, 6, 4) };
        var label = new TextBlock { Text = title, Width = 103, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        row.Children.Add(label);
        control.MinHeight = Math.Max(26, control.MinHeight);
        System.Windows.Automation.AutomationProperties.SetName(control, title);
        row.Children.Add(control);
        TrackInput(control);
        fields.Children.Add(row);
    }

    private void Save(Action saved)
    {
        if (CanSubmit?.Invoke() == false) return;
        try
        {
            Action<byte[]>[] editsSnapshot = resetCommon is int id
                ? [data => document.ResetCommon(id).CopyTo(data, 0)]
                : changes.Select(capture => capture()).ToArray();
            var message = edits.CommitOfficer(document.Data, editsSnapshot, writeHeart?.Invoke(),
                document.EnsureCustomGameClosed, document.Save, () => { IsDirty = false; saved(); });
            if (message is not null) status.Text = message;
        }
        catch (Exception ex) { status.Text = ex.Message; }
    }
}
