using LiKanhaiTools;
using LiKanhaiTools.Native.Commands;
using LiKanhaiTools.Native.Compatibility;
using LiKanhaiTools.Native.Game;

internal static partial class Program
{
    private static void CheckWheel()
    {
        Require(QuizRequest.Parse(" 点题 战法 ") == new QuizRequest(QuizRequestKind.Topic, "战法")
            && QuizRequest.Parse("兑换 军师") == new QuizRequest(QuizRequestKind.Title, "")
            && QuizRequest.Parse("转盘") == new QuizRequest(QuizRequestKind.Wheel, "")
            && QuizRequest.Parse("转盘 成都") == new QuizRequest(QuizRequestKind.Wheel, "成都"),
            "互动命令、目标与类型分流");
        Require(QuizRequest.Parse("我想转盘") is null && QuizRequest.Parse("我的积分") is null
            && QuizRequest.Parse("转盘 " + new string('城', 80)) is null, "普通聊天、原口令和超长输入不走新消费");
        var wheel = new QuizWheel();
        const int round = 10;
        Require(wheel.Choices(First.Key, Opened, round, false, true)
            .SequenceEqual(new[] { QuizPrize.Title, QuizPrize.Topic, QuizPrize.Streak, QuizPrize.Cheer }),
            "空场四格均可兑现");
        Require(!wheel.Choices(First.Key, Opened, round, false, true)
            .Any(prize => prize is QuizPrize.Food or QuizPrize.Troops), "场外盘永远不包含资源写入");
        var game = wheel.Choices(First.Key, Opened, round, true, true);
        Require(game.Count == 4 && game.ToHashSet().SetEquals(new[]
            { QuizPrize.Title, QuizPrize.Streak, QuizPrize.Food, QuizPrize.Troops }),
            "战局盘使用称号、乘胜追击、援军和军需四格");

        foreach (var prize in new[] { QuizPrize.Title, QuizPrize.Topic, QuizPrize.Streak, QuizPrize.Cheer })
            wheel.ApplyPrize(prize, First.Key, First.Name, ["战法"], round, Opened);
        Require(wheel.HasTitle(First.Key, Opened.AddMinutes(14)) && !wheel.HasTitle(First.Key, Opened.AddMinutes(15))
            && !wheel.HasTitle(Second.Key, Opened), "称号归账号且满 15 分钟到期");
        Require(wheel.Topic == new QuizTopic("战法", First.Name, 0), "点题抽中可用类型且冠名");
        Require(wheel.Choices(First.Key, Opened, round, false, true).All(prize => prize == QuizPrize.Refund),
            "现存权益对应格预先替换为五分返还");
        Require(wheel.Bonus(First.Key, round) == 4 && wheel.Bonus(Second.Key, round) == 1
            && wheel.Bonus(First.Key, round + 2) == 3 && wheel.Bonus(First.Key, round + 3) == 0,
            "助威仅下一题，乘胜追击仅三题");
        wheel.ConsumeStreak(First.Key, round);
        Require(wheel.Bonus(First.Key, round) == 1 && wheel.Bonus(First.Key, round + 1) == 0,
            "兑现后不能再次拿三分");
        wheel.SetTopic(null);
        Require(wheel.Choices(First.Key, Opened, round + 1, false, false).Contains(QuizPrize.Refund),
            "无可用类型时点题格预先返还");

        wheel.Spin(First.Key, Opened);
        Require(wheel.OnCooldown(Second.Key, Opened.AddSeconds(29)) && !wheel.OnCooldown(Second.Key, Opened.AddSeconds(30)),
            "全场冷却三十秒");
        Require(wheel.OnCooldown(First.Key, Opened.AddMinutes(5).AddTicks(-1))
            && !wheel.OnCooldown(First.Key, Opened.AddMinutes(5)), "个人冷却五分钟");
        CheckGameGuard();
    }

