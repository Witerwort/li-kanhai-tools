using System.Numerics;
using LiKanhaiTools.Native.Commands;

static void Equal<T>(T actual, T expected, string label)
{
    if (!EqualityComparer<T>.Default.Equals(actual, expected))
        throw new Exception($"{label}: expected [{expected}], got [{actual}]");
}

static void InvalidRoom(string value, string label)
{
    try { _ = DanmakuCommands.ParseRoomId(value); }
    catch (FormatException) { return; }
    throw new Exception(label + ": expected invalid room");
}

Equal(DanmakuCommands.ParseRoomId(" 123 "), new BigInteger(123), "plain room");
Equal(DanmakuCommands.ParseRoomId("https://live.bilibili.com/123/?x=1"), new BigInteger(123), "room URL");
Equal(DanmakuCommands.ParseRoomId("http://LIVE.BILIBILI.COM/123/extra"), new BigInteger(123), "room URL case");
Equal(DanmakuCommands.ParseRoomId("123456789012345678901234567890"),
    BigInteger.Parse("123456789012345678901234567890"), "Python-sized room ID");
InvalidRoom("0123", "leading zero");
InvalidRoom("https://example.com/123", "wrong host");
InvalidRoom("https://live.bilibili.com/", "missing room");

Equal(DanmakuCommands.ParseOfficerQuery("查询今日牢房：赵云"), "赵云", "officer colon");
Equal(DanmakuCommands.ParseOfficerQuery("查询今日牢房+赵云"), "赵云", "officer plus");
Equal(DanmakuCommands.ParseOfficerQuery("查询今日牢房 赵云"), "赵云", "officer space");
Equal(DanmakuCommands.ParseOfficerQuery("查询今日牢房：赵\n云"), "赵\n云", "legacy officer newline");
Equal(DanmakuCommands.ParseOfficerQuery("赵云在哪"), null, "officer other chat");
Equal(DanmakuCommands.ParseOfficerQuery("查询今日牢房："), null, "officer empty");
Equal(DanmakuCommands.ParseOfficerQuery("查询今日牢房：" + new string('赵', 21)), null, "officer length");

Equal(DanmakuCommands.ParseStatsQuery("查询五维：赵云"), "赵云", "stats full colon");
Equal(DanmakuCommands.ParseStatsQuery("查询五维: 赵云"), "赵云", "stats ASCII colon");
Equal(DanmakuCommands.ParseStatsQuery("查询五维赵云"), null, "stats separator required");
Equal(DanmakuCommands.ParseStatsQuery("查询五维：赵\n云"), null, "stats newline");

Equal(DanmakuCommands.ParseRelationsQuery("查询关系网：赵云"), "赵云", "relations full colon");
Equal(DanmakuCommands.ParseRelationsQuery("查询关系网: 赵云"), "赵云", "relations ASCII colon");
Equal(DanmakuCommands.ParseRelationsQuery("  查询关系网： 赵云  "), "赵云", "relations trimmed");
Equal(DanmakuCommands.ParseRelationsQuery("查询关系：赵云"), null, "relations shorthand rejected");
Equal(DanmakuCommands.ParseRelationsQuery("查询关系网赵云"), null, "relations separator required");
Equal(DanmakuCommands.ParseRelationsQuery("查询关系网："), null, "relations empty");
Equal(DanmakuCommands.ParseRelationsQuery("查询关系网：赵\n云"), null, "relations newline");
Equal(DanmakuCommands.ParseRelationsQuery("查询关系网：" + new string('赵', 21)), null, "relations length");
Equal(DanmakuCommands.ParseCityCommand("增加金钱：福州", "增加金钱"), "福州", "gold city");
Equal(DanmakuCommands.ParseCityCommand("增加粮草: 豫章", "增加粮草"), "豫章", "food city");
Equal(DanmakuCommands.ParseCityCommand("增加金钱福州", "增加金钱"), null, "city separator required");
Equal(DanmakuCommands.ParseCityCommand("增加兵力：" + new string('城', 13), "增加兵力"), null, "city length");

