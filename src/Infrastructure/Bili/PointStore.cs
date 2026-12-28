using LiKanhaiTools.Native.Records;
using LiKanhaiTools.Native.Records.Capture;

namespace LiKanhaiTools;

internal sealed partial class PointStore(string directory) : IPointStore
{
    private string FilePath => Path.Combine(directory, "danmaku-points.sqlite3");
    private const string Schema = """
        CREATE TABLE rules(id INTEGER PRIMARY KEY CHECK(id=1),enabled INTEGER NOT NULL,
            troops INTEGER NOT NULL,gold INTEGER NOT NULL,food INTEGER NOT NULL,
            gift INTEGER NOT NULL,soldiers INTEGER NOT NULL,award INTEGER NOT NULL);
        CREATE TABLE users(uid TEXT PRIMARY KEY,nick TEXT NOT NULL);
        CREATE TABLE ledger(id INTEGER PRIMARY KEY,uid TEXT NOT NULL,delta INTEGER NOT NULL,
            reason TEXT NOT NULL,pending INTEGER NOT NULL DEFAULT 0,
            stamp TEXT NOT NULL);
        CREATE INDEX user_history ON ledger(uid,id);
        CREATE TABLE gifts(uid TEXT NOT NULL,event TEXT NOT NULL,quantity INTEGER NOT NULL,PRIMARY KEY(uid,event));
        CREATE TABLE bindings(uid TEXT PRIMARY KEY,source TEXT NOT NULL,officer INTEGER NOT NULL,
            name TEXT NOT NULL,cursor INTEGER NOT NULL,manual INTEGER NOT NULL,remainder INTEGER DEFAULT 0,
            UNIQUE(source,officer));
        CREATE TABLE exclusions(uid TEXT PRIMARY KEY);
        PRAGMA user_version=1;
        """;

    private const string ValueSchema = """
        CREATE TABLE gift_rules(id INTEGER PRIMARY KEY CHECK(id=1),by_value INTEGER NOT NULL,
            douyin_coins INTEGER NOT NULL,douyin_award INTEGER NOT NULL,
            bili_coins INTEGER NOT NULL,bili_award INTEGER NOT NULL);
        CREATE TABLE gift_remainders(uid TEXT PRIMARY KEY, amount INTEGER NOT NULL CHECK(amount>=0));
        PRAGMA user_version=2;
        """;

    // bindings.manual: 0 automatic, 1 local manual, 2 explicitly retained across campaigns.
    // The projection in bindings shows the last checked campaign. Each campaign owns its cursor.
    private const string PendingCustomSource = "editdataexSC.s14";
    private const string PermanentSchema = """
        CREATE TABLE permanent_progress(uid TEXT NOT NULL,source TEXT NOT NULL,cursor INTEGER NOT NULL,
            remainder INTEGER NOT NULL,paused INTEGER NOT NULL,PRIMARY KEY(uid,source));
        CREATE UNIQUE INDEX permanent_officer ON bindings(officer) WHERE manual=2;
        PRAGMA user_version=3;
        """;

    private const string RenumberSchema = """
        ALTER TABLE permanent_progress ADD COLUMN actor INTEGER NOT NULL DEFAULT 0
            CHECK(actor=0 OR actor BETWEEN 3001 AND 3150);
        PRAGMA user_version=5;
        """;

    private static bool HasRenumberedOfficers(SqliteConnection db) => db.ScalarLong("PRAGMA user_version") == 5;

    private static void EnableRenumberedOfficers(SqliteConnection db)
    {
        if (!HasLinks(db)) db.Exec(LinkSchema);
        db.Exec(RenumberSchema);
    }

    private SqliteConnection OpenBattle(string database, out string path)
    {
        path = new NativeRecordQueryService(directory).ResolveDatabase(database)
            ?? throw new InvalidOperationException("请先在弹幕与字幕设置选择战绩库和局名。");
        var battle = new SqliteConnection(path, true);
        try { battle.Exec("BEGIN"); return battle; }
        catch { battle.Dispose(); throw; }
    }

    private static (long Campaign, string Source) Source(SqliteConnection battle, string database, string campaign)
    {
        using var q = string.IsNullOrWhiteSpace(campaign)
            ? Query(battle, "SELECT id,name,created_at FROM campaigns ORDER BY id DESC LIMIT 1")
            : Query(battle, "SELECT id,name,created_at FROM campaigns WHERE name=?", campaign.Trim());
        if (!q.ReadRow()) throw new InvalidOperationException("战绩库中找不到对应局名。");
        return (q.ColumnInt64(0), $"{database.ToUpperInvariant()}|{q.ColumnInt64(0)}|{q.ColumnText(2)}|{q.ColumnText(1)}");
    }

    public IReadOnlyList<PointOfficer> Officers(string database, string campaign)
    {
        using var battle = OpenBattle(database, out string path);
        var (id, source) = Source(battle, path, campaign);
        using var query = Query(battle, """
            SELECT entity_id,name FROM entities WHERE campaign_id=? AND kind='person' AND entity_id>0
            ORDER BY name,entity_id
            """, id);
        List<PointOfficer> rows = [];
        while (query.ReadRow()) rows.Add(new(checked((int)query.ColumnInt64(0)), query.ColumnText(1), source));
        return rows.OrderByDescending(officer => officer.Custom).ToArray();
    }

    public IReadOnlyList<PointOfficer> CustomOfficers(string file)
    {
        var document = RosterLoader.ReadCustomOfficers(file);
        return document.Entries().Where(entry => !string.IsNullOrWhiteSpace(entry.Name))
            .Select(entry => new PointOfficer(entry.Id, entry.Name, PendingCustomSource) { CustomFile = document.Path })
            .OrderBy(officer => officer.Name, StringComparer.Ordinal).ThenBy(officer => officer.Id).ToArray();
    }

