namespace LiKanhaiTools;

internal sealed partial class KarmaEngine
{
    public Dictionary<int, int> LikeRotation { get; set; } = [];
    public Dictionary<int, int> HateRotation { get; set; } = [];
    public bool Restored { get; set; }

    private IEnumerable<KarmaLink> Links => Pairs.Values.Cast<KarmaLink>().Concat(LegionFollows.Values).Concat(Hatreds.Values);

    private static bool IsLike(KarmaLink link) => link is KarmaPair or KarmaFollow;

    internal bool Temporary(int id) => People.GetValueOrDefault(id)?.Temporary == true;

    internal bool Present(int id) => People.TryGetValue(id, out var person) && !person.Missing && !person.Temporary;

    internal bool Present(KarmaLink link) => Present(link.A) && Present(link.B);

    // 缺员保留上次核实的身份与槽位，仅用于回来时核对，不能作为当前参与者。
    internal string RosterIssue(Dictionary<int, KarmaOfficer> current, bool reconnect)
    {
        int known = People.Values.Count(p => !p.Missing && !KarmaOfficer.Reusable(p.Id));
        int regular = 0, common = 0;
        foreach (var (id, person) in current)
        {
            if (id <= 0 || person.Id != id || person.Missing) return "名册数据异常";
            if (KarmaOfficer.Reusable(id)) continue;
            regular++;
            if (!People.TryGetValue(id, out var prior)) continue;
            if (prior.Name != person.Name)
                return $"武将 {id} 身份变化";
            if (!prior.Missing) common++;
            if (reconnect && (prior.Force != person.Force || prior.Dead != person.Dead ||
                !prior.Likes.SequenceEqual(person.Likes) || !prior.Dislikes.SequenceEqual(person.Dislikes)))
                return $"重连时武将 {id} 状态或名单变化";
        }
        int changes = known - common + regular - common;
        return common > 0 && changes <= Math.Clamp(known / 20, 2, 16) ? "" : "名册变化过大";
    }

    // 仅供旧版本因复用槽中断后，玩家在相同进程、相同档案手动确认启用时核对。
    internal bool CanCarryRoster(Dictionary<int, KarmaOfficer> current)
    {
        if (RangeAware || Restored || Links.Any(x => x.Active) || RosterIssue(current, false).Length > 0)
            return false;
        bool reused = false;
        var transferred = new HashSet<int>();
        foreach (var id in People.Keys.Union(current.Keys))
        {
            var old = People.GetValueOrDefault(id);
            var now = current.GetValueOrDefault(id);
            if (KarmaOfficer.Reusable(id))
            {
                if (now == null ? old?.Missing == false :
                    old == null || old.Missing || old.Name != now.Name || old.Force != now.Force)
                    reused = true;
                continue;
            }
            if (now == null && old?.Missing == true) continue;
            if (now == null || old == null || old.Missing || old.Name != now.Name || old.Dead != now.Dead ||
                !old.Likes.SequenceEqual(now.Likes) || !old.Dislikes.SequenceEqual(now.Dislikes)) return false;
            if (old.Force != now.Force) transferred.Add(id);
        }
        if (!reused || transferred.Count > 16) return false;
        bool Changed(int a, int b) => transferred.Contains(a) || transferred.Contains(b);
        return !Links.Any(l => Changed(l.A, l.B)) && !History.Any(e => Changed(e.A, e.B)) &&
            !Rewards.Any(key => Changed((int)(key >> 32), (int)key)) &&
            !transferred.Any(id => LikeRotation.ContainsKey(id) || HateRotation.ContainsKey(id) || SharedTurns.ContainsKey(id));
    }

    // 只隔离变化的槽位。保留旧战绩的姓名，避免将旧记录和旧奖励归到新身份上。
    internal void CheckReusedSlots(Dictionary<int, KarmaOfficer> current)
    {
        var retired = new HashSet<int>();
        foreach (var person in People.Values)
        {
            if (!KarmaOfficer.Reusable(person.Id) || person.Quarantined) continue;
            if (current.TryGetValue(person.Id, out var now) && !person.Missing &&
                !person.Temporary && person.Name == now.Name) continue;
            person.Quarantined = true;
            retired.Add(person.Id);
        }
        if (retired.Count == 0) return;
        for (int i = 0; i < History.Count; ++i)
        {
            var e = History[i];
            if (retired.Contains(e.A) && e.PreviousA == null) e = e with { PreviousA = People[e.A].Name };
            if (retired.Contains(e.B) && e.PreviousB == null) e = e with { PreviousB = People[e.B].Name };
            History[i] = e;
        }
        RetireTemporaryLinks();
    }

