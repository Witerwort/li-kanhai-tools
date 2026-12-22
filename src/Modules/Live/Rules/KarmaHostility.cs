namespace LiKanhaiTools;

internal sealed partial class KarmaEngine
{
    // 同一城陷稍后可能被确认为末城。按同一场次只补足差额，不依赖到达顺序。
    public Dictionary<string, int> SiegeAwards { get; set; } = [];

    public Dictionary<string, int> MeritAwards { get; set; } = [];

    internal bool IsRuler(int id, int force) => id > 0 && force > 0 && Eligible(id) &&
        People[id].Force == force && People[id].Status == 1 && People[id].RulerId == id;

    private bool Serves(int id, int ruler, int force) =>
        id != ruler && Eligible(id) && People[id].Force == force && People[id].RulerId == ruler &&
        IsRuler(ruler, force) && Allies(id, ruler);

    // 同旬内的一般武将和太守切换非常频繁。候选只留在会话，下一旬确认仍在任才结算。
    internal bool Nominee(int id, int ruler, int force) => Settings.Cooperate && Settings.Promote > 0 &&
        Serves(id, ruler, force) && KnownPair(id, ruler)?.Promoted != true;

    internal HashSet<int> Appointments(KarmaEngine before, IReadOnlyDictionary<int, KarmaOfficer> previous,
        HashSet<int> pending, bool nextTurn)
    {
        var waiting = new HashSet<int>();
        if (!Settings.Cooperate || Settings.Recruit == 0 && Settings.Promote == 0) return waiting;
        foreach (var (id, now) in People)
        {
            if (now.Status is not (3 or 4) || !previous.TryGetValue(id, out var old) ||
                !before.Eligible(id) || !Eligible(id)) continue;
            int ruler = now.RulerId;
            if (now.Status == 3)
            {
                if (old.Status != 4 && !(old.Status == 3 && pending.Contains(id))) continue;
                if (old.Force != now.Force || old.RulerId != ruler ||
                    !before.Nominee(id, ruler, now.Force) || !Nominee(id, ruler, now.Force)) continue;
                if (old.Status == 4 || !nextTurn) { waiting.Add(id); continue; }
                var promoted = Pair(id, ruler);
                promoted.Promoted = true;
                Touch(promoted);
                Bond(promoted, Settings.Promote, "升任太守");
                continue;
            }
            if (old.Status != 5 || old.Force != 0 || Settings.Recruit == 0 ||
                !Serves(id, ruler, now.Force) || !before.IsRuler(ruler, now.Force) ||
                !before.Allies(id, ruler)) continue;
            var pair = Pair(id, ruler);
            if (pair.Recruited) continue;
            pair.Recruited = true;
            Touch(pair);
            Bond(pair, Settings.Recruit, "在野入仕");
        }
        return waiting;
    }

    // 只收集本帧归途产生的新达标对象。设置变更和静默帧不补录旧候补、不轮换。
    private readonly List<KarmaHate> _homecomingGrudges = [];

    internal void ReconcileHomecomings()
    {
        foreach (var hate in _homecomingGrudges.Where(h => !h.Active && !h.Conflict && Present(h) &&
            h.RemovedMonth != Month && h.Score >= Settings.HateAt)
            .OrderByDescending(Rank).ThenBy(h => h.A).ThenBy(h => h.B))
            TryAdd(hate, false, false);
        _homecomingGrudges.Clear();
    }

    // 归途只记本人对灭国方的仇恨，不创建击破、连败或代偿凭据。
    internal bool ApplyHomecoming(string key, int person, int host, int winner, int ruler, int commander)
    {
        if (!Settings.Defeat || string.IsNullOrWhiteSpace(key) || host is < 1 or > 45 ||
            winner is < 1 or > 45 || host == winner || !Eligible(person) ||
            People[person].Status != 4 || People[person].Force != host ||
            !IsRuler(People[person].RulerId, host) || !IsRuler(ruler, winner) || !Seen.Add(key)) return false;
        bool Raise(int target, string reason)
        {
            if (target == person || !Eligible(target) || People[target].Force != winner ||
                People[target].Status is < 1 or > 4 || !Opponents(person, target)) return false;
            var hate = Hate(person, target);
            Touch(hate);
            int before = hate.Score;
            Grudge(hate, 20, reason);
            if (before < Settings.HateAt && hate.Score >= Settings.HateAt)
                _homecomingGrudges.Add(hate);
            return true;
        }
        _event = key;
        bool applied = Raise(ruler, "败军归途 · 灭国方君主");
        if (commander > 0 && commander != ruler) applied |= Raise(commander, "败军归途 · 攻城主将");
        _event = "名单";
        return applied;
    }

    // 攻城论功与败方记仇分开判定。即使旧主阵亡、转仕或与破城者亲爱，仍可论功。
    private bool Merit(string kind, int actor, int force, int ruler, string? scene)
    {
        if (!Settings.Cooperate || string.IsNullOrWhiteSpace(scene) || !Serves(actor, ruler, force)) return false;
        int paid = MeritAwards.GetValueOrDefault(scene);
        int amount = kind == "city" ? Settings.CityMerit : Settings.DestroyMerit;
        if (amount <= paid) return false;
        MeritAwards[scene] = amount;
        var pair = Pair(actor, ruler);
        Touch(pair);
        Bond(pair, amount - paid, kind == "city" ? "攻城论功" : "灭国论功");
        return true;
    }