    public void Bind(Viewer viewer, string database, string campaign, int officerId, string? expectedSource = null,
        PointAccount? expected = null) => Write(db =>
    {
        CheckSelection(db, viewer, expected, true);
        Track(db, viewer);
        string owner = OwnerKey(db, viewer.Key);
        if (officerId == 0)
        {
            if (db.ScalarLong("PRAGMA user_version") >= 3)
                Run(db, "DELETE FROM permanent_progress WHERE uid=?", owner);
            ClearSlayProgress(db, owner);
            Run(db, "DELETE FROM bindings WHERE uid=?", owner);
            Run(db, "INSERT OR IGNORE INTO exclusions VALUES(?)", owner);
            return true;
        }
        if (!Rules(db).Enabled) throw new InvalidOperationException("请先启用积分并保存。");
        if (expectedSource == PendingCustomSource)
            throw new InvalidOperationException("自建档武将请使用「长期绑定」。");
        using var battle = OpenBattle(database, out string path);
        var (id, source) = Source(battle, path, campaign);
        if (expectedSource != null && source != expectedSource)
            throw new InvalidOperationException("战绩局已变化，请重新读取武将。");
        string name;
        using (var row = Query(battle, "SELECT name FROM entities WHERE campaign_id=? AND kind='person' AND entity_id=?",
            id, officerId))
        {
            if (officerId <= 0 || !row.ReadRow()) throw new InvalidOperationException("找不到指定武将。");
            name = row.ColumnText(0);
        }
        if (Scalar(db, "SELECT count(*) FROM bindings WHERE (source=? OR manual=2) AND officer=?", source, officerId) != 0 ||
            db.ScalarLong("PRAGMA user_version") >= 3 && ResolvePermanentActors(db, battle, id, source).ContainsValue(officerId))
            throw new InvalidOperationException("该武将已有绑定，请先解绑。");
        if (Scalar(db, "SELECT count(*) FROM bindings WHERE uid=?", owner) != 0)
            throw new InvalidOperationException("请先解除水友原有绑定。");
        Run(db, "DELETE FROM exclusions WHERE uid=?", owner);
        long cursor = Last(battle, id);
        Run(db, "INSERT INTO bindings VALUES(?,?,?,?,?,1,0)", owner, source, officerId, name, cursor);
        StartSlays(db, battle, id, source, owner);
        return true;
    });

    public void BindPermanent(Viewer viewer, string database, string campaign, PointOfficer officer,
        PointAccount? expected = null) => Write(db =>
    {
        if (!Rules(db).Enabled) throw new InvalidOperationException("请先启用积分并保存。");
        CheckSelection(db, viewer, expected, true);
        string owner = OwnerKey(db, viewer.Key);
        if (!officer.Custom || string.IsNullOrWhiteSpace(officer.Name))
            throw new InvalidOperationException("长期绑定仅支持有姓名的自建武将（编号 3001–3150）。");
        using var battle = OpenBattle(database, out string path);
        var (id, source) = Source(battle, path, campaign);
        if (source != officer.Source || !SameOfficer(battle, id, officer.Id, officer.Name))
            throw new InvalidOperationException("战绩局或武将身份已变化，请重新读取武将。");

        long version = db.ScalarLong("PRAGMA user_version");
        if (version == 1) throw new InvalidOperationException("请先保存一次积分规则，再使用长期绑定。");
        if (Scalar(db, "SELECT count(*) FROM bindings WHERE officer=? AND uid<>?", officer.Id, owner) != 0 ||
            version >= 3 && ResolvePermanentActors(db, battle, id, source, owner).ContainsValue(officer.Id))
            throw new InvalidOperationException("该编号已绑定其他水友，请核对后先解绑。");
        long cursor = Last(battle, id), remainder = 0;
        using (var old = Query(db, "SELECT source,officer,name,cursor,remainder,manual FROM bindings WHERE uid=?", owner))
        {
            if (old.ReadRow())
            {
                if (old.ColumnInt64(1) != officer.Id || old.ColumnText(2) != officer.Name)
                    throw new InvalidOperationException("该水友已绑定其他武将，请先解绑。");
                if (old.ColumnInt64(5) == 2) throw new InvalidOperationException("已长期绑定该自建武将。");
                if (old.ColumnText(0) != source)
                    throw new InvalidOperationException("请回到原绑定战绩局升级，或先解绑。");
                if (old.ColumnInt64(3) > cursor)
                    throw new InvalidOperationException("战绩进度回退，未更改原绑定。");
                if (old.ColumnInt64(3) >= 0) cursor = old.ColumnInt64(3);
                remainder = old.ColumnInt64(4);
            }
        }
        if (version == 2) db.Exec(PermanentSchema);
        Track(db, viewer);
        Run(db, "DELETE FROM exclusions WHERE uid=?", owner);
        Run(db, """
            INSERT INTO bindings(uid,source,officer,name,cursor,manual,remainder) VALUES(?,?,?,?,?,2,?)
            ON CONFLICT(uid) DO UPDATE SET manual=2,cursor=excluded.cursor
            """, owner, source, officer.Id, officer.Name, cursor, remainder);
        Run(db, """
            INSERT INTO permanent_progress(uid,source,cursor,remainder,paused) VALUES(?,?,?,?,0)
            """, owner, source, cursor, remainder);
        StartSlays(db, battle, id, source, owner);
        return true;
    });

