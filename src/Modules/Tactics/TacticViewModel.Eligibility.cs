namespace LiKanhaiTools;

internal sealed partial class TacticViewModel
{
    public int SelectionVersion { get; private set; }
    public int NextSelection() => ++SelectionVersion;

    public bool ShouldBindDocument(TacticFile? bound, TacticFile file, bool busy) =>
        busy || !ReferenceEquals(bound, file);

    private bool CanWrite(TacticFile file, string path) =>
        !RequiresReload && TacticInput.MatchesPath(path, file.Path);

    // 页面忙碌覆盖对话框和刷新；模型内部的读写互斥仍由 EnsureIdle 负责。
    public (bool Enabled, bool Ready, bool Writable) Actions(TacticFile? file, string path, bool busy)
    {
        if (busy || file is null) return (!busy, false, false);
        return (true, true, CanWrite(file, path));
    }

    public (TacticFile File, T Slot)? WriteTarget<T>(TacticFile? file, string path, bool busy, T? slot) where T : class =>
        file is not null && Actions(file, path, busy).Writable && slot is not null ? (file, slot) : null;

    // 确认、字体检测和历史通知期间操作已经忙碌，复核身份时不能再用入口忙碌条件。
    public bool IsCurrent(TacticFile? bound, string path, object? selected, TacticFile file, object slot, int version) =>
        ReferenceEquals(bound, file) && version == SelectionVersion &&
        ReferenceEquals(selected, slot) && CanWrite(file, path);

    public string ValidationText(TacticFile? file, string path, TacticDraft draft, bool keep)
    {
        if (file is null) return "载入共享剧本后可校验";
        if (RequiresReload) return "已写入，需要重新载入后再操作";
        if (!CanWrite(file, path)) return "路径与当前文档不一致。按回车打开输入路径，或改回当前路径后保存。";
        var errors = Errors(draft, keep);
        return errors.Count == 0 ? "通过，可以保存" : $"{errors.Count} 个问题：{errors[0]}";
    }
}