    private static void CheckGameGuard()
    {
        var initial = new QuizCityTarget(new NativeGameReader.LiveBattle(101, 4, 3000, 4000, 5000, 6000, 201),
            22, "成都", 7000, 3, 2);
        var simulated = new FixtureGame(initial);
        var opens = new List<bool>();
        var cooldown = new CityCooldown();
        var wheel = new QuizGameWheel(cooldown, (pid, writable) =>
        {
            Require(pid == initial.Battle.ProcessId, "战局操作按原进程请求夹具");
            opens.Add(writable);
            return simulated;
        });
        var settings = LegacySettingsReader.DefaultBili() with { TroopAmount = 340, FoodAmount = 510 };
        var target = wheel.ReadAsync(101, "成都", settings).GetAwaiter().GetResult();
        Require(target == initial && opens.SequenceEqual(new[] { false }) && simulated.Writes == 0
            && simulated.Preflight.SequenceEqual(new[] { ("troops", 340), ("food", 510) }),
            "开盘前只读，同时预检两种可能的补给");
        var alternatives = new[]
        {
            initial with { Battle = initial.Battle with { ProcessStarted = 12 } },
            initial with { Battle = initial.Battle with { Root = 8888 } },
            initial with { Force = 4 }, initial with { Corps = 4 }, initial with { Address = 9999 },
        };
        foreach (var shifted in alternatives)
        {
            simulated.Target = shifted;
            var changed = Execute("troops");
            Require(!changed.Written && !changed.Uncertain && simulated.Writes == 0,
                "预检后目标身份或城市归属变化时无写入且结果确定");
        }
        simulated.Target = initial;
        using (var source = new CancellationTokenSource())
        {
            source.Cancel();
            var cancelled = wheel.ExecuteAsync(target, "troops", settings, source.Token).GetAwaiter().GetResult();
            Require(!cancelled.Written && !cancelled.Uncertain && simulated.Writes == 0, "切换取消阻止取得可写目标");
        }
        simulated.FailBeforeWrite = true;
        var failed = Execute("troops");
        Require(!failed.Written && !failed.Uncertain && simulated.Writes == 0, "写前失败可释放预留");
        simulated.FailBeforeWrite = false;
        simulated.FailReadback = true;
        var uncertain = Execute("troops");
        Require(!uncertain.Written && uncertain.Uncertain && simulated.Writes == 1 && cooldown.Snapshot().Count == 0,
            "已尝试补给但回读失败时标记待核对，未提交冷却");
        simulated.FailReadback = false;
        var success = Execute("food");
        Require(success.Written && !success.Uncertain && simulated.Writes == 2 && simulated.LastAmount == 510
            && cooldown.Snapshot().ContainsKey(("food", target.CityId)), "回读确认后仅执行抽中的补给并记录该资源冷却");
        Require(!Execute("food").Written && simulated.Writes == 2, "冷却期间重复请求没有第二次写入");
        Reject(() => wheel.ReadAsync(101, "成都", settings).GetAwaiter().GetResult(),
            "其中一种潜在奖项处于冷却就拒绝战局盘");
        cooldown.Clear();
        settings = settings with { TroopCooldownMinutes = 0, FoodCooldownMinutes = 1440 };
        int beforeSplit = simulated.Writes;
        Require(Execute("troops").Written && Execute("troops").Written && simulated.Writes == beforeSplit + 2 &&
            !cooldown.Snapshot().ContainsKey(("troops", target.CityId)), "转盘兵力设置零分钟后连续写入且无兵力冷却");
        Require(Execute("food").Written && cooldown.Remaining(target.CityId,
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0, "food") >= 86395 &&
            !Execute("food").Written && simulated.Writes == beforeSplit + 3,
            "转盘粮草使用独立的一日冷却且拒绝重复写入");
        cooldown.Clear();
        settings = settings with { TroopCooldownSeconds = 30, FoodCooldownSeconds = 20 };
        var secondWrite = Execute("food");
        Require(secondWrite.Written && cooldown.Remaining(target.CityId,
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0, "food") is >= 16 and <= 20 &&
            !Execute("food").Written, "转盘采用明确的粮草秒设置而非旧分钟设置");

        QuizGameResult Execute(string resource) =>
            wheel.ExecuteAsync(target, resource, settings, default).GetAwaiter().GetResult();
    }

    private sealed class FixtureGame(QuizCityTarget target) : IQuizGameReader
    {
        public QuizCityTarget Target { get; set; } = target;
        public List<(string, int)> Preflight { get; } = [];
        public bool FailBeforeWrite { get; set; }
        public bool FailReadback { get; set; }
        public int Writes { get; private set; }
        public int LastAmount { get; private set; }

        public QuizCityTarget City(string name)
        {
            if (name != Target.Name) throw new InvalidOperationException("找不到唯一合成城市");
            return Target;
        }

        public int ResolveCityId(string name) => City(name).CityId;
        public void CheckResource(QuizCityTarget expected, int amount, string resource)
        {
            if (expected != Target) throw new InvalidOperationException("预检目标不一致");
            Preflight.Add((resource, amount));
        }

        public ResourceChange AddGuarded(string city, int amount, string resource, Action<long> guard)
        {
            if (FailBeforeWrite) throw new IOException("合成写前错误");
            guard(City(city).Address);
            Writes++;
            LastAmount = amount;
            if (FailReadback) throw new IOException("合成回读错误");
            return new(Target.CityId, 500u, checked(500u + (uint)amount));
        }

        public ResourceChange AddCityResource(string cityName, int amount, string resource) =>
            throw new InvalidOperationException("资源必须通过回调守卫写入");
        public string FindOfficer(string name) => throw new NotSupportedException();
        public string FindOfficerStats(string name) => throw new NotSupportedException();
        public string FindOfficerRelations(string name) => throw new NotSupportedException();
        public void Dispose() { }
    }
}