    public void BindCustomPermanent(Viewer viewer, PointOfficer officer, PointAccount? expected = null) => Write(db =>
    {
        if (!Rules(db).Enabled) throw new InvalidOperationException("请先启用积分并保存。");
        CheckSelection(db, viewer, expected, true);
        if (officer.CustomFile is not { } file || !officer.Custom || !CustomOfficers(file).Contains(officer))
            throw new InvalidOperationException("自建武将来源或身份已变化，请重新读取武将。");

        string owner = OwnerKey(db, viewer.Key);
        long version = db.ScalarLong("PRAGMA user_version");
        if (version == 1) throw new InvalidOperationException("请先保存一次积分规则，再使用长期绑定。");
        if (Scalar(db, "SELECT count(*) FROM bindings WHERE uid=?", owner) != 0)
            throw new InvalidOperationException("该水友已有绑定。原局同一配对可通过「读取本局武将」升级长期绑定。");
        if (Scalar(db, "SELECT count(*) FROM bindings WHERE officer=?", officer.Id) != 0)
            throw new InvalidOperationException("该编号已绑定其他水友，请核对后先解绑。");
        if (version == 2) db.Exec(PermanentSchema);
        Track(db, viewer);
        Run(db, "DELETE FROM exclusions WHERE uid=?", owner);
        // The assigned slot and name stay fixed. A campaign establishes its own actor and cursors.
        Run(db, "INSERT INTO bindings VALUES(?,?,?,?,-2,2,0)", owner, PendingCustomSource, officer.Id, officer.Name);
        return true;
    });

    private static bool SameOfficer(SqliteConnection battle, long campaign, long officer, string name)
    {
        using var row = Query(battle, """
            SELECT name FROM entities WHERE campaign_id=? AND kind='person' AND entity_id=?
            """, campaign, officer);
        return row.ReadRow() && row.ColumnText(0) == name && !row.ReadRow();
    }

    private static Dictionary<string, long> ResolvePermanentActors(SqliteConnection db, SqliteConnection battle,
        long id, string source, string exceptLocalOwner = "",
        IReadOnlyDictionary<string, (long Id, string Name)>? autoMatches = null,
        ISet<long>? candidateActors = null)
    {
        // The records DB stores only the current slot and the full name for each person.
        Dictionary<string, long> uniqueNames = new(StringComparer.Ordinal);
        using (var people = Query(battle, """
            SELECT name,min(entity_id) FROM entities
            WHERE campaign_id=? AND kind='person' AND entity_id BETWEEN 3001 AND 3150
            GROUP BY name COLLATE BINARY HAVING count(*)=1
            """, id))
        {
            while (people.ReadRow()) uniqueNames.Add(people.ColumnText(0), people.ColumnInt64(1));
        }

        HashSet<long> occupied = [];
        using (var locals = Query(db, "SELECT uid,officer,name,manual FROM bindings WHERE source=? AND manual<>2 AND uid<>?",
            source, exceptLocalOwner))
        {
            while (locals.ReadRow())
            {
                long officer = locals.ColumnInt64(1);
                if (locals.ColumnInt64(3) == 1 ||
                    autoMatches?.TryGetValue(locals.ColumnText(0), out var match) == true &&
                    match == (officer, locals.ColumnText(2)))
                    occupied.Add(officer);
            }
        }

        List<(string Key, long Actor)> candidates = [];
        using (var bindings = db.Prepare("SELECT uid,name FROM bindings WHERE manual=2"))
        {
            while (bindings.ReadRow())
            {
                if (!uniqueNames.TryGetValue(bindings.ColumnText(1), out long actor)) continue;
                candidateActors?.Add(actor);
                if (!occupied.Contains(actor)) candidates.Add((bindings.ColumnText(0), actor));
            }
        }
        return candidates.GroupBy(pair => pair.Actor).Where(owners => owners.Count() == 1)
            .Select(owners => owners.Single()).ToDictionary(pair => pair.Key, pair => pair.Actor);
    }

    private static void ResumePermanent(SqliteConnection db, string source, long last, Dictionary<string, long> actors)
    {
        bool renumbered = HasRenumberedOfficers(db);
        var pairs = new List<(string Key, long Assigned, long Cursor, long Remainder, bool Paused, long PreviousActor)>();
        string previousActor = renumbered ? "coalesce(nullif(p.actor,0),b.officer)" : "b.officer";
        using (var links = Query(db, $"""
            SELECT b.uid,b.officer,p.cursor,p.remainder,p.paused,{previousActor} FROM bindings b
            LEFT JOIN permanent_progress p ON b.uid=p.uid AND p.source=? WHERE b.manual=2
            """, source))
        {
            while (links.ReadRow())
                pairs.Add((links.ColumnText(0), links.ColumnInt64(1), links.ColumnInt64OrNull(2) ?? last,
                    links.ColumnInt64(3), links.ColumnInt64(4) != 0, links.ColumnInt64(5)));
        }
        foreach (var pair in pairs)
        {
            long actor = actors.GetValueOrDefault(pair.Key);
            bool paused = actor == 0 || pair.Cursor > last;
            bool changed = !paused && actor != pair.PreviousActor;
            // Keep the high-water mark on rollback. Skip history after an absence or an actor change.
            long cursor = paused ? Math.Max(last, pair.Cursor) : pair.Paused || changed ? last : pair.Cursor;
            if (paused && (!pair.Paused || cursor != pair.Cursor))
                Run(db, """
                    INSERT INTO permanent_progress(uid,source,cursor,remainder,paused) VALUES(?,?,?,?,1)
                    ON CONFLICT(uid,source) DO UPDATE SET cursor=excluded.cursor,paused=1
                    """, pair.Key, source, cursor, pair.Remainder);
            if (changed)
            {
                if (!renumbered)
                {
                    EnableRenumberedOfficers(db);
                    renumbered = true;
                }
                Run(db, """
                    INSERT INTO permanent_progress(uid,source,cursor,remainder,paused,actor) VALUES(?,?,?,?,0,?)
                    ON CONFLICT(uid,source) DO UPDATE SET actor=excluded.actor
                    """, pair.Key, source, cursor, pair.Remainder, actor == pair.Assigned ? 0 : actor);
                PauseSlays(db, pair.Key, source);
            }
            Run(db, """
                UPDATE bindings SET source=?1,cursor=?2,remainder=?3 WHERE uid=?4
                    AND (source<>?1 OR cursor<>?2 OR remainder<>?3)
                """, source, paused ? -2 : cursor, pair.Remainder, pair.Key);
        }
    }

