using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Brushes = System.Windows.Media.Brushes;
using CheckBox = System.Windows.Controls.CheckBox;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using ComboBox = System.Windows.Controls.ComboBox;
using Control = System.Windows.Controls.Control;
using DataFormats = System.Windows.DataFormats;
using DragDropEffects = System.Windows.DragDropEffects;
using DragEventArgs = System.Windows.DragEventArgs;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MessageBox = System.Windows.MessageBox;
using NumberBox = Wpf.Ui.Controls.NumberBox;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using Point = System.Windows.Point;
using SaveFileDialog = Microsoft.Win32.SaveFileDialog;
using SelectionChangedEventArgs = System.Windows.Controls.SelectionChangedEventArgs;
using TextBox = System.Windows.Controls.TextBox;
using TextChangedEventArgs = System.Windows.Controls.TextChangedEventArgs;

namespace LiKanhaiTools;

/// <summary>战法制作页：生成战法标题图，并把战法写入共享剧本 fixdataex.s14 的槽位。</summary>
public partial class TacticMakerPage : System.Windows.Controls.UserControl
{
    private static readonly TimeSpan PreviewDelay = TimeSpan.FromMilliseconds(320);
    private static readonly IReadOnlyList<TacticEffectOption> EffectChoices =
        [new TacticEffectOption(0, "无"), .. TacticCatalog.Effects];

    private readonly DispatcherTimer _previewTimer;
    private TacticFile? _file;
    private string? _pendingDefaultPath;
    private Task? _fontTask;
    private string? _fontPath;
    private bool _busy;
    private bool _loadedOnce;
    private readonly TacticViewModel _model;
    private readonly Func<string, string?> _selectPng;
    private readonly Func<int, string, bool> _confirmTexture;
    private readonly Action<string, Exception> _outputError;
    private readonly Func<bool> _discard;
    private readonly Func<int, string, bool> _confirmDelete;
    private readonly Func<string, int, Task<BitmapSource?>> _original;
    private const string ImportedInfo = "已导入标题图，保存时写入大小两张纹理";
    internal bool IsBusy => _busy;
    private bool _loadingFields;

    public TacticMakerPage() : this(null) { }

    public TacticMakerPage(string? defaultDataPath) : this(defaultDataPath, new TacticViewModel(DesktopServices.CreateTactics())) { }

    internal TacticMakerPage(string? defaultDataPath, Func<string, Task<TacticFile>> load,
        Func<string, string, string, string?, string, Task> export,
        Func<string, int, string, string, string?, byte[]?, string, Task<string>> write,
        Func<string, string?> select, Func<int, string, bool> confirm, Action<string, Exception> error)
        : this(defaultDataPath, new TacticViewModel(DesktopServices.CreateTactics(), load,
            (target, name, title) => export(target, name, title.Palette, title.Font, title.Effect),
            (file, slot, name, title) => write(file.Path, slot, name, title.Palette, title.Font, title.Image, title.Effect)))
    {
        _selectPng = select;
        _confirmTexture = confirm;
        _outputError = error;
    }

    internal TacticMakerPage(string? defaultDataPath, Func<string, Task<TacticFile>> load,
        Func<TacticFile, int, TacticDraft> read, Func<TacticFile, TacticDraft, bool, Task> save,
        Func<TacticFile, int, Task> delete, Func<bool> discard, Func<int, string, bool> confirmDelete,
        Action<string, Exception> error, Func<string, int, Task<BitmapSource?>> original)
        : this(defaultDataPath, new TacticViewModel(new TacticDocumentStore(
            DesktopServices.CreateTactics(), load, read, save, delete)))
    {
        _discard = discard;
        _confirmDelete = confirmDelete;
        _outputError = error;
        _original = original;
    }

    internal TacticMakerPage(string? defaultDataPath, TacticViewModel model)
    {
        _model = model;
        _discard = AskDiscard;
        _confirmDelete = ConfirmDelete;
        _original = ReadOriginalAsync;
        _selectPng = SelectPng;
        _confirmTexture = ConfirmTexture;
        _outputError = ShowError;
        DataContext = model;
        InitializeComponent();
        _previewTimer = new DispatcherTimer { Interval = PreviewDelay };
        _previewTimer.Tick += Preview_Tick;
        InitializeChoices();
        PinyinBox.TextChanged += (_, _) => UpdateSummary();
        KeepTemplateCheck.Click += (_, _) => UpdateSummary();
        ApplyTextureCheck.Click += (_, _) => CaptureEdits();
        foreach (var box in new[] { Effect1ValueBox, Effect1DurationBox, Effect2ValueBox, Effect2DurationBox })
            box.ValueChanged += (_, _) => UpdateSummary();
        if (!string.IsNullOrWhiteSpace(defaultDataPath) && File.Exists(defaultDataPath))
        {
            PathBox.Text = defaultDataPath;
            _pendingDefaultPath = defaultDataPath;
        }
        UpdateSummary();
    }

