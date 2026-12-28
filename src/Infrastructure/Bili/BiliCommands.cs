using System.Text;
using LiKanhaiTools.Native.Commands;
using LiKanhaiTools.Native.Compatibility;
using LiKanhaiTools.Native.Game;
using LiKanhaiTools.Native.Records;

namespace LiKanhaiTools;

internal sealed class BiliCommands(NativeCommandExecutor executor, NativeRecordQueryService queries)
    : IBiliCommands<RecordCommand, DanmakuAction, LegacySettingsReader.BiliSettings, CommandExecution>
{
    public void Export(string path, IEnumerable<(string Time, string User, string Text)> messages)
    {
        using var writer = new StreamWriter(path, false, new UTF8Encoding(true));
        writer.WriteLine("接收时间,观众,弹幕内容");
        foreach (var row in messages)
            writer.WriteLine(string.Join(',', new[] { row.Time, row.User, row.Text }.Select(MessageRules.CsvCell)));
    }

    public Task<string> QueryAsync(RecordCommand record, LegacySettingsReader.BiliSettings snapshot) => Task.Run(() => queries.Query(record, snapshot.DatabasePath, snapshot.Campaign));

    public Task<CommandExecution> ExecuteAsync(int processId, DanmakuAction action,
        LegacySettingsReader.BiliSettings snapshot) => Task.Run(() =>
    {
        using IGameCommandBackend reader = new NativeGameCommandBackend(processId,
            writable: action.Kind == DanmakuActionKind.Resource);
        var settings = ResourceSettings(snapshot);
        var execution = executor.ExecuteWithOutcome(action, reader, settings);
        if (action.Kind == DanmakuActionKind.Officer
            && BiliOverlayText.OfficerResultNeedsDeathDetail(execution.Text))
        {
            // 与旧版 GameWorker 一致：死亡武将补充战绩库中的死因。
            string detail = queries.DeathRecordDetail(
                action.Target, snapshot.DatabasePath, snapshot.Campaign);
            return execution with { Text = execution.Text + detail };
        }
        return execution;
    });

    internal static ResourceCommandSettings ResourceSettings(LegacySettingsReader.BiliSettings settings) =>
        new(settings.TroopAmount, settings.GoldAmount, settings.FoodAmount, settings.CooldownMinutes, settings.CooldownEnabled)
        {
            TroopCooldownMinutes = settings.TroopCooldownMinutes,
            GoldCooldownMinutes = settings.GoldCooldownMinutes,
            FoodCooldownMinutes = settings.FoodCooldownMinutes,
            TroopCooldownSeconds = settings.TroopCooldownSeconds,
            GoldCooldownSeconds = settings.GoldCooldownSeconds,
            FoodCooldownSeconds = settings.FoodCooldownSeconds,
        };
}
