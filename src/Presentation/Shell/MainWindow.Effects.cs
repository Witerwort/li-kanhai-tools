using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using Button = System.Windows.Controls.Button;
using MessageBox = System.Windows.MessageBox;

namespace LiKanhaiTools;

public partial class MainWindow
{
    private EffectBindings _effectDraft = EffectBindings.Empty;
    private EffectBindings? _appliedEffects;
    private PersonalityEffectReferences? _effectSources;
    private long _checkedRosterVersion;
    private byte? _editingNumber;

    private readonly Stack<EffectBindings> _effectHistory = new();

    private void ClearAppliedEffects()
    {
        _appliedEffects = null;
        NativeEffectNotice.Visibility = Visibility.Collapsed;
        _effectSources = null;
        EffectForm.Visibility = Visibility.Collapsed;
        EffectTags.IsEnabled = true;
        EffectPanel.IsEnabled = false;
        EffectIssue.Text = "请重新读取功能设置。";
        EffectTags.Children.Clear();
        _effectHistory.Clear();
        PublishEffects();
    }

    private void PublishEffects()
    {
        if (PersonalityHost.Content is RosterPage page)
            page.SetAppliedEffects(DataPath, _appliedEffects, _exeState.OfflineLayout || _exeState.UnverifiedEffects);
    }

    private void BindPersonalityEffects(SettingsAvailability availability)
    {
        bool invalid = _exeState.UnverifiedEffects;
        CustomOfficerSelectionSwitch.IsChecked = !invalid && _exeState.Effects.HasFlag(PersonalityEffects.CustomOfficerSelection);
        CustomOfficerSelectionSwitch.IsEnabled = availability.CanSetEffects && !invalid && !_exeState.OfflineLayout;
        CustomOfficerSelectionSwitch.ToolTip = invalid ? _exeState.Detail : availability.EffectsHint;
        _effectHistory.Clear();
        _effectSources = null;
        EffectForm.Visibility = Visibility.Collapsed;
        EffectTags.IsEnabled = true;
        EffectIssue.Text = "";
        if (invalid || !availability.CanSetEffects && !_exeState.OfflineLayout)
        {
            ClearAppliedEffects();
            EffectIssue.Text = invalid ? _exeState.Detail : availability.EffectsHint;
            _effectDraft = EffectBindings.Empty;
            return;
        }
        _appliedEffects = _effectDraft = _exeState.Bindings;
        var builtIn = _exeState.BuiltInEffects;
        NativeEffectNotice.Visibility = builtIn == EffectBindings.Empty ? Visibility.Collapsed : Visibility.Visible;
        NativeEffectNotice.Text = builtIn == EffectBindings.Empty ? "" : $"主程序已内置 {Labels(builtIn)}，这些效果及编号已占用。";
        EffectPanel.IsEnabled = !_exeState.OfflineLayout;
        PublishEffects();
        ShowEffects();
        if (_exeState.OfflineLayout) EffectIssue.Text = _exeState.Detail;
        else if (_exeState.TraitTextUpgrade)
            EffectIssue.Text = "可更新战斗个性。每次普攻损兵独立判定扣敌主将体力，取消每日限制。" +
                (_exeState.TraitPeriodUpgrade ? "受击损兵提高攻军改为按旬累计。" : "") +
                "退出游戏后保持设置不变，点「保存并应用」，无需解绑。";
    }

    private void ShowEffects(byte? target = null)
    {
        if (_appliedEffects == null) return;
        EffectTags.Children.Clear();
        Button? focus = null;
        foreach (var item in _effectDraft.Definitions.OrderBy(item => _effectDraft.Id(item.Key)))
        {
            byte? slot = _effectDraft.Id(item.Key);
            bool changed = slot != _appliedEffects.Id(item.Key);
            if (slot is not byte id) continue;
            var button = AddTag(item, id, changed);
            if (target == id) focus = button;
        }
        EffectUndo.IsEnabled = _effectHistory.Count != 0;
        EffectTags.Children.Add(EffectAdd);
        if (target != null) (focus ?? EffectAdd).Focus();
    }