    private sealed class Choice
    {
        public Choice(int id, string display)
        {
            Id = id;
            Display = display;
        }

        public int Id { get; }
        public string Display { get; }

        public override string ToString() => Display;
    }

    private void InitializeChoices()
    {
        var initial = TacticViewModel.InitialFields();
        PaletteBox.ItemsSource = TacticCatalog.Palettes;
        PaletteBox.DisplayMemberPath = nameof(TitlePalette.Name);
        PaletteBox.SelectedIndex = 0;
        TitleEffectBox.ItemsSource = TacticTitleRenderer.StaticEffects;
        TitleEffectBox.SelectedIndex = 0;

        CategoryBox.ItemsSource = TacticCatalog.Categories;
        CategoryBox.DisplayMemberPath = nameof(TacticCategoryOption.Name);
        CategoryBox.SelectedItem = TacticCatalog.Categories.First(option => option.Id == initial.Category);

        AbilityBox.ItemsSource = TacticCatalog.Abilities;
        AbilityBox.DisplayMemberPath = nameof(TacticAbilityOption.Name);
        AbilityBox.SelectedItem = TacticCatalog.Abilities.First(option => option.Id == initial.Ability);

        foreach (var (box, effectId) in new[] { (Effect1Box, initial.Effect1Id), (Effect2Box, initial.Effect2Id) })
        {
            box.ItemsSource = EffectChoices;
            box.DisplayMemberPath = nameof(TacticEffectOption.Name);
            box.SelectedItem = EffectChoices.First(option => option.Id == effectId);
        }

        foreach (var (box, range) in new[] { (Effect1RangeBox, initial.Effect1Range), (Effect2RangeBox, initial.Effect2Range) })
        {
            box.ItemsSource = TacticCatalog.Ranges;
            box.DisplayMemberPath = nameof(TacticRangeOption.Name);
            box.SelectedItem = TacticCatalog.Ranges.First(option => option.Id == range);
        }

        UpdatePaletteSwatch();
        UpdateEffectControls();
    }

    private async void Page_Loaded(object sender, RoutedEventArgs e)
    {
        if (_loadedOnce) return;
        _loadedOnce = true;
        _previewTimer.Stop();
        string? path = _pendingDefaultPath;
        _pendingDefaultPath = null;
        if (path is not null && File.Exists(path))
        {
            await LoadFileAsync(path);
            return;
        }
        if (path is not null)
            StateText.Text = $"未找到共享剧本：{path}。可点“选择文件”或把 fixdataex.s14 拖到此页。";
        await RefreshPreviewAsync(quiet: true);
    }

    // ── 载入共享剧本 ────────────────────────────────────────────────

    private TacticSnapshot Snapshot() => SnapshotOf(BuildDraft());

    private TacticSnapshot SnapshotOf(TacticDraft draft) =>
        _model.Snapshot(draft, KeepTemplateCheck.IsChecked == true, ApplyTextureCheck.IsChecked == true,
            PaletteBox.SelectedIndex, TitleEffectBox.SelectedIndex);

    private void CaptureEdits() => CaptureDraft(BuildDraft());

    private void CaptureDraft(TacticDraft draft)
    {
        if (!_loadingFields && !_busy && _file is not null && _model.Slot == draft.SlotId)
            _model.Capture(SnapshotOf(draft));
    }

    internal bool ConfirmDiscard()
    {
        CaptureEdits();
        return !_busy && (!_model.History.IsDirty || _discard());
    }

