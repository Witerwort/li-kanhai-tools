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
        traits.BeginningEdit += (_, args) => args.Cancel = OfflineSource || args.Row.Item is TraitRow row && !TraitLayout.CanEdit(row.Entry.Id);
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

    private string? _effectShared;
    private EffectBindings? _effects;
    private bool _effectRefreshPending;
    private bool _offlineEffects;
    private bool OfflineSource => _offlineEffects && _effectShared != null && current != null &&
        RosterSource.BelongsToGame(_effectShared, current.Path, current.Kind);
    private bool RejectOfflineEdit()
    {
        if (!OfflineSource) return false;
        status.Text = "当前游戏使用未验证的离线布局，个性仅供查看，不能保存。";
        return true;
    }
    private EffectBindings ActiveEffects =>
        _effects != null && _effectShared != null && current != null &&
        files.MatchesGame(_effectShared) && RosterSource.BelongsToGame(_effectShared, current.Path, current.Kind)
            ? _effects : EffectBindings.Empty;

    internal void SetAppliedEffects(string shared, EffectBindings? bindings, bool offline = false)
    {
        if (!_effectRefreshPending && _effectShared == shared && bindings == _effects && _offlineEffects == offline) return;
        _offlineEffects = offline;
        _effectShared = shared;
        _effects = bindings;
        if (_layout == null || current == null) return;
        create.IsEnabled = Custom && !OfflineSource;
        UpdateDeleteButtons();
        _effectRefreshPending = true;
        if (!CommitTraitCell()) return;
        _choices[TraitChoices.Effect] = _layout.Options(TraitChoices.Effect, RosterResources.Conditions,
            RosterResources.Effects(ActiveEffects))?.Select(item => new Choice(item.Id, item.Name)).ToArray();
        while (traits.Columns.Count > 1) traits.Columns.RemoveAt(traits.Columns.Count - 1);
        AddTraitColumns(_layout);
        _effectRefreshPending = false;
        RefreshCustomTraitPreview();
    }

    private void LoadTraits()
    {
        _effectRefreshPending = false;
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
            kind => _layout.Options(kind, RosterResources.Conditions, RosterResources.Effects(ActiveEffects))?
                .Select(item => new Choice(item.Id, item.Name)).ToArray());
        traitRows = entries.Select(CreateTraitRow).ToArray();
        AddTraitColumns(_layout);
    }

    private void AddTraitColumns(TraitLayout layout)
    {
        var applied = ActiveEffects;
        bool longDescription = applied.Definitions.Any(effect =>
            effect.IsBattleTrait && effect.Name.Length >= 9 && applied.Id(effect.Key) != null);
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
            // 长描述另给编号和编辑框右侧箭头留出空间，未绑定时沿用原列宽。
            column.Width = field.Choices == TraitChoices.Effect && longDescription ? 256 : field.Width;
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
            RosterResources.TraitPreview(_draft.Buffer, row.Entry.Offset, ActiveEffects) is { } preview
            ? "说明预览\n" + preview
            : "选择一条自建个性查看说明预览。";
    }

    private bool CommitTraitCell()
    {
        if (traits.CommitEdit(DataGridEditingUnit.Cell, true) && traits.CommitEdit(DataGridEditingUnit.Row, true)) return true;
        status.Text = "请修正当前单元格的数值或按 Esc 取消该格的编辑。";
        return false;
    }

    private async Task<Dictionary<int, string>> UsedTraitIds(RosterDocument document)
    {
        var snapshot = files.Snapshot();
        var used = new Dictionary<int, string>();
        bool enabled = IsEnabled;
        try
        {
            IsEnabled = false;
            status.Text = "正在查找空闲个性编号…";
            await _commands.ReloadAsync(() => snapshot.ReferencedTraits(document),
                () => ReferenceEquals(current, document),
                ids => { used = ids; status.Text = ""; },
                error => status.Text = $"暂时无法核对引用，可先编辑草稿，保存时须重新核对。{error.Message}");
        }
        finally { IsEnabled = enabled; }
        return used;
    }

    private async Task CreateTrait()
    {
        if (RejectOfflineEdit() || !_commands.AllowChange(false) || !CommitTraitCell() || current is null) return;
        try
        {
            var document = current;
            var version = files.Version;
            if (document.Kind != RosterKind.CustomPersonality) return;
            var used = _traitList.PendingTrait == null ? await UsedTraitIds(document) : new Dictionary<int, string>();
            if (!_commands.AllowChange(false) || !ReferenceEquals(current, document) ||
                files.Version != version || RejectOfflineEdit()) return;
            var row = _traitList.StageTrait(
                () => CreateTraitRow(RosterEdits.CreateTrait(_draft, Custom, () => document.NewTrait(used), entry => (entry.Offset, entry.Id))),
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

    private bool CanSaveEffects(RosterDocument document)
    {
        if (_effectRefreshPending && _effectShared != null)
        {
            SetAppliedEffects(_effectShared, _effects, _offlineEffects);
            status.Text = "效果选项已变化，请重新核对个性再保存。";
            return false;
        }
        if (_layout == null) return false;
        if (RejectOfflineEdit()) return false;
        var active = ActiveEffects;
        foreach (var row in traitRows)
            foreach (var field in _layout.Fields.Where(f => f.Choices == TraitChoices.Effect))
            {
                int at = row.Entry.Offset + field.Offset;
                byte slot = _draft.Buffer[at];
                if (active.InvalidBattleValue(document.Data.AsSpan(at, 3), _draft.Buffer.AsSpan(at, 3)) is { } effect)
                {
                    status.Text = $"个性 {row.Entry.Id:D3} 的 {field.Header}「{effect.Name}」数值无效。{effect.ValueHint}";
                    return false;
                }
                if (PersonalityEffectDefinitions.FindDefault(slot) == null || active.Get(slot) != null) continue;
                if (document.Data.AsSpan(at, 3).SequenceEqual(_draft.Buffer.AsSpan(at, 3))) continue;
                status.Text = $"个性 {row.Entry.Id:D3} 的 {field.Header} 编号 {slot:D3} 未确认，请保留原值或选择已确认选项。";
                return false;
            }
        return true;
    }

    private void UpdateDeleteButtons()
    {
        bool visible = Custom && current?.Kind == RosterKind.CustomPersonality;
        deleteTrait.Visibility = undoDelete.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        deleteTrait.IsEnabled = visible && !OfflineSource && traits.SelectedItem is TraitRow;
        undoDelete.IsEnabled = visible && !OfflineSource && _draft.DeletedIds.Count > 0;
        if (_traitList.PendingTrait != null && traits.SelectedItem == _traitList.PendingTrait)
            deleteTrait.Content = "撤回新建个性";
        else deleteTrait.Content = "删除选中个性";
    }

    private async Task DeleteTrait()
    {
        if (!_commands.AllowChange(false) || current is not { Kind: RosterKind.CustomPersonality } document ||
            !CommitTraitCell() || traits.SelectedItem is not TraitRow row) return;
        try
        {
            var version = files.Version;
            bool pending = ReferenceEquals(_traitList.PendingTrait, row);
            bool Current() => _commands.AllowChange(false) && !OfflineSource && ReferenceEquals(current, document)
                && files.Version == version && ReferenceEquals(traits.SelectedItem, row);
            if (!RosterEdits.ConfirmDelete(Custom, OfflineSource, Current, () => ConfirmTraitRemoval(row, pending))) return;
            if (!pending && !await CheckTraitUses(document, [row.Entry.Id])) return;
            if (!Current()) return;
            _draft.Delete(document.Data, row.Entry.Offset, row.Entry.Id, pending);
            if (pending) _traitList.ClearPendingTrait();
            traitRows = traitRows.Where(item => !ReferenceEquals(item, row)).ToArray();
            Filter();
            status.Text = pending ? "已撤回本次新建，未写入文件。"
                : $"个性 {row.Entry.Id:D3} 待删除，可撤销。点击「保存到文件」后生效。";
        }
        catch (Exception ex) { status.Text = ex.Message; }
    }

    private bool ConfirmTraitRemoval(TraitRow row, bool pending)
    {
        string name = string.IsNullOrWhiteSpace(row.Name) ? "未命名" : row.Name;
        string action = pending ? "撤回新建" : "删除";
        string detail = pending ? "仅撤回这一行，不能撤销。"
            : "保存后停用该编号。将检查同账号武将和关联剧本，旧存档未检查，可能出现个性缺失或编号复用。";
        return System.Windows.MessageBox.Show(Window.GetWindow(this),
            $"确认{action}个性 {row.Entry.Id:D3}「{name}」？\n{detail}", action + "个性",
            MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) == MessageBoxResult.OK;
    }

    private void UndoTraitDeletion()
    {
        if (!_commands.AllowChange(false) || !Custom || current?.Kind != RosterKind.CustomPersonality ||
            RejectOfflineEdit() || !CommitTraitCell() || _draft.DeletedIds.Count == 0) return;
        int id = _draft.UndoDelete();
        var deleted = _draft.DeletedIds;
        traitRows = entries.Where(entry => !deleted.Contains(entry.Id)).Select(CreateTraitRow).ToArray();
        if (_traitList.PendingTrait is { } pending) traitRows = [.. traitRows, pending];
        Filter(id);
        status.Text = $"已撤销个性 {id:D3} 的删除，其他改动保留。";
    }

    private async Task<bool> CheckTraitUses(RosterDocument document, int[] ids, int? pendingOnly = null)
    {
        if (files.OfficerBlocked(pendingOnly))
        {
            status.Text = "请等武将页操作结束，并保存或还原武将改动后再试。";
            return false;
        }
        var version = files.Version;
        var officersAtStart = files.OfficerRevision;
        var snapshot = files.Snapshot();
        bool passed = false;
        bool enabled = IsEnabled;
        try
        {
            IsEnabled = false;
            status.Text = "正在核对武将和关联剧本的个性引用…";
            await _commands.ReloadAsync(() => { snapshot.CheckTraitRemoval(document, ids); return true; },
                () => ReferenceEquals(current, document), ok => passed = ok, error => status.Text = error.Message);
        }
        finally { IsEnabled = enabled; }
        if (!passed || _commands.IsClosed) return false;
        if (files.Version == version && files.OfficerRevision == officersAtStart && !files.OfficerBlocked(pendingOnly) &&
            ReferenceEquals(current, document) && !OfflineSource) return true;
        status.Text = "核对期间来源、武将或编辑状态已变化，请重新确认。";
        return false;
    }

    private async Task SaveTraits()
    {
        if (!_commands.AllowChange(false) || current is not { } document || !CommitTraitCell()) return;
        if (!CanSaveEffects(document)) return;
        int? id = Selected?.Id;
        var pending = _traitList.PendingTrait;
        var targets = _draft.ReferenceTargets(pending?.Entry.Id);
        if (targets.Length != 0)
        {
            try
            {
                int? pendingOnly = _draft.DeletedIds.Count == 0 ? pending?.Entry.Id : null;
                if (!await CheckTraitUses(document, targets, pendingOnly) || !CanSaveEffects(document)) return;
            }
            catch (Exception ex) { status.Text = ex.Message; return; }
        }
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