Equal(DanmakuCommands.ParseRecordCommand(" 查询战绩：赵云 "), new RecordCommand("战绩", "赵云"), "person record");
Equal(DanmakuCommands.ParseRecordCommand("查询城池:洛阳"), new RecordCommand("城池", "洛阳"), "city record");
Equal(DanmakuCommands.ParseRecordCommand("查询名次："), new RecordCommand("名次", ""), "ranking");
Equal(DanmakuCommands.ParseRecordCommand("查询战绩：赵云：删除"), null, "extra separator");
Equal(DanmakuCommands.ParseRecordCommand("聊天中查询战绩：赵云"), null, "embedded command");
Equal(DanmakuCommands.ParseRecordCommand("查询战绩：赵\n云"), null, "record newline");

var all = new DanmakuFeatures(true, true, true, true, true);
Equal(DanmakuDispatcher.Dispatch("查询今日牢房：赵云", all).Single(),
    new DanmakuAction(DanmakuActionKind.Officer, "赵云"), "dispatch officer");
Equal(DanmakuDispatcher.Dispatch("查询关系网：赵云", all).Single(),
    new DanmakuAction(DanmakuActionKind.Relations, "赵云"), "dispatch relations");
Equal(DanmakuDispatcher.Dispatch("查询关系网：赵云", new DanmakuFeatures(Officer: false)).Count, 0,
    "dispatch relations disabled");
Equal(DanmakuDispatcher.Dispatch("查询战绩：赵云", all).Single(),
    new DanmakuAction(DanmakuActionKind.Record, "赵云", Record: new RecordCommand("战绩", "赵云")), "dispatch record");
Equal(DanmakuDispatcher.Dispatch("增加金钱：福州", all).Single(),
    new DanmakuAction(DanmakuActionKind.Resource, "福州", "gold"), "dispatch gold");
Equal(DanmakuDispatcher.Dispatch("增加金钱：福州", new DanmakuFeatures(Gold: false)).Count, 0,
    "disabled feature");

var cooldown = new CityCooldown();
Equal(cooldown.Remaining(1, 1000), 0, "new cooldown");
cooldown.Mark(1, 10, 1000, "troops");
Equal(cooldown.Remaining(1, 1000.5, "troops"), 600, "ceil remaining");
Equal(cooldown.Remaining(1, 1000.5, "gold"), 0, "resource isolation");
Equal(cooldown.Remaining(2, 1000.5, "troops"), 0, "city isolation");
Equal(cooldown.Remaining(1, 1600, "troops"), 0, "expired cooldown");
Equal(cooldown.Export(1001).Single().Key, "troops:1", "settings export key");
cooldown.Clear();
Equal(cooldown.Snapshot().Count, 0, "clear");
cooldown.Restore(new Dictionary<string, double> {
    ["troops:1"] = 1300, ["1"] = 1400, ["gold:2"] = 1450,
    ["food:52"] = 1400, ["bad:3"] = 1400, ["gold:3"] = 900,
    ["gold:4"] = 88000
}, 1000);
Equal(cooldown.Remaining(1, 1000), 400, "legacy key overrides structured troop key");
Equal(cooldown.Remaining(2, 1000, "gold"), 450, "restore gold");
Equal(cooldown.Snapshot().Count, 2, "restore filters invalid/expired/far future");