    private Button AddTag(PersonalityEffectDefinition effect, byte id, bool changed)
    {
        string label = effect.Label(id);
        var tag = new Grid { Margin = new Thickness(0, 0, 7, 4) };
        var edit = new Button
        {
            Style = (Style)EffectPanel.FindResource("EffectTagStyle"), Content = label + (changed ? " ●" : ""), Tag = id, ToolTip = effect.ValueHint,
            Margin = new Thickness(0, 5, 4, 0), Padding = new Thickness(10, 5, 24, 5)
        };
        var remove = new Button
        {
            Content = "×", Tag = id, ToolTip = "删除 " + label, Width = 22, Height = 22,
            MinWidth = 0, MinHeight = 0, Padding = new Thickness(0),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right, VerticalAlignment = System.Windows.VerticalAlignment.Top
        };
        AutomationProperties.SetName(edit, "修改 " + label + (changed ? "，待应用" : ""));
        AutomationProperties.SetName(remove, "删除 " + label);
        edit.Click += EditEffect;
        remove.Click += RemoveEffect;
        tag.Children.Add(edit);
        tag.Children.Add(remove);
        EffectTags.Children.Add(tag);
        return edit;
    }

    private IEnumerable<EffectCandidate> Choices(byte? editing)
    {
        if (_effectSources == null || _appliedEffects == null) return [];
        var rows = _effectSources.Rows.Where(r => !PercentDamageTraitValues.IsHistorical(r));
        var reserved = _exeState.BuiltInEffects;
        return _effectDraft.Options(editing, _appliedEffects, rows, offline: false, _effectSources.Table)
            .Where(item => reserved.Id(item.Key) == null && reserved.Get(item.Slot) == null);
    }

    private IEnumerable<byte> Candidates(byte? editing) =>
        Choices(editing).Where(c => c.Reason == null).Select(c => c.Slot).Distinct();

    private bool CanManageEffects()
    {
        if (_saving || _closingPrograms || !_source.Ready || _appliedEffects == null || _exeState.OfflineLayout) return false;
        if (PersonalityHost.Content is RosterPage { BlocksFixedUpdate: true })
        {
            EffectIssue.Text = "请先保存或还原固定或自建个性页面的编辑。";
            return false;
        }
        return true;
    }

    private async void CheckEffects(object sender, RoutedEventArgs e) => await CheckEffectSources();

    private async Task CheckEffectSources()
    {
        if (!CanManageEffects() || EffectForm.Visibility == Visibility.Visible) return;
        string root = _root, exe = _exe;
        _checkedRosterVersion = _rosterSource?.Version ?? 0;
        _effectSources = null;
        EffectForm.Visibility = Visibility.Collapsed;
        EffectTags.IsEnabled = true;
        SetSettingsBusy(true);
        try
        {
            if (!CurrentRoster()) throw new InvalidDataException("请将个性编辑器的来源切换到当前游戏目录。");
            var accounts = await Task.Run(() => PersonalityEffectReferences.Accounts(root));
            string prompt = "请确认以下目录均归属当前游戏并允许只读检查其自建个性表：" +
                Environment.NewLine + string.Join(Environment.NewLine, accounts);
            if (MessageBox.Show(this, prompt, "确认账号范围", MessageBoxButton.OKCancel,
                    MessageBoxImage.Question) != MessageBoxResult.OK) return;
            var result = await Task.Run(() => PersonalityEffectReferences.Read(root, exe, accounts));
            if (root != _root || exe != _exe || !CurrentRoster()) throw new InvalidDataException("来源变化，请重读。");
            _effectSources = result;
            EffectIssue.Text = "";
        }
        catch (Exception error) { EffectIssue.Text = "无法确认个性来源，请核对目录并重新检查。" + error.Message; }
        finally
        {
            SetSettingsBusy(false);
            ShowEffects();
        }
    }

    private bool CurrentRoster() => _rosterSource == null ||
        (_checkedRosterVersion == _rosterSource.Version && _rosterSource.MatchesGame(DataPath));