    private static long Last(SqliteConnection battle, long id) =>
        Scalar(battle, "SELECT coalesce(max(id),0) FROM siege_damage_observations WHERE campaign_id=?", id);

    private static Dictionary<string, (long Id, string Name)> FindAutoMatches(SqliteConnection db,
        SqliteConnection battle, long id)
    {
        Dictionary<string, long> choices = new(StringComparer.Ordinal);
        using (var officers = Query(battle, """
            SELECT name,min(entity_id) FROM entities WHERE campaign_id=? AND kind='person' AND entity_id>0
            GROUP BY name HAVING count(*)=1
            """, id))
            while (officers.ReadRow()) choices[officers.ColumnText(0)] = officers.ColumnInt64(1);

        Dictionary<string, (long Id, string Name)> matches = [];
        string scope = HasLinks(db) ? "AND uid NOT IN (SELECT secondary FROM account_links)" : "";
        using (var viewers = Query(db, $"""
            SELECT min(uid),nick FROM users
            WHERE uid NOT GLOB 'bili/open:*'
              AND (uid NOT GLOB 'bili/*' OR (instr(nick,'*')=0 AND instr(nick,'＊')=0)) {scope}
            GROUP BY nick
            HAVING count(*)=1 AND min(uid) NOT IN (SELECT uid FROM exclusions)
            """))
            while (viewers.ReadRow())
            {
                string name = viewers.ColumnText(1);
                if (Viewer.IsNamed(name) && choices.TryGetValue(name, out long officer))
                    matches.Add(viewers.ColumnText(0), (officer, name));
            }

        return matches;
    }

    private static void Match(SqliteConnection db, string source, long last,
        Dictionary<string, (long Id, string Name)> matches, IReadOnlySet<long> candidateActors)
    {
        using (var reserved = db.Prepare("SELECT officer FROM bindings WHERE manual=2"))
        {
            HashSet<long> ids = [];
            while (reserved.ReadRow()) ids.Add(reserved.ColumnInt64(0));
            foreach (string key in matches.Where(p => ids.Contains(p.Value.Id)).Select(p => p.Key).ToList())
                matches.Remove(key);
        }

        // Revalidate uniqueness before attributing new damage, including after a rename or a new namesake.
        List<string> revoke = [];
        using (var existing = Query(db, "SELECT uid,source,officer,name FROM bindings WHERE manual=0"))
            while (existing.ReadRow())
            {
                string key = existing.ColumnText(0);
                if (existing.ColumnText(1) != source || !matches.TryGetValue(key, out var match)
                    || match != (existing.ColumnInt64(2), existing.ColumnText(3))) revoke.Add(key);
                else matches.Remove(key);
            }
        foreach (var key in revoke)
        {
            ClearSlayProgress(db, key);
            Run(db, "DELETE FROM bindings WHERE uid=?", key);
        }
        foreach (var (key, match) in matches)
            if (!candidateActors.Contains(match.Id))
                Run(db, "INSERT OR IGNORE INTO bindings VALUES(?,?,?,?,?,0,0)", key, source, match.Id, match.Name, last);
    }

    public int Poll(string database, string campaign) => Write(db =>
    {
        var rules = Rules(db);
        if (!rules.Enabled || db.ScalarLong("SELECT count(*) FROM users") == 0) return 0;
        using var battle = OpenBattle(database, out string path);
        var (id, source) = Source(battle, path, campaign);
        long last = Last(battle, id);
        bool permanent = db.ScalarLong("PRAGMA user_version") >= 3;
        var matches = FindAutoMatches(db, battle, id);
        HashSet<long> candidateActors = [];
        Dictionary<string, long> actors = permanent
            ? ResolvePermanentActors(db, battle, id, source, autoMatches: matches, candidateActors: candidateActors) : [];
        if (permanent) ResumePermanent(db, source, last, actors);
        Match(db, source, last, matches, candidateActors);
        Dictionary<long, (string Key, string Name, long Cursor, long Remainder)> targets = [];
        using (var bindings = Query(db, """
            SELECT officer,uid,name,cursor,remainder,manual FROM bindings WHERE source=? AND cursor<>-2
            """, source))
            while (bindings.ReadRow())
            {
                string owner = bindings.ColumnText(1);
                long actor = bindings.ColumnInt64(5) == 2 ? actors[owner] : bindings.ColumnInt64(0);
                targets.Add(actor, (owner, bindings.ColumnText(2), bindings.ColumnInt64(3), bindings.ColumnInt64(4)));
            }
        if (targets.Values.Any(t => t.Cursor > last))
            throw new InvalidOperationException("战绩进度回退，请核对战绩局并重新绑定。");
        long start = targets.Values.Where(t => t.Cursor >= 0).Select(t => t.Cursor).DefaultIfEmpty(last).Min();
        Dictionary<long, long> damage = [];
        if (rules.Award > 0 && start < last)
        {
            using var events = Query(battle, """
                SELECT b.id,b.attacker_id,b.damage,e.name FROM siege_damage_observations b
                JOIN entities e ON e.kind='person' AND e.campaign_id=b.campaign_id AND e.entity_id=b.attacker_id
                WHERE b.campaign_id=? AND b.id>? AND b.kind='unit' AND b.damage>0
                  AND b.attacker_id>0 AND b.leader_id>0 AND b.attacker_id<>b.leader_id
                  AND (b.attacker_force_id IS NULL OR b.leader_force_id IS NULL OR b.attacker_force_id<>b.leader_force_id)
                """, id, start);
            while (events.ReadRow())
            {
                long officer = events.ColumnInt64(1);
                if (!targets.TryGetValue(officer, out var owner) || owner.Cursor < 0 ||
                    owner.Cursor >= events.ColumnInt64(0) || owner.Name != events.ColumnText(3)) continue;
                damage[officer] = checked(damage.GetValueOrDefault(officer) + events.ColumnInt64(2));
            }
        }
        HashSet<string> awarded = [];
        foreach (var (officer, amount) in damage)
        {
            var owner = targets[officer];
            long total = checked(owner.Remainder + amount);
            long units = total / rules.Soldiers;
            if (units > 0)
            {
                Post(db, owner.Key, checked(units * rules.Award), $"{owner.Name} 杀敌 {units * rules.Soldiers} 兵");
                awarded.Add(owner.Key);
            }
            Run(db, "UPDATE bindings SET remainder=? WHERE uid=?", total % rules.Soldiers, owner.Key);
        }
        Run(db, "UPDATE bindings SET cursor=? WHERE source=? AND cursor>=-1 AND cursor<?", last, source, last);
        if (permanent)
            Run(db, """
                INSERT INTO permanent_progress(uid,source,cursor,remainder,paused)
                SELECT b.uid,b.source,b.cursor,b.remainder,0 FROM bindings b
                LEFT JOIN permanent_progress p ON p.uid=b.uid AND p.source=b.source
                WHERE b.manual=2 AND b.source=? AND b.cursor>=0
                  AND (p.uid IS NULL OR p.cursor<>b.cursor OR p.remainder<>b.remainder OR p.paused<>0)
                ON CONFLICT(uid,source) DO UPDATE SET cursor=excluded.cursor,remainder=excluded.remainder,paused=0
                """, source);
        if (rules.Slay > 0 && HasSlays(db))
            AwardSlays(db, battle, id, source, rules.Slay, awarded, actors);
        return awarded.Count;
    });

