using System.Globalization;
using LiKanhaiTools.Native.Commands;

namespace LiKanhaiTools.Native.Records;

/// <summary>Read-only text responses for the 1.5 assistant's record commands.</summary>
internal sealed class NativeRecordQueryService(string appDirectory)
{
    private readonly string _appDirectory = Path.GetFullPath(appDirectory);
    public event Action<string>? Diagnostic;

    public string Query(RecordCommand command, string? databasePath = null, string? campaignName = null)
    {
        string? path = ResolveDatabase(databasePath);
        if (path is null)
        {
            Notify("战绩数据库查找");
            return "战绩查询：未找到数据库，请在“战绩查询设置”中选择 war_records.sqlite3";
        }
        try
        {
            var store = new RecordReadService(path);
            using var db = store.Open();
            RecordCampaign campaign;
            try { campaign = RecordReadService.ResolveCampaign(db, campaignName); }
            catch (RecordReadException error) when (error.Reason == RecordReadError.CampaignNotFound)
            {
                Notify("战绩存档选择：" + error.Message);
                return "战绩查询：没有可用存档，请检查战绩查询设置";
            }
            return command.Kind switch
            {
                "名次" => TopForces(db, campaign.Id),
                "势力" => ForceResult(db, campaign.Id, command.Target),
                "城池" => CityResult(db, campaign.Id, command.Target),
                "战绩" or "战损" or "抓捕" or "单挑" or "攻城" or "官职"
                    => PersonResult(db, campaign.Id, command),
                _ => throw new ArgumentOutOfRangeException(nameof(command), "未知战绩查询类型"),
            };
        }
        catch (RecordReadException error)
        {
            Notify($"战绩查询{command.Kind}；数据库={path}；{error}");
            return "战绩查询失败：OperationalError，请检查数据库或稍后重试";
        }
        catch (IOException error)
        {
            Notify($"战绩查询{command.Kind}；数据库={path}；{error}");
            return "战绩查询失败：OSError，请检查数据库或稍后重试";
        }
    }

    public string DeathRecordDetail(string name, string? databasePath = null, string? campaignName = null)
    {
        string? path = ResolveDatabase(databasePath);
        if (path is null) return "；战绩库未连接";
        try
        {
            using var db = new RecordReadService(path).Open();
            long campaign;
            try { campaign = RecordReadService.ResolveCampaign(db, campaignName).Id; }
            catch (RecordReadException error) when (error.Reason == RecordReadError.CampaignNotFound)
            { return "；死亡原因未确认"; }
            var (personId, entityError) = EntityId(db, campaign, "person", name);
            if (entityError is not null || personId is null) return "；死亡原因未确认";
            using var q = db.Prepare("""
                SELECT b.observed_at,b.evidence,e.name FROM battle_events b
                LEFT JOIN entities e ON e.campaign_id=b.campaign_id AND e.kind='person'
                AND e.entity_id=b.actor_id WHERE b.campaign_id=?1 AND b.kind='death'
                AND b.target_id=?2 ORDER BY b.id DESC LIMIT 1
                """);
            q.BindInt64(1, campaign); q.BindInt64(2, personId.Value);
            if (!q.Step()) return "；死亡原因未确认";
            var evidence = q.Text(1) ?? "";
            var killer = q.Text(2);
            return DeathCause(killer, evidence);
        }
        catch (RecordReadException error)
        {
            Notify($"死亡记录读取；数据库={path}；{error}");
            return "；死亡记录暂不可读";
        }
        catch (IOException error)
        {
            Notify($"死亡记录读取；数据库={path}；{error}");
            return "；死亡记录暂不可读";
        }
    }

    private static string DeathCause(string? killer, string evidence)
    {
        return killer is not null && evidence.Contains("duel_slain", StringComparison.Ordinal)
            ? $"；阵斩（{killer}）"
            : evidence.Contains("executed", StringComparison.Ordinal) ? "；处决" : "；死亡";
    }

