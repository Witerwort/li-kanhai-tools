namespace LiKanhaiTools.Native.Commands;

internal sealed record ResourceChange(int CityId, uint Before, uint After);
internal sealed record CommandExecution(string Text, bool ResourceWritten = false);

/// <summary>Minimal game boundary, allowing command behavior to be tested without a game process.</summary>
internal interface IGameCommandBackend : IDisposable
{
    string FindOfficer(string name);
    string FindOfficerStats(string name);
    string FindOfficerRelations(string name);
    int ResolveCityId(string cityName);
    ResourceChange AddCityResource(string cityName, int amount, string resource);
}

internal sealed record ResourceCommandSettings(int TroopAmount, int GoldAmount,
    int FoodAmount, int CooldownMinutes, bool CooldownEnabled)
{
    public int AmountFor(string resource) => resource switch
    {
        "troops" => TroopAmount,
        "gold" => GoldAmount,
        "food" => FoodAmount,
        _ => throw new ArgumentException("未知城市资源。", nameof(resource)),
    };
}

/// <summary>
/// Executes one parsed command. The game backend verifies the write and reads
/// the value back; only then is the per-city, per-resource cooldown committed.
/// </summary>
internal sealed class NativeCommandExecutor(CityCooldown cooldown, Func<double>? unixTime = null)
{
    private readonly Func<double> _unixTime = unixTime ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0);

    public string Execute(DanmakuAction action, IGameCommandBackend game, ResourceCommandSettings settings)
        => ExecuteWithOutcome(action, game, settings).Text;

    public CommandExecution ExecuteWithOutcome(DanmakuAction action, IGameCommandBackend game, ResourceCommandSettings settings)
    {
        return action.Kind switch
        {
            DanmakuActionKind.Officer => new CommandExecution(game.FindOfficer(action.Target)),
            DanmakuActionKind.Stats => new CommandExecution(game.FindOfficerStats(action.Target)),
            DanmakuActionKind.Relations => new CommandExecution(game.FindOfficerRelations(action.Target)),
            DanmakuActionKind.Resource => AddResource(action, game, settings),
            _ => throw new NotSupportedException("战绩弹幕查询尚未接入原生执行层。"),
        };
    }

    private CommandExecution AddResource(DanmakuAction action, IGameCommandBackend game, ResourceCommandSettings settings)
    {
        string resource = action.Resource ?? throw new ArgumentException("资源类型缺失。", nameof(action));
        int cityId = game.ResolveCityId(action.Target);
        int remaining = settings.CooldownEnabled ? cooldown.Remaining(cityId, _unixTime(), resource) : 0;
        if (remaining > 0)
            return new CommandExecution($"{action.Target}{ResourceLabel(resource)}冷却中，还需 {(int)Math.Ceiling(remaining / 60.0)} 分钟");
        int amount = settings.AmountFor(resource);
        if (amount is < 1 or > 100000) throw new ArgumentOutOfRangeException(nameof(settings), "每次增加数量应为 1–100000。");
        var change = game.AddCityResource(action.Target, amount, resource);
        if (change.CityId != cityId) throw new InvalidOperationException("写入后的城市编号与查询结果不一致。");
        if (settings.CooldownEnabled)
            cooldown.Mark(cityId, settings.CooldownMinutes, _unixTime(), resource);
        return new CommandExecution($"{action.Target}{ResourceLabel(resource)} +{amount}：{change.Before} → {change.After}", true);
    }

    private static string ResourceLabel(string resource) => resource switch
    {
        "troops" => "兵力", "gold" => "金钱", "food" => "粮草",
        _ => throw new ArgumentException("未知城市资源。", nameof(resource)),
    };
}