    private void Extra(KarmaHate hate, int amount, string reason)
    {
        if (amount <= 0 || hate.Conflict || !Eligible(hate.A) || !Eligible(hate.B) ||
            Hatreds.GetValueOrDefault(Id(hate.B, hate.A))?.Conflict == true ||
            KnownPair(hate.A, hate.B)?.Conflict == true) return;
        Grudge(hate, amount, reason);
    }

    // 单挑、抓捕只消费可用的旧败凭据，不创建个人击破、连败或雪恨记录。
    internal bool ApplyHostility(string key, string kind, int winner, int loser, int winnerForce, int loserForce,
        int turn = 0, string? scene = null, DateTimeOffset? observedAt = null, int rulerId = 0, bool allowHatred = true, bool verifiedSiege = false)
    {
        if (string.IsNullOrWhiteSpace(key) || winner == loser || winner <= 0 || loser <= 0 ||
            !Eligible(winner) || Seen.Contains(key) || winnerForce <= 0 || loserForce <= 0 || winnerForce == loserForce ||
            kind is not ("duel" or "capture" or "city" or "destroyed" or "death" or "independence" or "emperor")) return false;

        // 被俘、死亡或势力覆灭后可能已经没有所属势力。新君主的军团字段偶尔滞后于势力表。
        if (People[winner].Force != winnerForce && !(kind == "independence" && People[winner].Force == loserForce)) return false;
        // 失城与灭国通报之间，原君主可能已经被胜方登用。只认本次会话同一城陷的原双方。
        bool surrendered = kind == "destroyed" && verifiedSiege && !string.IsNullOrWhiteSpace(scene) &&
            People.GetValueOrDefault(loser) is { Status: 4 } recruit && recruit.Force == winnerForce;
        bool hostile = allowHatred && Present(loser) && (kind == "death" ? People[loser].Dead : Eligible(loser)) &&
            (surrendered || People[loser].Force == loserForce || People[loser].Force == 0 && kind is "capture" or "death" or "destroyed" or "city") &&
            Opponents(loser, winner) && (kind != "emperor" || Feud(loser, winner) || Feud(winner, loser) ||
                People[loser].Dislikes.Contains(winner) || People[winner].Dislikes.Contains(loser));
        _event = key;
        bool merit = kind is "city" or "destroyed" && Merit(kind, winner, winnerForce, rulerId, scene);
        if (!hostile)
        {
            if (merit) { Seen.Add(key); Reconcile(); }
            _event = "名单";
            return merit;
        }
        Seen.Add(key);
        if (kind is "duel" or "capture")
        {
            bool duel = kind == "duel";
            Avenge(winner, loser, turn, duel ? Settings.DuelAvenge : Settings.CaptureAvenge,
                duel ? "单挑代友" : "抓捕代友", id => People[id].Force, observedAt: observedAt);
            var hate = Hate(loser, winner);
            int count = duel ? ++hate.DuelLosses : ++hate.Captures;
            Touch(hate);
            Extra(hate, duel ? Settings.DuelLoss : Settings.Captured, duel ? "单挑落败" : "被俘");
            if (count > 1) Extra(hate, duel ? Settings.DuelRepeat : Settings.CaptureRepeat, duel ? "再输单挑" : "再遭抓捕");
        }
        if (kind is "duel" or "capture" or "death")
        {
            if (Settings.Friends) RelatedLoss(kind, winner, loser, loserForce);
        }
        else
        {
            var (amount, reason) = kind switch
            {
                "city" => (Settings.CityLost, "失城"),
                "destroyed" => (Settings.Destroyed, "灭国"),
                "independence" => (Settings.Independence, "部下自立"),
                _ => (Settings.Emperor, "自立为帝")
            };
            if (kind is "city" or "destroyed" && scene != null)
            {
                int paid = SiegeAwards.GetValueOrDefault(scene);
                SiegeAwards[scene] = Math.Max(paid, amount);
                amount -= paid;
            }
            if (amount > 0)
            {
                var hate = Hate(loser, winner);
                Touch(hate);
                Extra(hate, amount, reason);
            }
        }
        Reconcile();
        _event = "名单";
        return true;
    }

    private void RelatedLoss(string kind, int winner, int victim, int force)
    {
        // 亲友和战友各取一人。同一人只取较高值，不把单挑或抓捕当作配合记录。
        var allies = People.Values.Where(p => p.Id != victim && p.Id != winner && p.Force == force && Eligible(p.Id) &&
                CanResent(p.Id, winner) && Allies(p.Id, victim))
            .Select(p => (p.Id, Pair: KnownPair(p.Id, victim)))
            .OrderByDescending(x => x.Pair?.Bond ?? 0).ThenBy(x => x.Id);
        int friend = allies.FirstOrDefault(x => Friends(x.Id, victim) || kind == "death" && x.Pair?.ReleasedOnDeath == true).Id;
        int partner = kind == "death" ? allies.FirstOrDefault(x => x.Pair is { Bond: > 0 } p &&
            (p.Direct > 0 || p.Reverse > 0 || p.Shared > 0)).Id : 0;
        var (amount, reason) = kind switch
        {
            "duel" => (Settings.FriendDuel, "亲友单挑落败"),
            "capture" => (Settings.FriendCapture, "亲友被俘"),
            _ => (Settings.FriendKilled, "亲友被杀")
        };
        if (friend != 0 && amount > 0 && (friend != partner || amount >= Settings.PartnerKilled))
            Extra(Hate(friend, winner), amount, reason);
        if (partner != 0 && Settings.PartnerKilled > 0 && (friend != partner || amount < Settings.PartnerKilled))
            Extra(Hate(partner, winner), Settings.PartnerKilled, "战友被杀");
    }
}
