using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LiKanhaiTools.Native.Game;
using LiKanhaiTools.Native.Records.Capture;
using LiKanhaiTools.Native.Records.Engine;
using LiveFeed = LiKanhaiTools.Native.Records.Capture.RecordCaptureHost.LiveFeed;
using Frame = LiKanhaiTools.Native.Game.NativeGameReader.KarmaFrame;

namespace LiKanhaiTools;

internal sealed record KarmaState(string Status, KarmaEngine? View = null, bool Running = false);
internal sealed record KarmaSave(int Version, string Scope, Guid Epoch, long ProcessStart, long Calendar,
    int Turn, string Anchor, int LogCount, KarmaEngine Game, ulong[]? LogTrail = null, KarmaLegionMark? Legion = null);

internal sealed record KarmaLegionMark(ulong Campaign, ulong Branch, uint Epoch)
{
    internal static KarmaLegionMark? Of(KarmaLegionFeed? feed) => feed is { Unbound: false }
        ? new(feed.Campaign, feed.Branch, feed.Epoch) : null;
}

internal sealed class KarmaSession
{
    private readonly string _dataRoot;
    private readonly Action<LiveFeed> _check;
    private readonly Func<LiveFeed, Frame> _read;
    private readonly Action<LiveFeed, Frame, KarmaEngine, Action> _commit;

    private readonly Func<LiveFeed, Frame, IReadOnlyList<KarmaNews>, int>? _publish;
    private readonly Queue<KarmaNews> _pendingNews = new();
    private uint _newsEpoch;
    private bool _confirmNews;
    private (string Anchor, ulong[]? Trail) _storedProgress;

    internal KarmaSession() : this(Path.Combine(AppContext.BaseDirectory, "data", "karma"), Check, feed =>
    {
        using var reader = new NativeGameReader(feed.Pid);
        return reader.ReadKarma(feed);
    }, (feed, frame, engine, persist) =>
    {
        using var reader = new NativeGameReader(feed.Pid, writable: true);
        if (!StringComparer.OrdinalIgnoreCase.Equals(reader.ExecutablePath, feed.Exe))
            throw new IOException("目标进程已变化");
        reader.CommitKarma(frame, engine, () => Check(feed), persist);
    }, (feed, frame, news) =>
    {
        Check(feed);
        using var reader = new NativeGameReader(feed.Pid, writable: true);
        return reader.SendAwards(feed, frame, news, () => Check(feed));
    }) { }

    internal KarmaSession(string dataRoot, Action<LiveFeed> check, Func<LiveFeed, Frame> read,
        Action<LiveFeed, Frame, KarmaEngine, Action> commit,
        Func<LiveFeed, Frame, IReadOnlyList<KarmaNews>, int>? publish = null)
    {
        _publish = publish;
        _dataRoot = dataRoot;
        _check = check;
        _read = read;
        _commit = commit;
    }

    private readonly object _gate = new();
    private LiveFeed? _source;
    private KarmaSave? _save;
    private Dictionary<int, KarmaOfficer>? _lastRanks;
    private HashSet<int> _pendingRanks = [];
    private (uint Epoch, uint Last)? _returns;
    private KarmaLegionFeed? _legion;
    private bool _awaitingReturns;
    private DateTimeOffset _start, _awardsSince;
    private string _path = "";
    private string? _hash;
    private volatile KarmaState _state = new("未启用 · 需在战绩监控开启抓捕探针并开始记录");
    private volatile string _newsWarning = "";
    internal KarmaState State
    {
        get
        {
            var state = _state;
            string warning = _newsWarning;
            return warning.Length == 0 ? state : state with { Status = state.Status + warning };
        }
    }
    private static readonly JsonSerializerOptions Format = new()
    {
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
        IgnoreReadOnlyProperties = true
    };