var limits = new CityCooldown();
limits.Restore(new Dictionary<string, double> {
    ["1"] = 1200, ["troops:1"] = 1300, ["food:51"] = 87400,
    ["gold:0"] = 1200, ["gold:+1"] = 1200, ["gold: 2"] = 1200,
    ["food:3"] = 1000, ["gold:4"] = double.NaN, ["gold:5"] = double.PositiveInfinity
}, 1000);
Equal(limits.Export(1000).Count, 2, "strict key and time boundaries");
Equal(limits.Remaining(1, 1000), 200, "legacy priority independent of input order");
Equal(limits.Remaining(51, 1000, "food"), 86400, "last city, full day");
Equal(limits.Export(87400).Count, 0, "expired at deadline");
var splitCooldown = new CityCooldown();
splitCooldown.Mark(1, 10, 1000, "troops");
splitCooldown.Mark(2, 10, 1000, "troops");
splitCooldown.Mark(1, 10, 1010, "gold");
splitCooldown.Mark(1, 10, 1020, "food");
splitCooldown.Mark(3, 10, 500, "food");
int Old(string _) => 10;
int New(string resource) => resource switch { "troops" => 5, "food" => 20, _ => 0 };
try
{
    splitCooldown.Reconfigure(1120, Old, New, _ => throw new IOException("fixture-save"));
    throw new InvalidOperationException("failed cooldown save returned successfully");
}
catch (IOException error) when (error.Message == "fixture-save") { }
Equal(splitCooldown.Remaining(1, 1120, "gold"), 490, "failed save preserves old timer");
IReadOnlyDictionary<string, double>? savedCooldowns = null;
splitCooldown.Reconfigure(1120, Old, New, deadlines => savedCooldowns = deadlines);
Equal(splitCooldown.Remaining(1, 1120, "troops"), 180, "shorter duration keeps first resource write time");
Equal(splitCooldown.Remaining(2, 1120, "troops"), 180, "all active cities use the edited troop duration");
Equal(splitCooldown.Remaining(1, 1120, "gold"), 0, "zero minutes clears only gold");
Equal(splitCooldown.Remaining(1, 1120, "food"), 1100, "longer duration keeps first resource write time");
Equal(splitCooldown.Remaining(3, 1120, "food"), 0, "longer duration does not revive an expired city timer");
True(savedCooldowns is not null && splitCooldown.Export(1120).OrderBy(x => x.Key).SequenceEqual(savedCooldowns.OrderBy(x => x.Key)),
    "saved deadlines agree with applied deadlines");
var secondsCooldown = new CityCooldown();
secondsCooldown.MarkSeconds(1, 30, 1000, "troops");
secondsCooldown.MarkSeconds(2, 10, 1001, "gold");
secondsCooldown.MarkSeconds(1, 20, 1002, "food");
int OldSeconds(string resource) => resource switch { "troops" => 30, "gold" => 10, _ => 20 };
int NewSeconds(string resource) => resource switch { "troops" => 15, "gold" => 0, _ => 60 };
secondsCooldown.ReconfigureSeconds(1005, OldSeconds, NewSeconds, _ => { });
Equal(secondsCooldown.Remaining(1, 1005, "troops"), 10, "integer seconds shorten an active timer without restarting");
Equal(secondsCooldown.Remaining(2, 1005, "gold"), 0, "zero seconds only clears the edited resource");
Equal(secondsCooldown.Remaining(1, 1005, "food"), 57, "second-based extension preserves the original write time");
foreach (var (text, resource) in new[] { ("增加兵力：城", "troops"), ("增加金钱：城", "gold"), ("增加粮草：城", "food") })
{
    Equal(DanmakuDispatcher.Dispatch(text, all).Single(), new DanmakuAction(DanmakuActionKind.Resource, "城", resource), resource);
    Equal(DanmakuDispatcher.Dispatch(text, new DanmakuFeatures()).Count, 0, "disabled " + resource);
}

Console.WriteLine("PASS: native command parsing, dispatch and cooldown parity samples");

var allFeatures = new DanmakuFeatures(true, true, true, true, true);
var header = BiliOverlayText.BuildHeader(allFeatures);
True(header.Contains("查询今日牢房", StringComparison.Ordinal), "header officer hint");
True(header.Contains("查询关系网：武将名", StringComparison.Ordinal), "header relations hint");
True(header.Contains("查询名次", StringComparison.Ordinal), "header record hint");
True(header.Contains("增加粮草", StringComparison.Ordinal), "header food hint");
Equal(BiliOverlayText.BuildHeader(new DanmakuFeatures()), "当前功能均已关闭", "disabled header");
Equal(BiliOverlayText.BuildHeader(new DanmakuFeatures(Officer: true)),
    "输入  查询今日牢房：游戏名  查找自己所在地     输入  查询五维：武将名  查看统率武力智力政治魅力     输入  查询关系网：武将名  查看关系网",
    "officer-only header");
True(BiliOverlayText.OfficerResultNeedsDeathDetail("赵云：地府，最后据点洛阳"), "death trigger 地府");
True(BiliOverlayText.OfficerResultNeedsDeathDetail("赵云：已死亡"), "death trigger 已死亡");
True(!BiliOverlayText.OfficerResultNeedsDeathDetail("赵云：曹操势力，所在地洛阳"), "alive no death detail");

Console.WriteLine("PASS: overlay header and death-detail trigger");

static void True(bool value, string label)
{
    if (!value) throw new Exception(label);
}