    private bool Exists()
    {
        try { _ = File.GetAttributes(FilePath); return true; }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }

    private static SqliteStatement Query(SqliteConnection db, string sql, params object[] values)
    {
        var query = db.Prepare(sql);
        try
        {
            for (int i = 0; i < values.Length; i++)
            {
                if (values[i] is string text) query.Bind(i + 1, text);
                else query.Bind(i + 1, Convert.ToInt64(values[i]));
            }
            return query;
        }
        catch { query.Dispose(); throw; }
    }

    private static void Run(SqliteConnection db, string sql, params object[] values)
    {
        using var statement = Query(db, sql, values);
        statement.Execute();
    }

    private static long Scalar(SqliteConnection db, string sql, params object[] values)
    {
        using var statement = Query(db, sql, values);
        return statement.ReadInt64() ?? throw new InvalidOperationException("未找到对应记录。");
    }

    private T Write<T>(Func<SqliteConnection, T> action)
    {
        if (!Exists()) throw new InvalidOperationException("请先保存积分规则。");
        using var db = new SqliteConnection(FilePath);
        db.Exec("BEGIN IMMEDIATE");
        _ = Rules(db);
        var output = action(db);
        db.Exec("COMMIT");
        return output;
        // sqlite3_close automatically rolls back an uncommitted transaction on failure.
    }

    private static PointRules Rules(SqliteConnection db)
    {
        long version = db.ScalarLong("PRAGMA user_version");
        if (version is < 1 or > 5)
            throw new InvalidOperationException("积分库版本不兼容，已停止处理。");
        using var q = db.Prepare("SELECT enabled,troops,gold,food,gift,soldiers,award FROM rules WHERE id=1");
        if (!q.ReadRow() || q.ColumnText(0) is not ("0" or "1"))
            throw new InvalidOperationException("无法读取积分规则。");
        var rules = new PointRules
        {
            ByValue = false,
            Enabled = q.ColumnInt64(0) == 1,
            Troops = PointRules.Number(q.ColumnText(1)), Gold = PointRules.Number(q.ColumnText(2)),
            Food = PointRules.Number(q.ColumnText(3)), Gift = PointRules.Number(q.ColumnText(4)),
            Soldiers = PointRules.Number(q.ColumnText(5)), Award = PointRules.Number(q.ColumnText(6))
        }.Validate();
        if (HasSlays(db))
        {
            using var slay = db.Prepare("SELECT award FROM slay_rules WHERE id=1");
            if (!slay.ReadRow()) throw new InvalidOperationException("无法读取阵斩规则。");
            rules = rules with { Slay = PointRules.Number(slay.ColumnText(0)) };
        }
        // Old ledgers did not have a separate gift switch. Reading never migrates them.
        if (db.ScalarLong("SELECT count(*) FROM sqlite_master WHERE type='table' AND name='gift_switch'") != 0)
        {
            using var gift = db.Prepare("SELECT enabled FROM gift_switch WHERE id=1");
            if (!gift.ReadRow() || gift.ColumnText(0) is not ("0" or "1"))
                throw new InvalidOperationException("无法读取礼物积分开关。");
            rules = rules with { GiftEnabled = gift.ColumnInt64(0) == 1 };
        }
        if (version == 1) return rules;
        using var rates = db.Prepare("SELECT by_value,douyin_coins,douyin_award,bili_coins,bili_award FROM gift_rules WHERE id=1");
        if (!rates.ReadRow() || rates.ColumnText(0) is not ("0" or "1"))
            throw new InvalidOperationException("无法读取礼物兑换规则。");
        return (rules with
        {
            ByValue = rates.ColumnInt64(0) == 1,
            DouyinCoins = PointRules.Number(rates.ColumnText(1)), DouyinAward = PointRules.Number(rates.ColumnText(2)),
            BiliCoins = PointRules.Number(rates.ColumnText(3)), BiliAward = PointRules.Number(rates.ColumnText(4))
        }).Validate();
    }

    public PointRules Settings()
    {
        if (!Exists()) return new();
        using var db = new SqliteConnection(FilePath, true);
        return Rules(db);
    }

