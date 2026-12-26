using LiKanhaiTools.Native.Commands;

double now = 1_000_000;
var cooldown = new CityCooldown();
var execute = new NativeCommandExecutor(cooldown, () => now);
var game = new FakeGame();
var settings = new ResourceCommandSettings(1000, 2000, 3000, 10, true);

var officer = new DanmakuAction(DanmakuActionKind.Officer, "赵云");
var stats = new DanmakuAction(DanmakuActionKind.Stats, "赵云");
var relations = new DanmakuAction(DanmakuActionKind.Relations, "赵云");
Check(execute.Execute(officer, game, settings) == "赵云：洛阳", "officer result");
Check(execute.Execute(stats, game, settings) == "赵云五维", "stats result");
var relationsOutcome = execute.ExecuteWithOutcome(relations, game, settings);
Check(relationsOutcome.Text == "赵云关系网：配偶：马云禄", "relations result");
Check(!relationsOutcome.ResourceWritten, "relations must not mark resource written");
Check(cooldown.Remaining(1, now) == 0, "relations must not affect city cooldown");
Check(game.Writes == 0, "queries must not write");

var troops = new DanmakuAction(DanmakuActionKind.Resource, "洛阳", "troops");
game.FailWrite = true;
try { execute.Execute(troops, game, settings); throw new Exception("write failure swallowed"); }
catch (IOException) { }
Check(cooldown.Remaining(1, now) == 0, "failed write did not start cooldown");
game.FailWrite = false;
Check(execute.Execute(troops, game, settings) == "洛阳兵力 +1000：100 → 1100", "verified write result");
Check(game.Writes == 1 && cooldown.Remaining(1, now) == 600, "success starts cooldown");
Check(execute.Execute(troops, game, settings).Contains("冷却中，还需 10 分钟"), "same resource blocked");
Check(game.Writes == 1, "cooldown blocks write");

var gold = new DanmakuAction(DanmakuActionKind.Resource, "洛阳", "gold");
Check(execute.Execute(gold, game, settings).Contains("金钱 +2000"), "different resource independent");
Check(game.Writes == 2, "different resource wrote");
now += 601;
Check(execute.Execute(troops, game, settings).Contains("兵力 +1000"), "cooldown expired");
Check(game.Writes == 3, "write after expiry");

var noCooldown = settings with { CooldownEnabled = false };
Check(execute.Execute(troops, game, noCooldown).Contains("兵力 +1000"), "disabled cooldown");
Check(game.Writes == 4, "disabled cooldown allows write");
Console.WriteLine("Native command execution: PASS");

static void Check(bool condition, string name)
{
    if (!condition) throw new Exception("FAILED: " + name);
}

sealed class FakeGame : IGameCommandBackend
{
    public int Writes { get; private set; }
    public bool FailWrite { get; set; }
    public string FindOfficer(string name) => name + "：洛阳";
    public string FindOfficerStats(string name) => name + "五维";
    public string FindOfficerRelations(string name) => name + "关系网：配偶：马云禄";
    public int ResolveCityId(string cityName) => cityName == "洛阳" ? 1 : throw new ArgumentException("unknown city");
    public ResourceChange AddCityResource(string cityName, int amount, string resource)
    {
        if (FailWrite) throw new IOException("write/readback failed");
        Writes++;
        return new ResourceChange(1, 100, (uint)(100 + amount));
    }
    public void Dispose() { }
}
