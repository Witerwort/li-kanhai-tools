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

public partial class TacticMakerPage
{
    private void Name_TextChanged(object sender, TextChangedEventArgs e)
    {
        NameCount.Text = $"{NameBox.Text.Trim().Length} / 4";
        AppearanceChanged(rename: true);
    }

    private void Palette_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingFields || _busy) return;
        UpdatePaletteSwatch();
        AppearanceChanged(rename: false);
    }

    private void TitleEffect_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        AppearanceChanged(rename: false);

    private void AppearanceChanged(bool rename)
    {
        if (_loadingFields || _busy || _model.IsBusy) return;
        ApplyTextureCheck.IsChecked = _model.EditAppearance(rename, _file is not null, ApplyTextureCheck.IsChecked == true);
        SchedulePreviewRefresh();
        UpdateSummary();
    }

    private async void Field_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingFields) return;
        if (sender == SlotBox && _file is not null)
        {
            if (_busy || _model.IsBusy || SlotBox.SelectedItem is null)
            {
                _model.NextSelection();
                RestoreSlot();
                return;
            }
            await LoadSelectedTacticAsync();
            return;
        }
        if (_busy || _model.IsBusy) return;
        ApplySelectedTemplate(sender, e);
        if (sender is ComboBox box) ApplyEffectSelection(box);
        UpdateSummary();
    }

    private void ApplySelectedTemplate(object sender, SelectionChangedEventArgs e)
    {
        if (sender == BaseTacticBox && _file is not null && BaseTacticBox.SelectedItem is Choice selected)
        {
            _loadingFields = true;
            try
            {
                FillEffects(_model.ReadTemplate(_file, selected.Id));
                KeepTemplateCheck.IsChecked = false;
            }
            catch (Exception error)
            {
                BaseTacticBox.SelectedItem = e.RemovedItems.OfType<Choice>().FirstOrDefault();
                _outputError("无法读取模板", error);
            }
            finally { _loadingFields = false; }
        }
    }

    private void ApplyEffectSelection(ComboBox box)
    {
        if (box == Effect1Box) ApplyDurationRule(box, Effect1DurationBox);
        else if (box == Effect2Box) ApplyDurationRule(box, Effect2DurationBox);
        if (box == Effect1Box || box == Effect2Box) UpdateEffectControls();
    }

    private static void ApplyDurationRule(ComboBox kind, NumberBox duration)
    {
        int? id = (kind.SelectedItem as TacticEffectOption)?.Id;
        var input = new TacticEffectInput(id, null, duration.Value, null);
        if (TacticViewModel.DurationAfterSelection(id, input.Days) is int days)
            duration.Value = days;
    }

    private void Field_CheckedChanged(object sender, RoutedEventArgs e) => UpdateSummary();

    private void EffectGuide_Click(object sender, RoutedEventArgs e)
    {
        var window = new EffectGuideWindow { Owner = Window.GetWindow(this) };
        window.ShowDialog();
    }

    private void UpdatePaletteSwatch()
    {
        if (PaletteBox.SelectedItem is not TitlePalette palette)
        {
            PaletteSwatch.Background = Brushes.Transparent;
            return;
        }
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        brush.GradientStops.Add(new GradientStop(ParseColor(palette.Highlight), 0));
        brush.GradientStops.Add(new GradientStop(ParseColor(palette.Core), 0.4));
        brush.GradientStops.Add(new GradientStop(ParseColor(palette.Rim), 0.75));
        brush.GradientStops.Add(new GradientStop(ParseColor(palette.Shadow), 1));
        brush.Freeze();
        PaletteSwatch.Background = brush;
    }

    private void UpdateEffectControls()
    {
        BindEffectGroup(Effect1Box, Effect1ValueBox, Effect1DurationBox, Effect1RangeBox,
            Effect1ValueDash, Effect1DurationDash, Effect1ValueCaption);
        BindEffectGroup(Effect2Box, Effect2ValueBox, Effect2DurationBox, Effect2RangeBox,
            Effect2ValueDash, Effect2DurationDash, Effect2ValueCaption);
    }

    private static void BindEffectGroup(ComboBox kind, NumberBox amount, NumberBox days, Control range,
        TextBlock amountDash, TextBlock daysDash, TextBlock caption)
    {
        var state = TacticViewModel.EffectState((kind.SelectedItem as TacticEffectOption)?.Id);
        amount.IsEnabled = state.AmountEnabled;
        days.IsEnabled = state.DurationEnabled;
        range.IsEnabled = state.RangeEnabled;
        amount.Visibility = state.AmountVisible ? Visibility.Visible : Visibility.Hidden;
        amountDash.Visibility = state.AmountVisible ? Visibility.Collapsed : Visibility.Visible;
        days.Visibility = state.DurationVisible ? Visibility.Visible : Visibility.Hidden;
        daysDash.Visibility = state.DurationVisible ? Visibility.Collapsed : Visibility.Visible;
        caption.Text = "效果量 0–255";
    }

    private void UpdateSummary() => RefreshSummary(capture: true);

    private void RefreshSummary(bool capture)
    {
        if (_loadingFields) return;
        var fields = ReadFields();
        var draft = TacticViewModel.BuildDraft(fields);
        if (capture) CaptureDraft(draft);
        string name = draft.Name;
        string pinyin = draft.Pinyin;
        string slot = SlotBox.SelectedItem is Choice slotChoice ? slotChoice.Display : "未载入";
        string baseTactic = BaseTacticBox.SelectedItem is Choice baseChoice ? baseChoice.Display : "未载入";
        string ability = AbilityBox.SelectedItem is TacticAbilityOption abilityOption
            ? (abilityOption.Id == 0 ? "—（等同空槽，不建议）" : abilityOption.Name)
            : "—";
        PreviewSummary.Text = string.Join("\n",
            $"名称：{(name.Length == 0 ? "（未填写）" : name)} · {name.Length}/4 字",
            $"拼音：{(pinyin.Length == 0 ? "（可空）" : pinyin)}",
            $"颜色：{SelectedPaletteName()} · 标题效果：{SelectedEffectName()} · 类别：{CategoryName()} · 能力：{ability}",
            $"据点：{(TargetBaseCheck.IsChecked == true ? "可对据点使用" : "不可对据点使用")}",
            $"效果1：{fields.First.Summary}",
            $"效果2：{fields.Second.Summary}",
            $"基础模板：{baseTactic} · 槽位：{slot}",
            $"校验：{ValidationText(draft)}");
    }

    private string ValidationText(TacticDraft draft) =>
        _model.ValidationText(_file, PathBox.Text, draft, KeepTemplateCheck.IsChecked == true);

    private string SelectedPaletteName() =>
        PaletteBox.SelectedItem is TitlePalette palette ? palette.Name : TacticCatalog.Palettes[0].Name;

    private string SelectedEffectName() =>
        TitleEffectBox.SelectedItem is string effect ? effect : "无";

    private string CategoryName() =>
        CategoryBox.SelectedItem is TacticCategoryOption category ? category.Name : "—";

    private int SelectedSlotId(int fallback) => SlotBox.SelectedItem is Choice { Id: var id } ? id : fallback;

    // ── 预览与导出 ──────────────────────────────────────────────────

    private void SchedulePreviewRefresh()
    {
        if (_loadingFields) return;
        _previewTimer.Stop();
        if (!_model.SchedulePreview())
        {
            PreviewInfo.Text = ImportedInfo;
            return;
        }
        _previewTimer.Start();
        PreviewInfo.Text = "预览待刷新…";
    }

    private async void Preview_Tick(object? sender, EventArgs e)
    {
        _previewTimer.Stop();
        await RefreshPreviewAsync(quiet: true);
    }

    private async void RefreshPreview_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var edited = _model.EditTitle(Snapshot(), null);
        _previewTimer.Stop();
        ApplyTextureCheck.IsChecked = edited.Title;
        await RefreshPreviewAsync(quiet: false);
    }

    private async Task RefreshPreviewAsync(bool quiet)
    {
        string text = PreviewName();
        string palette = SelectedPaletteName();
        string effect = SelectedEffectName();
        if (!quiet) PreviewInfo.Text = "正在生成预览…";
        long version = _model.PreviewVersion;
        try
        {
            var image = await _model.GenerateAsync(EnsureFontAsync,
                () => TacticPreview.RenderAsync(text, palette, _fontPath, effect, ToBitmapSource), out version);
            if (image is null || !_model.IsPreviewCurrent(version)) return;
            PreviewImage.Source = image;
            PreviewHint.Visibility = Visibility.Collapsed;
            PreviewInfo.Text = $"1024 × 256 · {palette} · 效果 {effect}";
            if (!quiet) StateText.Text = $"预览已刷新（{text} · {palette} · 效果 {effect}）。";
        }
        catch (Exception error)
        {
            if (!_model.IsPreviewCurrent(version)) return;
            PreviewImage.Source = null;
            PreviewHint.Visibility = Visibility.Visible;
            PreviewInfo.Text = "预览生成失败";
            StateText.Text = "无法生成预览：" + error.Message;
            if (!quiet) ShowError("无法生成预览", error);
        }
    }

    private string PreviewName()
    {
        string name = NameBox.Text.Trim();
        return name.Length == 0 ? "战法" : name;
    }

    private static BitmapSource ToBitmapSource(System.Drawing.Bitmap bitmap)
    {
        using var stream = new MemoryStream();
        bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
        stream.Position = 0;
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }

    private Task EnsureFontAsync() => _fontTask ??= LoadFontAsync();

    private async Task LoadFontAsync()
    {
        try
        {
            _fontPath = await Task.Run(TacticTitleRenderer.FindFont);
        }
        catch (Exception error)
        {
            _fontPath = null;
            FontInfo.Text = "字体检测失败：" + error.Message;
            return;
        }
        FontInfo.Text = string.IsNullOrWhiteSpace(_fontPath)
            ? "字体：未找到随附字体，请检查工具目录下的fonts文件夹。"
            : "字体：" + Path.GetFileName(_fontPath);
    }

    private async Task<string?> OutputFontAsync()
    {
        await EnsureFontAsync();
        return _fontPath;
    }

    private string? SelectPng(string fileName)
    {
        var dialog = new SaveFileDialog
        {
            Title = "导出战法标题 PNG",
            Filter = "PNG 图片 (*.png)|*.png",
            DefaultExt = ".png",
            AddExtension = true,
            FileName = fileName
        };
        return dialog.ShowDialog(Window.GetWindow(this)) == true ? dialog.FileName : null;
    }

    private async void ExportPng_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _busy = true;
        try
        {
            UpdateActionStates();
            string? output = await _model.ExportPngAsync(NameBox.Text, SelectedPaletteName(), SelectedEffectName(),
                OutputFontAsync, fileName =>
                {
                    var path = _selectPng(fileName);
                    if (path is not null) StateText.Text = "正在导出 PNG…";
                    return path;
                }, _file?.Path);
            if (output is not null) StateText.Text = $"已导出 {output}（1024 × 256 透明 PNG）。";
        }
        catch (Exception error) { _outputError("无法导出 PNG", error); }
        finally { _busy = false; UpdateActionStates(); }
    }

    // ── 删除新增战法 ────────────────────────────────────────────────

    private bool ConfirmDelete(int slot, string name) =>
        MessageBox.Show(Window.GetWindow(this),
            $"直接清空 {slot} · {name} 的定义？不生成备份。已有原始标题保留，新增190–200的独立资源将移除。",
            "清空战法", MessageBoxButton.OKCancel, MessageBoxImage.Warning) == MessageBoxResult.OK;

    private async void DeleteSlot_Click(object sender, RoutedEventArgs e) => await SubmitAsync(delete: true);

    private async void Save_Click(object sender, RoutedEventArgs e) => await SubmitAsync(delete: false);

    private async Task SubmitAsync(bool delete)
    {
        if (WriteTarget() is not { } target) return;
        var (file, slot) = target;
        int version = _model.SelectionVersion;
        bool Current() => IsCurrent(file, slot, version);
        var snapshot = Snapshot();
        _model.Capture(snapshot);
        if (!Current()) return;
        _busy = true;
        UpdateActionStates();
        bool committed = false;
        try
        {
            var selection = delete
                ? await _model.DeleteAndReloadAsync(file, slot.Id, _confirmDelete, Current)
                : await _model.SaveAndReloadAsync(file, snapshot, SelectedPaletteName(), SelectedEffectName(),
                    OutputFontAsync, Current);
            if (selection is null) return;
            committed = true;
            await DisplayAsync(selection);
            StateText.Text = delete ? $"已清空{slot.Id}，直接写入原文件，未生成备份。" :
                $"已直接保存{slot.Id} · {snapshot.Draft.Name}，定义与资源整组写入，未生成备份。";
        }
        catch (TacticReloadException error)
        {
            UpdateSummary();
            StateText.Text = error.Message;
            _outputError("已写入，重新读取失败", error);
        }
        catch (Exception error)
        {
            ReportSubmitFailure(error, committed, delete);
        }
        finally
        {
            _busy = false;
            UpdateActionStates();
        }
    }

    private void ReportSubmitFailure(Exception error, bool committed, bool delete)
    {
        string title = committed ? "已写入，界面更新失败" : delete ? "清空失败" : "保存失败";
        StateText.Text = title + "：" + error.Message;
        _outputError(title, error);
    }

    private bool ConfirmTexture(int slot, string name) =>
        MessageBox.Show(Window.GetWindow(this), $"只写入 {slot} · {name} 的大小标题图，使用当前配色。继续吗？",
            "确认写入标题贴图", MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK;

    private async void SaveTextureOnly_Click(object sender, RoutedEventArgs e)
    {
        if (WriteTarget() is not { } target) return;
        var (file, slot) = target;
        int version = _model.SelectionVersion;
        _busy = true;
        try
        {
            UpdateActionStates();
            var saved = await _model.SaveTextureAndReadAsync(file, slot.Id, SelectedPaletteName(), SelectedEffectName(),
                OutputFontAsync, _confirmTexture, () => IsCurrent(file, slot, version), _original);
            if (saved is not { } texture || !IsCurrent(file, slot, version)) return;
            // 同槽位上一次显示的原图可能仍在读取，不能再覆盖写后的回读结果。
            _model.NextSelection();
            OriginalImage.Source = texture.Image;
            OriginalInfo.Text = "原本战法图（文件中的实际图片）";
            StateText.Text = $"已直接更新 {texture.Path}，未生成备份。";
        }
        catch (TacticReloadException error)
        {
            if (version != _model.SelectionVersion) return;
            _model.NextSelection();
            OriginalImage.Source = null;
            OriginalInfo.Text = StateText.Text = error.Message;
            _outputError("标题贴图已写入，回读失败", error);
        }
        catch (Exception error) { _outputError("无法写入标题贴图", error); }
        finally { _busy = false; UpdateActionStates(); }
    }

    private void ImportTitle_Click(object sender,RoutedEventArgs e)
    {
        if (_busy) return;
        var dialog = new OpenFileDialog { Title = "导入战法标题图", Filter = "PNG图片 (*.png)|*.png" };
        int version = _model.SelectionVersion;
        _busy = true;
        UpdateActionStates();
        try
        {
            if (dialog.ShowDialog(Window.GetWindow(this)) != true || version != _model.SelectionVersion) return;
            ApplyImport(dialog.FileName);
        }
        catch (Exception error) { _outputError("导入标题图失败", error); }
        finally { _busy = false; UpdateActionStates(); }
    }

    private void ImportTitle(string path)
    {
        if (_busy) return;
        ApplyImport(path);
    }

    private void ApplyImport(string path)
    {
        var (edited, image) = _model.ImportFile(Snapshot(), path, File.ReadAllBytes, RenderImportedTitle);
        _previewTimer.Stop();
        ShowImportedTitle(image);
        ApplyTextureCheck.IsChecked = edited.Title;
    }

    private static BitmapSource RenderImportedTitle(byte[] bytes)
    {
        try
        {
            using var image = new TacticTitle("", "", null, bytes, "无").Render();
            return ToBitmapSource(image);
        }
        catch (ArgumentException error)
        {
            throw new InvalidDataException("无法读取标题图，请选择完整的 PNG 文件。", error);
        }
    }

    private void ShowImportedTitle(BitmapSource image)
    {
        PreviewImage.Source = image;
        PreviewHint.Visibility = Visibility.Collapsed;
        PreviewInfo.Text = ImportedInfo;
    }

    private TacticDraft BuildDraft() => TacticViewModel.BuildDraft(ReadFields());

    private TacticFields ReadFields() => new(
        (SlotBox.SelectedItem as Choice)?.Id,
        (BaseTacticBox.SelectedItem as Choice)?.Id,
        NameBox.Text, PinyinBox.Text,
        (CategoryBox.SelectedItem as TacticCategoryOption)?.Id,
        (AbilityBox.SelectedItem as TacticAbilityOption)?.Id,
        TargetBaseCheck.IsChecked == true,
        ReadEffect(Effect1Box, Effect1ValueBox, Effect1DurationBox, Effect1RangeBox),
        ReadEffect(Effect2Box, Effect2ValueBox, Effect2DurationBox, Effect2RangeBox));

    private static TacticEffectInput ReadEffect(ComboBox kind, NumberBox amount, NumberBox duration, ComboBox range) =>
        new((kind.SelectedItem as TacticEffectOption)?.Id, amount.Value, duration.Value,
            (range.SelectedItem as TacticRangeOption)?.Id);

    private static Color ParseColor(string value) => (Color)ColorConverter.ConvertFromString(value)!;

    private void ShowError(string title, Exception error)
    {
        StateText.Text = error.Message;
        MessageBox.Show(Window.GetWindow(this), error.Message, title, MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
