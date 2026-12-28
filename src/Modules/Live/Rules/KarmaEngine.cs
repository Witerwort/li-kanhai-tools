namespace LiKanhaiTools;

internal sealed record KarmaOfficer(int Id, string Name, int Force)
{
    public int Force { get; set; } = Force;
    public int[] Likes { get; set; } = Enumerable.Repeat(-1, 8).ToArray();
    public int[] Dislikes { get; set; } = Enumerable.Repeat(-1, 8).ToArray();
    public int Status { get; set; }
    public int RulerId { get; set; }
    public string ForceName { get; set; } = "";
    // 复用范围内仍可能有普通武将。只隔离贼兵或本局身份已经不连续的槽位。
    internal static bool Reusable(int id) => id is >= 4000 and <= 4100;
    public bool Quarantined { get; set; }
    public bool Temporary => Reusable(Id) && (Quarantined || Name is "贼将" or "贼徒" or
        "乌桓贼将" or "乌桓贼徒" or "鲜卑贼将" or "鲜卑贼徒" or "羌贼将" or "羌贼徒" or
        "山越贼将" or "山越贼徒" or "南蛮贼将" or "南蛮贼徒");
    public bool Missing { get; set; }
    public bool Dead { get; set; }
    public bool Available { get; set; } = true;
}

internal sealed record KarmaBattle(string Key, int Turn, int Winner, int Loser, int[] Assists,
    bool Complete = true, int[]? Witnesses = null, IReadOnlyDictionary<int, int>? Forces = null,
    DateTimeOffset? ObservedAt = null, int LoserRulerId = 0);
internal sealed record KarmaEntry(int Month, string Key, int A, int B, string Reason, int Before, int After, bool? Like = null)
{
    public string? Award { get; init; }
    public string? PreviousA { get; init; }
    public string? PreviousB { get; init; }
}

internal abstract class KarmaLink
{
    public int A { get; set; }
    public int B { get; set; }
    public bool Active { get; set; }
    public int Slot { get; set; } = -1;
    public int OtherSlot { get; set; } = -1;
    public bool Locked { get; set; }
    public bool Conflict { get; set; }
    public int RemovedMonth { get; set; } = -1;
    public int Created { get; set; }
    public int Idle { get; set; }
    public int Last { get; set; } = -1;
    public int LastMonth { get; set; } = -1;
    public int Total { get; set; }
    public Dictionary<int, int> Recent { get; set; } = [];
    public string Reason { get; set; } = "";
    public abstract int Value { get; }
}

internal sealed class KarmaPair : KarmaLink
{
    public bool ReleasedOnDeath { get; set; }
    public int ValidDirect { get; set; }
    public int DirectTurn { get; set; } = -1;
    public int InTurn { get; set; }
    public bool Recruited { get; set; }
    public bool Promoted { get; set; }
    public int LastDirectMonth { get; set; } = -1;
    public int AvengeTurn { get; set; } = -1;
    public int Bond { get; set; }
    public int Direct { get; set; }
    public int Reverse { get; set; }
    public int Shared { get; set; }
    public bool Rewarded { get; set; }
    public override int Value => Bond;
}

internal sealed class KarmaFollow : KarmaLink
{
    public int Bond { get; set; }
    public override int Value => Bond;
}

internal sealed class KarmaHate : KarmaLink
{
    public int DuelLosses { get; set; }
    public int Captures { get; set; }
    public bool MutualLossAwarded { get; set; }
    public int Score { get; set; }
    public int Streak { get; set; }
    public int Revenge { get; set; }
    public int AidRevenge { get; set; }
    public bool Feud { get; set; }
    public int Wins { get; set; }
    public int Losses { get; set; }
    public int Helps { get; set; }
    public int Against { get; set; }
    public DateTimeOffset? LastLossAt { get; set; }
    public DateTimeOffset? DefeatAt { get; set; }
    public int DefeatTurn { get; set; } = -1;
    public int DefeatOrder { get; set; }
    public int DefeatForce { get; set; }
    public int AvengeLoss { get; set; } = -1;
    public int LastLoss { get; set; } = -1;
    public bool MissingAssists { get; set; }
    public int SpreadTurn { get; set; } = -1;
    public int Spread { get; set; }
    public override int Value => Score;
}

