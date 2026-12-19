using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using QuhaiPersonalityEditor;

namespace LiKanhaiTools;

internal sealed partial class RosterPage
{
    private TraitRow[] traitRows = [];
    private readonly TraitDraft _draft = new();
    private readonly RosterEdits _traitEdits = new();

    private bool TraitChangesPending => current is not null && _draft.Changed(current.Data);

    private void EnableTraitCellEditing()
    {
        traits.BeginningEdit += (_, args) => args.Cancel = args.Row.Item is TraitRow row && !TraitLayout.CanEdit(row.Entry.Id);
        traits.CellEditEnding += (_, args) =>
        {
            if (args.EditAction != DataGridEditAction.Commit) return;
            var binding = args.EditingElement switch
            {
                System.Windows.Controls.TextBox input => input.GetBindingExpression(System.Windows.Controls.TextBox.TextProperty),
                System.Windows.Controls.ComboBox picker => picker.GetBindingExpression(Selector.SelectedValueProperty),
                _ => null
            };
            binding?.UpdateSource();
            args.Cancel = System.Windows.Controls.Validation.GetHasError(args.EditingElement);
            if (args.Cancel) status.Text = "请修正当前单元格的数值，或按 Esc 取消该格编辑。";
        };
        traits.PreviewMouseLeftButtonDown += (_, args) =>
        {
            for (var element = args.OriginalSource as DependencyObject; element is Visual; element = VisualTreeHelper.GetParent(element))
            {
                if (element is not DataGridCell { IsEditing: false, IsReadOnly: false } cell) continue;
                traits.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (cell.IsKeyboardFocusWithin) traits.BeginEdit();
                }), System.Windows.Threading.DispatcherPriority.Input);
                break;
            }
        };
    }

    private void LoadTraits()
    {
        _traitList.ClearPendingTrait();
        _draft.Reset(current?.Data ?? []);
        customTraitPreview.Visibility = Custom ? Visibility.Visible : Visibility.Collapsed;
        traits.Columns.Clear();
        traits.Columns.Add(new DataGridTextColumn { Header = "编号", Binding = new System.Windows.Data.Binding("Entry.Id"), IsReadOnly = true, Width = 56 });
        if (current is null)
        {
            traitRows = [];
            return;
        }
        _layout = new TraitLayout(Custom, current.FixedPersonalityCount, RosterResources.TraitDataOffset);
        _choices = Enum.GetValues<TraitChoices>().ToDictionary(kind => kind,
            kind => _layout.Options(kind, RosterResources.Conditions, RosterResources.Effects())?
                .Select(item => new Choice(item.Id, item.Name)).ToArray());
        traitRows = entries.Select(CreateTraitRow).ToArray();
        AddTraitColumns(_layout);
    }

    private void AddTraitColumns(TraitLayout layout)
    {
        foreach (var field in layout.Fields)
        {
            var binding = new System.Windows.Data.Binding($"[{field.Header}]")
            {
                Mode = field.ReadOnlyReason is null ? BindingMode.TwoWay : BindingMode.OneWay, ValidatesOnExceptions = true,
                UpdateSourceTrigger = UpdateSourceTrigger.Explicit
            };
            DataGridColumn column;
            if (_choices[field.Choices] is not { } choices) column = new DataGridTextColumn { Binding = binding };
            else
            {
                var known = choices.Select(choice => choice.Id).ToHashSet();
                choices = [.. choices, .. traitRows.Select(row => (int)row[field.Header]).Distinct()
                    .Where(id => !known.Contains(id)).Select(id => new Choice(id, $"{id:D3}  原值"))];
                var pickerStyle = new Style(typeof(System.Windows.Controls.ComboBox), (Style)FindResource("RosterPicker"));
                pickerStyle.Setters.Add(new Setter(System.Windows.Controls.ComboBox.IsDropDownOpenProperty, true));
                column = new DataGridComboBoxColumn
                {
                    ItemsSource = choices, DisplayMemberPath = nameof(Choice.Name),
                    SelectedValuePath = nameof(Choice.Id), SelectedValueBinding = binding,
                    EditingElementStyle = pickerStyle
                };
            }
            column.Header = field.Header;
            if (field.ReadOnlyReason is string reason)
            {
                var header = new Style(typeof(DataGridColumnHeader));
                header.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, reason));
                column.HeaderStyle = header;
                column.IsReadOnly = true;
            }
            column.Width = field.Width;
            column.CanUserSort = false;
            traits.Columns.Add(column);
        }
        traits.FrozenColumnCount = 2;
    }

    private TraitLayout? _layout;
    private Dictionary<TraitChoices, Choice[]?> _choices = [];

    private TraitRow CreateTraitRow(RosterEntry entry)
    {
        var row = new TraitRow(entry, _draft.Buffer, _layout!, _choices);
        if (Custom) row.PropertyChanged += (_, _) => RefreshCustomTraitPreview();
        return row;
    }

    private void RefreshCustomTraitPreview()
    {
        if (!Custom) return;
        customTraitPreview.Text = traits.SelectedItem is TraitRow row &&
            RosterResources.TraitPreview(_draft.Buffer, row.Entry.Offset) is { } preview
            ? "说明预览\n" + preview
            : "选择一条自建个性查看说明预览。";
    }

    private bool CommitTraitCell()
    {
        if (traits.CommitEdit(DataGridEditingUnit.Cell, true) && traits.CommitEdit(DataGridEditingUnit.Row, true)) return true;
        status.Text = "请修正当前单元格的数值或按 Esc 取消该格的编辑。";
        return false;
    }

    private void CreateTrait()
    {
        if (!_commands.AllowChange(false) || !CommitTraitCell() || current is null) return;
        try
        {
            var row = _traitList.StageTrait(
                () => CreateTraitRow(RosterEdits.CreateTrait(_draft, Custom, current.NewEntry, entry => (entry.Offset, entry.Id))),
                created =>
                {
                    traitRows = [.. traitRows, created];
                    Filter();
                });
            traits.SelectedItem = row;
            traits.ScrollIntoView(row, traits.Columns[1]);
            traits.CurrentCell = new DataGridCellInfo(row, traits.Columns[1]);
            traits.Focus();
            traits.BeginEdit();
        }
        catch (Exception ex) { status.Text = ex.Message; }
    }

    private void SaveTraits()
    {
        if (!_commands.AllowChange(false) || current is not { } document || !CommitTraitCell()) return;
        int? id = Selected?.Id;
        var pending = _traitList.PendingTrait;
        string? message = _traitEdits.CommitTrait(_draft, document.Data, pending?.Entry.Id,
            pending?.Name, document.EnsureCustomGameClosed, document.Save,
            () => { Load(id); return current is null ? status.Text : null; }, files.NotifyPersonalitiesSaved);
        if (message is not null) status.Text = message;
    }

    private void ResetTraits()
    {
        traits.CancelEdit(DataGridEditingUnit.Cell);
        traits.CancelEdit(DataGridEditingUnit.Row);
        _draft.Reset(current?.Data ?? []);
        Load(Selected?.Id);
    }

    private sealed class TraitRow(RosterEntry entry, byte[] bytes, TraitLayout fields,
        Dictionary<TraitChoices, Choice[]?> choices) : INotifyPropertyChanged
    {
        public RosterEntry Entry { get; } = entry;
        public string Name => (string)this["名称"];
        public event PropertyChangedEventHandler? PropertyChanged;

        public object this[string key]
        {
            get
            {
                TraitField field = fields[key];
                return RosterEdits.ReadTrait(bytes, Entry.Offset + field.Offset, field.Size,
                    field.Bit, field.Hex, field.Choices != TraitChoices.None, TacticDataService.DecodeText);
            }
            set
            {
                TraitField field = fields[key];
                if (!fields.Set(bytes, Entry.Offset, Entry.Id, field, value, this[key],
                    choices[field.Choices]?.Select(item => item.Id), RosterDocument.PutText)) return;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(System.Windows.Data.Binding.IndexerName));
            }
        }
    }
}
