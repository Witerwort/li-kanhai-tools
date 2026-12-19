using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using QuhaiPersonalityEditor;
using Button = System.Windows.Controls.Button;
using ComboBox = System.Windows.Controls.ComboBox;
using ListBox = System.Windows.Controls.ListBox;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using TextBox = System.Windows.Controls.TextBox;
using UserControl = System.Windows.Controls.UserControl;

namespace LiKanhaiTools;

internal sealed partial class RosterPage
{
    private async Task ReloadAsync()
    {
        if (!AllowChange()) return;
        var snapshot = files.Snapshot();
        bool custom = Custom;
        bool readOfficers = officers;
        string active = ActiveScenarioPath;
        int? selected = Selected?.Id;
        var document = current;
        long version = files.Version;
        long personalities = _personalityVersion;
        IsEnabled = false;
        try
        {
            await _commands.ReloadAsync(() => RosterLoader.Read(snapshot, readOfficers, custom, active),
                () => CurrentDocument(document, version) && _personalityVersion == personalities,
                data => BindDocument(data, selected), error => status.Text = error.Message,
                fixedSource: !readOfficers && !custom ? snapshot.Shared : null);
            if (officers && !_commands.IsClosed) RefreshScenarioCatalog(refresh: true);
        }
        finally { if (!_commands.IsClosed) IsEnabled = true; }
    }

    private void Load(int? selectId = null)
    {
        if (AllowChange()) ReadSource(false, Custom, null, data => BindDocument(data, selectId));
    }

    private void ReadSource(bool reversible, bool custom, string? file, Action<RosterLoader.Snapshot> bind) =>
        _commands.ReadSource(reversible, () => RosterLoader.Read(files.Snapshot(), officers, custom, file ?? ActiveScenarioPath),
            bind, RestoreSource, () => BindDocument(null, null), error => status.Text = error.Message);

    private void BindDocument(RosterLoader.Snapshot? data, int? selectId)
    {
        BindRosterSource(data);
        BindRosterStatus(data);
        if (!officers) LoadTraits();
        Filter(selectId);
        SyncScenarioPicker();
    }

    private void BindRosterSource(RosterLoader.Snapshot? data)
    {
        loadedSource = source.SelectedIndex;
        editor = null;
        editingEntry = null;
        editorHost.Content = null;
        fixedPersonalities = data?.Fixed;
        current = data?.Current;
        entries = data?.Entries ?? [];
        personalityChoices = data is null || !officers ? [] : PersonalityChoices(data.Personalities);
        policies = data is null ? [] : PolicyChoices(data.Fixed.Data);
        officerNames = data?.Names ?? [];
        path.Text = current?.Path ?? "";
    }

    private void BindRosterStatus(RosterLoader.Snapshot? data)
    {
        status.Text = Custom
            ? officers ? "自建存档在游戏关闭时保存，下次启动读取。"
                : "条件 2 扩展仅显示存档原值。类型及标志由游戏载入时生成。请退出游戏后保存。"
            : "保存后，游戏下次加载对应剧本时读取文件。";
        if (data?.Warning is not null) status.Text += " " + data.Warning;
    }

    private readonly RosterListViewModel<RosterEntry> _officerList = new(row => row.Id, row => row.Label);
    private readonly RosterListViewModel<TraitRow> _traitList = new(row => row.Entry.Id, row => row.Name);

    private void RestoreSearch(string text)
    {
        search.Text = text;
        if (officers && _commands.IsBusy && !_commands.IsClosed)
            status.Text = "正在处理当前来源，请稍候。";
    }

    private void WithoutSelectionEvents(Action bind)
    {
        bool wasSelecting = selecting;
        selecting = true;
        try { bind(); }
        finally { selecting = wasSelecting; }
    }

    private void Filter(int? restoreId = null)
    {
        string text = search.Text;
        WithoutSelectionEvents(() => BindFilteredRows(text, restoreId));
        _commands.SearchBound(text);
        SelectionChanged();
    }

    private void BindFilteredRows(string text, int? restoreId)
    {
        if (officers)
        {
            _officerList.Officers(entries, text, restoreId);
            list.ItemsSource = _officerList.Rows;
            list.SelectedItem = _officerList.Selected;
        }
        else
        {
            _traitList.Traits(traitRows, text, Selected?.Id, _traitList.PendingTrait?.Entry.Id, restoreId);
            traits.ItemsSource = _traitList.Rows;
            traits.SelectedItem = _traitList.Selected;
        }
    }

