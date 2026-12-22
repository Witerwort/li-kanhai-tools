using System.Collections.Immutable;

namespace LiKanhaiTools;

// 人物和势力均按局内代际辨别。编号相同不代表同一个对象。
internal readonly record struct AllianceKey(int Id, int Generation)
{
    internal bool Valid => Id > 0 && Generation > 0;
}

// 上游结算已筛出本次直接转为在野的合法人物及其合格去处。分数单位为百分之一分。
internal sealed record AllianceDeparture(AllianceKey Person, AllianceKey Target, int City, int Distance,
    int Troops, int Score100)
{
    public int Leadership { get; init; }
}

internal sealed record AllianceTrip(Guid Event, AllianceKey Target, int City, int Start, int Due,
    int Troops, bool Rerouted);

internal enum AllianceFinish { Arrived, Unconfirmed, JoinFailed, Scattered, Reassigned, Ended, Disabled }

internal sealed record AllianceReceipt(AllianceTrip Trip, int Turn, AllianceFinish Result, int? Accepted)
{
    public int? Disbanded => Trip.Troops - Accepted;
}

// 由结算边界提供同一原生快照中的事实。仅结算结果，不会向游戏发出入仕或增兵指令。
internal sealed record AllianceObservation(AllianceKey Target)
{
    public int City { get; init; }
    public bool Ended { get; init; }
    public bool Missing { get; init; }
    public bool DeadOrReassigned { get; init; }
    public bool TargetGone { get; init; }
    public bool CityLost { get; init; }
    public int AlternateCity { get; init; }
    public bool Joined { get; init; }
    public int FreeSpace { get; init; }
    public bool TroopsConfirmed { get; init; }
}

internal sealed record AllianceStep(int Turn, Guid Event, ImmutableArray<AllianceDeparture> Batch,
    AllianceKey Person, AllianceObservation? Observation);

internal sealed record AllianceGame
{
    private AllianceGame(Guid campaign, int turn)
    {
        Campaign = campaign;
        StartTurn = Turn = turn;
    }

    public Guid Campaign { get; }
    public int StartTurn { get; }
    public int Turn { get; private init; }
    public bool Stopped { get; private init; }
    public bool CanDispatch => Campaign != Guid.Empty && !Stopped && Turn < 720;
    public ImmutableDictionary<AllianceKey, AllianceTrip> Active { get; private init; } =
        ImmutableDictionary<AllianceKey, AllianceTrip>.Empty;
    public ImmutableDictionary<AllianceKey, AllianceReceipt> Receipts { get; private init; } =
        ImmutableDictionary<AllianceKey, AllianceReceipt>.Empty;
    public ImmutableList<AllianceStep> History { get; private init; } = ImmutableList<AllianceStep>.Empty;
    private ImmutableHashSet<Guid> Events { get; init; } = ImmutableHashSet<Guid>.Empty;
    private ImmutableDictionary<AllianceKey, ImmutableList<(int Turn, int Score)>> Hosts { get; init; } =
        ImmutableDictionary<AllianceKey, ImmutableList<(int Turn, int Score)>>.Empty;

    public static AllianceGame Unknown { get; } = new(Guid.Empty, 0) { Stopped = true };

    // 仅限已证明的新局或可证明首次启用的旧局。无扩展的存档不构成证明。
    public static AllianceGame Start(Guid campaign, int turn = 0) =>
        campaign != Guid.Empty && turn is >= 0 and <= 100_000 ? new(campaign, turn) : Unknown;

    public bool HasDeparted(AllianceKey person) => IsExiled(person) || Receipts.ContainsKey(person);
    public bool IsExiled(AllianceKey person) => Active.ContainsKey(person);
    public int Received(AllianceKey target) => Hosts.GetValueOrDefault(target)?.Count ?? 0;

    internal bool Processed(Guid eventId) => Events.Contains(eventId);

    internal bool CanHost(AllianceDeparture candidate)
    {
        if (Active.Values.Any(trip => trip.Target == candidate.Target)) return false;
        if (!Hosts.TryGetValue(candidate.Target, out var history)) return true;
        return history.Count < 5 && Turn - history[^1].Turn >= 18 &&
            history.Count(entry => Turn - entry.Turn < 36) < 2 &&
            (candidate.Score100 < 9500 || history.Count(entry => entry.Score >= 9500) < 2) &&
            (candidate.Score100 < 10500 || history.All(entry => entry.Score < 10500));
    }