    private bool AskDiscard() => MessageBox.Show(Window.GetWindow(this),
            "战法有未保存的修改，是否放弃？", "战法制作", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _model.Undo() is not { } snapshot) return;
        _previewTimer.Stop();
        var draft = snapshot.Draft;
        _loadingFields = true;
        try
        {
            NameBox.Text = draft.Name;
            PinyinBox.Text = draft.Pinyin;
            BaseTacticBox.SelectedItem = BaseTacticBox.Items.OfType<Choice>().FirstOrDefault(x => x.Id == draft.BaseTacticId);
            FillEffects(draft);
            KeepTemplateCheck.IsChecked = snapshot.Keep;
            ApplyTextureCheck.IsChecked = snapshot.Title;
            PaletteBox.SelectedIndex = snapshot.Palette;
            UpdatePaletteSwatch();
            TitleEffectBox.SelectedIndex = snapshot.Effect;
        }
        finally { _loadingFields = false; }
        if (snapshot.Image is { } bytes)
            ShowImportedTitle(RenderImportedTitle(bytes));
        else
            SchedulePreviewRefresh();
        UpdateSummary();
    }

    private async Task<bool> LoadFileAsync(string path, bool committed = false)
    {
        if (_busy) return false;
        CaptureEdits();
        _busy = true;
        UpdateActionStates();
        string previous = StateText.Text;
        try
        {
            StateText.Text = "正在载入共享剧本…";
            var selection = await _model.OpenAsync(path, SelectedSlotId(TacticViewModel.InitialFields().SlotId), _discard);
            if (selection is null)
            {
                StateText.Text = previous;
                return false;
            }
            await DisplayAsync(selection);
            StateText.Text = "已载入全部战法。选中编号可读取原始效果和标题图，保存时直接覆盖，不生成备份。";
            return true;
        }
        catch (Exception error)
        {
            StateText.Text = error.Message;
            _outputError("无法载入共享剧本", error);
            return false;
        }
        finally
        {
            if (_file is not null) PathBox.Text = _file.Path;
            _busy = false;
            UpdateActionStates();
        }
    }

    private void PopulateSlots(TacticFile file, int preferredId)
    {
        Choice[] choices = file.Slots.Select(slot => new Choice(slot.Id, $"{slot.Id} · {slot.Name}")).ToArray();
        SlotBox.ItemsSource = choices;
        SlotBox.SelectedItem = choices.FirstOrDefault(choice => choice.Id == preferredId) ?? choices.FirstOrDefault();
    }

    private void FillEffects(TacticDraft d)
    {
        CategoryBox.SelectedItem=TacticCatalog.Categories.FirstOrDefault(x=>x.Id==d.Category);
        AbilityBox.SelectedItem=TacticCatalog.Abilities.FirstOrDefault(x=>x.Id==d.Ability);
        TargetBaseCheck.IsChecked=d.CanTargetBase;
        Effect1Box.SelectedItem=EffectChoices.FirstOrDefault(x=>x.Id==d.Effect1Id);
        Effect2Box.SelectedItem=EffectChoices.FirstOrDefault(x=>x.Id==d.Effect2Id);
        Effect1RangeBox.SelectedItem=TacticCatalog.Ranges.FirstOrDefault(x=>x.Id==d.Effect1Range);
        Effect2RangeBox.SelectedItem=TacticCatalog.Ranges.FirstOrDefault(x=>x.Id==d.Effect2Range);
        Effect1ValueBox.Value=d.Effect1Value;Effect2ValueBox.Value=d.Effect2Value;
        Effect1DurationBox.Value=d.Effect1Duration;Effect2DurationBox.Value=d.Effect2Duration;
        UpdateEffectControls();
    }

    private async Task LoadSelectedTacticAsync()
    {
        if (_busy || _file is not { } file || SlotBox.SelectedItem is not Choice slot) return;
        try
        {
            var selection = _model.SelectSlot(file, slot.Id, _discard);
            if (selection is null) RestoreSlot();
            else await DisplayAsync(selection);
        }
        catch (Exception error)
        {
            RestoreSlot();
            _outputError("无法选取战法", error);
        }
    }

    private void RestoreSlot()
    {
        _loadingFields = true;
        try { SlotBox.SelectedItem = SlotBox.Items.OfType<Choice>().FirstOrDefault(item => item.Id == _model.Slot); }
        finally { _loadingFields = false; }
    }

    private static Task<BitmapSource?> ReadOriginalAsync(string path, int slot) => Task.Run(() =>
    {
        using var image = TacticIndependentResourceService.ReadTitle(path, slot);
        return image is null ? null : ToBitmapSource(image);
    });

    private async Task DisplayAsync(TacticSelection selection)
    {
        int version = _model.NextSelection();
        _previewTimer.Stop();
        BindSelection(selection);
        _model.Begin(Snapshot());
        UpdateSummary();
        Task preview = RefreshPreviewAsync(quiet: true);
        try
        {
            var source = await _model.OriginalAsync(selection, _original);
            if (version != _model.SelectionVersion) return;
            OriginalImage.Source = source;
            OriginalInfo.Text = source is null ? "原本战法图：此编号没有标题资源" : "原本战法图（文件中的实际图片）";
        }
        catch (Exception error)
        {
            if (version == _model.SelectionVersion) OriginalInfo.Text = "原图读取失败：" + error.Message;
        }
        await preview;
    }

    private void BindSelection(TacticSelection selection)
    {
        var file = selection.File;
        var draft = selection.Original;
        _loadingFields = true;
        try
        {
            if (_model.ShouldBindDocument(_file, file, _busy))
            {
                _file = file;
                PathBox.Text = file.Path;
                PopulateSlots(file, selection.Slot);
                FileInfo.Text = $"{Path.GetFileName(file.Path)} · {file.Bytes.Length:N0} 字节 · " +
                    $"可写槽位 {file.Slots.Count} 个 · 基础模板 {file.BaseTactics.Count} 个 · 全部记录 {file.AllRecords.Count} 条";
            }
            NameBox.Text = draft.Name;
            PinyinBox.Text = draft.Pinyin;
            var bases = file.BaseTactics.Select(r => new Choice(r.Id, $"{r.Id} · {r.Name}")).ToList();
            int basis = draft.BaseTacticId;
            if (!bases.Any(x => x.Id == basis)) bases.Insert(0, new Choice(basis, $"{basis} · 当前记录"));
            BaseTacticBox.ItemsSource = bases;
            BaseTacticBox.SelectedItem = bases.First(x => x.Id == basis);
            FillEffects(selection.Fields);
            KeepTemplateCheck.IsChecked = false;
            ApplyTextureCheck.IsChecked = selection.ApplyTexture;
            PreviewImage.Source = null;
            PreviewHint.Visibility = Visibility.Visible;
            PreviewInfo.Text = "修改后可刷新预览";
            OriginalImage.Source = null;
            OriginalInfo.Text = "正在读取文件中的标题…";
            ExistingEffectsText.Text = $"文件中的效果 · {draft.Name} ({selection.Slot})\n" +
                TacticCatalog.EffectSummary(draft.Effect1Id, draft.Effect1Value, draft.Effect1Duration, draft.Effect1Range) + "\n" +
                TacticCatalog.EffectSummary(draft.Effect2Id, draft.Effect2Value, draft.Effect2Duration, draft.Effect2Range);
        }
        finally { _loadingFields = false; }
    }

    private void Path_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loadingFields || _file is null) return;
        UpdateActionStates();
        RefreshSummary(capture: false);
    }

    private (TacticFile File, Choice Slot)? WriteTarget() =>
        _model.WriteTarget(_file, PathBox.Text, _busy, SlotBox.SelectedItem as Choice);

    private bool IsCurrent(TacticFile file, Choice slot, int version) =>
        _model.IsCurrent(_file, PathBox.Text, SlotBox.SelectedItem, file, slot, version);

    private void UpdateActionStates()
    {
        IsEnabled = !_busy;
        var (enabled, ready, writable) = _model.Actions(_file, PathBox.Text, _busy);
        BrowseButton.IsEnabled = enabled;
        SaveButton.IsEnabled = writable;
        SaveTextureOnlyButton.IsEnabled = writable;
        ReloadButton.IsEnabled = ready;
        BaseTacticBox.IsEnabled = ready;
        SlotBox.IsEnabled = ready;
        DeleteSlotButton.IsEnabled = writable;
    }

    // ── 输入事件 ────────────────────────────────────────────────────

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var dialog = new OpenFileDialog
        {
            Title = "选择共享剧本文件",
            Filter = "三国志14共享剧本 (*.s14)|*.s14|所有文件 (*.*)|*.*",
            FileName = "fixdataex.s14"
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) _ = LoadFileAsync(dialog.FileName);
    }

    private void Reload_Click(object sender, RoutedEventArgs e) => _ = LoadFileAsync(_file?.Path ?? PathBox.Text);

    private void Path_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        _ = LoadFileAsync(PathBox.Text);
        e.Handled = true;
    }

    private void Page_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Page_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
        {
            if (_busy) return;
            _ = LoadFileAsync(files[0]);
        }
        e.Handled = true;
    }
}
