namespace LiKanhaiTools;

internal sealed class PointService(IPointStore store)
{
    public static bool IsQuery(string text) => text.Trim() is "查询积分" or "我的积分";

    public async Task<(string Text, bool Written)> SpendAsync(Viewer viewer, string resource,
        Func<Task<(string Text, bool Written)>> execute, Func<bool> valid)
    {
        if (!valid()) return ("指令已失效。", false);
        var hold = await Task.Run(() => store.Reserve(viewer, resource));
        if (hold.Id == 0)
        {
            if (hold.Cost > 0)
                return (!viewer.Identified ? "未收到平台账号，无法核实积分，未执行。"
                    : $"{viewer.Name} 积分不足，需要 {hold.Cost} 分，余额 {hold.Available} 分。", false);
            return valid() ? await execute() : ("指令已失效。", false);
        }
        (string Text, bool Written) result;
        try
        {
            result = valid() ? await execute() : ("指令已失效。", false);
        }
        catch (Exception error)
        {
            try { await Task.Run(() => store.Finish(hold.Id, false)); }
            catch (Exception release)
            {
                throw new InvalidOperationException($"游戏指令异常，积分预留 #{hold.Id} 待核对。", new AggregateException(error, release));
            }
            throw;
        }
        try
        {
            var available = await Task.Run(() => store.Finish(hold.Id, result.Written));
            return result.Written
                ? ($"{result.Text}｜{viewer.Name} -{hold.Cost} 分，余 {available} 分", true)
                : result;
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            // Preserve ResourceWritten so a verified write still commits the original cooldown.
            return ($"{result.Text}｜积分预留 #{hold.Id} 结算失败，请核对流水，勿重复操作。", result.Written);
        }
    }
}
