using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using LiKanhaiTools.Native.Records;
using LiKanhaiTools.Native.Records.Capture;
using LiKanhaiTools.Native.Records.Interaction;
using Microsoft.Win32;
using Binding = System.Windows.Data.Binding;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Control = System.Windows.Controls.Control;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using ComboBox = System.Windows.Controls.ComboBox;
using DataGrid = System.Windows.Controls.DataGrid;
using FontFamily = System.Windows.Media.FontFamily;
using MessageBox = System.Windows.MessageBox;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using Orientation = System.Windows.Controls.Orientation;
using SaveFileDialog = Microsoft.Win32.SaveFileDialog;
using TabControl = System.Windows.Controls.TabControl;
using TabItem = System.Windows.Controls.TabItem;
using TextBox = System.Windows.Controls.TextBox;
using UserControl = System.Windows.Controls.UserControl;
using WrapPanel = System.Windows.Controls.WrapPanel;

namespace LiKanhaiTools.Native;

internal sealed partial class NativeRecordPreview
{
    private sealed class CellRow
    {
        public string[] Cells { get; init; } = [];
        public RecordRow Source { get; init; } = new();
    }

    /// <summary>One tab: filter bar + DataGrid with the legacy filter/sort semantics.</summary>
    private sealed class RecordPage
    {
        private readonly string? _pageName;
        private readonly DataGrid _grid = new()
        {
            IsReadOnly = true, AutoGenerateColumns = false, CanUserAddRows = false,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            SelectionMode = DataGridSelectionMode.Single, SelectionUnit = DataGridSelectionUnit.FullRow,
            CanUserSortColumns = true, GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
            RowHeaderWidth = 0, Margin = new Thickness(0, 4, 0, 0),
            BorderThickness = new Thickness(0),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        private readonly WrapPanel _filters = new() { Margin = new Thickness(0, 0, 0, 4) };
        private readonly TextBlock _notice = new()
        {
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 5), Visibility = Visibility.Collapsed,
        };
        private readonly Button _delete = new()
        {
            Content = "删除选中记录…", Margin = new Thickness(0, 0, 0, 4),
            Visibility = Visibility.Collapsed,
        };
        private readonly RecordTableViewModel _model;
        private RecordFilterState _state => _model.Filters;
        private readonly List<Action> _resetActions = [];
        private bool _building;
        private Func<RecordRow, Task>? _deleteHandler;
        private ComboBox? _analysis;
        private RecordTable? _summary;
        private bool CompactFilters => _pageName == RecordQueryTableBuilder.PersonBattle;

        private string FilterLabel(RecordFilterSpec spec) =>
            CompactFilters && spec.Label == "武将" ? "武将姓名" : spec.Label;

        public RecordPage(string? pageName = null)
        {
            _pageName = pageName;
            _model = new RecordTableViewModel(CompactFilters);
            ThemeBrush.Bind(_grid, BackgroundProperty, "KanhaiCardBrush");
            ThemeBrush.Bind(_grid, ForegroundProperty, "KanhaiTextBrush");
            ThemeBrush.Bind(_grid, DataGrid.RowBackgroundProperty, "KanhaiCardBrush");
            ThemeBrush.Bind(_grid, DataGrid.AlternatingRowBackgroundProperty, "KanhaiTableAltRowBrush");
            ThemeBrush.Bind(_grid, DataGrid.HorizontalGridLinesBrushProperty, "KanhaiBorderBrush");
            ThemeBrush.Bind(_notice, TextBlock.ForegroundProperty, "KanhaiAccentBrush");
            ThemeBrush.ApplyStyle(_delete, "KanhaiDangerButton");
            var root = new DockPanel { LastChildFill = true, Margin = new Thickness(6) };
            var filterScroller = new ScrollViewer
            {
                Content = _filters, MaxHeight = 190,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            };
            DockPanel.SetDock(filterScroller, Dock.Top);
            root.Children.Add(filterScroller);
            DockPanel.SetDock(_notice, Dock.Top);
            root.Children.Add(_notice);
            var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
            DockPanel.SetDock(bar, Dock.Top);
            root.Children.Add(bar);
            DockPanel.SetDock(_delete, Dock.Right);
            bar.Children.Add(_delete);
            if (CompactFilters)
            {
                _analysis = new ComboBox { Width = 134, Margin = new Thickness(0, 0, 8, 0),
                    ToolTip = "切换综合战绩和击破排行，按列名排序" };
                _analysis.SelectionChanged += (_, _) =>
                {
                    if (!_building && _summary != null) Load(_summary, _deleteHandler);
                };
                DockPanel.SetDock(_analysis, Dock.Left);
                bar.Children.Add(_analysis);
            }
            AddPager(bar);
            root.Children.Add(_grid);
            Root = root;
            _grid.Sorting += GridSorting;
            _delete.Click += async (_, _) => await DeleteSelectedAsync();
        }