// 每次事务在独立快照中运算，只有写后验证完成才发布给查询。
internal sealed partial class KarmaEngine
{
    public bool MilderDefaults { get; set; }
    public bool FallDefaults { get; set; }
    public bool HostilityDefaults { get; set; }
    public bool BalancedDefaults { get; set; }
    public bool UpdatedDefaults { get; set; }
    public bool RangeAware { get; set; }
    public KarmaSettings Settings { get; set; } = new();
    public Dictionary<int, KarmaOfficer> People { get; set; } = [];
    public int Month { get; set; }
    public int Clock { get; set; }
    public Dictionary<long, KarmaPair> Pairs { get; set; } = [];
    public Dictionary<long, KarmaFollow> LegionFollows { get; set; } = [];
    public Dictionary<long, KarmaHate> Hatreds { get; set; } = [];
    public List<KarmaEntry> History { get; set; } = [];
    public HashSet<string> Seen { get; set; } = [];
    public Dictionary<int, int> SharedTurns { get; set; } = [];
    public HashSet<long> Rewards { get; set; } = [];
    private string _event = "名单";

    private static long Id(int a, int b) => ((long)a << 32) | (uint)b;

    public KarmaPair Pair(int a, int b)
    {
        if (a > b) (a, b) = (b, a);
        long id = Id(a, b);
        if (!Pairs.TryGetValue(id, out var pair))
            Pairs[id] = pair = new() { A = a, B = b, Rewarded = Rewards.Contains(id) };
        return pair;
    }

    public KarmaHate Hate(int from, int to)
    {
        long id = Id(from, to);
        if (!Hatreds.TryGetValue(id, out var hate))
            Hatreds[id] = hate = new() { A = from, B = to };
        return hate;
    }

    private void Record(KarmaLink link, string reason, int before) =>
        History.Add(new(Month, _event, link.A, link.B, reason, before, link.Value, IsLike(link)));

    private void Touch(KarmaLink link)
    {
        link.Last = Clock;
        link.LastMonth = Month;
        link.Total++;
        link.Recent[Clock] = link.Recent.GetValueOrDefault(Clock) + 1;
        foreach (int key in link.Recent.Keys.Where(x => x <= Clock - 12).ToArray()) link.Recent.Remove(key);
    }

    private void Bond(KarmaPair pair, int delta, string reason)
    {
        int before = pair.Bond;
        pair.Bond = Math.Clamp(before + delta, 0, 100);
        if (delta > 0) pair.Idle = 0;
        Record(pair, reason, before);
    }

    private void Grudge(KarmaHate hate, int delta, string reason, bool personal = false, bool aid = false)
    {
        int before = hate.Score;
        hate.Score = Math.Clamp(before + delta, 0, 100);
        if (delta != 0 && (before > 0 || delta > 0)) hate.Idle = 0;
        if (hate.Score >= Settings.HateAt) hate.Feud = true;
        if (hate.Feud && hate.Score <= Settings.UnhateAt)
        {
            hate.Feud = false;
            if (personal && before > Settings.UnhateAt)
            {
                hate.Revenge++;
                if (aid) hate.AidRevenge++;
                reason += aid ? " · 协助雪恨" : " · 亲手雪恨";
            }
        }
        if (hate.Score == 0) { hate.LastLoss = -1; hate.LastLossAt = null; }
        if (before > 0 || delta > 0) Record(hate, reason, before);
    }

    private bool Friends(int a, int b) => People[a].Likes.Contains(b) || People[b].Likes.Contains(a);
    private bool Feud(int a, int b) => Hatreds.GetValueOrDefault(Id(a, b))?.Feud == true;

