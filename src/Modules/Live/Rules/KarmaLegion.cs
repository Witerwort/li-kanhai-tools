namespace LiKanhaiTools;

internal sealed record KarmaLegionFollower(int Id, int Draw);
internal sealed record KarmaLegionEvent(uint Sequence, int Turn, int OldRuler, int NewRuler,
    int OldForce, int NewForce, bool Enabled, uint EventId, uint OldName, uint NewName, KarmaLegionFollower[] Followers);

internal sealed partial class KarmaEngine
{
    internal void ApplyLegion(string key, KarmaLegionEvent split)
    {
        if (!split.Enabled || !Seen.Add(key)) return;
        _event = key;
        try
        {
            ApplyLegionHatred(split.OldRuler, split.NewRuler);
            foreach (var follower in split.Followers.Where(x => x.Draw < 30))
            {
                int id = follower.Id;
                int ruler = split.NewRuler;
                if (!Present(id) || !Present(ruler) || People[id].Force != split.NewForce)
                {
                    History.Add(new(Month, key, id, ruler, "军团分家 · 追随身份无法核实", 0, 0, true));
                    continue;
                }

                var follow = new KarmaFollow { A = id, B = ruler, Bond = 100, Last = Clock };
                if (LegionFollows.ContainsKey(Id(id, ruler)) || KnownPair(id, ruler)?.Conflict == true ||
                    Hatreds.GetValueOrDefault(Id(id, ruler))?.Conflict == true ||
                    Hatreds.GetValueOrDefault(Id(ruler, id))?.Conflict == true)
                {
                    Block(follow, "军团分家 · 已有记录或外部修改冲突");
                    continue;
                }

                TryAdd(follow, Settings.Replace, false);
                if (follow.Active) LegionFollows.Add(Id(id, ruler), follow);
            }
        }
        finally { _event = "名单"; }
    }

    private void ApplyLegionHatred(int a, int b)
    {
        var plans = new List<(int Owner, int Target)>();
        var outgoing = new List<KarmaLink>();
        string Plan(int owner, int target)
        {
            if (!Present(owner) || !Present(target) || !CanResent(owner, target))
                return "原有亲爱或冲突受保护";
            if (People[owner].Dislikes.Contains(target)) return "";
            var candidate = new KarmaHate { A = owner, B = target, Score = 100, Last = Clock };
            string reason = Eligibility(candidate);
            if (reason.Length == 0) reason = PlanSlot(candidate, owner, Settings.Replace, outgoing);
            if (reason.Length == 0) plans.Add((owner, target));
            return reason;
        }

        string reason = Plan(a, b);
        if (reason.Length == 0) reason = Plan(b, a);
        if (reason.Length > 0)
        {
            History.Add(new(Month, _event, a, b, "军团分家 · 双向厌恶未落位 · " + reason, 0, 0, false));
            return;
        }

        foreach (var old in outgoing)
        {
            HateRotation[old.A] = Month;
            old.RemovedMonth = Month;
            Remove(old, "轮换移出厌恶");
        }
        foreach (var (owner, target) in plans)
        {
            var hate = Hate(owner, target);
            hate.Score = 100;
            hate.Feud = true;
            hate.Last = Clock;
            hate.LastMonth = Month;
            hate.Idle = 0;
            Install(hate);
            Record(hate, "军团分家 · 双向厌恶", hate.Score);
        }
    }
}