        private void AddPager(DockPanel bar)
        {
            var pager = new System.Windows.Controls.WrapPanel { DataContext = _model.Pages };
            var hint = new TextBlock { Text = "点击列名排序", VerticalAlignment = VerticalAlignment.Center };
            ThemeBrush.Bind(hint, TextBlock.ForegroundProperty, "KanhaiTextMutedBrush");
            bar.Children.Add(hint);
            void UpdatePager()
            {
                bool show = _model.ShowPager;
                pager.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                foreach (UIElement child in pager.Children) child.Visibility = pager.Visibility;
                hint.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
            }
            _model.Pages.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(_model.Pages.Total)) UpdatePager(); };
            var size = new System.Windows.Controls.ComboBox
            {
                ItemsSource = new[] { "全部", "50 条", "100 条", "200 条" },
                SelectedIndex = 0, MinWidth = 78, MinHeight = 26, Height = 28, Padding = new Thickness(6,1,4,1), ToolTip = "每页行数，点击列名排序"
            };
            size.SelectionChanged += (_, _) =>
            {
                _model.Pages.PageSize = size.SelectedIndex switch { 1 => 50, 2 => 100, 3 => 200, _ => 0 };
                ApplyView();
            };
            pager.Children.Add(size);
            void AddPageButton(string text, int delta, string flag)
            {
                var button = new Button { Content = text, MinHeight = 26, Height = 28, Padding = new Thickness(6,1,6,1), Margin = new Thickness(3, 0, 0, 0) };
                button.SetBinding(Button.IsEnabledProperty, flag);
                button.Click += (_, _) => { _model.Pages.Move(delta); ApplyView(reset: false); };
                pager.Children.Add(button);
            }
            AddPageButton("上一页", -1, nameof(_model.Pages.HasPrevious));
            AddPageButton("下一页", 1, nameof(_model.Pages.HasNext));
            var summary = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6,0,0,0) };
            summary.SetBinding(TextBlock.TextProperty, nameof(_model.Pages.Summary));
            pager.Children.Add(summary);
            bar.Children.Add(pager);
            UpdatePager();
        }

        public UIElement Root { get; }

        public void Clear()
        {
            _model.Clear();
            _summary = null;
            if (_analysis != null) _analysis.ItemsSource = null;
            _deleteHandler = null;
            _delete.Visibility = Visibility.Collapsed;
            _grid.ItemsSource = null;
            _grid.Columns.Clear();
            _filters.Children.Clear();
            _notice.Visibility = Visibility.Collapsed;
            _resetActions.Clear();
        }

        public void Load(RecordTable table, Func<RecordRow, Task>? deleteHandler,
            bool preserveView = false)
        {
            _building = true;
            if (_analysis != null)
            {
                _summary = table;
                string mode = _analysis.SelectedItem as string ?? "综合战绩";
                _analysis.Visibility = table.Views.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                _analysis.ItemsSource = new[] { "综合战绩" }.Concat(table.Views.Keys).ToArray();
                _analysis.SelectedItem = table.Views.ContainsKey(mode) ? mode : "综合战绩";
                table = table.Views.GetValueOrDefault(mode) ?? table;
            }
            bool preserve = _model.Load(table, preserveView);
            _deleteHandler = deleteHandler;
            _delete.Visibility = deleteHandler is null ? Visibility.Collapsed : Visibility.Visible;
            _notice.Text = _pageName switch
            {
                "战绩明细" => "最近 10000 条关键战绩。生涯可填姓名或 #武将编号，如 #100，含助攻。",
                "武将战绩" when _analysis?.Visibility == Visibility.Visible =>
                    "仅统计已观察到的事件。横线表示未采到或无法计算。战损比为部队伤害造成量除以承受量。",
                "单挑" when table.Rows.Count == 0 =>
                    "暂无单挑记录。单挑结果需要游戏探针采集；当前数据库没有单挑探针数据。",
                "抓捕" when table.Rows.Count > 0 && table.Rows.All(row =>
                    string.IsNullOrWhiteSpace(row.Texts[0])) =>
                    "现有记录只确认了被俘武将，抓捕者尚未获得探针证据，不能根据状态变化推测。",
                _ => "",
            };
            _notice.Visibility = _notice.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            if (!preserve)
            {
                BuildFilters(table);
                BuildColumns(table.Columns);
            }
            _building = false;
            ApplyView(reset: !preserve);
        }

        private void BuildColumns(IReadOnlyList<string> columns)
        {
            _grid.Columns.Clear();
            for (int i = 0; i < columns.Count; i++)
            {
                var column = new DataGridTextColumn
                {
                    Header = columns[i],
                    Binding = new Binding($"Cells[{i}]"),
                    IsReadOnly = true,
                    Width = columns[i] == "详情" ? new DataGridLength(1, DataGridLengthUnitType.Star)
                        : DataGridLength.Auto,
                    MinWidth = 72,
                };
                if (columns[i] == "详情")
                {
                    var textStyle = new Style(typeof(TextBlock));
                    textStyle.Setters.Add(new Setter(TextBlock.TextWrappingProperty, TextWrapping.Wrap));
                    textStyle.Setters.Add(new Setter(TextBlock.MarginProperty, new Thickness(0, 3, 0, 3)));
                    column.ElementStyle = textStyle;
                }
                _grid.Columns.Add(column);
            }
        }

        private void BuildFilters(RecordTable table)
        {
            bool wasBuilding = _building;
            _building = true;
            _filters.Children.Clear();
            _resetActions.Clear();
            IEnumerable<int> visibleFilters = CompactFilters
                ? _model.Active.ToArray()
                : Enumerable.Range(0, table.Filters.Count);
            foreach (int i in visibleFilters)
                AddFilterCell(table, i);
            if (CompactFilters && _model.Active.Count < table.Filters.Count)
                AddFilterMenu(table);
            AddResetButton(table);
            _building = wasBuilding;
        }

        private void AddFilterCell(RecordTable table, int filterIndex)
        {
            var spec = table.Filters[filterIndex];
            var cell = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 14, 4) };
            var filterLabel = new TextBlock
            {
                Text = FilterLabel(spec),
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0),
                FontSize = 12,
            };
            ThemeBrush.Bind(filterLabel, TextBlock.ForegroundProperty, "KanhaiTextSecondaryBrush");
            cell.Children.Add(filterLabel);
            switch (spec.Kind)
            {
                case RecordFilterKind.Text:
                    AddTextFilter(cell, filterIndex);
                    break;
                case RecordFilterKind.NumberRange:
                    AddRangeFilter(cell, filterIndex);
                    break;
                case RecordFilterKind.Choice:
                    AddChoiceFilter(cell, filterIndex, spec);
                    break;
            }
            if (CompactFilters)
            {
                var remove = new Button
                {
                    Content = "×", ToolTip = $"移除{FilterLabel(spec)}筛选",
                    MinWidth = 28, Padding = new Thickness(4, 0, 4, 0),
                    Margin = new Thickness(5, 0, 0, 0),
                };
                remove.Click += (_, _) =>
                {
                    _model.RemoveFilter(filterIndex);
                    BuildFilters(table);
                    ApplyView();
                };
                cell.Children.Add(remove);
            }
            _filters.Children.Add(cell);
        }

        private void AddTextFilter(StackPanel cell, int filterIndex)
        {
            var box = new TextBox { Width = 145, FontSize = 12, Text = _state.Text(filterIndex),
                VerticalContentAlignment = VerticalAlignment.Center };
            box.TextChanged += (_, _) =>
            {
                if (_building) return;
                _state.SetText(filterIndex, box.Text);
                ApplyView();
            };
            cell.Children.Add(box);
            _resetActions.Add(() => box.Text = "");
        }

        private void AddRangeFilter(StackPanel cell, int filterIndex)
        {
            var low = new TextBox { Width = 82, FontSize = 12, Text = _state.Low(filterIndex),
                VerticalContentAlignment = VerticalAlignment.Center };
            var high = new TextBox { Width = 82, FontSize = 12, Text = _state.High(filterIndex),
                VerticalContentAlignment = VerticalAlignment.Center };
            low.TextChanged += (_, _) =>
            {
                if (_building) return;
                _state.SetLow(filterIndex, low.Text);
                ApplyView();
            };
            high.TextChanged += (_, _) =>
            {
                if (_building) return;
                _state.SetHigh(filterIndex, high.Text);
                ApplyView();
            };
            cell.Children.Add(low);
            cell.Children.Add(new TextBlock
            {
                Text = "~", VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(2, 0, 2, 0),
            });
            cell.Children.Add(high);
            _resetActions.Add(() => low.Text = "");
            _resetActions.Add(() => high.Text = "");
        }

        private void AddChoiceFilter(StackPanel cell, int filterIndex, RecordFilterSpec spec)
        {
            var choices = spec.Choices ?? [];
            var combo = new ComboBox { Width = 112, FontSize = 12, IsReadOnly = true, ItemsSource = choices };
            combo.SelectedItem = _state.Choice(filterIndex);
            combo.SelectionChanged += (_, _) =>
            {
                if (_building) return;
                _state.SetChoice(filterIndex, combo.SelectedItem as string ?? "");
                ApplyView();
            };
            cell.Children.Add(combo);
            _resetActions.Add(() => combo.SelectedIndex = choices.Length > 0 ? 0 : -1);
        }

        private void AddFilterMenu(RecordTable table)
        {
            var add = new Button
            {
                Content = "＋ 添加条件", Padding = new Thickness(9, 1, 9, 1),
                Margin = new Thickness(0, 0, 8, 4),
            };
            var menu = new ContextMenu { PlacementTarget = add,
                Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            for (int i = 0; i < table.Filters.Count; i++)
            {
                if (_model.Active.Contains(i)) continue;
                int filterIndex = i;
                var option = new MenuItem { Header = FilterLabel(table.Filters[i]) };
                option.Click += (_, _) =>
                {
                    _model.AddFilter(filterIndex);
                    BuildFilters(table);
                    ApplyView();
                };
                menu.Items.Add(option);
            }
            add.ContextMenu = menu;
            add.Click += (_, _) => menu.IsOpen = true;
            _filters.Children.Add(add);
        }

        private void AddResetButton(RecordTable table)
        {
            var reset = new Button
            {
                Content = "重置", Padding = new Thickness(10, 1, 10, 1), Margin = new Thickness(0, 0, 0, 4),
            };
            reset.Click += (_, _) =>
            {
                _building = true;
                _model.ResetFilters();
                if (CompactFilters)
                {
                    BuildFilters(table);
                }
                else foreach (var action in _resetActions) action();
                _building = false;
                ApplyView();
            };
            _filters.Children.Add(reset);
        }

        private void GridSorting(object sender, DataGridSortingEventArgs e)
        {
            e.Handled = true;
            int column = e.Column.DisplayIndex;
            if (column < 0) return;
            _model.Sort(column);
            foreach (var gridColumn in _grid.Columns)
                if (!ReferenceEquals(gridColumn, e.Column)) gridColumn.SortDirection = null;
            e.Column.SortDirection = _model.Descending ? ListSortDirection.Descending : ListSortDirection.Ascending;
            ApplyView();
        }

        private void ApplyView(bool reset = true)
        {
            _grid.ItemsSource = _model.Rows(reset)
                .Select(row => new CellRow { Cells = row.Texts, Source = row }).ToList();
        }

        public bool IsSelected(RecordRow row) =>
            _grid.SelectedItem is CellRow selected && ReferenceEquals(selected.Source, row);

        private async Task DeleteSelectedAsync()
        {
            if (_deleteHandler is null) return;
            if (_grid.SelectedItem is not CellRow selected) return;
            await _deleteHandler(selected.Source);
        }
    }
}