    // 只放弃对这些槽位的管理，原生名单与历史均保留。
    internal void RetireTemporaryLinks()
    {
        bool IncludesTemporary(long key) => Temporary((int)(key >> 32)) || Temporary((int)key);
        foreach (long key in Pairs.Keys.Where(IncludesTemporary).ToArray()) Pairs.Remove(key);
        foreach (long key in LegionFollows.Keys.Where(IncludesTemporary).ToArray()) LegionFollows.Remove(key);
        foreach (long key in Hatreds.Keys.Where(IncludesTemporary).ToArray()) Hatreds.Remove(key);
        Rewards.RemoveWhere(IncludesTemporary);
        foreach (int id in LikeRotation.Keys.Where(Temporary).ToArray()) LikeRotation.Remove(id);
        foreach (int id in HateRotation.Keys.Where(Temporary).ToArray()) HateRotation.Remove(id);
        foreach (int id in SharedTurns.Keys.Where(Temporary).ToArray()) SharedTurns.Remove(id);
    }

    public void Advance(int month, bool covered = true)
    {
        if (month < Month) throw new InvalidOperationException("战局进度待确认");
        if (!covered) { Month = month; return; }
        while (Month < month)
        {
            ++Month;
            ++Clock;
            _event = "月结";
            if (Settings.Decay)
            {
                foreach (var link in Links.Where(l => l.Value > 0 && Present(l)))
                {
                    int drop = ++link.Idle switch
                    {
                        <= 6 => 0, <= 12 => Settings.Early, <= 24 => Settings.Middle, _ => Settings.Late
                    };
                    if (drop == 0) continue;
                    int before = link.Value;
                    if (link is KarmaPair p) p.Bond = Math.Max(0, before - drop);
                    else if (link is KarmaFollow f) f.Bond = Math.Max(0, before - drop);
                    else if (link is KarmaHate h)
                    {
                        h.Score = Math.Max(0, before - drop);
                        if (h.Score == 0) { h.LastLoss = -1; h.LastLossAt = null; }
                    }
                    Record(link, "自然消退", before);
                }
            }
            Reconcile(true);
            _event = "名单";
        }
    }

    private int[] Slots(KarmaLink link, int owner) =>
        IsLike(link) ? People[owner].Likes : People[owner].Dislikes;

    private static int[] Owners(KarmaLink link) => link is KarmaPair ? [link.A, link.B] : [link.A];

    internal bool Owned(KarmaLink link) =>
        People.ContainsKey(link.A) && People.ContainsKey(link.B) && link.Slot is >= 0 and < 8 &&
        Slots(link, link.A)[link.Slot] == link.B &&
        (link is not KarmaPair || link.OtherSlot is >= 0 and < 8 && Slots(link, link.B)[link.OtherSlot] == link.A);

    private void Block(KarmaLink link, string reason)
    {
        if (link.Reason != reason && reason.Length > 0) Record(link, reason, link.Value);
        link.Reason = reason;
    }

    // 与上次回读确认的名单逐项比对。手删、移位或外部占用均不得反向覆盖。
    public void Refresh(Dictionary<int, KarmaOfficer> current)
    {
        string issue = RosterIssue(current, false);
        if (issue.Length > 0) throw new InvalidOperationException($"{issue}，战局进度待确认");
        CheckReusedSlots(current);
        var merged = new Dictionary<int, KarmaOfficer>(current);
        foreach (var (id, person) in current)
        {
            if (!People.TryGetValue(id, out var prior)) continue;
            if (prior.Quarantined)
            {
                merged[id] = person with { Quarantined = true };
                continue;
            }
            if (person.Temporary) continue;
            for (int i = 0; i < 8; ++i)
            {
                int like = prior.Likes[i], hate = prior.Dislikes[i];
                if (person.Likes[i] != like && like > 0 && People.ContainsKey(like) && !Temporary(like))
                {
                    if (LegionFollows.TryGetValue(Id(id, like), out var following) && following.Slot == i)
                        Conflict(following);
                    else
                        Conflict(Pair(id, like));
                }
                if (person.Dislikes[i] != hate && hate > 0 && People.ContainsKey(hate) && !Temporary(hate))
                    Conflict(Hate(id, hate));
            }
        }
        foreach (var (id, prior) in People)
            if (!merged.ContainsKey(id)) merged.Add(id, prior with { Missing = true, Available = false });
        People = merged;
        RetireTemporaryLinks();
    }

    private void Conflict(KarmaLink link)
    {
        link.Active = false;
        link.Conflict = true;
        Block(link, "外部修改冲突，已保留现状");
    }