    // 先核对两侧现有关系，再选合格人选。筛选本身不创建空的关系记录。
    private KarmaPair? KnownPair(int a, int b) =>
        Pairs.GetValueOrDefault(Id(Math.Min(a, b), Math.Max(a, b)));

    private bool Allies(int a, int b)
    {
        bool Hostile(int x, int y) => People[x].Dislikes.Contains(y) ||
            Hatreds.GetValueOrDefault(Id(x, y)) is { } h && (h.Feud || h.Conflict || h.Score >= Settings.HateAt);
        return !Hostile(a, b) && !Hostile(b, a) && KnownPair(a, b)?.Conflict != true;
    }

    private bool CanResent(int a, int b) => !Friends(a, b) && KnownPair(a, b)?.Conflict != true &&
        Hatreds.GetValueOrDefault(Id(a, b))?.Conflict != true;

    private bool Eligible(int id) => Present(id) && People[id].Available && !People[id].Dead;

    private int ClosestPartner(int loser, int winner, Func<int, int> force)
    {
        if (!Settings.Defeat || Settings.PartnerHate == 0 || !Eligible(loser) || !Eligible(winner)) return 0;
        return Pairs.Values.Where(p => (p.A == loser || p.B == loser) && p.Bond > 0 &&
                (p.Direct > 0 || p.Reverse > 0 || p.Shared > 0))
            .Select(p => (Id: p.A == loser ? p.B : p.A, p.Bond))
            .Where(p => Eligible(p.Id) && force(p.Id) == force(loser) && Allies(p.Id, loser) && CanResent(p.Id, winner))
            .OrderByDescending(p => p.Bond).ThenBy(p => p.Id).Select(p => p.Id).FirstOrDefault();
    }

    private void Spread(int id, KarmaBattle battle, bool partner, bool friend)
    {
        int ally = partner ? Settings.PartnerHate : 0;
        int usual = !friend ? 0 : battle.Witnesses?.Contains(id) == true ? Settings.Witness : Settings.Indirect;
        int amount = Math.Max(ally, usual);
        if (amount == 0) return;
        var hate = Hate(id, battle.Winner);
        if (hate.SpreadTurn != battle.Turn) hate.Spread = 0;
        hate.SpreadTurn = battle.Turn;
        if (amount <= hate.Spread) return;
        Grudge(hate, amount - hate.Spread, ally > usual ? "战友连带" : "好友连带");
        hate.Spread = amount;
    }

    private static bool Outstanding(KarmaHate h, DateTimeOffset? at) =>
        !h.Conflict && h.Score > 0 && h.LastLoss > 0 && h.AvengeLoss < h.LastLoss &&
        (at == null || h.LastLossAt == null || h.LastLossAt < at);

    private bool Opponents(int a, int b) => CanResent(a, b) && Hatreds.GetValueOrDefault(Id(b, a))?.Conflict != true;

    private void Avenge(int winner, int loser, int turn, int amount, string reason, Func<int, int> force,
        KarmaBattle? battle = null, DateTimeOffset? observedAt = null)
    {
        if (!Settings.Friends || !Settings.Cooperate || amount == 0 || turn < 0 || !Eligible(winner) || !Eligible(loser)) return;
        var loss = Hatreds.Values.Where(h => h.B == loser && Outstanding(h, observedAt ?? battle?.ObservedAt) && h.A != winner && Eligible(h.A) &&
                force(h.A) == force(winner) && People[h.A].Force == People[winner].Force && People[h.A].Force > 0 &&
                battle?.Assists.Contains(h.A) != true && battle?.Witnesses?.Contains(h.A) != true &&
                Opponents(h.A, loser) && Allies(h.A, winner) && KnownPair(h.A, winner)?.AvengeTurn != turn)
            .OrderByDescending(h => h.Score).ThenByDescending(h => h.LastLoss).ThenBy(h => h.A).FirstOrDefault();
        if (loss == null) return;
        // 击破、单挑和抓捕共用同对同旬的名额。同一笔旧败也不能再用于助友雪耻。
        var pair = Pair(winner, loss.A);
        pair.AvengeTurn = turn;
        loss.AvengeLoss = loss.LastLoss;
        Touch(pair);
        Bond(pair, amount, reason);
    }