    private Func<Task>? _refreshEffects = null;

    private async Task<bool> ReadyForTag(bool refresh = false)
    {
        if (!CanManageEffects() || EffectForm.Visibility == Visibility.Visible) return false;
        if (_effectSources == null || !CurrentRoster()) await CheckEffectSources();
        else if (refresh)
        {
            var snapshot = _effectSources;
            string root = _root, exe = _exe;
            SetSettingsBusy(true);
            try
            {
                await (_refreshEffects?.Invoke() ?? Task.Run(() => snapshot.RequireCurrent(root, exe)));
                if (snapshot != _effectSources || root != _root || exe != _exe || !CurrentRoster())
                    throw new InvalidDataException("来源变化，请重读。");
            }
            catch (Exception error)
            {
                _effectSources = null;
                EffectIssue.Text = "无法确认个性来源，请重新检查。" + error.Message;
                ShowEffects();
                return false;
            }
            finally { SetSettingsBusy(false); }
        }
        return _effectSources != null && CanManageEffects() && CurrentRoster();
    }

    private async void EditEffect(object sender, RoutedEventArgs e)
    {
        byte? editing = (sender as Button)?.Tag as byte?;
        if (!await ReadyForTag(refresh: true)) return;
        _editingNumber = editing;
        EffectTags.IsEnabled = false;
        EffectForm.Visibility = Visibility.Visible;
        EffectNumber.ItemsSource = Candidates(_editingNumber).Select(id => id.ToString("D3")).ToArray();
        EffectNumber.SelectedIndex = -1;
        EffectBehavior.ItemsSource = null;
        EffectBehavior.IsEnabled = StageButton.IsEnabled = false;
        EffectIssue.Text = EffectNumber.Items.Count == 0
            ? "没有可用组合。" + Environment.NewLine + BlockedChoices()
            : "";
        if (editing == null && EffectNumber.Items.Count > 0) EffectNumber.SelectedIndex = 0;
        EffectNumber.Focus();
    }

    private string BlockedChoices()
    {
        var blocked = Choices(_editingNumber).Where(c => c.Reason != null);
        return string.Join(Environment.NewLine, blocked.Select(c => $"{c.Slot:D3} · {c.Reason}"));
    }

    private void NumberSelected(object sender, SelectionChangedEventArgs e)
    {
        EffectBehavior.ItemsSource = null;
        EffectBehavior.IsEnabled = StageButton.IsEnabled = false;
        EffectIssue.Text = "";
        if (!byte.TryParse(EffectNumber.SelectedItem as string, out byte number)) return;
        var keys = Choices(_editingNumber).Where(c => c.Slot == number && c.Reason == null).Select(c => c.Key).ToHashSet();
        EffectBehavior.ItemsSource = _effectDraft.Definitions.Where(item => keys.Contains(item.Key));
        EffectBehavior.SelectedIndex = -1;
        EffectBehavior.IsEnabled = true;
        StageButton.IsEnabled = false;
    }

    private void BehaviorSelected(object sender, SelectionChangedEventArgs e)
    {
        StageButton.IsEnabled = EffectBehavior.SelectedItem is PersonalityEffectDefinition;
        EffectIssue.Text = "";
    }

    private void StageEffect(object sender, RoutedEventArgs e)
    {
        if (EffectBehavior.SelectedItem is not PersonalityEffectDefinition effect ||
            !byte.TryParse(EffectNumber.SelectedItem as string, out byte number)) return;
        if (!Choices(_editingNumber).Any(c => c.Slot == number && c.Key == effect.Key && c.Reason == null))
        {
            EffectIssue.Text = "该组合不可用，请取消后重新检查。";
            return;
        }
        ChangeEffects(draft => draft.Stage(_editingNumber, number, effect.Key, _appliedEffects!,
            _effectSources!.Rows.Where(r => !PercentDamageTraitValues.IsHistorical(r)), offline: false,
            _effectSources.Table), number);
    }

