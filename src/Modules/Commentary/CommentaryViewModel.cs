namespace LiKanhaiTools;

internal sealed record CommentaryLogEntry(
    DateTimeOffset Timestamp,
    string FocusRegion,
    int HypeScore,
    string Text,
    bool IsDiagnostic = false)
{
    public string DisplayLine => IsDiagnostic
        ? $"[{Timestamp.ToLocalTime():HH:mm:ss}] [提示] {Text}"
        : $"[{Timestamp.ToLocalTime():HH:mm:ss}] [{(string.IsNullOrEmpty(FocusRegion) ? "天下" : FocusRegion)} · 燃{HypeScore}] {Text}";
}

/// <summary>
/// Application-layer view model for F14 AI Commentary page.
/// Manages configuration persistence, bounded utterance log (max 200) and status formatting.
/// </summary>
internal sealed class CommentaryViewModel
{
    public const int MaxLogEntries = 200;

    private readonly ICommentarySettingsStore _settingsStore;
    private readonly List<CommentaryLogEntry> _logs = [];

    public CommentaryViewModel(ICommentarySettingsStore settingsStore)
    {
        _settingsStore = settingsStore;
    }

    public CommentaryConfig Config { get; private set; } = new();
    public bool SettingsLoadFailed { get; private set; }
    public string LastError { get; private set; } = "";
    public IReadOnlyList<CommentaryLogEntry> Logs => Array.AsReadOnly(_logs.ToArray());

    public bool TryLoadSettings(out string statusMessage)
    {
        try
        {
            Config = _settingsStore.Load();
            SettingsLoadFailed = false;
            LastError = "";
            statusMessage = "已读取 AI 解说设置。";
            return true;
        }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            SettingsLoadFailed = true;
            LastError = error.Message;
            statusMessage = error.Message;
            return false;
        }
    }

    public bool TrySaveSettings(CommentaryConfig updated, out string statusMessage)
    {
        if (SettingsLoadFailed)
        {
            statusMessage = "原配置文件格式无效，为避免覆盖原文件已阻止保存，请修复或备份后重新读取。";
            return false;
        }

        try
        {
            _settingsStore.Save(updated);
            Config = updated;
            LastError = "";
            statusMessage = "AI 解说设置已保存。";
            return true;
        }
        catch (Exception error) when (error is ArgumentException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            LastError = error.Message;
            statusMessage = error.Message;
            return false;
        }
    }

    public void AppendUtterance(CommentaryUtterance utterance)
    {
        AppendEntry(new CommentaryLogEntry(
            utterance.CreatedAt,
            utterance.FocusRegion,
            utterance.HypeScore,
            utterance.Text,
            IsDiagnostic: false));
    }

    public void AppendDiagnostic(string message, DateTimeOffset? timestamp = null)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        AppendEntry(new CommentaryLogEntry(
            timestamp ?? DateTimeOffset.UtcNow,
            "",
            0,
            message.Trim(),
            IsDiagnostic: true));
    }

    public void ClearLogs() => _logs.Clear();

    public static string DescribeHypeBand(CommentaryHypeBand band) => band switch
    {
        CommentaryHypeBand.Calm => "蓄力铺垫",
        CommentaryHypeBand.Heated => "白热交锋",
        CommentaryHypeBand.Nuclear => "核爆高潮",
        _ => "平稳"
    };

    private void AppendEntry(CommentaryLogEntry entry)
    {
        _logs.Insert(0, entry);
        while (_logs.Count > MaxLogEntries)
        {
            _logs.RemoveAt(_logs.Count - 1);
        }
    }
}
