using System.ComponentModel;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using LiKanhaiTools;

internal sealed partial class GridPage
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly GridStore store = new();
    private readonly FormationViewModel model;
    private readonly FormationEditorPage page;
    private readonly DataGrid grid;
    private readonly string id, label;
    public int Assertions { get; private set; }

    public GridPage(string id, string label)
    {
        this.id = id;
        this.label = label;
        model = new FormationViewModel(store);
        model.LoadAsync(store.InputPath).GetAwaiter().GetResult();
        Func<string?> select = () => throw new Exception("dialog");
        Func<string, string?> output = _ => throw new Exception("output");
        Action<string, Exception> error = (_, ex) => throw ex;
        page = (FormationEditorPage)Activator.CreateInstance(typeof(FormationEditorPage), Hidden, null,
            [model, select, output, error], null)!;
        grid = (DataGrid)page.FindName("Formations");
        Layout();
    }

    private void Layout()
    {
        page.Measure(new Size(1600, 800));
        page.Arrange(new Rect(0, 0, 1600, 800));
        page.UpdateLayout();
        page.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
    }

    private void Check(bool ok, string message)
    {
        if (!ok) throw new Exception($"{id} {message}");
        Assertions++;
    }

    public void CheckIsolation()
    {
        Check(!page.IsLoaded && Window.GetWindow(page) == null && Application.Current.Windows.Count == 0, "window");
        Check(store.Loads == 1 && store.Writes == 0 && !model.IsBusy, "store");
    }

    private static IEnumerable<T> Children<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var item = VisualTreeHelper.GetChild(root, i);
            if (item is T value) yield return value;
            foreach (var child in Children<T>(item)) yield return child;
        }
    }

    private static void Click(ButtonBase button) =>
        button.GetType().GetMethod("OnClick", Hidden)!.Invoke(button, null);

    private void Undo()
    {
        var undo = Children<ButtonBase>(page).Single(button => Equals(button.Content, "撤销"));
        Check(undo.IsEnabled && model.History.IsDirty && model.History.CanUndo, $"undo enabled={undo.IsEnabled}, dirty={model.History.IsDirty}, can={model.History.CanUndo}, context={undo.DataContext?.GetType().Name}");
        Click(undo);
        Layout();
        Check(!undo.IsEnabled && !model.History.IsDirty && !model.History.CanUndo, "undo exhausted");
    }

    public void Table()
    {
        Check(ReferenceEquals(grid.ItemsSource, model.Rows), "Rows");
        Check(grid.Name == label && grid.Columns.Count == 12 && !grid.AutoGenerateColumns, "columns");
        Check(!grid.CanUserAddRows && !grid.CanUserDeleteRows, "fixed rows");
        Check(grid.SelectionUnit == DataGridSelectionUnit.Cell && grid.SelectionMode == DataGridSelectionMode.Single, "selection");
        Check(grid.Items.Cast<FormationRow>().Select(row => row.Id).SequenceEqual([37, 12, 91]), "physical order");
        Check(Text(7, 1) == "30", "clamped high mobility");
    }

    private string Text(int index, int row = 0) =>
        ((TextBlock)grid.Columns[index].GetCellContent(model.Rows[row])).Text;

    private Binding Column(int index, string path)
    {
        var column = (DataGridTextColumn)grid.Columns[index];
        Check(column.DisplayIndex == index && Equals(column.Header, label), "header");
        var binding = (Binding)column.Binding;
        Check(binding.Path.Path == path, "path");
        return binding;
    }

    public void ReadOnly(int index, string path, string expected)
    {
        Column(index, path);
        Check(grid.Columns[index].IsReadOnly && Text(index) == expected, "read-only value");
        grid.CurrentCell = new DataGridCellInfo(model.Rows[0], grid.Columns[index]);
        Check(!grid.BeginEdit() && !model.History.IsDirty, "read-only edit");
    }

    public void SortRanged()
    {
        var column = (DataGridTemplateColumn)grid.Columns[4];
        Check(Equals(column.Header, label) && column.SortMemberPath == "IsRanged" && column.CanUserSort, "sort key");
        var header = Children<DataGridColumnHeader>(grid).Single(h => h.Column == column);
        Click(header);
        Layout();
        Check(column.SortDirection == ListSortDirection.Ascending, "ascending");
        Check(grid.Items.Cast<FormationRow>().Select(row => row.IsRanged).SequenceEqual([false, false, true]), "false first");
        Click(header);
        Layout();
        Check(column.SortDirection == ListSortDirection.Descending, "descending");
        Check(grid.Items.Cast<FormationRow>().Select(row => row.IsRanged).SequenceEqual([true, false, false]), "true first");
        Check(!model.History.IsDirty, "sort without edits");
    }

    private CheckBox Range(int index) =>
        Children<CheckBox>(grid.Columns[4].GetCellContent(model.Rows[index])).Single();

    public void Toggle()
    {
        var box = Range(0);
        Check(AutomationProperties.GetName(box) == "远距离", "accessible label");
        Check(box.IsChecked == false && Range(1).IsChecked == true, "initial");
        Check(box.GetBindingExpression(ToggleButton.IsCheckedProperty)!.ParentBinding.Mode == BindingMode.OneWay, "mode");
        Click(box);
        Layout();
        Check(box.IsChecked == true && model.Rows[0].IsRanged && !model.Rows[2].IsRanged, "toggle on");
        Undo();
        Check(!model.Rows[0].IsRanged && Range(0).IsChecked == false, "undo toggle");
        Click(Range(1));
        Layout();
        Check(!model.Rows[1].IsRanged, "toggle off");
        Undo();
        Check(model.Rows[1].IsRanged && Range(1).IsChecked == true, "undo off");
    }

    public void Edit(int index, string field, string initial, string value, string boundary, params string[] invalid)
    {
        var binding = Column(index, $"Values[{field}]");
        Check(!grid.Columns[index].IsReadOnly && binding.UpdateSourceTrigger == UpdateSourceTrigger.LostFocus, "editable");
        Check(Text(index) == initial, "initial");
        var row = model.Rows[0];
        var original = new Dictionary<string, string>(row.Values);
        grid.CurrentCell = new DataGridCellInfo(row, grid.Columns[index]);
        Check(grid.BeginEdit(), "begin edit");
        Layout();
        var editor = (TextBox)grid.Columns[index].GetCellContent(row);
        var expression = editor.GetBindingExpression(TextBox.TextProperty)!;
        foreach (var text in invalid.Append("x"))
        {
            editor.Text = text;
            expression.UpdateSource();
            Check(Validation.GetHasError(editor) && row.Values[field] == initial, "invalid " + text);
        }
        editor.Text = boundary;
        Check(expression.ValidateWithoutUpdate(), "boundary");
        editor.Text = value;
        editor.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent, editor));
        Check(row.Values[field] == value, "lost focus");
        Check(grid.CommitEdit(DataGridEditingUnit.Cell, true), "commit cell");
        Check(grid.CommitEdit(DataGridEditingUnit.Row, true), "commit row");
        Layout();
        Check(row.Values[field] == value && Text(index) == value, "edited value");
        Check(original.All(pair => pair.Key == field || row.Values[pair.Key] == pair.Value), "isolated field");
        Undo();
        Check(Text(index) == initial && model.Rows[0].Values[field] == initial, "undo value");
    }
}