    // 必须按战前的身份、仇恨与既有合作记录选人。当前击破可能会让仇恨归零。
    private (HashSet<int> Direct, int Helper) DirectBonuses(KarmaBattle battle, int[] team,
        Func<int, int> force, bool incomplete)
    {
        int winner = battle.Winner, loser = battle.Loser;
        if (!Settings.Cooperate || incomplete || !Eligible(winner) || !Eligible(loser) ||
            People[winner].Force != force(winner) ||
            People[loser].Force != force(loser) && !(People[loser] is { Status: 6, Force: 0 } && battle.LoserRulerId == loser) ||
            !Opponents(winner, loser)) return ([], 0);
        var direct = team.Skip(1).Where(id => Eligible(id) && People[id].Force == force(winner) &&
            Allies(winner, id) && Opponents(id, loser)).ToHashSet();
        if (!Settings.Friends || Settings.HelpRevenge == 0 ||
            !Hatreds.TryGetValue(Id(winner, loser), out var loss) || !Outstanding(loss, battle.ObservedAt)) return (direct, 0);
        int helper = direct.Where(id => KnownPair(winner, id)?.LastDirectMonth != Month).Order().FirstOrDefault();
        if (helper > 0) loss.AvengeLoss = loss.LastLoss;
        return (direct, helper);
    }

    private void SharedDefeat(KarmaBattle battle, Func<int, int> force)
    {
        int winner = battle.Winner, loser = battle.Loser, turn = battle.Turn;
        if (!Settings.Cooperate || Settings.SharedDefeat == 0 || turn < 0 || !Eligible(winner) || !Eligible(loser) ||
            People[winner].Force != force(winner) || People[loser].Force != force(loser) ||
            !Opponents(loser, winner) || SharedTurns.GetValueOrDefault(loser, -1) == turn) return;

        // 两场只需确认主将及败将，不依赖助攻资料，也不借用个人结怨开关或历史败绩。
        var previous = Hatreds.Values.Where(h => h.B == winner && h.A != loser && h.DefeatTurn == turn &&
                (h.DefeatAt == null || battle.ObservedAt == null || h.DefeatAt <= battle.ObservedAt) &&
                h.DefeatOrder > 0 && h.DefeatForce == force(loser) && Eligible(h.A) &&
                People[h.A].Force == h.DefeatForce && force(h.A) == h.DefeatForce &&
                !battle.Assists.Contains(h.A) && battle.Witnesses?.Contains(h.A) != true &&
                SharedTurns.GetValueOrDefault(h.A, -1) != turn && Opponents(h.A, winner) && Allies(h.A, loser))
            .OrderByDescending(h => h.DefeatAt).ThenByDescending(h => h.DefeatOrder).ThenBy(h => h.A).FirstOrDefault();
        var current = Hate(loser, winner);
        current.DefeatAt = battle.ObservedAt;
        current.DefeatTurn = turn;
        current.DefeatForce = force(loser);
        current.DefeatOrder = Seen.Count;
        if (previous == null) return;
        SharedTurns[loser] = SharedTurns[previous.A] = turn;
        var pair = Pair(loser, previous.A);
        Touch(pair);
        Bond(pair, Settings.SharedDefeat, "同袍共患难");
    }