    public AllianceGame Depart(Guid eventId, params AllianceDeparture[] batch)
    {
        if (!CanDispatch || eventId == Guid.Empty || Events.Contains(eventId) || batch.Length > 5)
            return this;

        var selected = new List<AllianceDeparture>(5);
        foreach (var candidate in batch)
        {
            if (candidate is null || !candidate.Person.Valid || !candidate.Target.Valid ||
                candidate.City <= 0 || candidate.Score100 < 8500 || candidate.Distance < -1 ||
                candidate.Leadership is < 0 or > 255 || candidate.Troops != StandardTroops(candidate.Leadership) ||
                HasDeparted(candidate.Person) ||
                !CanHost(candidate) || selected.Any(other => other.Person == candidate.Person ||
                    other.Target == candidate.Target || other.Score100 >= 9500 && candidate.Score100 >= 9500))
                continue;

            selected.Add(candidate);
        }

        var troops = Allocate(selected);
        var active = Active;
        var hosts = Hosts;
        for (int i = 0; i < selected.Count; i++)
        {
            var entry = selected[i];
            int distance = Math.Min(entry.Distance, 13);
            int travel = distance == -1 ? 5 : 2 + (distance + 1) / 2;
            active = active.Add(entry.Person, new(eventId, entry.Target, entry.City, Turn, Turn + travel,
                troops[i], false));
            var history = hosts.GetValueOrDefault(entry.Target) ?? ImmutableList<(int, int)>.Empty;
            hosts = hosts.SetItem(entry.Target, history.Add((Turn, entry.Score100)));
        }

        // 无人启程的事件也已结算。重读不能等到接收方冷却期结束再发。
        return this with
        {
            Active = active, Hosts = hosts, Events = Events.Add(eventId),
            History = History.Add(new(Turn, eventId, [.. selected], default, null))
        };
    }

    internal static int StandardTroops(int leadership) => leadership switch
    {
        < 80 => 500,
        < 90 => 700,
        _ => 900
    };

    private static int[] Allocate(List<AllianceDeparture> selected)
    {
        var result = selected.Select(item => item.Troops).ToArray();
        if (result.Sum() <= 3000) return result;
        Array.Fill(result, 500);
        int budget = 3000 - result.Length * 500;
        var order = Enumerable.Range(0, result.Length).OrderByDescending(i => selected[i].Leadership).ToArray();
        while (budget > 0)
        {
            foreach (int i in order)
            {
                if (budget == 0) break;
                if (result[i] >= selected[i].Troops) continue;
                result[i] += 100;
                budget -= 100;
            }
        }
        return result;
    }

    // 绝对旬只可前进。死亡和势力消失独立于城市，失守及抵达则必须指明当前目标城。
    public AllianceGame Advance(int turn, AllianceKey person, AllianceObservation observation)
    {
        if (Stopped || turn < Turn || turn > 100_000) return this;
        var next = this with { Turn = turn };
        if (observation.Ended)
            next = next.Close(AllianceFinish.Ended);
        else if (!observation.Missing && Active.TryGetValue(person, out var trip))
        {
            if (observation.DeadOrReassigned)
                next = next.Finish(person, trip, AllianceFinish.Reassigned);
            else if (observation.Target.Valid && observation.Target.Id == trip.Target.Id &&
                (observation.TargetGone || observation.Target != trip.Target))
                next = next.Finish(person, trip, AllianceFinish.Scattered);
            else if (observation.Target == trip.Target && observation.City == trip.City)
                next = next.ResolveCity(person, trip, observation);
            else
                // 仅保留时间推进。旧版无城市的入账记录回放时无法通过历史一致性核对。
                observation = new(trip.Target) { Missing = true };
        }

        if (next.Turn == Turn && next.Active == Active && next.Stopped == Stopped) return this;
        return next with { History = History.Add(new(turn, Guid.Empty, [], person, observation)) };
    }

    private AllianceGame ResolveCity(AllianceKey person, AllianceTrip trip, AllianceObservation observation)
    {
        if (observation.CityLost)
        {
            if (trip.Rerouted || observation.AlternateCity <= 0 || observation.AlternateCity == trip.City ||
                Turn >= trip.Due + 2)
                return Finish(person, trip, AllianceFinish.Scattered);

            var rerouted = trip with { City = observation.AlternateCity, Due = trip.Due + 2, Rerouted = true };
            return this with { Active = Active.SetItem(person, rerouted) };
        }
        if (Turn < trip.Due) return this;
        if (!observation.Joined) return Finish(person, trip, AllianceFinish.JoinFailed);
        if (!observation.TroopsConfirmed)
            return Finish(person, trip, AllianceFinish.Unconfirmed, null);
        return Finish(person, trip, AllianceFinish.Arrived, Math.Clamp(observation.FreeSpace, 0, trip.Troops));
    }

    private AllianceGame Finish(AllianceKey person, AllianceTrip trip, AllianceFinish result, int? accepted = 0) =>
        this with
        {
            Active = Active.Remove(person),
            Receipts = Receipts.Add(person, new(trip, Turn, result, accepted))
        };

    internal AllianceGame Close(AllianceFinish reason)
    {
        var next = this with { Stopped = true };
        foreach (var (person, trip) in Active)
            next = next.Finish(person, trip, reason);
        return next;
    }
}
