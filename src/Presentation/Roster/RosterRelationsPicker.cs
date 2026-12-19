using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using CheckBox = System.Windows.Controls.CheckBox;
using ListBox = System.Windows.Controls.ListBox;
using TextBox = System.Windows.Controls.TextBox;
using Choice = LiKanhaiTools.RosterPage.Choice;

namespace LiKanhaiTools;

internal sealed class RosterRelationsPicker : Window
{
    private readonly Choice[] people;
    private readonly RelationSelection selected;
    private readonly string unit;
    private readonly Func<int, System.Windows.Media.Brush>? optionColor;
    private readonly TextBox search = new() { Margin = new Thickness(0, 0, 0, 8) };
    private readonly ListBox results = new();
    private readonly TextBlock count = new() { Margin = new Thickness(0, 8, 0, 8) };

    public RosterRelationsPicker(string title, Choice[] people, IEnumerable<int> initial, int capacity,
        string searchLabel = "按武将姓名或编号搜索", string unit = "人", bool includeZero = false,
        Func<int, System.Windows.Media.Brush>? optionColor = null)
    {
        Title = title;
        Width = 500;
        Height = 530;
        MinWidth = 375;
        MinHeight = 315;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        this.people = people;
        this.unit = unit;
        this.optionColor = optionColor;
        selected = new RelationSelection(initial, capacity, includeZero);

        var root = new DockPanel { Margin = new Thickness(16) };
        var label = new TextBlock { Text = searchLabel, Margin = new Thickness(0, 0, 0, 6) };
        DockPanel.SetDock(label, Dock.Top);
        root.Children.Add(label);
        DockPanel.SetDock(search, Dock.Top);
        System.Windows.Automation.AutomationProperties.SetName(search, label.Text);
        root.Children.Add(search);

        var footer = new StackPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        footer.Children.Add(count);
        var buttons = new WrapPanel();
        var apply = RosterPage.CreateButton("确定", () => DialogResult = true);
        apply.IsDefault = true;
        buttons.Children.Add(apply);
        var cancel = RosterPage.CreateButton("取消", () => DialogResult = false);
        cancel.IsCancel = true;
        buttons.Children.Add(cancel);
        footer.Children.Add(buttons);
        root.Children.Add(footer);

        ConfigureResults();
        root.Children.Add(results);
        Content = root;

        search.TextChanged += (_, _) => Filter();
        Loaded += (_, _) => search.Focus();
        UpdateCount();
        Filter();
    }

    private void ConfigureResults()
    {
        ScrollViewer.SetCanContentScroll(results, true);
        ScrollViewer.SetVerticalScrollBarVisibility(results, ScrollBarVisibility.Auto);
        VirtualizingPanel.SetIsVirtualizing(results, true);
        VirtualizingPanel.SetVirtualizationMode(results, VirtualizationMode.Recycling);
        var item = new FrameworkElementFactory(typeof(CheckBox));
        item.SetBinding(ContentControl.ContentProperty, new System.Windows.Data.Binding(nameof(RelationOption.Label)));
        if (optionColor is not null)
            item.SetBinding(System.Windows.Controls.Control.ForegroundProperty, new System.Windows.Data.Binding(nameof(RelationOption.Foreground)));
        item.SetBinding(CheckBox.IsCheckedProperty, new System.Windows.Data.Binding(nameof(RelationOption.IsChecked))
        {
            Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged
        });
        item.SetValue(FrameworkElement.MarginProperty, new Thickness(4, 3, 4, 3));
        results.ItemTemplate = new DataTemplate { VisualTree = item };
    }

    public int[] SelectedIds => selected.Snapshot();

    private void Filter()
    {
        string query = search.Text.Trim();
        results.ItemsSource = people.Where(choice => selected.Matches(choice.Id, choice.Name, query))
            .Select(choice => new RelationOption(choice, this)).ToArray();
    }

    private void UpdateCount(bool full = false) =>
        count.Text = full ? $"最多选择 {selected.Capacity} {unit}，取消一项后可继续添加。" : $"已选 {selected.Count} / {selected.Capacity} {unit}";

    private sealed class RelationOption(Choice choice, RosterRelationsPicker picker) : INotifyPropertyChanged
    {
        public string Label => $"{choice.Id:D4}  {choice.Name}";
        public System.Windows.Media.Brush? Foreground => picker.optionColor?.Invoke(choice.Id);
        public event PropertyChangedEventHandler? PropertyChanged;
        public bool IsChecked
        {
            get => picker.selected.Contains(choice.Id);
            set
            {
                if (value == IsChecked) return;
                if (!picker.selected.TrySet(choice.Id, value))
                {
                    picker.UpdateCount(full: true);
                    picker.Dispatcher.BeginInvoke(new Action(Refresh));
                    return;
                }
                picker.UpdateCount();
                Refresh();
            }
        }

        private void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChecked)));
    }
}
