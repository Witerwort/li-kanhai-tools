namespace LiKanhaiTools;

/// <summary>仅注册已拥有的恢复动作。单项失败不应阻止其余恢复。</summary>
internal sealed class Compensation
{
    private readonly Stack<(string Label, Action Restore)> steps = new();

    public void Add(string label, Action restore) => steps.Push((label, restore));

    public IReadOnlyList<string> Restore() => Restore(null);

    public IReadOnlyList<string> Restore(ICollection<Exception>? errors)
    {
        var failures = new List<string>();
        while (steps.TryPop(out var step))
        {
            try { step.Restore(); }
            catch (Exception error)
            {
                errors?.Add(error);
                failures.Add($"{step.Label}：{error.Message}");
            }
        }
        return failures;
    }
}
