using System.Runtime.InteropServices;
using System.Text;

namespace LiKanhaiTools.Native.Records;

internal sealed record RecordBattleEvent(
    long Id,
    string ObservedAtUtc,
    string Kind,
    string? City,
    string? Actor,
    string? Target);

/// <summary>
/// Read the existing recorder database without changing it or performing legacy backfills.
/// Each operation opens its own read-only SQLite handle so the capture engine may keep writing.
/// </summary>
internal sealed class RecordReadService(string databasePath)
{
    private readonly string _databasePath = Path.GetFullPath(databasePath);

    public IReadOnlyList<RecordCampaign> ListCampaigns()
    {
        using var db = Open();
        using var query = db.Prepare("SELECT id,name,created_at FROM campaigns ORDER BY id DESC");
        var campaigns = new List<RecordCampaign>();
        while (query.Step())
            campaigns.Add(new RecordCampaign(query.Int64(0), query.Text(1)!, query.Text(2)));
        return campaigns;
    }

    /// <param name="campaignName">An exact name, or null/empty for the latest campaign.</param>
    public RecordSummary GetSummary(string? campaignName = null)
    {
        using var db = Open();
        var campaign = ResolveCampaign(db, campaignName);
        long id = campaign.Id;
        return new RecordSummary(
            campaign,
            Count(db, "SELECT COUNT(*) FROM battle_events WHERE campaign_id=?1 AND kind='duel'", id),
            Count(db, "SELECT COUNT(*) FROM battle_events WHERE campaign_id=?1 AND kind='duel' AND actor_id IS NOT NULL", id),
            Count(db, "SELECT COUNT(*) FROM battle_events WHERE campaign_id=?1 AND kind='capture'", id),
            Count(db, "SELECT COUNT(*) FROM battle_events WHERE campaign_id=?1 AND kind='capture' AND actor_id IS NOT NULL", id),
            Count(db, "SELECT COUNT(*) FROM battle_events WHERE campaign_id=?1 AND kind='city_fall'", id),
            Count(db, "SELECT COUNT(*) FROM siege_damage_observations WHERE campaign_id=?1 AND kind IN ('soldier','durability')", id),
            Count(db, "SELECT COUNT(*) FROM entities WHERE campaign_id=?1 AND kind='person'", id),
            Count(db, "SELECT COUNT(*) FROM events WHERE campaign_id=?1", id));
    }

    /// <param name="campaignName">An exact name, or null/empty for the latest campaign.</param>
    public IReadOnlyList<RecordBattleEvent> GetRecentBattleEvents(string? campaignName = null, int limit = 20)
    {
        if (limit is < 1 or > 500) throw new ArgumentOutOfRangeException(nameof(limit));
        using var db = Open();
        var campaign = ResolveCampaign(db, campaignName);
        using var query = db.Prepare("""
            SELECT b.id,b.observed_at,b.kind,city.name,actor.name,target.name
            FROM battle_events b
            LEFT JOIN entities city ON city.campaign_id=b.campaign_id AND city.kind='city' AND city.entity_id=b.city_id
            LEFT JOIN entities actor ON actor.campaign_id=b.campaign_id AND actor.kind='person' AND actor.entity_id=b.actor_id
            LEFT JOIN entities target ON target.campaign_id=b.campaign_id AND target.kind='person' AND target.entity_id=b.target_id
            WHERE b.campaign_id=?1 AND b.kind NOT IN ('sortie','sortie_end') ORDER BY b.id DESC LIMIT ?2
            """);
        query.BindInt64(1, campaign.Id);
        query.BindInt64(2, limit);
        var events = new List<RecordBattleEvent>();
        while (query.Step())
            events.Add(new RecordBattleEvent(query.Int64(0), query.Text(1)!, query.Text(2)!,
                query.Text(3), query.Text(4), query.Text(5)));
        return events;
    }