    internal static string Scope(LiveFeed feed) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"{feed.Exe.ToUpperInvariant()}\n{feed.Database.ToUpperInvariant()}\n{feed.Campaign}\n{feed.Name}")));

    private static void Check(LiveFeed feed)
    {
        if (!ReferenceEquals(feed, RecordCaptureHost.CurrentFeed) || feed.Stop.IsCancellationRequested ||
            Environment.TickCount64 - Volatile.Read(ref feed.LastTick) > 5000)
            throw new InvalidOperationException("战绩监控中断或切换，战局进度待确认");
    }

    private void Detach(string reason)
    {
        if (_source != null) Volatile.Write(ref _source.Subscriber, null);
        _lastRanks = null;
        _pendingRanks.Clear();
        _pendingNews.Clear();
        _newsWarning = "";
        _confirmNews = false;
        _returns = null;
        _legion = null;
        _awaitingReturns = false;
        _state = new(reason, _state.View);
    }

    internal Task PauseAsync() => Task.Run(() =>
    {
        lock (_gate) Detach("已暂停 · 已有关系保留");
    });

    internal Task ObserveAsync(string exe) => Task.Run(() =>
    {
        lock (_gate)
        {
            if (!_state.Running || _source == null) return;
            try
            {
                _check(_source);
                if (!StringComparer.OrdinalIgnoreCase.Equals(exe, _source.Exe)) Detach("主程序已切换，战局进度待确认");
            }
            catch (InvalidOperationException e) { Detach(e.Message); }
        }
    });

    internal static LiveFeed Target(string exe)
    {
        var feed = RecordCaptureHost.CurrentFeed ?? throw new InvalidOperationException(
            "请在战绩监控开启抓捕探针并开始记录，确认击破探针运行中。");
        Check(feed);
        if (!StringComparer.OrdinalIgnoreCase.Equals(exe, feed.Exe))
            throw new InvalidOperationException("游戏主程序与战绩监控选择的进程不符");
        return feed;
    }

    internal static bool CanResume(KarmaSave save, Guid epoch, Frame frame) =>
        ResumeIssue(save, epoch, frame).Length == 0;

    internal static string ResumeIssue(KarmaSave save, Guid epoch, Frame frame)
    {
        if (save.Legion != null && save.Legion != KarmaLegionMark.Of(frame.Legion)) return "军团分家战局载入代次或分支已变化";
        if (save.ProcessStart != frame.Battle.ProcessStarted) return "游戏进程已变化";
        if (save.Calendar != frame.Battle.Calendar) return "战局日期来源已变化";
        if (frame.Turn < save.Turn) return "战局日期倒退";
        if (frame.LogCount < save.LogCount) return "战局日志数量回退";
        bool reconnect = save.Epoch != epoch;
        string roster = save.Game.RosterIssue(frame.People, reconnect);
        if (roster.Length > 0) return roster;
        if (reconnect && save.Turn != frame.Turn) return "重连时战局日期已变化";
        if (reconnect && frame.LogCount == 0) return "重连时缺少战局日志";
        if (frame.LogAnchor == save.Anchor || !reconnect && Continuous(save.LogTrail, frame.LogTrail)) return "";
        return reconnect ? "重连时战局日志不一致" : "战局日志不连续";
    }

    internal static bool Continuous(ulong[]? before, ulong[]? after)
    {
        if (before == null || after == null || after.Length < before.Length) return false;
        if (after.Length > before.Length)
        {
            // 已确认的旧日志必须完整保留，数量增加本身不能证明同局。
            return after.AsSpan().StartsWith(before) || after.AsSpan().EndsWith(before);
        }
        if (before.Length < 2000) return false;
        // 满环后允许短距离滚动或一次连续槽段的覆盖。其他跳变交由玩家确认。
        for (int n = 1; n <= 16; n++)
            if (before.AsSpan(n).SequenceEqual(after.AsSpan(0, after.Length - n)) ||
                after.AsSpan(n).SequenceEqual(before.AsSpan(0, before.Length - n))) return true;
        int changes = 0, starts = 0;
        for (int i = 0; i < before.Length; i++)
        {
            if (before[i] == after[i]) continue;
            ++changes;
            int previous = (i + before.Length - 1) % before.Length;
            if (before[previous] == after[previous]) ++starts;
        }
        return changes is > 0 and <= 16 && starts == 1;
    }

    // 停用期间没有逐帧证据，不能按满环短滚动推断进度。
    private static string StoppedIssue(KarmaSave save, Guid epoch, Frame frame)
    {
        string issue = ResumeIssue(save, epoch, frame);
        if (issue.Length > 0 || save.Anchor == frame.LogAnchor || frame.LogCount > save.LogCount) return issue;
        return "停用期间战局日志已轮换";
    }

    private static void CheckProgress(KarmaSave save, Guid epoch, Frame frame, bool running)
    {
        string issue = running ? ResumeIssue(save, epoch, frame) : StoppedIssue(save, epoch, frame);
        if (issue.Length > 0) throw new IOException($"战局进度待确认 · {issue}");
    }

    private sealed record Envelope(string Checksum, byte[] Payload);

    private sealed record StoredOptions(StoredGame Game);
    private sealed record StoredGame(JsonElement Settings);

    private KarmaSave? Load(LiveFeed feed, out bool upgrade)
    {
        upgrade = false;
        string scope = Scope(feed);
        string dir = _dataRoot;
        Directory.CreateDirectory(dir);
        _path = Path.Combine(dir, scope + ".json");
        _hash = null;
        if (!File.Exists(_path)) return null;
        byte[] raw = File.ReadAllBytes(_path);
        _hash = Convert.ToHexString(SHA256.HashData(raw));
        var envelope = JsonSerializer.Deserialize<Envelope>(raw, Format);
        if (envelope?.Payload == null || envelope.Checksum != Convert.ToHexString(SHA256.HashData(envelope.Payload)))
            throw new InvalidDataException("因果记录校验失败，原件已保留");
        var prior = JsonSerializer.Deserialize<KarmaSave>(envelope.Payload, Format);
        if (prior?.Version != 1 || prior.Scope != scope || prior.Game?.People == null || prior.Game.Settings == null ||
            prior.Game.People.Any(p => p.Key != p.Value.Id || p.Value.Likes.Length != 8 || p.Value.Dislikes.Length != 8))
            throw new InvalidDataException("因果记录损坏或版本不符，原件已保留");
        if (prior.Game.Pairs.Any(p => p.Value.A >= p.Value.B || !ValidLink(p.Key, p.Value)) ||
            prior.Game.Hatreds.Any(p => !ValidLink(p.Key, p.Value)) ||
            prior.Game.LegionFollows.Any(p => !ValidLink(p.Key, p.Value) || p.Value.OtherSlot != -1))
            throw new InvalidDataException("因果记录中人物关系不一致，已拒绝加载");
        bool ValidLink(long key, KarmaLink link) => link.A > 0 && link.B > 0 && link.A != link.B &&
            key == (((long)link.A << 32) | (uint)link.B) && link.Value is >= 0 and <= 100 &&
            prior.Game.People.ContainsKey(link.A) && prior.Game.People.ContainsKey(link.B) &&
            (!link.Active || !link.Conflict && prior.Game.Owned(link));
        prior.Game.Settings.Validate();
        if (!prior.Game.MilderDefaults)
        {
            var stored = JsonSerializer.Deserialize<StoredOptions>(envelope.Payload)!.Game.Settings;
            upgrade = prior.Game.Settings.WasRecommended(prior.Game.FallDefaults, prior.Game.HostilityDefaults,
                stored.EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.Ordinal));
        }
        return prior;
    }

    // 严格续接失败时，只有手动启动能走这条旧版兼容路径。按顺序逐条验证旧日志，禁止猜测滚动环。
    private static bool CanCarry(KarmaSave save, LiveFeed feed, Frame frame)
    {
        if (save.Legion != KarmaLegionMark.Of(frame.Legion) || save.Epoch == feed.Epoch || save.ProcessStart != frame.Battle.ProcessStarted ||
            save.Calendar != frame.Battle.Calendar || frame.Battle.ProcessId != feed.Pid ||
            (ulong)frame.Battle.Root != feed.Root || frame.Turn - save.Turn is < 0 or > 1 ||
            save.LogCount <= 0 || frame.LogCount >= 2000 || frame.LogCount - save.LogCount is < 1 or > 16 ||
            save.LogTrail == null || frame.LogTrail == null || save.LogTrail.Length != save.LogCount ||
            frame.LogTrail.Length != frame.LogCount || !frame.LogTrail.AsSpan().StartsWith(save.LogTrail))
            return false;
        return save.Game.CanCarryRoster(frame.People);
    }

    private Frame ConfirmCarry(KarmaSave save, LiveFeed feed, Frame first)
    {
        _check(feed);
        var check = _read(feed);
        if (first.Battle != check.Battle || check.Turn != first.Turn || check.LogAnchor != first.LogAnchor ||
            !CanCarry(save, feed, check) || !first.LogTrail!.AsSpan().SequenceEqual(check.LogTrail!) ||
            first.People.Any(p => !KarmaOfficer.Reusable(p.Key) &&
                (!check.People.TryGetValue(p.Key, out var now) || p.Value.Force != now.Force)))
            throw new InvalidOperationException("接续核对期间战局已变化，原进度已保留");
        return check with { ReadOnlyResume = true };
    }

    internal Task StartAsync(LiveFeed feed, KarmaSettings? options, bool fresh,
        IReadOnlySet<string>? edited = null) => Task.Run(() =>
    {
        lock (_gate)
        {
            if (_state.Running) throw new InvalidOperationException("请先暂停再更改起点");
            _source = null;
            _save = null;
            _check(feed);
            var frame = _read(feed);
            var prior = Load(feed, out bool upgrade);
            string issue = prior == null ? "" : StoppedIssue(prior, feed.Epoch, frame);
            bool carry = !fresh && prior != null && issue.Length > 0 && CanCarry(prior, feed, frame);
            if (carry) frame = ConfirmCarry(prior!, feed, frame);
            bool match = prior != null && (issue.Length == 0 || carry);
            if (prior != null && !match && !fresh)
            {
                _state = new($"战局进度待确认 · {issue} · 仅显示旧记录，核实后可另立起点", prior.Game);
                throw new InvalidOperationException(_state.Status);
            }

            var engine = fresh || prior == null || prior.Game.Restored
                ? new KarmaEngine { People = frame.People, Month = frame.Turn / 3 }
                : prior.Game;
            if (prior != null && !ReferenceEquals(engine, prior.Game))
            {
                if (match)
                {
                    prior.Game.CheckReusedSlots(frame.People);
                    prior.Game.RetireTemporaryLinks();
                    engine.Rewards.UnionWith(prior.Game.Rewards);
                    engine.ReturnAwards.UnionWith(prior.Game.ReturnAwards);
                }
                // 另立起点只继承只读明细，不能把过去的分数或候补名单应用到新进度。
                if (match) engine.History.AddRange(prior.Game.History);
                else
                {
                    string archive = _path + "." + _hash + ".previous";
                    if (!File.Exists(archive)) File.Copy(_path, archive);
                }
                engine.History.Add(new(engine.Month, "分界", 0, 0, "另立起点", 0, 0));
            }
            // 只在旧档首次启用时升级完整默认方案。自定义参数、旧战绩与已结算分数保持原样。
            var saved = prior?.Game;
            var baseline = saved == null || upgrade ? new KarmaSettings() : saved.Settings;
            engine.Settings = options == null ? baseline : edited == null ? options : baseline.Merge(options, edited);
            engine.MilderDefaults = true;
            engine.FallDefaults = true;
            engine.HostilityDefaults = true;
            engine.BalancedDefaults = true;
            engine.UpdatedDefaults = true;
            engine.RangeAware = true;
            engine.Settings.Validate();
            engine.Refresh(frame.People);
            engine.Advance(frame.Turn / 3, false);
            int removed = frame.ReadOnlyResume ? 0 : engine.Cleanup();
            Store(feed, frame, engine);
            _returns = Cursor(frame.Homecomings);
            _legion = frame.Legion;
            _awaitingReturns = false;
            _source = feed;
            _start = _awardsSince = DateTimeOffset.UtcNow;
            Volatile.Write(ref feed.Subscriber, Handle);
            string status = carry ? "已接续旧分数，停用期间不补算" : "从当前战绩开始";
            if (removed > 0) status += $" · 解除低分关系 {removed} 项";
            _state = new($"运行中 · {feed.Name} · {status}", engine, true);
        }
    });

    private void Store(LiveFeed feed, Frame frame, KarmaEngine engine)
    {
        engine.PrepareReturnAwards((id, offset) =>
            frame.Source.TryGetValue(id, out var row) && row.Length > offset ? row[offset] :
                throw new IOException("无法核实归途奖励对应的基础能力"));
        var save = new KarmaSave(1, Scope(feed), feed.Epoch, frame.Battle.ProcessStarted,
            frame.Battle.Calendar, frame.Turn, frame.LogAnchor, frame.LogCount, engine, frame.LogTrail,
            KarmaLegionMark.Of(frame.Legion));
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(save, Format);
        byte[] raw = JsonSerializer.SerializeToUtf8Bytes(new Envelope(Convert.ToHexString(SHA256.HashData(payload)), payload), Format);
        string digest = Convert.ToHexString(SHA256.HashData(raw));
        string temp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, raw);
            string? disk = File.Exists(_path) ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(_path))) : null;
            if (_hash != disk) throw new IOException("因果记录已被外部修改，停止提交");
            _check(feed);
            _commit(feed, frame, engine, () => File.Move(temp, _path, _hash != null));
            engine.HomecomingBonuses.Clear();
            _hash = digest;
            _storedProgress = (save.Anchor, save.LogTrail);
            _save = save;
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private KarmaEngine Draft(Frame frame)
    {
        var current = _save!.Game;
        var draft = JsonSerializer.Deserialize<KarmaEngine>(JsonSerializer.SerializeToUtf8Bytes(current, Format), Format)!;
        draft.Refresh(frame.People);
        return draft;
    }

    // 除同旬 3↔4 之外与已核实名册逐项一致。仅更新内存中的候选，避免反复复制历史、写盘。
    private bool QuietFrame(Frame frame, KarmaSave save)
    {
        var game = save.Game;
        if (frame.Turn != save.Turn || frame.People.Count != game.People.Values.Count(p => !p.Missing)) return false;
        List<KarmaOfficer>? changed = null;
        foreach (var (id, now) in frame.People)
        {
            if (!game.People.TryGetValue(id, out var old) || old.Missing || old.Name != now.Name ||
                old.ForceName != now.ForceName || old.RulerId != now.RulerId ||
                old.Dead != now.Dead || old.Available != now.Available || old.Force != now.Force ||
                !old.Likes.SequenceEqual(now.Likes) || !old.Dislikes.SequenceEqual(now.Dislikes)) return false;
            int prior = _lastRanks == null ? old.Status : _lastRanks[id].Status;
            if (prior == now.Status) continue;
            if (prior is not (3 or 4) || now.Status is not (3 or 4)) return false;
            (changed ??= []).Add(now);
        }
        if (changed != null)
        {
            foreach (var now in changed)
            {
                if (now.Status == 3 && game.Nominee(now.Id, now.RulerId, now.Force)) _pendingRanks.Add(now.Id);
                else _pendingRanks.Remove(now.Id);
            }
            _lastRanks = frame.People;
        }
        return true;
    }

    // 游标只属于当前会话。首次启用和重新启用都以当前进度为起点，不追补停用期间的事件。
    private static (uint Epoch, uint Last)? Cursor(byte[]? ring)
    {
        if (ring is not { Length: 10272 or 11296 }) return null;
        uint version = BinaryPrimitives.ReadUInt32LittleEndian(ring.AsSpan(12));
        if (version != (ring.Length == 11296 ? 4u : 0u)) return null;
        if (ring.AsSpan().IndexOfAnyExcept((byte)0) < 0) return (0, 0);
        if (BinaryPrimitives.ReadUInt32LittleEndian(ring) != 0x334D4348) return null;
        return (BinaryPrimitives.ReadUInt32LittleEndian(ring.AsSpan(8)),
            BinaryPrimitives.ReadUInt32LittleEndian(ring.AsSpan(4)));
    }

    private (uint Epoch, uint Last)? CurrentReturns(Frame frame)
    {
        if (Cursor(frame.Homecomings) is not { } head) return null;
        if (_returns is { } old && (head.Epoch < old.Epoch ||
            head.Epoch == old.Epoch && head.Last < old.Last)) return null;
        return head;
    }

    // 只能在 Store 成功后更新。重开时保留最后可信下界，连续回退也不能成为新的起点。
    private void CommitReturns(Frame frame, (uint Epoch, uint Last)? next, bool reopening = false)
    {
        if (reopening || _awaitingReturns)
        {
            if (CurrentReturns(frame) is not { } baseline)
            {
                _awaitingReturns = true;
                return;
            }
            _awaitingReturns = false;
            next = baseline;
        }
        _returns = next;
    }

    private (uint Epoch, uint Last)? Homecomings(LiveFeed feed, Frame frame, KarmaEngine draft)
    {
        // 仅返回草稿进度。名单和战局记录提交之后，再由调用方一并推进会话游标。
        var prior = _returns;
        if (CurrentReturns(frame) is not { } head) return prior;
        if (_awaitingReturns || !draft.Settings.Defeat || prior is not { } start || head.Epoch != start.Epoch ||
            head.Last == start.Last || frame.Turn - _save!.Turn is < 0 or > 1) return head;
        var ring = frame.Homecomings!;
        uint first = head.Last - Math.Min(512u, head.Last - start.Last);
        for (uint i = first; i < head.Last; i++)
        {
            var row = ring.AsSpan(32 + (int)(i % 512) * 20, 20);
            if (BinaryPrimitives.ReadUInt32LittleEndian(row) != i + 1) continue;
            uint incident = BinaryPrimitives.ReadUInt32LittleEndian(row[4..]);
            int year = BinaryPrimitives.ReadUInt16LittleEndian(row[16..]), month = row[18], day = row[19];
            if (incident == 0 || year == 0 || month is < 1 or > 12 || day is < 1 or > 30) continue;
            int turn = (year * 12 + month - 1) * 3 + (day - 1) / 10;
            if (turn < _save.Turn || turn > frame.Turn) continue;
            int person = BinaryPrimitives.ReadUInt16LittleEndian(row[8..]);
            int ruler = BinaryPrimitives.ReadUInt16LittleEndian(row[10..]);
            int commander = BinaryPrimitives.ReadUInt16LittleEndian(row[12..]);
            int origin = 0, town = 0;
            if (ring.Length == 11296)
            {
                origin = (int)(incident >> 26);
                town = (int)(incident >> 20 & 63);
                incident &= 0xFFFFF;
                if (incident == 0 || origin is < 1 or > 46 || town is < 1 or > 46 || origin == town) continue;
                int patron = BinaryPrimitives.ReadUInt16LittleEndian(ring.AsSpan(10272 + (int)(i % 512) * 2));
                if (!draft.IsRuler(patron, row[14]) || draft.People.GetValueOrDefault(person)?.RulerId != patron) continue;
            }
            string key = $"home/{feed.Epoch}/{frame.Battle.ProcessStarted}/{head.Epoch}/{incident}/{person}";
            draft.ApplyHomecoming(key, person, row[14], row[15], ruler, commander, origin, town, DateTimeOffset.UtcNow);
        }
        return head;
    }

    // 只在本帧事务完整提交后交付；内存中限每武将四项，停用、换局、身份变化或发送异常不补播。
    private void Announce(LiveFeed feed, Frame frame, IReadOnlyList<KarmaNews>? fresh = null)
    {
        if (_publish == null || (_pendingNews.Count == 0 && fresh is not { Count: > 0 })) return;
        try
        {
            if (!frame.AwardNews || _awaitingReturns || CurrentReturns(frame) is not { } head ||
                _returns != head || _save?.Game.Settings is not { Defeat: true, Homecoming: > 0 })
            {
                _pendingNews.Clear();
                return;
            }
            if (head.Epoch != _newsEpoch) { _pendingNews.Clear(); _confirmNews = false; }
            _newsEpoch = head.Epoch;
            if (fresh != null)
                foreach (var row in fresh)
                    if (_pendingNews.Count < 1650 * 4) _pendingNews.Enqueue(row);
            // 本帧采样时上一条仍未消费。即便稍后的投递检查显示已空，也应先观察更新后的日志。
            if (frame.AwardNewsPending) return;
            List<KarmaNews> ready = [];
            // 日志物理槽首次滚满时，连续发布可能同时补尾和覆盖首行。
            // 等下一次正常观察确认进度，不放宽原有日志连续性判据。
            bool nearWrap = frame.LogCount is >= 1997 and <= 2000;
            int limit = nearWrap ? 1 : frame.Story ? 2 : 4;
            while (_pendingNews.Count > 0 && ready.Count < limit)
            {
                var item = _pendingNews.Dequeue();
                if (frame.People.TryGetValue(item.Person, out var p) && p.Status is >= 1 and <= 4 &&
                    p.Force == item.Force && item.NameHash == KarmaNews.Hash(p.Name))
                {
                    if (item.Part != 0 && !frame.Story) continue;
                    ready.Add(frame.Story && nearWrap && item.Part == 0 ? item with { Part = 1 } : item);
                    if (item.Part == 2) break;
                }
            }
            if (ready.Count == 0) return;
            int sent;
            try { sent = _publish(feed, frame, ready); }
            catch (InvalidDataException invalid) when (frame.Story)
            {
                // 格式异常只可能在发布序号写入前抛出。拆开本组，后续活动不受一个异常姓名影响。
                _newsWarning = " · 个别归途故事无法显示，奖励已保留：" + invalid.Message;
                if (ready.Count == 1) return;
                try { sent = _publish(feed, frame, [ready[0]]); }
                catch (InvalidDataException first)
                {
                    _newsWarning = " · 个别归途故事无法显示，奖励已保留：" + first.Message;
                    ready.RemoveAt(0);
                    sent = 0;
                }
            }
            if (sent < 0 || sent > ready.Count) throw new IOException("奖励履历接收数无效");
            if (sent > 0) _confirmNews = true;
            bool follow = sent == 1 && ready[0].Part == 1;
            if (follow || sent < ready.Count)
            {
                var tail = _pendingNews.ToArray();
                _pendingNews.Clear();
                if (follow) _pendingNews.Enqueue(ready[0] with { Part = 2 });
                foreach (var row in ready.Skip(sent))
                    _pendingNews.Enqueue(row.Part == 1 ? row with { Part = 0 } : row);
                foreach (var row in tail) _pendingNews.Enqueue(row);
            }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or InvalidOperationException or
            UnauthorizedAccessException or System.ComponentModel.Win32Exception or ArgumentException or OverflowException or NotSupportedException)
        {
            _newsWarning = " · 游戏奖励履历未确认，已结算的奖励保留：" + e.Message;
            // 已提交的能力和因果记录不受展示故障影响，不能在不确定是否已发布时重发。
            _pendingNews.Clear();
        }
    }

    private static bool VerifiedLegionRuler(Frame frame, int id, int force, uint name) =>
        frame.People.TryGetValue(id, out var person) && person.Status == 1 && !person.Temporary &&
        person.Force == force && person.RulerId == id && frame.Source.TryGetValue(id, out var raw) &&
        raw.Length >= 0x34 && NativeGameReader.RawAwardName(raw) == name;

    internal static bool IsLegionIndependence(KarmaLegionEvent split, SettledDefeat report, int turn) =>
        report.Kind == "independence" && (turn - split.Turn is >= 0 and <= 1) &&
        report.Winner == split.NewRuler && report.Loser == split.OldRuler &&
        report.WinnerForce == split.NewForce && report.LoserForce == split.OldForce;

    // 空区段有已核验地址。没有区段、暂停或迟启均不能代替这项观察。
    internal static KarmaLegionEvent[] NewLegionEvents(KarmaLegionFeed? previous, KarmaLegionFeed? current)
    {
        if (previous == null) return [];
        if (previous.SameLoad(current) && current!.Published >= previous.Published)
            return current.Events.Where(x => x.Sequence > previous.Published).ToArray();

        bool firstBinding = previous.Unbound && current is { Unbound: false, Published: <= 1 } &&
            current.Address == previous.Address && previous.Epoch < uint.MaxValue &&
            current.Epoch == previous.Epoch + 1;
        if (firstBinding) return current!.Events;

        throw new IOException("军团分家战局载入代次或事件序号变化");
    }

    private void Handle(LiveFeed feed, IReadOnlyList<SettledDefeat> events, GameSnapshot snapshot)
    {
        lock (_gate)
        {
            if (!_state.Running || !ReferenceEquals(_source, feed) || _save == null) return;
            try
            {
                _check(feed);
                var frame = _read(feed);
                CheckProgress(_save, feed.Epoch, frame, true);
                var legion = frame.Legion;
                var splits = NewLegionEvents(_legion, legion);
                bool quiet = events.Count == 0 && splits.Length == 0 && QuietFrame(frame, _save);
                if (quiet && (CurrentReturns(frame) is not { } incoming || !_awaitingReturns && incoming == _returns))
                {
                    // 末条履历可能先于消费回执可见。_save 逐帧前移以核实连续性，
                    // 确认整批消费后须和最后成功落盘的进度比较，避免漏掉只改变回执的一帧。
                    if (_confirmNews && _pendingNews.Count == 0 && frame.AwardNews && !frame.AwardNewsPending &&
                        CurrentReturns(frame) is { } delivery && delivery.Epoch == _newsEpoch &&
                        (_storedProgress.Anchor != frame.LogAnchor || !_storedProgress.Trail.AsSpan().SequenceEqual(frame.LogTrail)))
                    {
                        Store(feed, frame with { ReadOnlyResume = true }, _save.Game);
                        _confirmNews = false;
                    }
                    else _save = _save with { Anchor = frame.LogAnchor, LogCount = frame.LogCount, LogTrail = frame.LogTrail };
                    _legion = legion;
                    Announce(feed, frame);
                    return;
                }
                var draft = Draft(frame);
                bool continuous = frame.Turn - _save.Turn <= 1;
                draft.Advance(frame.Turn / 3, continuous);
                var returns = Homecomings(feed, frame, draft);
                foreach (var split in splits)
                {
                    if (!continuous || split.Turn != frame.Turn ||
                        !VerifiedLegionRuler(frame, split.OldRuler, split.OldForce, split.OldName) ||
                        !VerifiedLegionRuler(frame, split.NewRuler, split.NewForce, split.NewName) ||
                        !_save.Game.IsRuler(split.OldRuler, split.OldForce) ||
                        !_save.Game.People.TryGetValue(split.NewRuler, out var priorLeader) ||
                        priorLeader.Status is < 2 or > 4 || priorLeader.Force != split.OldForce)
                        continue;
                    var verified = split.Followers.Where(x => frame.People.TryGetValue(x.Id, out var person) &&
                        _save.Game.People.TryGetValue(x.Id, out var before) && !before.Missing &&
                        before.Force == split.OldForce && before.Name == person.Name && person.Available &&
                        person.Force == split.NewForce).ToArray();
                    draft.ApplyLegion($"legion/{legion!.Campaign:X16}/{legion.Branch:X16}/{split.EventId}",
                        split with { Followers = verified });
                }
                var waiting = continuous ? draft.Appointments(_save.Game, _lastRanks ?? _save.Game.People,
                    _pendingRanks, frame.Turn != _save.Turn) : [];
                // 仅承认上一笔提交已有的同局凭据，避免本帧处理入仕前战报时误领。
                var head = CurrentReturns(frame);
                void Victory(SettledDefeat e, string key, int city)
                {
                    if (!continuous || e.ObservedAt <= _awardsSince || _awaitingReturns || head == null ||
                        frame.Homecomings?.Length != 11296 || !draft.Settings.Defeat || draft.Settings.Homecoming == 0) return;
                    string scope = $"home/{feed.Epoch}/{frame.Battle.ProcessStarted}/{head.Value.Epoch}/";
                    void Credit(int id, string role)
                    {
                        if (!_save.Game.ReturnStories.TryGetValue(id, out var prior) ||
                            draft.ReturnStories.GetValueOrDefault(id) != prior ||
                            !prior.Batch.StartsWith(scope, StringComparison.Ordinal)) return;
                        draft.HomecomingVictory(key, e.Kind, id, e.Loser, e.WinnerForce, e.LoserForce,
                            city, e.ObservedAt, role);
                    }
                    Credit(e.Winner, "leader");
                    // 单位助攻取本次完整伤害记录。城战只认同一署名事件附带的核实名单。
                    var helpers = e.Complete && (e.Kind == "unit_defeat" ||
                        e.Siege?.Helpers is { } confirmed && confirmed.SequenceEqual(e.Assists))
                        ? e.Assists.ToHashSet() : [];
                    helpers.Remove(e.Winner);
                    foreach (int id in helpers) Credit(id, "assist");
                    // 只认城变前就在胜方任职的旧臣。迟到的灭国公告不能给新降将发奖。
                    if (e.Kind == "destroyed" && e.Siege?.Members is { } members)
                        foreach (int id in members.Distinct())
                            if (id != e.Winner && !helpers.Contains(id)) Credit(id, "ally");
                }
                bool partial = false;
                int skipped = 0;
                foreach (var e in events.Where(x => x.ObservedAt >= _start))
                {
                    if (e.Id <= 0) continue;
                    if (e.Kind != "unit_defeat")
                    {
                        if (legion?.Events.Any(x => IsLegionIndependence(x, e, frame.Turn)) == true) continue;
                        string scene = $"{feed.Session}/{e.Id}";
                        string source = $"{feed.Session}/{e.Kind}/{e.Id}/{e.Loser}";
                        bool siege = e.Siege is { } proof && proof.Campaign == feed.Campaign &&
                            proof.Session == feed.Session && proof.CityEvent == e.Id && proof.Actor == e.Winner &&
                            proof.Lord == e.Loser && proof.Attacker == e.WinnerForce && proof.Owner == e.LoserForce;
                        bool fresh = !draft.Seen.Contains(source);
                        draft.ApplyHostility(source, e.Kind, e.Winner, e.Loser, e.WinnerForce, e.LoserForce, frame.Turn, scene,
                            e.ObservedAt, e.WinnerRulerId, e.AllowHatred, siege);
                        if (fresh && siege && e.AllowHatred && e.Kind is "city" or "destroyed")
                            Victory(e, source, e.Siege!.CityId);
                        continue;
                    }
                    string key = $"{feed.Session}/{e.Id}";
                    if (draft.Temporary(e.Winner) || draft.Temporary(e.Loser))
                    {
                        draft.Seen.Add(key);
                        continue;
                    }
                    if (!draft.Present(e.Winner) || !draft.Present(e.Loser))
                    {
                        if (draft.Seen.Add(key))
                        {
                            skipped++;
                            draft.History.Add(new(draft.Month, key, e.Winner, e.Loser, "武将暂缺，跳过结算", 0, 0));
                        }
                        continue;
                    }
                    var forces = snapshot.People.ToDictionary(x => x.Key, x => x.Value.ForceId);
                    forces[e.Winner] = e.WinnerForce;
                    forces[e.Loser] = e.LoserForce;
                    partial |= !e.Complete || e.Assists.Any(id => !draft.Present(id) && !draft.Temporary(id));
                    // 被俘后势力可能归零，只认上一帧已核实在任且战前快照同样为君主的败者。
                    int priorRuler = continuous && _save.Game.IsRuler(e.Loser, e.LoserForce) &&
                        snapshot.People.GetValueOrDefault(e.Loser) is { Status: 1 } prior && prior.ForceId == e.LoserForce
                        ? e.Loser : -1;
                    if (draft.Apply(new(key, frame.Turn, e.Winner, e.Loser, e.Assists,
                        e.Complete, Forces: forces, ObservedAt: e.ObservedAt, LoserRulerId: priorRuler)))
                        Victory(e, key, 0);
                }
                if (quiet) draft.ReconcileHomecomings();
                else draft.Reconcile();
                Store(feed, frame, draft);
                CommitReturns(frame, returns);
                _legion = legion;
                Announce(feed, frame, draft.AwardNews);
                _pendingRanks = waiting;
                _lastRanks = null;
                bool conflict = draft.Pairs.Values.Any(x => x.Conflict) || draft.Hatreds.Values.Any(x => x.Conflict) ||
                    draft.LegionFollows.Values.Any(x => x.Conflict);
                _state = new($"运行中 · {feed.Name} · {draft.Month / 12}年{draft.Month % 12 + 1}月" +
                    (skipped > 0 ? $" · 武将暂缺，跳过 {skipped} 场" : "") +
                    (conflict ? " · 名单冲突，已跳过" : "") + (partial ? " · 助攻资料不全" : ""), draft, true);
            }
            catch (Exception e)
            {
                // 独立玩法故障禁止中断战绩事务或将本帧重复交给战绩派生。
                Detach("因果已暂停 · " + e.Message + (events.Count > 0 ? $" · 本次 {events.Count} 场未结算，重启不追补" : ""));
            }
        }
    }

    internal Task ChangeAsync(LiveFeed feed, Action<KarmaEngine> change) => Task.Run(() =>
    {
        lock (_gate)
        {
            _check(feed);
            if (!ReferenceEquals(_source, feed) || _save == null || _save.Game.Restored)
                throw new InvalidOperationException("请先在当前战局启用因果与复仇");
            var frame = _read(feed);
            CheckProgress(_save, feed.Epoch, frame, _state.Running);
            if (_state.Running && frame.Turn / 3 != _save.Game.Month)
                throw new InvalidOperationException("正在跨月，请等月结后重试");
            var draft = Draft(frame);
            draft.Advance(frame.Turn / 3, false);
            // 应用设置、锁定也会更新观察基线。运行中先按原设置结算，暂停时不追补。
            var returns = _state.Running ? Homecomings(feed, frame, draft) : _returns;
            int entries = draft.History.Count;
            var waiting = _state.Running && frame.Turn - _save.Turn <= 1
                ? draft.Appointments(_save.Game, _lastRanks ?? _save.Game.People, _pendingRanks, frame.Turn != _save.Turn) : [];
            bool appointed = draft.History.Count > entries;
            change(draft);
            draft.Settings.Validate();
            bool reopening = _state.Running && (!_save.Game.Settings.Defeat || _save.Game.Settings.Homecoming == 0)
                && draft.Settings.Defeat && draft.Settings.Homecoming > 0;
            int removed = _state.Running ? draft.Cleanup(previous: _save.Game) : 0;
            if (appointed) draft.ReconcileAppointments(_save.Game);
            draft.ReconcileHomecomings();
            Store(feed, frame, draft);
            CommitReturns(frame, returns, reopening);
            if (reopening || !draft.Settings.Defeat || draft.Settings.Homecoming == 0) { _pendingNews.Clear(); _confirmNews = false; }
            if (reopening) _awardsSince = DateTimeOffset.UtcNow;
            _pendingRanks = draft.Settings.Cooperate && draft.Settings.Promote > 0 ? waiting : [];
            _lastRanks = null;
            string status = _state.Running ? "运行中 · 设置已生效" : "已暂停 · 设置已保存，启用时核对低分关系";
            if (removed > 0) status += $" · 解除低分关系 {removed} 项";
            _state = new(status, draft, _state.Running);
        }
    });

    internal sealed record RestorePlan(LiveFeed Feed, KarmaSave Save, Frame Frame, KarmaEngine Draft, int Count, int Conflicts);

    internal Task<RestorePlan> PreviewAsync(LiveFeed feed) => Task.Run(() =>
    {
        lock (_gate)
        {
            Detach("已暂停 · 等待确认还原");
            _check(feed);
            if (!ReferenceEquals(_source, feed) || _save == null || _save.Game.Restored)
                throw new InvalidOperationException("请先在当前战局启用并核对记录");
            var frame = _read(feed);
            CheckProgress(_save, feed.Epoch, frame, false);
            var draft = Draft(frame);
            int count = draft.Restore();
            return new RestorePlan(feed, _save, frame, draft, count,
                draft.Pairs.Values.Count(x => x.Conflict) + draft.Hatreds.Values.Count(x => x.Conflict));
        }
    });

    internal Task RestoreAsync(RestorePlan plan) => Task.Run(() =>
    {
        lock (_gate)
        {
            _check(plan.Feed);
            if (_state.Running || !ReferenceEquals(_save, plan.Save)) throw new IOException("请重新预览还原");
            Store(plan.Feed, plan.Frame, plan.Draft);
            _state = new($"已还原 {plan.Count} 项，跳过冲突 {plan.Conflicts} 项 · 下次开启另立起点", plan.Draft);
        }
    });
}