    public void Save(PointRules rules)
    {
        rules.Validate();
        bool create = !Exists();
        if (create) Directory.CreateDirectory(directory);
        using var db = new SqliteConnection(FilePath);
        db.Exec("BEGIN IMMEDIATE");
        if (create) db.Exec(Schema);
        else
        {
            var before = Rules(db);
            if ((before.Enabled != rules.Enabled || (before.Slay == 0) != (rules.Slay == 0)) && HasSlays(db))
                db.Exec("DELETE FROM slay_progress");
            // An inactive period cannot be attributed to an active viewer.
            if (before.Enabled != rules.Enabled || (before.Award == 0) != (rules.Award == 0))
            {
                db.Exec("UPDATE bindings SET cursor=-1");
                if (db.ScalarLong("PRAGMA user_version") >= 3)
                    db.Exec("UPDATE permanent_progress SET paused=1");
            }
        }
        Run(db, """
            INSERT INTO rules(id,enabled,troops,gold,food,gift,soldiers,award) VALUES(1,?,?,?,?,?,?,?)
            ON CONFLICT(id) DO UPDATE SET enabled=excluded.enabled,troops=excluded.troops,gold=excluded.gold,
                food=excluded.food,gift=excluded.gift,soldiers=excluded.soldiers,award=excluded.award
            """, rules.Enabled, rules.Troops, rules.Gold, rules.Food, rules.Gift, rules.Soldiers, rules.Award);
        // A v1 ledger stays byte-identical until the operator explicitly saves.
        // Both the extension tables and the version change roll back if validation fails.
        if (db.ScalarLong("PRAGMA user_version") == 1) db.Exec(ValueSchema);
        Run(db, """
            INSERT INTO gift_rules(id,by_value,douyin_coins,douyin_award,bili_coins,bili_award) VALUES(1,?,?,?,?,?)
            ON CONFLICT(id) DO UPDATE SET by_value=excluded.by_value,douyin_coins=excluded.douyin_coins,
                douyin_award=excluded.douyin_award,bili_coins=excluded.bili_coins,bili_award=excluded.bili_award
            """, rules.ByValue, rules.DouyinCoins, rules.DouyinAward, rules.BiliCoins, rules.BiliAward);
        db.Exec("CREATE TABLE IF NOT EXISTS gift_switch(id INTEGER PRIMARY KEY CHECK(id=1),enabled INTEGER NOT NULL CHECK(enabled IN (0,1)))");
        Run(db, "INSERT INTO gift_switch(id,enabled) VALUES(1,?) ON CONFLICT(id) DO UPDATE SET enabled=excluded.enabled",
            rules.GiftEnabled);
        if (!HasSlays(db)) db.Exec(SlaySchema);
        Run(db, "INSERT OR REPLACE INTO slay_rules(id, award) VALUES(1,?)", rules.Slay);
        if (Rules(db) != rules) throw new InvalidOperationException("积分规则回读失败。");
        db.Exec("COMMIT");
    }

    private static long Funds(SqliteConnection db, string uid) =>
        Scalar(db, "SELECT coalesce(sum(delta),0) FROM ledger WHERE uid=?", OwnerKey(db, uid));

    private static void Track(SqliteConnection db, Viewer viewer) =>
        Run(db, "INSERT OR IGNORE INTO users VALUES(?,?)", viewer.Key, viewer.Name);

    private static void Identify(SqliteConnection db, Viewer viewer)
    {
        if (viewer.HasVisibleName)
            Run(db, "INSERT INTO users VALUES(?,?) ON CONFLICT(uid) DO UPDATE SET nick=excluded.nick", viewer.Key, viewer.Name);
        else
            Track(db, viewer with { Name = string.IsNullOrWhiteSpace(viewer.Name) ? "匿名用户" : viewer.Name });
    }

    public bool Remember(Viewer viewer, bool refreshName = true) => Write(db =>
    {
        if (!Rules(db).Enabled || IsBlocked(db, viewer.Key)) return false;
        if (refreshName) Identify(db, viewer);
        else Track(db, viewer with { Name = string.IsNullOrWhiteSpace(viewer.Name) ? "匿名用户" : viewer.Name });
        return true;
    });

    public long Balance(Viewer viewer)
    {
        if (!Exists()) return 0;
        using var db = new SqliteConnection(FilePath, true);
        db.Exec("PRAGMA busy_timeout=1000");
        db.Exec("BEGIN");
        return IsBlocked(db, viewer.Key) ? 0 : Funds(db, viewer.Key);
    }