    private void RenderDetail()
    {
        var selected = Selected;
        create.IsEnabled = current is not null && Custom;
        if (clearHearts is not null)
        {
            clearHearts.Visibility = Custom ? Visibility.Visible : Visibility.Collapsed;
            clearHearts.IsEnabled = current?.HasCustomHeartExtension == true;
        }
        if (current is null || selected is null)
        {
            _portraitSelection.Clear();
            portrait.Source = null;
            portraitNote.Text = "";
            officerHeading.Text = "";
            detail.Text = current is null ? "请选择可用的数据文件。" : "没有符合搜索条件的记录。";
            return;
        }
        string description = officers ? RenderOfficerDetail(selected) : selected.Detail;
        detail.Text = officers ? description : $"{selected.Name}  ·  {selected.Id}\n{description}";
    }

    private string RenderOfficerDetail(RosterEntry selected)
    {
        var layout = new OfficerLayout(Custom, selected.Offset, false);
        int portraitId = current!.ReadWord(layout["头像资源 ID"].Offset);
        ShowPortrait(selected.Name, portraitId);
        officerHeading.Text = $"{selected.Name}  ·  {selected.Id:D4}";
        var personalities = layout["个性"];
        var tactic = layout["战法"];
        var tactics = Enumerable.Range(0, tactic.Count)
            .Select(i => RosterResources.Tactic(fixedPersonalities!.Data, current.Data[tactic.Slot(i)])).OfType<string>();
        var names = personalityChoices.ToDictionary(p => p.Id, p => p.Name);
        var traits = Enumerable.Range(0, personalities.Count).Select(i => current.ReadWord(personalities.Slot(i)))
            .Where(id => id != 0).Select(id => names.GetValueOrDefault(id, $"ID {id}"));
        string description = $"个性  {string.Join("、", traits)}\n战法  {string.Join("、", tactics)}";
        int doctrine = current.Data[layout["主义"].Offset];
        int policy = current.Data[layout["政策"].Offset];
        int level = current.Data[layout["施政等级"].Offset];
        int affinity = current.Data[layout["相性"].Offset];
        description += $"\n\n政策  {NameOf(policies, policy)}    施政等级  {level}\n主义  {NameOf(Doctrines, doctrine)}    相性  {affinity}";
        int sex = current.Data[layout["性别"].Offset];
        ushort born = current.ReadWord(layout["生年"].Offset);
        ushort died = current.ReadWord(layout["卒年"].Offset);
        description += $"\n性别  {(sex == 0 ? "男" : sex == 1 ? "女" : $"ID {sex}")}    生年  {born}    卒年  {died}";
        description += $"\n\n亲爱武将  {RelationshipSummary(layout["亲爱武将"])}\n厌恶武将  {RelationshipSummary(layout["厌恶武将"])}";
        description += $"\n父亲  {OfficerName(current.ReadWord(layout["父亲"].Offset))}" +
            $"    母亲  {OfficerName(current.ReadWord(layout["母亲"].Offset))}" +
            $"    配偶  {OfficerName(current.ReadWord(layout["配偶"].Offset))}";
        int[]? heart = Custom ? current.ReadCustomHeart(selected.Id) : Enumerable.Range(0, layout["内心"].Count)
            .Select(i => (int)unchecked((short)current.ReadWord(layout["内心"].Slot(i)))).ToArray();
        description += "\n\n内心\n" + (heart is null ? "未保存独立的固定内心" : string.Join("    ",
            RosterDocument.HeartNames.Select((name, i) => $"{name} {heart[i]:+0;-0;0}")));
        return description;
    }

    private readonly PortraitSelection _portraitSelection = new();

    private void ShowPortrait(string officerName, int resourceId)
    {
        portrait.Source = null;
        portrait.Visibility = Visibility.Collapsed;
        portraitNote.Text = $"头像资源 {resourceId}\n未匹配到本地立绘";
        _ = _portraitSelection.ShowAsync<BitmapImage>(portraitDirectory, files.Root, officerName, resourceId,
            static path => RosterSource.ReadPortrait(path, DecodePortrait),
            (image, byName) =>
            {
                portrait.Source = image;
                portrait.Visibility = Visibility.Visible;
                portraitNote.Text = $"头像资源 {resourceId}" + (byName ? " · 同名参考图" : "");
            },
            error => portraitNote.Text = $"头像资源 {resourceId}\n读取失败。{error.Message}");
    }

    private static BitmapImage DecodePortrait(Stream stream)
    {
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.DecodePixelHeight = 420;
        bitmap.StreamSource = stream;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }

    private string RelationshipSummary(OfficerField field)
    {
        var ids = Enumerable.Range(0, field.Count).Select(i => current!.ReadWord(field.Slot(i))).Where(id => id != 0).ToArray();
        return ids.Length == 0 ? "无" : string.Join("、", ids.Select(OfficerName));
    }