    internal NativeSqliteConnection Open()
    {
        if (!File.Exists(_databasePath))
            throw new RecordReadException(RecordReadError.MissingFile, $"战绩数据库不存在：{_databasePath}");
        try
        {
            var db = new NativeSqliteConnection(_databasePath);
            try
            {
                foreach (var table in new[] { "campaigns", "battle_events", "entities", "events", "siege_damage_observations" })
                    if (!db.HasTable(table))
                        throw new RecordReadException(RecordReadError.UnsupportedSchema, $"战绩数据库缺少 {table} 表：{_databasePath}");
                return db;
            }
            catch
            {
                db.Dispose();
                throw;
            }
        }
        catch (DllNotFoundException error)
        {
            throw new RecordReadException(RecordReadError.CannotOpen, "系统缺少 winsqlite3.dll，无法读取战绩数据库。", error);
        }
        catch (EntryPointNotFoundException error)
        {
            throw new RecordReadException(RecordReadError.CannotOpen, "系统 SQLite 接口不可用。", error);
        }
    }

    internal static RecordCampaign ResolveCampaign(NativeSqliteConnection db, string? name)
    {
        bool latest = string.IsNullOrWhiteSpace(name);
        using var query = db.Prepare(latest
            ? "SELECT id,name,created_at FROM campaigns ORDER BY id DESC LIMIT 1"
            : "SELECT id,name,created_at FROM campaigns WHERE name=?1 ORDER BY id DESC LIMIT 1");
        if (!latest) query.BindText(1, name!.Trim());
        if (query.Step()) return new RecordCampaign(query.Int64(0), query.Text(1)!, query.Text(2));
        throw new RecordReadException(RecordReadError.CampaignNotFound,
            latest ? "战绩数据库中没有存档。" : $"战绩数据库中没有存档“{name!.Trim()}”。");
    }

    private static long Count(NativeSqliteConnection db, string sql, long campaignId)
    {
        using var query = db.Prepare(sql);
        query.BindInt64(1, campaignId);
        return query.Step() ? query.Int64(0) : 0;
    }
}

internal sealed class NativeSqliteConnection : IDisposable
{
    private const int SqliteOk = 0, SqliteBusy = 5, SqliteLocked = 6, SqliteCorrupt = 11, SqliteNotDb = 26;
    private const int SqliteOpenReadOnly = 0x00000001;
    private IntPtr _handle;

    public NativeSqliteConnection(string path)
    {
        int code = sqlite3_open_v2(Utf8(path), out _handle, SqliteOpenReadOnly, IntPtr.Zero);
        if (code != SqliteOk)
        {
            string detail = ErrorMessage();
            Dispose();
            throw Failure(code, "打开战绩数据库", detail);
        }
        sqlite3_busy_timeout(_handle, 1500);
    }

    public bool HasTable(string name)
    {
        using var query = Prepare("SELECT 1 FROM sqlite_master WHERE type='table' AND name=?1 LIMIT 1");
        query.BindText(1, name);
        return query.Step();
    }