    private void Remove(KarmaLink link, string reason)
    {
        Slots(link, link.A)[link.Slot] = -1;
        if (link is KarmaPair pair)
        {
            Slots(link, link.B)[link.OtherSlot] = -1;
            pair.ReleasedOnDeath = reason == "死亡释放";
        }
        link.Active = false;
        link.Reason = "";
        Record(link, reason, link.Value);
    }

    public int Restore()
    {
        if (Links.Any(l => l.Active && !Present(l)))
            throw new InvalidOperationException("动态关系涉及暂缺武将，已保留名单。待武将重新出现后再还原");
        int removed = 0;
        foreach (var link in Links.Where(l => l.Active))
        {
            if (!Owned(link) || link.Conflict) { Conflict(link); continue; }
            Remove(link, IsLike(link) ? "还原亲爱" : "还原厌恶");
            ++removed;
        }
        Restored = true;
        return removed;
    }

    // 启用、应用设置和解锁只清退低分关系，不填候补、不轮换。锁定操作只检查该条。
    internal int Cleanup(bool releaseDead = false, KarmaEngine? previous = null)
    {
        if (Restored) return 0;
        int removed = 0;
        var active = Links.Where(x => x.Active && Present(x));
        if (previous != null && previous.Settings == Settings)
        {
            var toggled = active.Where(x => x.Locked != (x is KarmaPair
                ? previous.KnownPair(x.A, x.B)?.Locked
                : x is KarmaFollow ? previous.LegionFollows.GetValueOrDefault(Id(x.A, x.B))?.Locked
                : previous.Hatreds.GetValueOrDefault(Id(x.A, x.B))?.Locked)).ToArray();
            if (toggled.Length > 0) active = toggled;
        }
        foreach (var hate in Hatreds.Values.Where(Present))
        {
            if (hate.Score <= Settings.UnhateAt) hate.Feud = false;
            else if (hate.Score >= Settings.HateAt) hate.Feud = true;
        }
        foreach (var link in active)
        {
            if (link.Conflict || !Owned(link)) { Conflict(link); continue; }
            if (link.Locked) continue;
            if (releaseDead && Settings.ReleaseDead && (People[link.A].Dead || People[link.B].Dead)) Remove(link, "死亡释放");
            else if (IsLike(link) && link.Value <= Settings.UnlikeAt) Remove(link, "解除亲爱");
            else if (link is KarmaHate && link.Value <= Settings.UnhateAt) Remove(link, "解除厌恶");
            else continue;
            removed++;
        }
        return removed;
    }

    // 设置或锁定恰好是任命确认后的首次读取，只处理本次任命新达标的关系，不能顺带填补旧候补。
    internal void ReconcileAppointments(KarmaEngine before)
    {
        foreach (var pair in Pairs.Values.Where(p => !p.Active && !p.Conflict && Present(p) &&
            p.RemovedMonth != Month && p.Bond >= Math.Max(before.Settings.LikeAt, Settings.LikeAt))
            .OrderByDescending(Rank).ThenBy(p => p.A).ThenBy(p => p.B))
        {
            var old = before.KnownPair(pair.A, pair.B);
            if ((old?.Bond ?? 0) >= before.Settings.LikeAt) continue;
            if (pair.Promoted && old?.Promoted != true || pair.Recruited && old?.Recruited != true)
                TryAdd(pair, false, false);
        }
    }

    public void Reconcile(bool replace = false)
    {
        if (Restored) return;
        Cleanup(releaseDead: true);
        var candidates = Links.Where(x => x is not KarmaFollow && !x.Active && !x.Conflict && Present(x) && x.RemovedMonth != Month &&
            x.Value >= (x is KarmaPair ? Settings.LikeAt : Settings.HateAt))
            .OrderByDescending(Rank).ThenBy(x => x.A).ThenBy(x => x.B).ToArray();
        foreach (var link in candidates) TryAdd(link, false, replace && Settings.Replace);
        if (replace && Settings.Replace)
            foreach (var link in candidates.Where(x => !x.Active)) TryAdd(link, true, false);
        foreach (var link in Links.Where(x => x is not KarmaFollow && !x.Active && !x.Conflict && Present(x) && x.Reason.Length == 0 &&
            x.Value >= (x is KarmaPair ? Settings.LikeAt : Settings.HateAt)))
            Block(link, $"候补 · {People[link.A].Name}({link.A}) 名单已满");
        foreach (var link in Links.Where(x => x is not KarmaFollow && !x.Active && !x.Conflict && Present(x) &&
            x.Value < (x is KarmaPair ? Settings.LikeAt : Settings.HateAt))) link.Reason = "";
    }

    private (int Score, int Last, int Recent, int Total) Rank(KarmaLink link) =>
        (link.Value, link.Last, link.Recent.Where(x => x.Key > Clock - 12).Sum(x => x.Value), link.Total);