    private string OfficerName(ushort id) => id == 0 ? "无" : officerNames.GetValueOrDefault(id, $"#{id}");

    private static string NameOf(Choice[] choices, int id) =>
        choices.FirstOrDefault(option => option.Id == id)?.Name ?? $"ID {id}";

    internal static readonly Choice[] Doctrines =
        RosterEdits.Doctrines.Select(item => new Choice(item.Id, item.Name)).ToArray();

    internal static Choice[] PolicyChoices(byte[] shared) =>
        RosterResources.Policies(shared).Select(item => new Choice(item.Id, item.Name)).ToArray();

    private static Choice[] PersonalityChoices(RosterEntry[] rows) =>
        [new(0, "无"), .. rows.Select(e => new Choice(e.Id, e.Name))];

    private void RefreshPersonalityChoices()
    {
        if (_commands.IsClosed || current is null) return;
        _personalityVersion++;
        try
        {
            var traitsSource = RosterLoader.FixedTraits(Shared);
            var (choices, warning) = RosterLoader.Personalities(files, traitsSource);
            fixedPersonalities = traitsSource;
            personalityChoices = PersonalityChoices(choices);
            editor?.RefreshPersonalityChoices(personalityChoices);
            RenderDetail();
            status.Text = warning ?? "已刷新个性列表。";
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            status.Text = $"刷新个性列表失败。{ex.Message}";
        }
    }

    internal bool BlocksFixedUpdate => _commands.IsBusy || HasUnsavedEdit;

    internal bool HasUnsavedEdit => officers ? editor?.IsDirty == true : !CommitTraitCell() || TraitChangesPending;

    internal bool IsEditingFixedFile(string file) => _commands.IsEditingFixedFile(
        current?.Kind == RosterKind.FixedPersonality ? current.Path : null, file);

    internal void RefreshFixedFile(string file)
    {
        if (IsEditingFixedFile(file) && !HasUnsavedEdit) Load(Selected?.Id);
    }

    private bool AllowChange()
    {
        if (_commands.IsClosed) return false;
        if (_commands.AllowChange(HasUnsavedEdit)) return true;
        if (_commands.IsBusy)
        {
            status.Text = "正在处理当前来源，请稍候。";
            return false;
        }
        status.Text = "请先保存或还原当前表单，再切换记录或来源。";
        return false;
    }

    private void SelectionChanged()
    {
        if (selecting) return;
        if (!officers)
        {
            RenderDetail();
            RefreshCustomTraitPreview();
            return;
        }
        if (!AllowChange())
        {
            WithoutSelectionEvents(() => list.SelectedItem = editingEntry);
            return;
        }
        RenderDetail();
        Edit(Selected, createNew: false);
    }

    private void Edit(RosterEntry? selected, bool createNew = true)
    {
        if (!AllowChange()) return;
        editor = null;
        editingEntry = null;
        editorHost.Content = null;
        if (current is null || NeedsSelection(selected, createNew))
        {
            editorHost.Content = new TextBlock { Text = current is null ? "请选择可用的数据文件。" : "选择一条记录后即可直接编辑。",
                Margin = new Thickness(8, 14, 8, 0) };
            return;
        }
        try
        {
            var entry = selected ?? current.NewEntry();
            editingEntry = selected;
            if (selected is null && officers) ShowNewOfficer();
            OpenEditor(entry, selected);
        }
        catch (Exception ex) { status.Text = ex.Message; }
    }

    private bool NeedsSelection(RosterEntry? selected, bool createNew) =>
        (selected is null && !createNew) || (!officers && selected?.Id == 0);

    private void ShowNewOfficer()
    {
        officerHeading.Text = "新建武将";
        _portraitSelection.Clear();
        portrait.Source = null;
        portraitNote.Text = "";
    }

    private void OpenEditor(RosterEntry entry, RosterEntry? selected)
    {
        Choice[] people = [new(0, "无"), .. officerNames.OrderBy(pair => pair.Key).Select(pair => new Choice(pair.Key, pair.Value))];
        RosterEditDialog? created = null;
        created = new RosterEditDialog(current!, entry, selected is null, personalityChoices, people, fixedPersonalities!.Data,
            () =>
            {
                editor = null;
                _commands.OfficerSaved(text => search.Text = text, () => Load(entry.Id));
                status.Text = (current is null ? "已保存，重新载入失败。" : "已保存。 ") + status.Text;
            },
            () =>
            {
                editor = null;
                if (selected is null) RenderDetail();
                Edit(selected, createNew: false);
            }) { CanSubmit = () => _commands.AllowChange(false) && ReferenceEquals(editor, created) };
        editor = created;
        editorHost.Content = editor;
    }
}