    private static long Post(SqliteConnection db, string uid, long delta, string reason, bool pending = false)
    {
        string owner = OwnerKey(db, uid);
        if (owner != uid) reason = "副账号 · " + reason;
        Run(db, "INSERT INTO ledger(uid,delta,reason,pending,stamp) VALUES(?,?,?,?,?)", owner, delta, reason, pending,
            DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        var balance = Funds(db, uid);
        if (balance < 0) throw new InvalidOperationException("余额不足，未扣分。");
        return balance;
    }

    public long Adjust(Viewer viewer, int delta, string note, PointAccount? expected = null) => Write(db =>
    {
        CheckSelection(db, viewer, expected, false);
        if (delta is < -1000000 or 0 or > 1000000 || note.Length > 100)
            throw new InvalidOperationException("手动调整请填写 1 至 1000000 的整数，备注最多 100 字。");
        Track(db, viewer);
        return Post(db, viewer.Key, delta, "手动调整 " + note.Trim());
    });

    public void ClearBalance(Viewer viewer, PointAccount expected) => Write(db =>
    {
        ArgumentNullException.ThrowIfNull(expected);
        CheckSelection(db, viewer, expected, false);
        string owner = OwnerKey(db, viewer.Key);
        long balance;
        using (var wallet = Query(db, """
            SELECT coalesce(sum(delta),0),coalesce(max(id),0),coalesce(max(pending),0)
            FROM ledger WHERE uid=?
            """, owner))
        {
            if (!wallet.ReadRow()) throw new InvalidOperationException("无法读取积分余额。");
            balance = wallet.ColumnInt64(0);
            if (wallet.ColumnInt64(2) != 0)
                throw new InvalidOperationException("该水友有积分预留待结算，请等结算完成后再清除。");
            if (balance != expected.Balance || wallet.ColumnInt64(1) != expected.LastEntry || expected.Pending)
                throw new InvalidOperationException("积分或结算状态已变化，请刷新名单后重新确认。");
        }
        if (balance > 0) Post(db, viewer.Key, -balance, "清除该水友积分");
        return true;
    });

    private const string DeleteUserReason = "删除用户";
    private const string BlockUserReason = "加入黑名单";

    public void DeleteUser(Viewer viewer, PointAccount expected) => Write(db =>
    {
        RemoveUser(db, viewer, expected, DeleteUserReason);
        return true;
    });

    public void BlockUser(Viewer viewer, PointAccount expected) => Write(db =>
    {
        RemoveUser(db, viewer, expected, BlockUserReason);
        db.Exec("CREATE TABLE IF NOT EXISTS blocked_users(uid TEXT PRIMARY KEY,nick TEXT NOT NULL)");
        Run(db, "INSERT INTO blocked_users VALUES(?,?)", viewer.Key, viewer.Name);
        return true;
    });

    public IReadOnlyList<Viewer> BlockedUsers()
    {
        if (!Exists()) return [];
        using var db = new SqliteConnection(FilePath, true);
        db.Exec("PRAGMA busy_timeout=1000; BEGIN");
        if (!HasBlockedUsers(db)) return [];
        using var rows = db.Prepare("SELECT uid,nick FROM blocked_users ORDER BY nick,uid");
        List<Viewer> blocked = [];
        while (rows.ReadRow()) blocked.Add(ReadViewer(rows.ColumnText(0), rows.ColumnText(1)));
        return blocked;
    }

    public void UnblockUser(Viewer viewer) => Write(db =>
    {
        if (!HasBlockedUsers(db))
            throw new InvalidOperationException("该账号已移出黑名单。");
        Run(db, "DELETE FROM blocked_users WHERE uid=?", viewer.Key);
        return true;
    });

    public bool IsBlocked(Viewer viewer)
    {
        if (!viewer.Identified || !Exists()) return false;
        using var db = new SqliteConnection(FilePath, true);
        db.Exec("PRAGMA busy_timeout=1000; BEGIN");
        return IsBlocked(db, viewer.Key);
    }

    private static bool HasBlockedUsers(SqliteConnection db) =>
        Scalar(db, "SELECT count(*) FROM sqlite_master WHERE type='table' AND name='blocked_users'") != 0;

    private static bool IsBlocked(SqliteConnection db, string uid) =>
        HasBlockedUsers(db) && Scalar(db, "SELECT EXISTS(SELECT 1 FROM blocked_users WHERE uid=?)", uid) != 0;

    private static bool AwaitsRegistration(SqliteConnection db, string uid) =>
        Scalar(db, """
            SELECT EXISTS(SELECT 1 FROM exclusions WHERE uid=?)
            AND NOT EXISTS(SELECT 1 FROM users WHERE uid=?)
            """, uid, uid) != 0;

    private static PointAccount RequireCurrentUser(SqliteConnection db, Viewer viewer, PointAccount expected)
    {
        ArgumentNullException.ThrowIfNull(expected);
        string key = viewer.Key;
        var current = Accounts(db).SingleOrDefault(account => account.Viewer.Key == key);
        if (current != expected)
            throw new InvalidOperationException("账号、积分或武将绑定已变化，请刷新名单后重新确认。");
        string owner = OwnerKey(db, key);
        if (current.Pending || HasUnfinishedQuizPurchase(db, owner))
            throw new InvalidOperationException("此用户有积分消费或退款待结算，请结算后再删除。");

        return current;
    }

    private static void RemoveUser(SqliteConnection db, Viewer viewer, PointAccount expected, string reason)
    {
        var current = RequireCurrentUser(db, viewer, expected);
        string key = viewer.Key;
        if (current.Partner is not null) DetachUser(db, key, current);
        Post(db, key, -Funds(db, key), reason);
        long version = db.ScalarLong("PRAGMA user_version");
        if (version >= 2) Run(db, "DELETE FROM gift_remainders WHERE uid=?", key);
        if (version >= 3) Run(db, "DELETE FROM permanent_progress WHERE uid=?", key);
        ClearSlayProgress(db, key);
        Run(db, "DELETE FROM bindings WHERE uid=?", key);
        Run(db, "INSERT OR IGNORE INTO exclusions VALUES(?)", key);
        Run(db, "DELETE FROM users WHERE uid=?", key);
    }

    private static void DetachUser(SqliteConnection db, string key, PointAccount account)
    {
        if (account.Partner is not { } partner)
            throw new InvalidOperationException("该用户没有关联账号。");
        string survivor = partner.Key;
        string owner = account.IsSecondary ? survivor : key;
        string secondary = account.IsSecondary ? key : survivor;
        Run(db, "DELETE FROM account_links WHERE main=? AND secondary=?", owner, secondary);
        if (Funds(db, secondary) != 0)
            throw new InvalidOperationException("关联账号的余额记录异常，无法安全处理。");
        if (account.IsSecondary)
        {
            Run(db, "UPDATE bindings SET manual=1 WHERE uid=? AND manual=0", survivor);
            return;
        }

        if (account.Balance > 0) Post(db, survivor, account.Balance, "解除关联 · 保留共用余额");
        // A different nickname must not invalidate an existing automatic binding.
        Run(db, "UPDATE bindings SET uid=?,manual=CASE manual WHEN 0 THEN 1 ELSE manual END WHERE uid=?", survivor, key);
        if (db.ScalarLong("PRAGMA user_version") >= 3)
            Run(db, "UPDATE permanent_progress SET uid=? WHERE uid=?", survivor, key);
        if (HasSlays(db)) Run(db, "UPDATE slay_progress SET uid=? WHERE uid=?", survivor, key);
    }

    public int ClearAllBalances()
    {
        if (!Exists()) return 0;
        return Write(db =>
        {
            if (Scalar(db, "SELECT EXISTS(SELECT 1 FROM ledger WHERE pending=1)") != 0)
                throw new InvalidOperationException("仍有积分预留待结算，请等全部结算完成后再清除。");
            var wallets = Accounts(db).Where(account => !account.IsSecondary && account.Balance > 0).ToArray();
            foreach (var wallet in wallets)
                Post(db, wallet.Viewer.Key, -wallet.Balance, "清除全部积分");

            long version = db.ScalarLong("PRAGMA user_version");
            db.Exec("UPDATE bindings SET remainder=0 WHERE remainder IS NOT 0");
            if (version >= 3)
                db.Exec("UPDATE permanent_progress SET remainder=0 WHERE remainder<>0");
            if (version >= 2)
                db.Exec("UPDATE gift_remainders SET amount=0 WHERE amount<>0");
            return wallets.Length;
        });
    }

    private static long GiftRemainder(SqliteConnection db, string uid) =>
        Scalar(db, "SELECT coalesce(max(amount),0) FROM gift_remainders WHERE uid=?", uid);

    public long Reward(Viewer viewer, string eventId, int count, bool cumulative, long giftValue = 0,
        bool recordOnly = false) => Write(db =>
    {
        var rules = Rules(db);
        if (count is <= 0 or > 1000000 || string.IsNullOrWhiteSpace(eventId) || eventId.Length > 256)
            throw new InvalidOperationException("礼物标识或数量无效。");
        if (!rules.Enabled) return Funds(db, viewer.Key);
        long previous = Scalar(db, "SELECT coalesce(max(quantity),0) FROM gifts WHERE uid=? AND event=?", viewer.Key, eventId);
        if (previous >= count || previous > 0 && !cumulative) return Funds(db, viewer.Key);
        Run(db, "INSERT OR REPLACE INTO gifts VALUES(?,?,?)", viewer.Key, eventId, count);
        if (IsBlocked(db, viewer.Key)) return 0;
        if (recordOnly || AwaitsRegistration(db, viewer.Key)) return Funds(db, viewer.Key);
        Identify(db, viewer);
        // Advance the cumulative count even when rewards are off, without touching carry or ledger.
        if (!rules.GiftEnabled) return Funds(db, viewer.Key);
        long added = count - previous;
        long remainder = rules.ByValue ? GiftRemainder(db, viewer.Key) : 0;
        var (credit, left) = rules.ConvertGift(viewer.Platform, giftValue, count, added, cumulative, remainder);
        if (rules.ByValue && left != remainder)
            Run(db, "INSERT OR REPLACE INTO gift_remainders(uid,amount) VALUES(?,?)", viewer.Key, left);
        if (credit == 0) return Funds(db, viewer.Key);
        long value = cumulative ? giftValue / count * added : giftValue;
        string reason = !rules.ByValue ? $"礼物 × {added}" : viewer.Platform == "bili"
            ? $"礼物 × {added} · 新增 {value / 100m:0.##} 电池 · 每 {rules.BiliCoins} 电池换 {rules.BiliAward} 分"
            : $"礼物 × {added} · 新增 {value} 抖币 · 每 {rules.DouyinCoins} 抖币换 {rules.DouyinAward} 分";
        return Post(db, viewer.Key, credit, reason);
    });

    public PointHold Reserve(Viewer viewer, string resource)
    {
        return Write<PointHold>(db =>
        {
            int cost = Rules(db).Cost(resource);
            if (cost == 0 || !viewer.Identified) return new(0, cost, 0);
            if (IsBlocked(db, viewer.Key)) return new(0, cost, 0);
            long balance = Funds(db, viewer.Key);
            if (balance < cost) return new(0, cost, balance);
            Track(db, viewer);
            string reason = resource switch { "troops" => "加兵", "gold" => "加钱", _ => "加粮" };
            long left = Post(db, viewer.Key, -cost, reason, true);
            return new(db.ScalarLong("SELECT last_insert_rowid()"), cost, left);
        });
    }

    public long Finish(long id, bool written) => Write(db =>
    {
        string uid;
        using (var row = Query(db, "SELECT uid FROM ledger WHERE id=? AND pending=1", id))
        {
            if (!row.ReadRow()) throw new InvalidOperationException("积分预留已结算或不存在。");
            uid = row.ColumnText(0);
        }
        Run(db, written ? "UPDATE ledger SET pending=0 WHERE id=?" :
            "UPDATE ledger SET pending=0,delta=0,reason=reason||'（未扣分）' WHERE id=?", id);
        return Funds(db, uid);
    });

    public IReadOnlyList<PointAccount> Accounts()
    {
        if (!Exists()) return [];
        using var db = new SqliteConnection(FilePath, true);
        db.Exec("PRAGMA busy_timeout=1000");
        db.Exec("BEGIN");
        return Accounts(db);
    }

    public IReadOnlyList<string> History(Viewer viewer)
    {
        using var db = new SqliteConnection(FilePath, true);
        db.Exec("PRAGMA busy_timeout=1000");
        db.Exec("BEGIN");
        string peer = "";
        if (HasLinks(db))
        {
            using var link = Query(db, """
                SELECT CASE WHEN main=?1 THEN secondary ELSE main END FROM account_links WHERE main=?1 OR secondary=?1
                """, viewer.Key);
            if (link.ReadRow()) peer = link.ColumnText(0);
        }
        using var q = Query(db, """
            SELECT id,delta,reason,pending,stamp FROM ledger WHERE uid IN (?,?) ORDER BY pending DESC,id DESC LIMIT 100
            """, viewer.Key, peer);
        List<string> rows = [];
        while (q.ReadRow())
        {
            string state = q.ColumnInt64(3) == 1 ? "【预留待核对】" : "";
            rows.Add($"#{q.ColumnInt64(0)}  {q.ColumnText(4)}    {q.ColumnInt64(1):+0;-0;0}    {state}{q.ColumnText(2)}");
        }
        return rows;
    }
}