    public bool Apply(KarmaBattle battle)
    {
        int winner = battle.Winner, loser = battle.Loser;
        int Force(int id) => battle.Forces?.GetValueOrDefault(id) ?? People.GetValueOrDefault(id)?.Force ?? 0;
        if (winner <= 0 || loser <= 0 || winner == loser || !Present(winner) || !Present(loser) ||
            Force(winner) <= 0 || Force(loser) <= 0 || Force(winner) == Force(loser) ||
            string.IsNullOrWhiteSpace(battle.Key) || !Seen.Add(battle.Key)) return false;
        _event = battle.Key;
        var team = battle.Assists.Prepend(winner).Where(x => x != loser && Present(x) &&
            Force(x) == Force(winner)).Distinct().ToArray();
        bool incomplete = !battle.Complete || battle.Assists.Any(x => !Present(x) && !Temporary(x));
        if (incomplete)
        {
            Hate(winner, loser).MissingAssists = Hate(loser, winner).MissingAssists = true;
            History.Add(new(Month, _event, winner, loser, "助攻资料不全", 0, 0));
        }
        // 同袍先用战前的对败者仇恨。协助、代偿、连带方向互斥。
        var (direct, helper) = DirectBonuses(battle, team, Force, incomplete);
        for (int i = 0; i < team.Length; ++i)
            for (int j = i + 1; j < team.Length; ++j)
                Cooperate(team[i], team[j], battle, i == 0, i == 0 && direct.Contains(team[j]), team[j] == helper);

        if (Settings.Friends)
        {
            int partner = ClosestPartner(loser, winner, Force);
            foreach (var friend in People.Values.Where(x => x.Id != loser && !x.Missing && !x.Temporary && !x.Dead &&
                Force(x.Id) == Force(loser) && (x.Id == partner || x.Likes.Contains(loser)) && !Friends(x.Id, winner)))
                Spread(friend.Id, battle, friend.Id == partner, friend.Likes.Contains(loser));
            if (!incomplete) Avenge(winner, loser, battle.Turn, Settings.AvengeBond, "代友复仇", Force, battle);
            var compensation = People[winner].Likes.Distinct().Where(x => Present(x) && !People[x].Dead &&
                    Force(x) == Force(winner) && !Friends(x, loser))
                .Select(x => Hatreds.GetValueOrDefault(Id(x, loser)))
                .OfType<KarmaHate>().Where(h => h.LastLoss >= 0 && h.Score > 0)
                .OrderByDescending(h => h.Score).ThenByDescending(h => h.LastLoss).ThenBy(h => h.A).FirstOrDefault();
            if (compensation != null && !team.Contains(compensation.A))
                Grudge(compensation, -Settings.FriendRelief, "好友代偿");
        }

        SharedDefeat(battle, Force);
        bool surrounded = !incomplete && team.Count(Eligible) >= 3;
        foreach (int actor in team) Face(actor, loser, actor == winner, surrounded, battle.ObservedAt);
        Reconcile();
        _event = "名单";
        return true;
    }