    private async void RemoveEffect(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: byte slot } && await ReadyForTag()) ChangeEffects(draft => draft.Without(slot), slot);
    }

    private void ChangeEffects(Func<EffectBindings, EffectBindings> change, byte slot)
    {
        if (!CanManageEffects() || _effectSources == null) return;
        try
        {
            if (!CurrentRoster()) throw new InvalidDataException("个性来源已变化，请重新检查。");
            var next = change(_effectDraft);
            _effectSources.Validate(_appliedEffects!, next);
            _effectHistory.Push(_effectDraft);
            _effectDraft = next;
            EffectIssue.Text = "";
            EffectForm.Visibility = Visibility.Collapsed;
            EffectTags.IsEnabled = true;
            ShowEffects(slot);

        }
        catch (Exception error) { EffectIssue.Text = error.Message; }
    }

    private void CancelEffect(object sender, RoutedEventArgs e)
    {
        EffectForm.Visibility = Visibility.Collapsed;
        EffectTags.IsEnabled = true;
        EffectIssue.Text = "";
        ShowEffects();
        EffectAdd.Focus();
    }

    private void UndoEffect(object sender, RoutedEventArgs e)
    {
        if (!_effectHistory.TryPop(out var previous)) return;
        _effectDraft = previous;
        CancelEffect(sender, e);
    }

    private void DiscardEffects(object sender, RoutedEventArgs e)
    {
        if (_appliedEffects == null) return;
        _effectHistory.Clear();
        _effectDraft = _appliedEffects;
        CancelEffect(sender, e);
    }

    private static string Labels(EffectBindings bindings)
    {
        var labels = bindings.Definitions.Where(e => bindings.Id(e.Key) != null)
            .Select(e => e.Label(bindings.Id(e.Key)!.Value));
        return string.Join("、", labels.DefaultIfEmpty("无"));
    }

    private static string DescribeChange(PersonalityEffectDefinition effect, byte? oldSlot, byte? newSlot) =>
        (oldSlot, newSlot) switch
        {
            (byte old, byte next) => $"{old:D3} → {next:D3} {effect.Name}",
            (_, byte added) => "添加 " + effect.Label(added),
            (byte removed, _) => "删除 " + effect.Label(removed),
            _ => throw new InvalidOperationException()
        };

    private bool ConfirmEffectChanges(SettingsDraft draft)
    {
        if (draft.EditingBinding) { SetNotice("请先确定或取消当前编辑。"); return false; }
        if (_appliedEffects == null)
        {
            if (!_exeState.UnverifiedEffects && _exeState.Effects == PersonalityEffects.None) return true;
            SetNotice("已有个性设置无法确认，请先检查主程序和备份。");
            return false;
        }
        if (draft.Bindings == _appliedEffects) return true;
        if (!CanManageEffects() || _effectSources == null || !CurrentRoster())
        {
            SetNotice("请先保存或还原个性编辑，再重新检查全部来源。");
            return false;
        }
        var changes = draft.Bindings.Definitions.Where(e => draft.Bindings.Id(e.Key) != _appliedEffects.Id(e.Key))
            .Select(e => DescribeChange(e, _appliedEffects.Id(e.Key), draft.Bindings.Id(e.Key)));
        string message = string.Join(Environment.NewLine, changes);
        var oldItems = Labels(_appliedEffects);
        var newItems = Labels(draft.Bindings);
        message += Environment.NewLine + $"全局绑定：{oldItems} → {newItems}";
        if (draft.Bindings.Get(40) != _appliedEffects.Get(40))
            message += Environment.NewLine + "040 涉及安南、心学、英主、缮甲。启用时原值 1 转 25，解除时按历史记录恢复。";
        string other = string.Join("、", _source.OtherChanges(draft));
        if (other.Length != 0) message += Environment.NewLine + "同时修改：" + other;
        message += Environment.NewLine + "影响全局，不迁移历史存档，重启游戏后生效。";
        return MessageBox.Show(this, message, "保存并应用", MessageBoxButton.OKCancel,
            MessageBoxImage.Warning) == MessageBoxResult.OK && CurrentRoster() && CanManageEffects();
    }
}