    internal string? ResolveDatabase(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            var explicitPath = Path.GetFullPath(configured.Trim());
            return File.Exists(explicitPath) ? explicitPath : null;
        }
        string app = _appDirectory;
        string? parent = Directory.GetParent(app)?.FullName;
        string? grand = parent is null ? null : Directory.GetParent(parent)?.FullName;
        var candidates = new[]
        {
            Path.Combine(app, "records", "data", "war_records.sqlite3"),
            parent is null ? null : Path.Combine(parent, "records", "data", "war_records.sqlite3"),
            parent is null ? null : Path.Combine(parent, "三国志14战绩记录器", "data", "war_records.sqlite3"),
            grand is null ? null : Path.Combine(grand, "三国志14战绩记录器", "data", "war_records.sqlite3"),
            grand is null ? null : Path.Combine(grand, "🌰看海工具", "features", "records", "data", "war_records.sqlite3"),
            parent is null ? null : Path.Combine(parent, "🌰看海工具", "features", "records", "data", "war_records.sqlite3"),
            parent is null ? null : Path.Combine(parent, "栗子看海工具", "features", "records", "data", "war_records.sqlite3"),
        };
        return candidates.FirstOrDefault(candidate => candidate is not null && File.Exists(candidate));
    }

    private void Notify(string text)
    {
        try { Diagnostic?.Invoke(text); }
        catch (Exception) { }
    }

    private static string ForceName(NativeSqliteConnection db, long campaign, long? forceId)
    {
        if (forceId is null or 0) return "无势力";
        using var q = db.Prepare("SELECT name FROM forces WHERE campaign_id=?1 AND force_id=?2");
        q.BindInt64(1, campaign); q.BindInt64(2, forceId.Value);
        return q.Step() ? q.Text(0) ?? "" : $"势力{forceId}";
    }

    private static (long? Id, string? Error) EntityId(NativeSqliteConnection db, long campaign,
        string kind, string name)
    {
        using var q = db.Prepare("SELECT entity_id FROM entities WHERE campaign_id=?1 AND kind=?2 AND name=?3");
        q.BindInt64(1, campaign); q.BindText(2, kind); q.BindText(3, name);
        var ids = new List<long>();
        while (q.Step()) ids.Add(q.Int64(0));
        string label = kind == "person" ? "武将" : "城池";
        if (ids.Count == 0) return (null, $"{name}：当前存档没有该{label}");
        if (ids.Count > 1) return (null, $"{name}：当前存档存在同名{label}，请在记录器核对");
        return (ids[0], null);
    }

    private static long Count(NativeSqliteConnection db, long campaign, string kind, string column, long entity)
    {
        using var q = db.Prepare($"SELECT COUNT(*) FROM battle_events WHERE campaign_id=?1 AND kind=?2 AND {column}=?3");
        q.BindInt64(1, campaign); q.BindText(2, kind); q.BindInt64(3, entity);
        return q.Step() ? q.Int64(0) : 0;
    }

    private static long Assists(NativeSqliteConnection db, long campaign, long person)
    {
        using var q = db.Prepare("""
            SELECT COUNT(*) FROM battle_participants p JOIN battle_events b
            ON b.id=p.battle_event_id WHERE b.campaign_id=?1 AND b.kind='city_fall'
            AND p.role='assisted_siege' AND p.person_id=?2
            """);
        q.BindInt64(1, campaign); q.BindInt64(2, person);
        return q.Step() ? q.Int64(0) : 0;
    }

    private static string NamedCounts(NativeSqliteConnection db, long campaign, string entityKind,
        string kind, string column, long entity, string otherColumn, int limit = 8)
    {
        using var q = db.Prepare($"""
            SELECT e.name, COUNT(*) AS n FROM battle_events b
            LEFT JOIN entities e ON e.campaign_id=b.campaign_id AND e.kind=?1 AND e.entity_id=b.{otherColumn}
            WHERE b.campaign_id=?2 AND b.kind=?3 AND b.{column}=?4
            GROUP BY b.{otherColumn} ORDER BY n DESC, e.name LIMIT ?5
            """);
        q.BindText(1, entityKind); q.BindInt64(2, campaign); q.BindText(3, kind);
        q.BindInt64(4, entity); q.BindInt64(5, limit);
        var parts = new List<string>();
        while (q.Step())
        {
            string label = q.Text(0) is { Length: > 0 } name ? name : "未识别";
            long count = q.Int64(1);
            parts.Add(count == 1 ? label : $"{label}×{count}");
        }
        return string.Join('、', parts);
    }

    private static List<string> ForceHistory(NativeSqliteConnection db, long campaign,
        string kind, string column, long entity, int limit = 30)
    {
        using var q = db.Prepare($"""
            SELECT old_force_id,new_force_id FROM events
            WHERE campaign_id=?1 AND kind=?2 AND {column}=?3 ORDER BY id
            """);
        q.BindInt64(1, campaign); q.BindText(2, kind); q.BindInt64(3, entity);
        var rows = new List<(long? Old, long? New)>();
        while (q.Step()) rows.Add((q.NullableInt64(0), q.NullableInt64(1)));
        var lines = rows.Take(limit).Select(row =>
            $"{ForceName(db, campaign, row.Old)}→{ForceName(db, campaign, row.New)}").ToList();
        if (rows.Count > limit) lines.Add($"… 还有 {rows.Count - limit} 次");
        return lines;
    }

    private static string ForceResult(NativeSqliteConnection db, long campaign, string name)
    {
        var (personId, error) = EntityId(db, campaign, "person", name);
        if (personId is not null)
        {
            var chain = ForceHistory(db, campaign, "person_force_changed", "person_id", personId.Value);
            return chain.Count == 0 ? $"{name}：当前存档暂无武将势力变化记录"
                : $"{name}势力变化{chain.Count}段：{string.Join('｜', chain)}";
        }
        var (cityId, cityError) = EntityId(db, campaign, "city", name);
        if (cityId is not null)
        {
            var chain = ForceHistory(db, campaign, "city_owner_changed", "city_id", cityId.Value);
            return chain.Count == 0 ? $"{name}：当前存档暂无城市势力变化记录"
                : $"{name}势力变化{chain.Count}段：{string.Join('｜', chain)}";
        }
        return error ?? cityError ?? $"{name}：没有找到该武将或城市";
    }

    private (long? Dealt, long? Taken) DamageStats(NativeSqliteConnection db, long campaign, long person,
        out (long Dealt, long Taken)? unitStats)
    {
        unitStats = null;
        try
        {
            using var q = db.Prepare("""
                SELECT kind,leader_id,attacker_id,attacker_ids,damage FROM siege_damage_observations
                WHERE campaign_id=?1 AND damage IS NOT NULL AND
                (leader_id=?2 OR attacker_id=?2 OR (kind='soldier' AND attacker_ids IS NOT NULL))
                """);
            q.BindInt64(1, campaign);
            q.BindInt64(2, person);
            long dealt = 0, taken = 0, unitDealt = 0, unitTaken = 0;
            while (q.Step())
            {
                string kind = q.Text(0) ?? "";
                long? leader = q.NullableInt64(1), attacker = q.NullableInt64(2);
                string? attackerIds = q.Text(3);
                long damage = q.NullableInt64(4) ?? 0;
                if (leader == person) taken += damage;
                if (kind == "unit" && leader == person) unitTaken += damage;
                if (kind == "unit" && attacker == person) { dealt += damage; unitDealt += damage; }
                else if (IsSoldierAttacker(kind, attackerIds, person)) dealt += damage;
            }
            unitStats = (unitDealt, unitTaken);
            return (dealt, taken);
        }
        catch (RecordReadException error)
        {
            Notify("战损资料读取；" + error);
            return (null, null);
        }
    }

    private static bool IncludesAttacker(string attackerIds, long person)
    {
        var ids = attackerIds.Split(',');
        bool valid = ids.All(part => part.Trim().Length == 0
            || long.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out _));
        return valid && ids.Any(part => long.TryParse(part, NumberStyles.Integer,
            CultureInfo.InvariantCulture, out long id) && id == person);
    }

    private static bool IsSoldierAttacker(string kind, string? attackerIds, long person) =>
        kind == "soldier" && attackerIds is not null && IncludesAttacker(attackerIds, person);

    private static string RatioText(long dealt, long taken)
    {
        if (taken <= 0) return dealt > 0 ? "+∞" : "无";
        long ratio = (long)Math.Floor((decimal)(dealt - taken) * 100 / taken);
        return ratio.ToString("+0;-0;+0", CultureInfo.InvariantCulture) + "%";
    }

    private string TopForces(NativeSqliteConnection db, long campaign)
    {
        var rows = new List<(string? Name, long Cities)>();
        try
        {
            using var q = db.Prepare("""
                SELECT name,MAX(COALESCE(max_cities,current_cities,0)) AS cities
                FROM forces WHERE campaign_id=?1 GROUP BY force_id
                ORDER BY cities DESC,name LIMIT 40
                """);
            q.BindInt64(1, campaign);
            while (q.Step()) rows.Add((q.Text(0), q.Int64(1)));
        }
        catch (RecordReadException error)
        {
            Notify("城池名次读取；" + error);
            return "城池名次：数据不可读，请查看运行日志";
        }
        if (rows.Count == 0) return "城池名次：当前存档暂无势力数据";
        var distinct = rows.Select(row => row.Cities).Distinct().Take(3).ToArray();
        var groups = distinct.Select((cities, i) =>
            $"{i + 1}.{string.Join('、', rows.Where(row => row.Cities == cities).Select(row => row.Name ?? ""))}({cities})");
        return "城池名次：" + string.Join('｜', groups);
    }

    private string PersonResult(NativeSqliteConnection db, long campaign, RecordCommand command)
    {
        string name = command.Target;
        var (person, error) = EntityId(db, campaign, "person", name);
        if (error is not null) return error;
        long id = person!.Value;
        long wins = Count(db, campaign, "duel", "actor_id", id);
        long losses = Count(db, campaign, "duel", "target_id", id);
        long captures = Count(db, campaign, "capture", "actor_id", id);
        long captured = Count(db, campaign, "capture", "target_id", id);
        long sieges = Count(db, campaign, "city_fall", "actor_id", id);
        long assists = Assists(db, campaign, id);
        (long Dealt, long Taken)? unitStats = null;
        var (dealt, taken) = command.Kind is "战绩" or "战损"
            ? DamageStats(db, campaign, id, out unitStats) : (null, null);
        string ratio = dealt is null ? "不可读" : RatioText(dealt.Value, taken!.Value);
        if (command.Kind == "战绩")
        {
            var career = BattleCareer.Read(db, campaign, [id], id, unitStats, includeHistory: false)[id];
            return $"{name}：单挑{wins}胜{losses}负｜抓捕{captures}人/被俘{captured}次｜攻城{sieges}次/辅佐{assists}次｜"
                + (dealt is not null ? $"战损{dealt}/{taken}（{ratio}）" : "战损资料不可读")
                + (career.Defeats.HasValue || career.Sorties.HasValue || career.RulerCaptures.HasValue ||
                    career.ForceKills.HasValue ? career.Reply() : "");
        }
        if (command.Kind == "战损")
            return DamageResult(name, dealt, taken, ratio);
        if (command.Kind == "抓捕") return CaptureResult(db, campaign, name, id, captures, captured);
        if (command.Kind == "单挑") return DuelResult(db, campaign, name, id, wins, losses);
        if (command.Kind == "攻城") return SiegeResult(db, campaign, name, id, sieges, assists);
        return OfficeResult(db, campaign, name, id);
    }

    private static string DamageResult(string name, long? dealt, long? taken, string ratio) =>
        dealt is null ? $"{name}战损：数据不可读，请查看运行日志"
            : $"{name}战损：造成{dealt}｜遭受{taken}｜比例{ratio}";

    private static string CaptureResult(NativeSqliteConnection db, long campaign, string name, long id,
        long captures, long captured)
    {
        string caught = NamedCounts(db, campaign, "person", "capture", "actor_id", id, "target_id");
        string byWho = NamedCounts(db, campaign, "person", "capture", "target_id", id, "actor_id");
        return $"{name}抓捕：抓{captures}人" + (caught.Length > 0 ? $"（{caught}）" : "")
            + $"｜被俘{captured}次" + (byWho.Length > 0 ? $"（{byWho}）" : "");
    }

    private string DuelResult(NativeSqliteConnection db, long campaign, string name,
        long person, long wins, long losses)
    {
        string beaten = NamedCounts(db, campaign, "person", "duel", "actor_id", person, "target_id");
        string lostTo = NamedCounts(db, campaign, "person", "duel", "target_id", person, "actor_id");
        var slain = new List<string>();
        try
        {
            using var q = db.Prepare("""
                SELECT e.name,COUNT(*) FROM battle_events b
                LEFT JOIN entities e ON e.campaign_id=b.campaign_id AND e.kind='person' AND e.entity_id=b.target_id
                WHERE b.campaign_id=?1 AND b.kind='death' AND b.actor_id=?2
                AND (b.evidence LIKE '%duel_slain%' OR b.evidence LIKE '%阵斩%')
                GROUP BY b.target_id ORDER BY COUNT(*) DESC,e.name LIMIT 8
                """);
            q.BindInt64(1, campaign); q.BindInt64(2, person);
            while (q.Step())
                if (q.Text(0) is { Length: > 0 } label)
                    slain.Add(q.Int64(1) == 1 ? label : $"{label}×{q.Int64(1)}");
        }
        catch (RecordReadException error) { Notify("单挑阵斩明细；" + error); }
        string result = $"{name}单挑：{wins}胜{losses}负";
        if (beaten.Length > 0) result += $"｜胜：{beaten}";
        if (lostTo.Length > 0) result += $"｜负：{lostTo}";
        if (slain.Count > 0) result += $"｜阵斩：{string.Join('、', slain)}";
        return result;
    }

    private static string SiegeResult(NativeSqliteConnection db, long campaign, string name,
        long person, long sieges, long assists)
    {
        string cities = NamedCounts(db, campaign, "city", "city_fall", "actor_id", person, "city_id");
        using var q = db.Prepare("""
            SELECT c.name,a.name,COUNT(*) FROM battle_participants p
            JOIN battle_events b ON b.id=p.battle_event_id
            LEFT JOIN entities c ON c.campaign_id=b.campaign_id AND c.kind='city' AND c.entity_id=b.city_id
            LEFT JOIN entities a ON a.campaign_id=b.campaign_id AND a.kind='person' AND a.entity_id=b.actor_id
            WHERE b.campaign_id=?1 AND b.kind='city_fall' AND p.role='assisted_siege' AND p.person_id=?2
            GROUP BY b.city_id,b.actor_id ORDER BY COUNT(*) DESC,c.name LIMIT 8
            """);
        q.BindInt64(1, campaign); q.BindInt64(2, person);
        var assisted = new List<string>();
        while (q.Step()) assisted.Add($"{q.Text(0) ?? "未识别"}（主攻{q.Text(1) ?? "未识别"}）");
        string result = $"{name}攻城：主攻{sieges}次";
        if (cities.Length > 0) result += $"（{cities}）";
        result += $"｜辅佐{assists}次";
        if (assisted.Count > 0) result += $"（{string.Join('、', assisted)}）";
        return result;
    }

    private string OfficeResult(NativeSqliteConnection db, long campaign, string name, long person)
    {
        try
        {
            using var q = db.Prepare("""
                SELECT ps.title_name,ps.force_id,f.name FROM person_status ps
                LEFT JOIN forces f ON f.campaign_id=ps.campaign_id AND f.force_id=ps.force_id
                WHERE ps.campaign_id=?1 AND ps.person_id=?2 ORDER BY ps.updated_at DESC LIMIT 1
                """);
            q.BindInt64(1, campaign); q.BindInt64(2, person);
            if (!q.Step()) return $"{name}官职：暂无记录";
            string? title = q.Text(0), forceName = q.Text(2);
            long? forceId = q.NullableInt64(1);
            string force = forceName is { Length: > 0 } ? forceName
                : forceId is not null and not 0 ? ForceName(db, campaign, forceId) : "无势力";
            return $"{name}官职：{force}·{(string.IsNullOrEmpty(title) ? "无官职" : title)}";
        }
        catch (RecordReadException error)
        {
            Notify("官职资料读取；" + error);
            return $"{name}官职：数据不可读，请查看运行日志";
        }
    }

    private static string CityResult(NativeSqliteConnection db, long campaign, string name)
    {
        var (city, error) = EntityId(db, campaign, "city", name);
        if (error is not null) return error;
        long cityId = city!.Value;
        using var totalQuery = db.Prepare("SELECT COUNT(*) FROM events WHERE campaign_id=?1 AND kind='city_owner_changed' AND city_id=?2");
        totalQuery.BindInt64(1, campaign); totalQuery.BindInt64(2, cityId);
        long total = totalQuery.Step() ? totalQuery.Int64(0) : 0;
        if (total == 0) return $"{name}：当前存档暂无势力变化记录";
        string history = string.Join('｜', ForceHistory(db, campaign, "city_owner_changed", "city_id", cityId));
        bool hasNewForce = db.HasColumn("battle_events", "new_force_id");
        using var fall = db.Prepare(hasNewForce
            ? "SELECT b.observed_at,b.actor_id,b.new_force_id FROM battle_events b WHERE b.campaign_id=?1 AND b.kind='city_fall' AND b.city_id=?2 ORDER BY b.id DESC LIMIT 1"
            : "SELECT b.observed_at,b.actor_id FROM battle_events b WHERE b.campaign_id=?1 AND b.kind='city_fall' AND b.city_id=?2 ORDER BY b.id DESC LIMIT 1");
        fall.BindInt64(1, campaign); fall.BindInt64(2, cityId);
        string fallText = "";
        if (fall.Step())
        {
            long? actorId = fall.NullableInt64(1);
            long? forceId = hasNewForce ? fall.NullableInt64(2) : null;
            fallText = DescribeFall(db, campaign, cityId, actorId, hasNewForce, forceId);
        }
        return $"{name}：势力变化{total}次｜完整过程：{history}{fallText}";
    }

    private static string DescribeFall(NativeSqliteConnection db, long campaign, long cityId, long? actorId,
        bool hasNewForce, long? forceId)
    {
        using var actorQuery = db.Prepare("SELECT name FROM entities WHERE campaign_id=?1 AND kind='person' AND entity_id=?2");
        actorQuery.BindInt64(1, campaign);
        if (actorId is not null) actorQuery.BindInt64(2, actorId.Value);
        string? actor = actorQuery.Step() ? actorQuery.Text(0) : null;
        using var assists = db.Prepare("""
            SELECT e.name FROM battle_participants p JOIN battle_events b ON b.id=p.battle_event_id
            LEFT JOIN entities e ON e.campaign_id=b.campaign_id AND e.kind='person' AND e.entity_id=p.person_id
            WHERE b.campaign_id=?1 AND b.kind='city_fall' AND b.city_id=?2 ORDER BY p.person_id
            """);
        assists.BindInt64(1, campaign); assists.BindInt64(2, cityId);
        var assistNames = new List<string>();
        while (assists.Step())
        {
            var assist = assists.Text(0);
            if (DistinctAssist(assist, actor, assistNames)) assistNames.Add(assist!);
        }
        string forceLabel = hasNewForce ? ForceName(db, campaign, forceId) : "";
        string fallText = $"｜最近攻城：{actor ?? "未识别"}";
        if (forceLabel.Length > 0) fallText += $"（{forceLabel}）";
        if (assistNames.Count > 0) fallText += $" 辅佐：{string.Join('、', assistNames)}";
        return fallText;
    }

    private static bool DistinctAssist(string? assist, string? actor, List<string> assistNames) =>
        assist is { Length: > 0 } && assist != actor && !assistNames.Contains(assist);
}
