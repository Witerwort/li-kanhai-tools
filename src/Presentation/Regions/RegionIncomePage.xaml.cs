using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using TextBox = System.Windows.Controls.TextBox;
using MessageBox = System.Windows.MessageBox;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using Panel = System.Windows.Controls.Panel;

namespace LiKanhaiTools;

public partial class RegionIncomePage : System.Windows.Controls.UserControl
{
    private readonly RegionViewModel _model;
    private RegionIncomeDocument? _document => _model.Document;
    private RegionIncome? _selected => _model.Selected;
    private List<RegionIncome> _filtered = [];
    private bool _loading, _started;
    private bool _busy => _model.IsBusy;
    private bool _compact, _directoryOpen;
    private string? _defaultPath;
    private RegionCityComparisonWindow? _comparison;
    public bool HasPendingChanges => _model.HasPendingChanges;
    public RegionIncomeDocument? Document => _document;
    public bool IsBusy => _busy;

    public RegionIncomePage() : this(null) { }
    public RegionIncomePage(string? defaultPath) : this(defaultPath, new RegionViewModel(DesktopServices.CreateRegions())) { }
    internal RegionIncomePage(string? defaultPath, Func<string, string?, Task<RegionIncomeDocument>> load,
        Func<RegionIncomeDocument, string, Task<RegionIncomeDocument>> save)
        : this(defaultPath, new RegionViewModel(load, save)) { }