    public bool HasColumn(string table, string column)
    {
        // Table names are selected from code constants; quote defensively.
        string escaped = table.Replace("\"", "\"\"");
        using var query = Prepare($"PRAGMA table_info(\"{escaped}\")");
        while (query.Step())
            if (string.Equals(query.Text(1), column, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    public NativeSqliteStatement Prepare(string sql)
    {
        int code = sqlite3_prepare_v2(_handle, Utf8(sql), -1, out var statement, IntPtr.Zero);
        if (code != SqliteOk)
            throw Failure(code, "读取战绩数据", ErrorMessage());
        return new NativeSqliteStatement(this, statement);
    }

    public void Dispose()
    {
        if (_handle == IntPtr.Zero) return;
        sqlite3_close(_handle);
        _handle = IntPtr.Zero;
    }

    internal RecordReadException Failure(int code, string action) => Failure(code, action, ErrorMessage());

    private string ErrorMessage() => _handle == IntPtr.Zero ? "SQLite 无详细信息" :
        Marshal.PtrToStringUTF8(sqlite3_errmsg(_handle)) ?? "SQLite 无详细信息";

    private static RecordReadException Failure(int code, string action, string detail)
    {
        var reason = code switch
        {
            SqliteBusy or SqliteLocked => RecordReadError.Busy,
            SqliteCorrupt or SqliteNotDb => RecordReadError.InvalidDatabase,
            _ => RecordReadError.QueryFailed,
        };
        if (action == "打开战绩数据库" && reason == RecordReadError.QueryFailed)
            reason = RecordReadError.CannotOpen;
        return new RecordReadException(reason, $"{action}失败（SQLite {code}）：{detail}");
    }

    internal static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text + "\0");

    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_open_v2(byte[] filename, out IntPtr db, int flags, IntPtr vfs);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_close(IntPtr db);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_busy_timeout(IntPtr db, int milliseconds);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr sqlite3_errmsg(IntPtr db);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int bytes, out IntPtr statement, IntPtr tail);

    internal static class Api
    {
        [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int sqlite3_bind_int64(IntPtr statement, int index, long value);
        [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int sqlite3_bind_text(IntPtr statement, int index, byte[] text, int length, IntPtr destructor);
        [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int sqlite3_step(IntPtr statement);
        [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
        internal static extern long sqlite3_column_int64(IntPtr statement, int column);
        [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr sqlite3_column_text(IntPtr statement, int column);
        [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int sqlite3_column_type(IntPtr statement, int column);
        [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int sqlite3_finalize(IntPtr statement);
    }
}

internal sealed class NativeSqliteStatement(NativeSqliteConnection db, IntPtr handle) : IDisposable
{
    private const int SqliteRow = 100, SqliteDone = 101;
    private IntPtr _handle = handle;

    public void BindInt64(int index, long value)
    {
        int code = NativeSqliteConnection.Api.sqlite3_bind_int64(_handle, index, value);
        if (code != 0) throw db.Failure(code, "绑定战绩查询参数");
    }

    public void BindText(int index, string value)
    {
        byte[] bytes = NativeSqliteConnection.Utf8(value);
        int code = NativeSqliteConnection.Api.sqlite3_bind_text(_handle, index, bytes, bytes.Length - 1, new IntPtr(-1));
        if (code != 0) throw db.Failure(code, "绑定战绩查询参数");
    }

    public bool Step()
    {
        int code = NativeSqliteConnection.Api.sqlite3_step(_handle);
        return code switch
        {
            SqliteRow => true,
            SqliteDone => false,
            _ => throw db.Failure(code, "读取战绩数据"),
        };
    }

    public long Int64(int column) => NativeSqliteConnection.Api.sqlite3_column_int64(_handle, column);
    public long? NullableInt64(int column) => NativeSqliteConnection.Api.sqlite3_column_type(_handle, column) == 5
        ? null : Int64(column);
    public string? Text(int column) => Marshal.PtrToStringUTF8(NativeSqliteConnection.Api.sqlite3_column_text(_handle, column));

    public void Dispose()
    {
        if (_handle == IntPtr.Zero) return;
        NativeSqliteConnection.Api.sqlite3_finalize(_handle);
        _handle = IntPtr.Zero;
    }
}

// 查询、导出和弹幕共用同一套统计。对手和出征只按编号、会话和当时所属势力归并。
internal sealed class BattleCareer
{
    public static readonly string[] Columns = ["击破敌队", "自队覆灭", "助攻", "出征次数", "擒王", "灭国",
        "净伤害", "战损比", "单挑胜率", "最长连胜", "击破对手", "击破比", "击破排名"];
    public static readonly string[] ExcelColumns = [.. Columns[..^1], "单次出征", "势力交战", Columns[^1]];
    public long? Defeats, Defeated, Assists, Sorties, RulerCaptures, ForceKills, Rank;
    public long DamageDone, DamageTaken, BestDuelStreak;
    private long _wins, _losses, _streak;
    private bool _damageAvailable;
    private readonly Dictionary<string, int> _opponents = [];
    private readonly Dictionary<string, int> _fronts = [];
    private readonly List<Expedition> _history = [];
    private Expedition? _active;
    public IReadOnlyList<Expedition> Expeditions => _history;
    public Dictionary<(long From, long To), (long Defeats, long Damage)> Fronts { get; } = [];
    public sealed class Expedition(long session, string start, string at)
    {
        public readonly long Session = session;
        public readonly string StartTime = at;
        public string EndTime = "";
        public readonly List<string> Opponents = [];
        public int Defeats, Assists, Captures, Cities;
        public bool Lost, DefeatCovered, AssistCovered;
        public int? RecordedDefeats => DefeatCovered || Defeats > 0 ? Defeats : null;
        public int? RecordedAssists => AssistCovered || Assists > 0 ? Assists : null;
        public override string ToString() =>
            $"{start} 击破{RecordedDefeats?.ToString() ?? "-"} 助攻{RecordedAssists?.ToString() ?? "-"} " +
            $"抓捕{Captures} 攻城关{Cities}" + (Lost ? " 覆灭" : "");
    }
    public long NetDamage => DamageDone - DamageTaken;
    public double? DamageRatio => DamageTaken > 0 ? (double)DamageDone / DamageTaken : null;
    public double? DuelWinRate => _wins + _losses == 0 ? null : _wins * 100d / (_wins + _losses);
    private double? DefeatRatio => Defeated > 0 ? Defeats / (double?)Defeated : null;
    private static string? Summary(Dictionary<string, int> counts) => counts.Count == 0 ? null :
        string.Join("，", counts.OrderByDescending(x => x.Value).Select(x => $"{x.Key}×{x.Value}"));

    public object?[] Values() =>
    [
        Defeats, Defeated, Assists, Sorties, RulerCaptures, ForceKills, _damageAvailable ? NetDamage : null,
        DamageRatio, DuelWinRate, _wins + _losses > 0 ? BestDuelStreak : null,
        Summary(_opponents), DefeatRatio, Rank,
    ];

    public object?[] ExcelValues() =>
    [
        .. Values()[..^1], _history.Count == 0 ? null : string.Join("，", _history), Summary(_fronts), Rank,
    ];

    public string[] Display() => Values().Select((value, i) => value switch
    {
        null => "-",
        double number => number.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + (i == 8 ? "%" : ""),
        _ => value.ToString() ?? "-",
    }).ToArray();

    public string Reply()
    {
        var v = Display();
        return $"｜击破{v[0]}/覆灭{v[1]}/助攻{v[2]}/出征{v[3]}｜擒王{v[4]}/灭国{v[5]}｜净伤{v[6]}/战损比{v[7]}｜胜率{v[8]}/连胜{v[9]}";
    }

    public static Dictionary<long, BattleCareer> Read(NativeSqliteConnection db, long campaign,
        IEnumerable<long> ids, long? only = null, (long Dealt, long Taken)? unitStats = null,
        bool includeHistory = true, Dictionary<long, string>? personNames = null,
        Action<string, long?, long?, long?>? countBattle = null)
    {
        var rows = ids.Distinct().ToDictionary(x => x, _ => new BattleCareer());
        BattleCareer? For(long? id)
        {
            if (id is null or <= 0 or (>= 5000 and <= 6000)) return null;
            if (!rows.TryGetValue(id.Value, out var row)) rows[id.Value] = row = new();
            return row;
        }
        if (!db.HasColumn("battle_events", "evidence") || !db.HasColumn("battle_events", "session_id")) return rows;
        bool defeats = false, sorties = false, rulers = false, nations = false;
        var defeatSessions = new HashSet<long>();
        var assistSessions = new HashSet<long>();
        if (db.HasColumn("events", "kind") && db.HasColumn("events", "session_id"))
        {
            using var modes = db.Prepare("SELECT DISTINCT kind,session_id FROM events WHERE campaign_id=?1 " +
                "AND kind IN ('coverage_defeat','coverage_sortie','coverage_capture','coverage_assist')");
            modes.BindInt64(1, campaign);
            while (modes.Step())
            {
                switch (modes.Text(0))
                {
                    case "coverage_defeat": defeatSessions.Add(modes.Int64(1)); defeats = true; break;
                    case "coverage_assist": assistSessions.Add(modes.Int64(1)); break;
                    case "coverage_capture": rulers = true; break;
                    case "coverage_sortie": sorties = true; break;
                }
            }
        }
        var names = personNames ?? new Dictionary<long, string>();
        if (personNames is null)
        using (var people = db.Prepare("SELECT entity_id,name FROM entities WHERE campaign_id=?1 AND kind='person'"))
        {
            people.BindInt64(1, campaign);
            while (people.Step()) names[people.Int64(0)] = people.Text(1) ?? "";
        }
        var assists = ReadAssists(db, campaign);
        var boundaries = new Dictionary<long, Queue<string>>();
        if (includeHistory && db.HasColumn("possible_save_boundaries", "observed_at"))
        {
            using var saved = db.Prepare("SELECT session_id,observed_at FROM possible_save_boundaries WHERE campaign_id=?1 ORDER BY id");
            saved.BindInt64(1, campaign);
            while (saved.Step())
            {
                long s = saved.Int64(0);
                if (!boundaries.TryGetValue(s, out var q)) boundaries[s] = q = new();
                q.Enqueue(saved.Text(1) ?? "");
            }
        }
        string restrict = only.HasValue ? " AND (actor_id=?2 OR target_id=?2 OR kind='unit_defeat') " : "";
        using var events = db.Prepare("""
            SELECT id,kind,actor_id,target_id,evidence,old_force_id,new_force_id,observed_at,session_id,city_id
            FROM battle_events WHERE campaign_id=?1 AND kind IN
            ('unit_defeat','sortie','sortie_end','force_fall','duel','capture','city_fall','death')
            """ + restrict + " ORDER BY session_id,observed_at,id");
        events.BindInt64(1, campaign);
        if (only.HasValue) events.BindInt64(2, only.Value);
        while (events.Step())
        {
            long id = events.Int64(0), session = events.Int64(8);
            string stamp = events.Text(7) ?? "";
            if (boundaries.TryGetValue(session, out var queue))
                while (queue.TryPeek(out var time) && string.CompareOrdinal(time, stamp) <= 0)
                {
                    queue.Dequeue();
                    foreach (var row in rows.Values) row._active = null;
                }
            string kind = events.Text(1)!;
            var actorId = events.NullableInt64(2);
            var victimId = events.NullableInt64(3);
            countBattle?.Invoke(kind, actorId, victimId, events.NullableInt64(9));
            if (kind == "death") continue;
            var actor = For(actorId);
            var victim = For(victimId);
            var expedition = actor?._active is { } active && active.Session == session ? active : null;
            switch (kind)
            {
                case "sortie" when actor != null:
                    sorties = true;
                    actor.Sorties = actor.Sorties.GetValueOrDefault() + 1;
                    if (!includeHistory) break;
                    actor._active = new(session, $"第{actor.Sorties}次", stamp);
                    actor._history.Add(actor._active);
                    break;
                case "sortie_end" when actor != null:
                    if (expedition != null) expedition.EndTime = stamp;
                    actor._active = null;
                    break;
                case "unit_defeat" when victim != null:
                    defeats = true;
                    defeatSessions.Add(session);
                    if (assists.ContainsKey(id)) assistSessions.Add(session);
                    victim.Defeated = victim.Defeated.GetValueOrDefault() + 1;
                    if (victim._active?.Session == session) victim._active.Lost = true;
                    if (actor is null) break;
                    actor.Defeats = actor.Defeats.GetValueOrDefault() + 1;
                    if (expedition != null) expedition.Defeats++;
                    long target = events.Int64(3);
                    string enemy = $"{names.GetValueOrDefault(target)}[{target}]";
                    expedition?.Opponents.Add(enemy);
                    actor._opponents[enemy] = actor._opponents.GetValueOrDefault(enemy) + 1;
                    if (includeHistory && events.NullableInt64(5) is > 0 && events.NullableInt64(6) is > 0)
                    {
                        var key = (events.Int64(6), events.Int64(5));
                        var totals = actor.Fronts.GetValueOrDefault(key);
                        actor.Fronts[key] = (totals.Defeats + 1, totals.Damage);
                        string front = $"势力{events.Int64(6)}→势力{events.Int64(5)}";
                        actor._fronts[front] = actor._fronts.GetValueOrDefault(front) + 1;
                        string reverse = $"势力{events.Int64(5)}←势力{events.Int64(6)}";
                        victim._fronts[reverse] = victim._fronts.GetValueOrDefault(reverse) + 1;
                    }
                    if (assists.TryGetValue(id, out var helpers))
                        foreach (long person in helpers)
                            if (For(person) is { } helper && helper != actor && helper != victim)
                            {
                                helper.Assists = helper.Assists.GetValueOrDefault() + 1;
                                if (helper._active?.Session == session) helper._active.Assists++;
                            }
                    break;
                case "duel" when actor != null && victim != null:
                    actor._wins++;
                    actor.BestDuelStreak = Math.Max(actor.BestDuelStreak, ++actor._streak);
                    victim._losses++;
                    victim._streak = 0;
                    break;
                case "capture" when actor != null:
                    if (expedition != null) expedition.Captures++;
                    if (events.Text(4)?.Contains(";ruler", StringComparison.Ordinal) == true)
                    {
                        rulers = true;
                        actor.RulerCaptures = actor.RulerCaptures.GetValueOrDefault() + 1;
                    }
                    break;
                case "city_fall" when expedition != null:
                    expedition.Cities++;
                    break;
                case "force_fall" when actor != null:
                    nations = true;
                    actor.ForceKills = actor.ForceKills.GetValueOrDefault() + 1;
                    break;
            }
        }
        if (only is long focusedPerson && For(focusedPerson) is { } focus)
        {
            if (unitStats.HasValue)
            {
                focus.DamageDone = unitStats.Value.Dealt;
                focus.DamageTaken = unitStats.Value.Taken;
                focus._damageAvailable = focus.DamageDone != 0 || focus.DamageTaken != 0;
            }
        }
        else if (db.HasColumn("siege_damage_observations","attacker_id") && db.HasColumn("siege_damage_observations","leader_id"))
        {
            string forces = includeHistory && db.HasColumn("siege_damage_observations","attacker_force_id") &&
                db.HasColumn("siege_damage_observations","leader_force_id") ? "attacker_force_id,leader_force_id" : "NULL,NULL";
            using var damage = db.Prepare($"SELECT attacker_id,leader_id,SUM(damage),{forces} " +
                "FROM siege_damage_observations WHERE campaign_id=?1 AND kind='unit'" +
                " GROUP BY 1,2,4,5");
            damage.BindInt64(1, campaign);
            while (damage.Step())
            {
                long amount = damage.Int64(2);
                if (For(damage.NullableInt64(0)) is { } dealer)
                {
                    dealer.DamageDone += amount;
                    dealer._damageAvailable = true;
                    if (damage.NullableInt64(3) is > 0 && damage.NullableInt64(4) is > 0)
                    {
                        var key = (damage.Int64(3), damage.Int64(4));
                        var totals = dealer.Fronts.GetValueOrDefault(key);
                        dealer.Fronts[key] = (totals.Defeats, totals.Damage + amount);
                    }
                }
                if (For(damage.NullableInt64(1)) is { } hit)
                {
                    hit.DamageTaken += amount;
                    hit._damageAvailable = true;
                }
            }
        }
        // 旧版伤害表没有 session_id。只有唯一击破会话并且确有可识别的部队伤害才接受零助攻。
        if (defeatSessions.Count == 1 && assistSessions.Count == 0 &&
            db.HasColumn("siege_damage_observations", "attacker_id") &&
            !db.HasColumn("siege_damage_observations", "session_id"))
        {
            using var hit = db.Prepare("SELECT 1 FROM siege_damage_observations WHERE campaign_id=?1 " +
                "AND kind='unit' AND damage>0 AND attacker_id>0 AND leader_id>0 LIMIT 1");
            hit.BindInt64(1, campaign);
            if (hit.Step()) assistSessions.Add(defeatSessions.Single());
        }
        bool assistsCovered = db.HasTable("battle_participants") && assistSessions.Overlaps(defeatSessions);
        var ranks = rows.Values.Where(x => x.Defeats > 0).Select(x => x.Defeats!.Value)
            .Distinct().OrderDescending().Select((score, index) => (score, index))
            .ToDictionary(x => x.score, x => x.index + 1);
        foreach (var row in rows.Values)
        {
            if (defeats)
            {
                row.Defeats ??= 0;
                row.Defeated ??= 0;
                if (assistsCovered) row.Assists ??= 0;
                if (row.Defeats > 0) row.Rank = ranks[row.Defeats.Value];
            }
            if (sorties) row.Sorties ??= 0;
            if (rulers) row.RulerCaptures ??= 0;
            if (nations) row.ForceKills ??= 0;
            foreach (var trip in row._history)
            {
                trip.DefeatCovered = defeatSessions.Contains(trip.Session);
                trip.AssistCovered = trip.DefeatCovered && assistsCovered && assistSessions.Contains(trip.Session);
            }
        }
        return rows;
    }

    public static Dictionary<long, HashSet<long>> ReadAssists(NativeSqliteConnection db, long campaign)
    {
        var assists = new Dictionary<long, HashSet<long>>();
        if (!db.HasTable("battle_participants")) return assists;
        using var query = db.Prepare("SELECT p.battle_event_id,p.person_id FROM battle_participants p " +
            "JOIN battle_events b ON b.id=p.battle_event_id WHERE b.campaign_id=?1 AND p.role='unit_assist' AND b.kind='unit_defeat'");
        query.BindInt64(1, campaign);
        while (query.Step())
        {
            long key = query.Int64(0);
            if (!assists.TryGetValue(key, out var group)) assists[key] = group = [];
            group.Add(query.Int64(1));
        }
        return assists;
    }
}
