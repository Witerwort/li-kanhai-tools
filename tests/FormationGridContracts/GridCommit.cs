using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

internal sealed partial class GridPage
{
    internal static int CommitChecks()
    {
        var test = new GridPage("F04 commit", "费用");
        foreach (var (index, value) in new[] { (3, "65535"), (5, "500"), (6, ""), (7, "30"),
                     (8, "50"), (9, "60"), (10, "70"), (11, "80") })
        {
            test.Direct(index, value, split: false);
            test.Direct(index, value, split: true);
        }
        test.Cancel();
        test.Invalid();
        test.FocusTransitions();
        test.Consecutive();
        test.CheckIsolation();
        test.SwitchDocument();
        return test.Assertions;
    }

    private TextBox StartEdit(int index, string value)
    {
        grid.CurrentCell = new DataGridCellInfo(model.Rows[0], grid.Columns[index]);
        Check(grid.BeginEdit(), "begin");
        Layout();
        var editor = (TextBox)grid.Columns[index].GetCellContent(model.Rows[0]);
        editor.Text = value;
        return editor;
    }

    private void CommitRow(bool split = false)
    {
        Check(grid.CommitEdit(DataGridEditingUnit.Cell, true), "commit cell");
        if (split)
        {
            Layout();
            Check(!model.History.CanUndo, "premature history");
        }
        Check(grid.CommitEdit(DataGridEditingUnit.Row, true), "commit row");
        Layout();
    }

    private void Direct(int index, string value, bool split)
    {
        string before = Text(index);
        StartEdit(index, value);
        CommitRow(split);
        Check(Text(index) == value, $"column {index} not updated");
        Check(model.History.CanUndo && model.History.IsDirty, $"column {index} split={split} history");
        Undo();
        Check(Text(index) == before, $"column {index} restore");
    }

    private void Cancel()
    {
        StartEdit(3, "111");
        Check(grid.CancelEdit(DataGridEditingUnit.Cell), "cancel cell");
        Check(grid.CancelEdit(DataGridEditingUnit.Row), "cancel row");
        Layout();
        Check(Text(3) == "765" && !model.History.CanUndo, "canceled");
        StartEdit(3, "765");
        CommitRow();
        Check(!model.History.IsDirty && !model.History.CanUndo, "unchanged");
    }

    private void Invalid()
    {
        var editor = StartEdit(3, "65536");
        Check(!grid.CommitEdit(DataGridEditingUnit.Cell, true), "invalid rejected");
        Layout();
        Check(Validation.GetHasError(editor) && !model.History.CanUndo, "invalid history");
        editor.Text = "111";
        CommitRow();
        Check(Text(3) == "111", "corrected");
        Undo();
        Check(Text(3) == "765", "corrected undo");
    }

    private void FocusTransitions()
    {
        var invalid = StartEdit(3, "-1");
        invalid.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent, invalid));
        Layout();
        Check(model.Rows[0].Values["cost"] == "765" && !model.History.CanUndo, "invalid blur");
        grid.CancelEdit(DataGridEditingUnit.Cell);
        grid.CancelEdit(DataGridEditingUnit.Row);
        var valid = StartEdit(3, "123");
        valid.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent, valid));
        Layout();
        Check(model.Rows[0].Values["cost"] == "123" && model.History.CanUndo, "focus commit");
        grid.CancelEdit(DataGridEditingUnit.Cell);
        grid.CancelEdit(DataGridEditingUnit.Row);
        Undo();
        Check(Text(3) == "765", "cancel after commit does not duplicate history");
    }

    private void Consecutive()
    {
        StartEdit(3, "111");
        CommitRow();
        StartEdit(3, "222");
        CommitRow();
        Check(Text(3) == "222", "second write");
        var undo = Children<ButtonBase>(page).Single(button => Equals(button.Content, "撤销"));
        Check(undo.IsEnabled, "first undo available");
        Click(undo);
        Layout();
        Check(Text(3) == "111", "first undo");
        Undo();
        Check(Text(3) == "765", "second undo");
    }

    private void SwitchDocument()
    {
        StartEdit(3, "555");
        CommitRow();
        Check(model.History.IsDirty, "old dirty");
        var prior = SynchronizationContext.Current;
        try
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(page.Dispatcher));
            var next = model.LoadAsync("replacement");
            var timeout = System.Diagnostics.Stopwatch.StartNew();
            while (!next.IsCompleted && timeout.Elapsed < TimeSpan.FromSeconds(5)) Layout();
            Check(next.IsCompleted, "replacement timeout");
            next.GetAwaiter().GetResult();
        }
        finally { SynchronizationContext.SetSynchronizationContext(prior); }
        Layout();
        Check(model.Path == "replacement" && Text(3) == "765", "replacement baseline");
        Check(!model.History.CanUndo && !model.History.IsDirty, "new document clean");
        Check(store.Loads == 2 && store.Writes == 0 && Application.Current.Windows.Count == 0, "isolated");
    }
}