    private string Eligibility(KarmaLink link)
    {
        int a = link.A, b = link.B;
        if (!People.TryGetValue(a, out var left) || !People.TryGetValue(b, out var right) ||
            left.Dead || right.Dead || !left.Available || !right.Available) return "人物暂不可用";
        if (Friends(a, b)) return "原有亲爱受保护";
        if (left.Dislikes.Contains(b) || IsLike(link) && right.Dislikes.Contains(a))
            return "已有厌恶";
        if (IsLike(link))
        {
            if (Feud(a, b) || Feud(b, a)) return "仍有仇敌关系";
            if (left.Force <= 0 || left.Force != right.Force) return "暂不同势力";
        }
        return "";
    }

    private void TryAdd(KarmaLink link, bool rotate, bool defer)
    {
        string reason = Eligibility(link);
        if (reason.Length > 0) { Block(link, reason); return; }
        var outgoing = new List<KarmaLink>();
        bool like = IsLike(link);
        var used = like ? LikeRotation : HateRotation;
        foreach (int owner in Owners(link))
        {
            reason = PlanSlot(link, owner, rotate, outgoing);
            if (reason.Length == 0) continue;
            if (!defer && !(reason == "名单已满" && link.Reason.StartsWith("候补", StringComparison.Ordinal)))
                Block(link, $"候补 · {People[owner].Name}({owner}) {reason}");
            return;
        }

        if (outgoing.Count > 0)
        {
            if (Owners(link).Any(id => used.GetValueOrDefault(id, -1) == Month))
            {
                Block(link, "候补 · 本月已替换");
                return;
            }
            foreach (var old in outgoing)
            {
                foreach (int id in Owners(old)) used[id] = Month;
                old.RemovedMonth = Month;
                Remove(old, like ? "轮换移出亲爱" : "轮换移出厌恶");
            }
            foreach (int id in Owners(link)) used[id] = Month;
        }

        Install(link);
    }

    private void Install(KarmaLink link)
    {
        link.Slot = Array.IndexOf(Slots(link, link.A), -1);
        Slots(link, link.A)[link.Slot] = link.B;
        if (link is KarmaPair)
        {
            link.OtherSlot = Array.IndexOf(Slots(link, link.B), -1);
            Slots(link, link.B)[link.OtherSlot] = link.A;
        }
        if (link is KarmaPair pair) pair.ReleasedOnDeath = false;
        link.Active = true;
        link.Created = Clock;
        link.Reason = "";
        Record(link, link is KarmaFollow ? "军团分家 · 单向亲爱" : IsLike(link) ? "结为亲爱" : "产生厌恶", link.Value);
    }

    private KarmaLink? OwnedLike(int owner, int target) =>
        LegionFollows.GetValueOrDefault(Id(owner, target)) is { Active: true } following
            ? following : KnownPair(owner, target);

    private string PlanSlot(KarmaLink candidate, int owner, bool rotate, List<KarmaLink> outgoing)
    {
        bool like = IsLike(candidate);
        int limit = like ? Settings.LikeLimit : Settings.HateLimit;
        var slots = Slots(candidate, owner);
        var managed = slots.Where(id => id > 0).Select(id => like
            ? OwnedLike(owner, id)
            : Hatreds.GetValueOrDefault(Id(owner, id)))
            .OfType<KarmaLink>().Where(x => x.Active && !x.Conflict && !x.Locked && Owned(x)).ToArray();
        if (managed.Length < limit && slots.Contains(-1)) return "";
        if (managed.Length == 0) return slots.Contains(-1) ? "动态名额为零" : "原有关系已满，仅记录";
        if (managed.Length > limit || limit == 0) return "超过动态名额";
        if (!rotate) return "名单已满";
        var used = like ? LikeRotation : HateRotation;
        var weakest = managed.Where(x => Present(x) && Clock - x.Created >= (like ? Settings.LikeGuard : Settings.HateGuard) &&
                Clock - x.Last >= (like ? Settings.LikeRecent : Settings.HateRecent) &&
                Owners(x).All(id => used.GetValueOrDefault(id, -1) != Month))
            .OrderBy(Rank).ThenByDescending(x => x.A).ThenByDescending(x => x.B).FirstOrDefault();
        if (weakest == null) return "保护中或本月已替换";
        if (candidate.Value - weakest.Value < (like ? Settings.LikeLead : Settings.HateLead) &&
            !(Settings.Full && candidate.Value == 100 && weakest.Value == 100 && Rank(candidate).CompareTo(Rank(weakest)) > 0))
            return "分差不足";
        outgoing.Add(weakest);
        return "";
    }
}