    private void Cooperate(int a, int b, KarmaBattle battle, bool direct, bool qualified, bool helper)
    {
        int loser = battle.Loser;
        var pair = Pair(a, b);
        if (!direct) pair.Shared++;
        else if (pair.A == a) pair.Direct++;
        else pair.Reverse++;
        Touch(pair);
        bool hostile = Feud(a, b) || Feud(b, a);
        if (Settings.Reverse)
        {
            int relief = direct ? Settings.DirectPeace : Settings.SharedPeace;
            foreach (var key in new[] { Id(a, b), Id(b, a) })
                if (Hatreds.TryGetValue(key, out var old) && old.Score > 0)
                    Grudge(old, -relief, "冰释前嫌");
        }
        if (hostile || !Settings.Cooperate) return;
        int gain = direct ? Settings.Direct : Settings.Shared;
        string reason = direct ? "直接配合" : "共同助攻";
        if (direct && !pair.Rewarded && pair.Direct > 0 && pair.Reverse > 0)
        {
            pair.Rewarded = true;
            Rewards.Add(Id(pair.A, pair.B));
            gain += Settings.Mutual;
            reason += " · 首次互助";
        }
        int extra = 0;
        string source = "";
        void Consider(int value, string label)
        {
            if (value <= extra) return;
            extra = value;
            source = " · " + label;
        }
        if (Settings.Friends && (direct ? Feud(a, loser) || Feud(b, loser) : Feud(a, loser) && Feud(b, loser)))
            Consider(Settings.Bonus, "复仇配合");
        if (qualified)
        {
            if (battle.Turn != pair.DirectTurn) { pair.InTurn = 0; pair.DirectTurn = battle.Turn; }
            if (++pair.InTurn == 2 && battle.Turn >= 0) Consider(Settings.RepeatDirect, "同旬再战");
            if (++pair.ValidDirect == 5) Consider(Settings.FifthDirect, "第五次配合");
            if (battle.LoserRulerId != 0 ? battle.LoserRulerId == loser : IsRuler(loser, People[loser].Force))
                Consider(Settings.DefeatRuler, "击破敌君");
            if (Feud(a, loser) && Feud(b, loser)) Consider(Settings.CommonFoe, "同仇敌忾");
            if (pair.ValidDirect == 1 && Hatreds.GetValueOrDefault(Id(a, b)) is { } past &&
                (past.Wins > 0 || past.Losses > 0)) Consider(Settings.FormerRival, "昔日敌手");
        }
        if (qualified && pair.LastDirectMonth != Month)
        {
            // 旧档的 LastMonth 可能来自共同助攻等其他互动，不能推作直接配合。
            if (pair.LastDirectMonth >= 0)
            {
                int elapsed = Month - pair.LastDirectMonth;
                if (elapsed == 1) Consider(Settings.Consecutive, "连续配合");
                else if (elapsed >= 6) Consider(Settings.Reunion, "久别再战");
            }
            if (helper) Consider(Settings.HelpRevenge, "助友雪耻");
            pair.LastDirectMonth = Month;
        }
        Bond(pair, gain + extra, reason + source);
    }

    private void Face(int winner, int loser, bool direct, bool surrounded, DateTimeOffset? observedAt)
    {
        var win = Hate(winner, loser);
        var loss = Hate(loser, winner);
        Touch(win);
        Touch(loss);
        if (direct) { win.Wins++; loss.Losses++; }
        else { win.Helps++; loss.Against++; }
        bool friends = Friends(winner, loser);
        var pair = KnownPair(winner, loser);
        bool betrayal = direct && Settings.Reverse && Settings.Defeat && pair is { Bond: > 0, Conflict: false } &&
            (pair.Direct > 0 || pair.Reverse > 0 || pair.Shared > 0);
        if (Settings.Reverse && pair is { Bond: > 0 } && (!friends || pair.Active && !pair.Locked && !pair.Conflict))
            Bond(pair, direct ? -Settings.Break : -Settings.BreakAid, "反目");
        bool failed = loss.Feud;
        if (betrayal && (!friends || pair is { Active: true, Locked: false } && pair.Bond <= Settings.UnlikeAt && Owned(pair)))
            Extra(loss, Settings.Betrayal, "搭档反目");
        if (friends) return;
        Grudge(win, direct ? -Settings.KillRelief : -Settings.AidRelief, direct ? "击破减仇" : "助攻减仇", true, !direct);
        if (direct)
        {
            win.Streak = 0;
            loss.Streak++;
            if (!Settings.Defeat) return;
            int gain = Settings.Loss + (loss.Streak switch { 1 => 0, 2 => Settings.Second, _ => Settings.Third });
            if (gain > 0) { loss.LastLoss = Seen.Count; loss.LastLossAt = observedAt; }
            Grudge(loss, gain, "被击破");
            if (surrounded) Extra(loss, Settings.Surrounded, "围攻击破");
            if (failed) Extra(loss, Settings.FailedRevenge, "复仇失败");
            if (loss.Wins > 0 && !loss.MutualLossAwarded)
            {
                loss.MutualLossAwarded = true;
                Extra(loss, Settings.MutualLoss, "首次互败");
            }
        }
        else if (Settings.Assist)
        {
            Grudge(loss, Settings.Assisted, "被助攻");
            if (loss.Against > 1) Extra(loss, Settings.AssistRepeat, "再次被助攻");
        }
    }
}
