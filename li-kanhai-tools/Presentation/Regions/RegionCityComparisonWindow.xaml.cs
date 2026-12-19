using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;

namespace LiKanhaiTools;

public partial class RegionCityComparisonWindow : Window
{
    private RegionIncomeDocument _document;
    private bool _loading;
    private bool _closed;
    public RegionCityComparisonWindow(RegionIncomeDocument document, int? firstCity = null)
    {
        _document = document; _loading = true;
        InitializeComponent();
        UpdateDocument(document, firstCity);
        Closed += (_, _) => { _closed = true; Unsubscribe(); };
    }

    public void UpdateDocument(RegionIncomeDocument document, int? firstCity = null)
    {
        if (_closed) return;
        var cities = RegionCityComparison.Cities(document);
        var previous = Selection;
        var next = RegionCityComparison.Select(cities, firstCity ?? previous.A?.Id, previous.B?.Id);
        Unsubscribe();
        _document = document;
        foreach (var region in document.Regions) region.PropertyChanged += Region_Changed;
        BindSelection(next, cities);
    }

    private CityPair Selection => new(CityABox.SelectedItem as RegionCityOption, CityBBox.SelectedItem as RegionCityOption);

    private void BindSelection(CityPair pair, IReadOnlyList<RegionCityOption>? cities = null)
    {
        _loading = true;
        try
        {
            if (cities is not null)
            {
                CityABox.ItemsSource = cities;
                CityBBox.ItemsSource = cities;
            }
            CityABox.SelectedItem = pair.A;
            CityBBox.SelectedItem = pair.B;
        }
        finally { _loading = false; }
        RefreshComparison();
    }

    private void Unsubscribe()
    { foreach (var region in _document.Regions) region.PropertyChanged -= Region_Changed; }
    private void Region_Changed(object? sender, PropertyChangedEventArgs e)
    {
        if (_closed || _loading || e.PropertyName is not (nameof(RegionIncome.Gold) or nameof(RegionIncome.Food) or nameof(RegionIncome.Troops))) return;
        // Lists bind to the live region objects; only aggregate rows need replacing.
        RefreshTotals();
    }
    private void City_Changed(object sender, SelectionChangedEventArgs e) { if (!_loading) RefreshComparison(); }
    private void Swap_Click(object sender, RoutedEventArgs e) => BindSelection(Selection.Swap());

    private void RefreshComparison()
    {
        var (a, b) = Selection;
        if (a is null || b is null)
        {
            LeftGrid.ItemsSource = RightGrid.ItemsSource = TotalsGrid.ItemsSource = null;
            LeftHeading.Text = RightHeading.Text = ComparisonNote.Text = "";
            ATotalColumn.Header = "城市 A";
            BTotalColumn.Header = "城市 B";
            return;
        }
        LeftGrid.ItemsSource = RegionCityComparison.Regions(_document, a.Id);
        RightGrid.ItemsSource = RegionCityComparison.Regions(_document, b.Id);
        RefreshTotals();
    }

    public sealed record SummaryRow(string Metric, string A, string B, string Difference, string Ratio);

    private void RefreshTotals()
    {
        var (a, b) = Selection;
        if (a is null || b is null || LeftGrid.ItemsSource is not IReadOnlyList<RegionIncome> left ||
            RightGrid.ItemsSource is not IReadOnlyList<RegionIncome> right) return;
        var summary = RegionCityComparison.Summarize(a, b, left, right);
        LeftHeading.Text = summary.LeftHeading;
        RightHeading.Text = summary.RightHeading;
        ATotalColumn.Header = a.Name;
        BTotalColumn.Header = b.Name;
        TotalsGrid.ItemsSource = summary.Rows.Select(r => new SummaryRow(r.Metric, r.A, r.B, r.Difference, r.Ratio)).ToArray();
        ComparisonNote.Text = summary.Note;
    }
}
