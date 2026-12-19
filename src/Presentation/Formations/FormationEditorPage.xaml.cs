using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using SaveFileDialog = Microsoft.Win32.SaveFileDialog;
using System.Windows;
using System.Windows.Input;

namespace LiKanhaiTools;

public partial class FormationEditorPage : System.Windows.Controls.UserControl
{
    private readonly FormationViewModel _model;
    private readonly Func<string?> _selectInput;
    private readonly Func<string, string?> _selectOutput;
    private readonly Action<string, Exception> _reportError;
    internal bool IsBusy => _model.IsBusy;

    public FormationEditorPage() : this(new FormationViewModel(DesktopServices.CreateFormations())) { }
    internal FormationEditorPage(FormationViewModel model) : this(model, null, null, null) { }

    internal FormationEditorPage(FormationViewModel model, Func<string?>? selectInput,
        Func<string, string?>? selectOutput, Action<string, Exception>? reportError)
    {
        _model = model;
        _selectInput = selectInput ?? SelectCopyInput;
        _selectOutput = selectOutput ?? SelectCopyOutput;
        _reportError = reportError ?? ShowError;
        DataContext = model;
        InitializeComponent();
        // 失焦可先写回文本绑定；分步提交则可能在编辑器卸下后才由行绑定组写回。
        Formations.SourceUpdated += (_, e) =>
        {
            if (e.TargetObject is System.Windows.Controls.TextBox { DataContext: FormationRow item } &&
                _model.Rows.Any(row => ReferenceEquals(row, item)))
                _model.Capture();
        };
        Formations.RowValidationRules.Add(new CommittedRowRule(_model));
        foreach (var column in Formations.Columns.OfType<System.Windows.Controls.DataGridBoundColumn>())
            if (!column.IsReadOnly && column.Binding is System.Windows.Data.Binding binding)
            {
                binding.NotifyOnSourceUpdated = true;
                binding.ValidationRules.Add(new FormationValueRule(_model, binding.Path.Path[7..^1]));
            }
    }

    // 两条路径都触发时，编辑历史会忽略内容相同的快照。
    private sealed class CommittedRowRule(FormationViewModel model)
        : System.Windows.Controls.ValidationRule(System.Windows.Controls.ValidationStep.CommittedValue, false)
    {
        public override System.Windows.Controls.ValidationResult Validate(object value, System.Globalization.CultureInfo cultureInfo)
        {
            if (value is System.Windows.Data.BindingGroup group &&
                group.Items.OfType<FormationRow>().Any(item => model.Rows.Any(row => ReferenceEquals(row, item))))
                model.Capture();
            return System.Windows.Controls.ValidationResult.ValidResult;
        }
    }

    private sealed class FormationValueRule(FormationViewModel model, string field) : System.Windows.Controls.ValidationRule
    {
        public override System.Windows.Controls.ValidationResult Validate(object value, System.Globalization.CultureInfo cultureInfo) =>
            value is string text && model.TryParseField(field, text, out _)
                ? System.Windows.Controls.ValidationResult.ValidResult
                : new System.Windows.Controls.ValidationResult(false, "请输入此列允许的数值。");
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "选择共享剧本文件",
            Filter = "三国志14共享剧本 (*.s14)|*.s14|所有文件 (*.*)|*.*",
            FileName = "fixdataex.s14"
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) LoadDocument(dialog.FileName);
    }

    private void Ranged_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.CheckBox { DataContext: FormationRow row } checkBox)
        {
            row.IsRanged = checkBox.IsChecked == true;
            _model.Capture();
        }
    }

    private void Reload_Click(object sender, RoutedEventArgs e) => LoadDocument(PathBox.Text);

    private void Path_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        LoadDocument(PathBox.Text);
        e.Handled = true;
    }

    private void Page_DragOver(object sender, System.Windows.DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop)
            ? System.Windows.DragDropEffects.Copy : System.Windows.DragDropEffects.None;
        e.Handled = true;
    }

    private void Page_Drop(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] { Length: > 0 } files)
            LoadDocument(files[0]);
        e.Handled = true;
    }

    private bool Commit() =>
        Formations.CommitEdit(System.Windows.Controls.DataGridEditingUnit.Cell, true) &&
        Formations.CommitEdit(System.Windows.Controls.DataGridEditingUnit.Row, true);

    internal bool ConfirmDiscard() => _model.ConfirmDiscard(Commit, AskDiscard);

    private bool AskDiscard() =>
        System.Windows.MessageBox.Show(Window.GetWindow(this),
            "阵型有未保存的修改，是否放弃？", "阵型编辑", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    private async void LoadDocument(string path)
    {
        if (!_model.PrepareLoad(path, Commit, AskDiscard)) return;
        IsEnabled = false;
        try
        {
            await _model.LoadAsync(path);
            StateText.Text = $"已载入 {_model.Rows.Length} 个阵型。";
        }
        catch (Exception error) { _reportError("无法载入", error); }
        finally { IsEnabled = true; }
    }

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        if (!IsBusy && Commit()) _model.Undo();
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!_model.CanSave) return;
        if (!Commit()) { StateText.Text = "请先修正当前单元格的数值。"; return; }
        IsEnabled = false;
        try
        {
            int changed = await _model.SaveAsync();
            StateText.Text = changed == 0 ? "数值没有变化。" : $"已保存到原文件，修改 {changed} 个字段。";
        }
        catch (Exception error) { _reportError("无法保存", error); }
        finally { IsEnabled = true; }
    }

    private async void Patch_Click(object sender, RoutedEventArgs e)
    {
        if (IsBusy || !IsEnabled) return;
        IsEnabled = false;
        try
        {
            string? output = await _model.CopyAsync(_selectInput, _selectOutput);
            if (output is not null)
                StateText.Text = $"属性读取补丁已生成，修改 5 个跳转字节。审计报告：{output}.report.json";
        }
        catch (Exception error) { _reportError("无法生成补丁", error); }
        finally { IsEnabled = true; }
    }

    private string? SelectCopyInput()
    {
        var open = new OpenFileDialog
        {
            Title = "选择曲海金戈 V2.8 的 SAN14PK_SC.exe",
            Filter = "三国志14可执行文件 (SAN14PK_SC.exe)|SAN14PK_SC.exe|可执行文件 (*.exe)|*.exe"
        };
        return open.ShowDialog(Window.GetWindow(this)) == true ? open.FileName : null;
    }

    private string? SelectCopyOutput(string input)
    {
        var save = new SaveFileDialog
        {
            Title = "另存为属性读取补丁副本",
            Filter = "可执行文件 (*.exe)|*.exe",
            InitialDirectory = Path.GetDirectoryName(input)!,
            FileName = "SAN14PK_SC.formation-direct.exe"
        };
        return save.ShowDialog(Window.GetWindow(this)) == true ? save.FileName : null;
    }

    private void ShowError(string title, Exception error)
    {
        StateText.Text = error.Message;
        System.Windows.MessageBox.Show(Window.GetWindow(this), error.Message, title, MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