    internal RegionIncomePage(string? defaultPath, RegionViewModel model)
    {
        _model = model;
        DataContext = model;
        model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(RegionViewModel.IsBusy)) UpdateState();
        };
        _loading = true;
        InitializeComponent();
        _defaultPath = defaultPath;
        MetricBox.SelectedIndex = 0; CityFilter.Items.Add("全部都市圈"); CityFilter.SelectedIndex = 0;
        MotionBox.IsChecked = SystemParameters.ClientAreaAnimation;
        Atlas.RegionClicked += id => SelectRegion(id);
        Loaded += async (_, _) =>
        {
            if (_started) return; _started = true;
            if (!string.IsNullOrWhiteSpace(_defaultPath) && File.Exists(_defaultPath)) await LoadFileAsync(_defaultPath);
        };
        _loading = false;
        SizeChanged += (_, _) => AdaptLayout();
    }
    public bool ConfirmDiscard()
    {
        return !HasPendingChanges || MessageBox.Show(Window.GetWindow(this), "有尚未保存的府域修改，是否放弃？", "府域产出", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
    }
    public async Task LoadFileAsync(string path, string? mapOverride = null)
    {
        if (_busy) return;
        SetStatus("正在读取府域与构建立体地图…");
        try
        {
            var next = await _model.LoadAsync(path, mapOverride);
            _loading = true;
            _comparison?.UpdateDocument(next);
            CityFilter.Items.Clear(); CityFilter.Items.Add("全部都市圈");
            foreach (var g in next.Regions.GroupBy(r => r.CityId).OrderBy(g => g.Key)) CityFilter.Items.Add(new CityOption(g.Key, g.First().CityName));
            CityFilter.SelectedIndex = 0; SearchBox.Text = "";
            Atlas.Load(next); EmptyMap.Visibility = Visibility.Collapsed;
            FileLabel.Text = next.Path; FileLabel.ToolTip = next.Path + "\n地图：" + next.MapSource;
            _loading = false; Filter(); DisplaySelection(false);
            SetStatus($"已载入{next.Regions.Count}府 · 底图覆盖{next.TileRegions.Where(id => id > 0).Distinct().Count()}府 · 点击查看基础值");
        }
        catch (Exception error) { UpdateState(); SetStatus("载入失败：" + error.Message); }
        finally { _loading = false; }
    }
    private sealed record CityOption(int Id, string Name) { public override string ToString() => Name; }
    private void Filter_Changed(object sender, TextChangedEventArgs e) { if (!_loading && RegionList is not null) Filter(); }
    private void CityFilter_Changed(object sender, SelectionChangedEventArgs e) { if (!_loading) Filter(); }
    private void Filter()
    {
        if (_document is null) return;
        string q = SearchBox.Text.Trim(); int city = (CityFilter.SelectedItem as CityOption)?.Id ?? 0;
        _filtered = _model.Filter(q, city);
        _loading = true; RegionList.ItemsSource = _filtered; RegionList.SelectedItem = _filtered.FirstOrDefault(r => r.Id == _selected?.Id); _loading = false;
        Atlas.SetFilter(_filtered.Select(r => r.Id));
        CountLabel.Text = $"{_filtered.Count} / {_document.Regions.Count} 府";
        BatchScope.Text = $"当前筛选：{_filtered.Count}府 · {(city == 0 ? "所有都市圈" : ((CityOption)CityFilter.SelectedItem).Name)}";
        UpdateState();
    }
    public void SelectRegion(int id, bool focus = false)
    {
        if (_model.Select(id)) DisplaySelection(focus);
        else RestoreSelection();
    }

    private void RestoreSelection()
    {
        if (!_model.InputValid) SetStatus("请先修正当前府的输入，或点击“恢复此府”。");
        Atlas.Select(_selected?.Id ?? 0);
        _loading = true;
        RegionList.SelectedItem = _filtered.FirstOrDefault(r => ReferenceEquals(r, _selected));
        _loading = false;
    }

    private void DisplaySelection(bool focus)
    {
        if (_selected is not { } selected) return;
        _loading = true;
        RegionList.SelectedItem = _filtered.FirstOrDefault(r => ReferenceEquals(r, selected));
        _loading = false;
        if (RegionList.SelectedItem is not null) RegionList.ScrollIntoView(RegionList.SelectedItem);
        ShowFields();
        Atlas.Select(selected.Id, focus);
        if (_compact) { _directoryOpen = false; AdaptLayout(); }
    }
    private void RegionList_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || RegionList.SelectedItem is not RegionIncome row) return;
        if (_model.SelectRow(row)) DisplaySelection(false);
        else RestoreSelection();
    }
    private void ShowFields()
    {
        if (_selected is not { } r)
        {
            RegionTitle.Text = "请选择府域";
            RegionSubtitle.Text = GoldBox.Text = FoodBox.Text = TroopsBox.Text = "";
            GoldOriginal.Text = FoodOriginal.Text = TroopsOriginal.Text = ValidationLabel.Text = "";
            return;
        }
        _loading = true;
        RegionTitle.Text = r.Name; RegionSubtitle.Text = $"{r.CityName}都市圈  /  府 #{r.Id:D3}";
        GoldBox.Text = r.Gold.ToString(CultureInfo.InvariantCulture); FoodBox.Text = r.Food.ToString(CultureInfo.InvariantCulture); TroopsBox.Text = r.Troops.ToString(CultureInfo.InvariantCulture);
        GoldOriginal.Text = $"载入时 {r.OriginalGold:N0}"; FoodOriginal.Text = $"载入时 {r.OriginalFood:N0}"; TroopsOriginal.Text = $"载入时 {r.OriginalTroops:N0}";
        ValidationLabel.Text = ""; EditorPanel.IsEnabled = _model.CanEdit; _loading = false;
    }
    private void Value_Changed(object sender, TextChangedEventArgs e)
    {
        if (_loading || _selected is null) return;
        if (_model.Edit(_selected, GoldBox.Text, FoodBox.Text, TroopsBox.Text)) Atlas.RefreshColors();
        ValidationLabel.Text = _model.InputValid ? "" : "请输入0–65535之间的整数，不能为空。";
        UpdateState();
    }
    private void UpdateState()
    {
        if (SaveButton is null) return;
        EditorPanel.IsEnabled = _model.CanEdit;
        RegionList.IsEnabled = SearchBox.IsEnabled = CityFilter.IsEnabled = Atlas.IsHitTestVisible = !_busy;
        SaveButton.IsEnabled = _model.CanSave;
        BatchButton.IsEnabled = _model.CanBatch;
        CompareButton.IsEnabled = _model.CanCompare;
        UndoButton.IsEnabled = _model.CanUndo;
        ResetAllButton.IsEnabled = _model.CanResetAll;
        if (_document is not null && !_busy) StatusLabel.Text = $"{_document.Regions.Count}府 · 范围覆盖{_document.TileRegions.Where(id => id > 0).Distinct().Count()}府 · {_document.ChangedCount}府待保存 · 保存后重启游戏验证";
    }
    private void SetStatus(string text) => StatusLabel.Text = text;
    private async void Open_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || !ConfirmDiscard()) return;
        var dialog = new OpenFileDialog { Filter = "共享剧本 (fixdataex.s14)|fixdataex.s14|S14文件 (*.s14)|*.s14", Title = "选择曲海共享剧本" };
        if (_document is not null) dialog.InitialDirectory = Path.GetDirectoryName(_document.Path);
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) await LoadFileAsync(dialog.FileName);
    }
    private async void Reload_Click(object sender, RoutedEventArgs e)
    { if (!_busy && _document is not null && ConfirmDiscard()) await LoadFileAsync(_document.Path); }
    private async void Save_Click(object sender, RoutedEventArgs e) { if (_document is not null) await SaveAsync(_document.Path); }
    private async Task SaveAsync(string path)
    {
        if (!_model.CanSave) return;
        bool committed = false;
        try
        {
            var saved = await _model.SaveAsync(path);
            committed = true;
            _comparison?.UpdateDocument(saved);
            Atlas.UpdateDocument(saved); Filter(); ShowFields(); Atlas.Select(_selected?.Id ?? 0);
            UpdateState(); SetStatus("已保存到原剧本并回读核对，未生成副本。");
        }
        catch (Exception error) { UpdateState(); SetStatus((committed ? "已保存，显示刷新失败：" : "保存失败：") + error.Message); }
    }
    private void Focus_Click(object sender, RoutedEventArgs e) { if (_selected is not null) Atlas.Select(_selected.Id, true); }
    private void ResetRegion_Click(object sender, RoutedEventArgs e)
    { if (_selected is not null) { _model.Reset(_selected); ShowFields(); Atlas.RefreshColors(); UpdateState(); } }
    private void ResetAll_Click(object sender, RoutedEventArgs e)
    {
        if (!_model.CanResetAll || MessageBox.Show(Window.GetWindow(this), "恢复所有府到本次载入时的数值？可用撤销返回。", "恢复全部", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        _model.Reset(); ShowFields(); Atlas.RefreshColors(); UpdateState();
    }
    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        if (_document is null || !_model.Undo()) return;
        ShowFields(); Atlas.RefreshColors(); UpdateState();
    }
    private void Batch_Click(object sender, RoutedEventArgs e)
    {
        if (!_model.CanBatch) return;
        var result = _model.ApplyBatch(_filtered, [BatchGold.Text, BatchFood.Text, BatchTroops.Text],
            BatchMode.SelectedIndex == 1);
        if (result.Count > 0) { ShowFields(); Atlas.RefreshColors(); UpdateState(); }
        SetStatus(result.Message);
    }
    private void Metric_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || Atlas is null || MetricBox.SelectedItem is not ComboBoxItem item) return;
        string value = (string)item.Content; Atlas.SetMetric(value);
        LegendLabel.Text = value == "都市圈" ? "按都市圈着色 · 橙色点表示已修改" : $"{value}基础值：青色较低 → 金色较高 · 橙色点表示已修改";
    }
    private void View_Changed(object sender, RoutedEventArgs e) { if (!_loading && Atlas is not null) Atlas.SetTopDown(TopDownBox.IsChecked == true); }
    private void Motion_Changed(object sender, RoutedEventArgs e) { if (Atlas is not null) Atlas.SetMotion(MotionBox.IsChecked == true); }
    private void ZoomIn_Click(object sender, RoutedEventArgs e) => Atlas.Zoom(.8);
    private void ZoomOut_Click(object sender, RoutedEventArgs e) => Atlas.Zoom(1.25);
    private void Fit_Click(object sender, RoutedEventArgs e) => Atlas.Fit();
    private void Compare_Click(object sender, RoutedEventArgs e)
    {
        if (!_model.CanCompare || _document is null) return;
        if (_comparison is not null) { _comparison.Activate(); return; }
        _comparison = new RegionCityComparisonWindow(_document, _selected?.CityId) { Owner = Window.GetWindow(this) };
        _comparison.Closed += (_, _) => _comparison = null;
        _comparison.Show();
    }
    private void Directory_Click(object sender, RoutedEventArgs e) { _directoryOpen = !_directoryOpen; AdaptLayout(); }
    private void AdaptLayout()
    {
        _compact = ActualWidth < 900;
        DirectoryColumn.Width = new GridLength(_compact ? 0 : 210);
        DirectoryGap.Width = new GridLength(_compact ? 0 : 8);
        CardColumn.Width = new GridLength(_compact ? 245 : 270);
        DirectoryToggle.Visibility = _compact ? Visibility.Visible : Visibility.Collapsed;
        AdaptDirectoryPanel();
    }

    private void AdaptDirectoryPanel()
    {
        Grid.SetColumnSpan(DirectoryPanel, _compact ? 3 : 1);
        Panel.SetZIndex(DirectoryPanel, _compact ? 5 : 0);
        DirectoryPanel.Width = _compact ? 210 : double.NaN;
        DirectoryPanel.HorizontalAlignment = _compact ? System.Windows.HorizontalAlignment.Left : System.Windows.HorizontalAlignment.Stretch;
        DirectoryPanel.Visibility = !_compact || _directoryOpen ? Visibility.Visible : Visibility.Collapsed;
    }
}
