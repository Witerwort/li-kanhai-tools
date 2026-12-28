using LiKanhaiTools.Native.Commands;
using LiKanhaiTools.Native.Compatibility;
using LiKanhaiTools.Native.Game;

namespace LiKanhaiTools;

internal sealed record QuizCityTarget(NativeGameReader.LiveBattle Battle, int CityId, string Name, long Address,
    int Corps, int Force);

internal sealed record QuizGameResult(string Text, bool Written, bool Uncertain = false);
internal sealed class QuizCityCooldownException(string message) : InvalidOperationException(message);

internal interface IQuizGameReader : IGameCommandBackend
{
    QuizCityTarget City(string name);
    void CheckResource(QuizCityTarget target, int amount, string resource);
    ResourceChange AddGuarded(string city, int amount, string resource, Action<long> guard);
}

internal sealed class QuizGameWheel(CityCooldown cooldown, Func<int, bool, IQuizGameReader>? open = null)
{
    private readonly Func<int, bool, IQuizGameReader> _open = open ?? ((pid, write) => new GameReader(pid, write));

    public Task<QuizCityTarget> ReadAsync(int pid, string city, LegacySettingsReader.BiliSettings settings) => Task.Run(() =>
    {
        using var reader = _open(pid, false);
        var target = reader.City(city);
        if (settings.TroopAmount is < 1 or > 100000 || settings.FoodAmount is < 1 or > 100000)
            throw new InvalidOperationException("兵力或粮草的补给数量不可用。");
        CheckCooldown(target, settings, "troops");
        CheckCooldown(target, settings, "food");
        reader.CheckResource(target, settings.TroopAmount, "troops");
        reader.CheckResource(target, settings.FoodAmount, "food");
        return target;
    });

    public Task<QuizGameResult> ExecuteAsync(QuizCityTarget target, string resource,
        LegacySettingsReader.BiliSettings settings, CancellationToken token) => Task.Run(() =>
    {
        bool mayHaveWritten = false;
        try
        {
            token.ThrowIfCancellationRequested();
            using var reader = _open(target.Battle.ProcessId, true);
            void Guard(long address)
            {
                token.ThrowIfCancellationRequested();
                if (address != target.Address || reader.City(target.Name) != target)
                    throw new IOException("游戏、城市或归属已变化。");
                CheckCooldown(target, settings, resource);
                token.ThrowIfCancellationRequested();
                mayHaveWritten = true;
            }
            using var game = new GuardedGame(reader, Guard);
            var executor = new NativeCommandExecutor(cooldown);
            var action = new DanmakuAction(DanmakuActionKind.Resource, target.Name, resource);
            var outcome = executor.ExecuteWithOutcome(action, game, BiliCommands.ResourceSettings(settings));
            return new QuizGameResult(outcome.Text, outcome.ResourceWritten);
        }
        catch (QuizCityCooldownException error)
        {
            return new QuizGameResult(error.Message, false);
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or
            System.ComponentModel.Win32Exception or IOException or NotSupportedException or OperationCanceledException or
            UnauthorizedAccessException)
        {
            return mayHaveWritten ? new QuizGameResult("写入状态待核对", false, true) :
                new QuizGameResult("目标或资源已变化，补给未执行", false);
        }
    });

    private void CheckCooldown(QuizCityTarget target, LegacySettingsReader.BiliSettings settings, string resource)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;
        int remaining = settings.CooldownEnabled && settings.CooldownSecondsFor(resource) > 0
            ? cooldown.Remaining(target.CityId, now, resource) : 0;
        if (remaining > 0)
            throw new QuizCityCooldownException($"{target.Name}{NativeCommandExecutor.ResourceLabel(resource)}冷却中，还需 {remaining} 秒。可改用场外转盘。");
    }

    private sealed class GuardedGame(IQuizGameReader reader, Action<long> guard) : IGameCommandBackend
    {
        public string FindOfficer(string name) => reader.FindOfficer(name);
        public string FindOfficerStats(string name) => reader.FindOfficerStats(name);
        public string FindOfficerRelations(string name) => reader.FindOfficerRelations(name);
        public int ResolveCityId(string name) => reader.ResolveCityId(name);

        public ResourceChange AddCityResource(string cityName, int amount, string resource) =>
            reader.AddGuarded(cityName, amount, resource, guard);

        // The outer using owns the process handle.
        public void Dispose() { }
    }

    private sealed class GameReader(int pid, bool writable) : IQuizGameReader
    {
        private readonly NativeGameReader _native = new(pid, writable);
        public string FindOfficer(string name) => _native.FindOfficer(name);
        public string FindOfficerStats(string name) => _native.FindOfficerStats(name);
        public string FindOfficerRelations(string name) => _native.FindOfficerRelations(name);
        public int ResolveCityId(string cityName) => _native.ResolveCityId(cityName);
        public QuizCityTarget City(string name) => _native.QuizCity(name);
        public void CheckResource(QuizCityTarget target, int amount, string resource) =>
            _native.CheckQuizResource(target, amount, resource);
        public ResourceChange AddCityResource(string city, int amount, string resource) =>
            AddGuarded(city, amount, resource, _ => { });
        public ResourceChange AddGuarded(string city, int amount, string resource, Action<long> guard)
        {
            var change = _native.AddCityResource(city, amount, resource, guard);
            return new(change.CityId, change.Before, change.After);
        }
        public void Dispose() => _native.Dispose();
    }
}
