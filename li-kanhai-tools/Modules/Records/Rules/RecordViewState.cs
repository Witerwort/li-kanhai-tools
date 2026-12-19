using LiKanhaiTools.Native.Records.Interaction;

namespace LiKanhaiTools;

internal sealed class RecordViewState
{
    public int? Column { get; private set; }
    public bool Descending { get; private set; }

    public void Reset() => (Column, Descending) = (null, false);

    public void Toggle(int column)
    {
        Descending = RecordTableModel.NextDescending(column, Column, Descending);
        Column = column;
    }

    public IReadOnlyList<int> Visible(RecordTable table, RecordFilterState state)
    {
        var rows = RecordTableModel.Filter(table, state);
        return Column is int column ? RecordTableModel.Sort(table, rows, column, Descending) : rows;
    }
}
