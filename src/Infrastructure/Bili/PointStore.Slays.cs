using System.Globalization;
using LiKanhaiTools.Native.Records.Capture;

namespace LiKanhaiTools;

internal sealed partial class PointStore
{
    // Orthogonal to gift, permanent binding and account-link migrations. Only a
    // rule save creates these tables. A missing extension never enables backfill.
    private const string SlaySchema = """
        CREATE TABLE slay_rules(id INTEGER PRIMARY KEY CHECK(id=1),award INTEGER NOT NULL);
        CREATE TABLE slay_progress(uid TEXT NOT NULL,source TEXT NOT NULL,baseline INTEGER NOT NULL,
            cursor INTEGER NOT NULL,paused INTEGER NOT NULL,PRIMARY KEY(uid,source));
        CREATE TABLE slay_victims(source TEXT NOT NULL,target INTEGER NOT NULL,event INTEGER NOT NULL,
            PRIMARY KEY(source,target),UNIQUE(source,event));
        """;

    private sealed record SlayOwner(string Key, string Name, long Baseline, long Cursor);

    private static bool HasSlays(SqliteConnection db) =>
        db.ScalarLong("SELECT count(*) FROM sqlite_master WHERE type='table' AND name='slay_rules'") == 1;

    private static void ClearSlayProgress(SqliteConnection db, string owner)
    {
        if (HasSlays(db)) Run(db, "DELETE FROM slay_progress WHERE uid=?", owner);
    }

    private static void PauseSlays(SqliteConnection db, string owner, string source)
    {
        if (HasSlays(db))
            Run(db, "UPDATE slay_progress SET paused=1 WHERE uid=? AND source=?", owner, source);
    }

    private static long? BattleEnd(SqliteConnection battle, long id)
    {
        // Older battle databases may still support troop damage without duel/death attribution.
        if (battle.ScalarLong("""
            SELECT count(*) FROM pragma_table_info('battle_events')
            WHERE name IN ('id','campaign_id','session_id','observed_at','kind','actor_id','target_id',
                'old_force_id','new_force_id','evidence')
            """) != 10) return null;
        return Scalar(battle, "SELECT coalesce(max(id),0) FROM battle_events WHERE campaign_id=?", id);
    }

    private static void StartSlays(SqliteConnection db, SqliteConnection battle, long id, string source, string owner)
    {
        if (!HasSlays(db) || Rules(db).Slay == 0 || BattleEnd(battle, id) is not long last) return;
        // Keep pending duels and earned progress on an in-place upgrade to permanent binding.
        Run(db, "INSERT OR IGNORE INTO slay_progress VALUES(?,?,?,?,0)", owner, source, last, last);
    }

    private static Dictionary<long, SlayOwner> SlayOwners(SqliteConnection db, SqliteConnection battle,
        long id, string source, long last, IReadOnlyDictionary<string, long> actors)
    {
        Dictionary<long, SlayOwner> active = [];
        using var bindings = Query(db, """
            SELECT b.uid,b.officer,b.name,b.cursor,p.baseline,p.cursor,p.paused,b.manual FROM bindings b
            LEFT JOIN slay_progress p ON p.uid=b.uid AND p.source=b.source WHERE b.source=?
            """, source);
        while (bindings.ReadRow())
        {
            string key = bindings.ColumnText(0);
            long mode = bindings.ColumnInt64(7);
            long actor = mode == 2 ? actors.GetValueOrDefault(key) : bindings.ColumnInt64(1);
            var cursor = bindings.ColumnInt64OrNull(5);
            // Match and ResumePermanent already verified auto and permanent owners.
            string name = bindings.ColumnText(2);
            bool pause = bindings.ColumnInt64(3) == -2 || cursor > last ||
                mode == 1 && !SameOfficer(battle, id, actor, name);
            if (pause || cursor == null || bindings.ColumnInt64(6) != 0)
            {
                long mark = Math.Max(last, cursor ?? 0);
                if (!pause || cursor != mark || bindings.ColumnInt64(6) == 0)
                    Run(db, "INSERT OR REPLACE INTO slay_progress VALUES(?,?,?,?,?)", key, source, mark, mark, pause);
                continue;
            }
            active.Add(actor, new(key, name, bindings.ColumnInt64(4), cursor.Value));
        }
        return active;
    }

    private static bool Moment(string value, out DateTimeOffset stamp) =>
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out stamp);

    // Mirror the evidence that SettledHostilities can verify from persisted rows.
    // A plain duel win or a log fallback is not proof that the loser was slain.
    private static bool ConfirmDuel(SqliteConnection battle, long id, long session, long actor, long victim,
        DateTimeOffset death, long baseline)
    {
        using var fights = Query(battle, """
            SELECT id,actor_id,observed_at FROM battle_events
            WHERE campaign_id=? AND session_id=? AND kind='duel' AND target_id=?
                AND evidence='duel_result_flags_and_hp_hook'
            """, id, session, victim);
        DateTimeOffset? duel = null;
        while (fights.ReadRow())
        {
            if (!Moment(fights.ColumnText(2), out var at)) continue;
            if ((death - at).TotalSeconds is < 0 or > 30) continue;
            if (duel != null || fights.ColumnInt64(0) <= baseline || fights.ColumnInt64(1) != actor) return false;
            duel = at;
        }
        if (duel == null) return false;
        if (battle.ScalarLong("""
            SELECT count(*) FROM pragma_table_info('possible_save_boundaries')
            WHERE name IN ('campaign_id','session_id','observed_at')
            """) != 3) return true;
        using var boundaries = Query(battle, """
            SELECT observed_at FROM possible_save_boundaries WHERE campaign_id=? AND session_id=?
            """, id, session);
        while (boundaries.ReadRow())
            if (Moment(boundaries.ColumnText(0), out var mark) && duel < mark && mark <= death) return false;
        return true;
    }

    private static void AwardSlays(SqliteConnection db, SqliteConnection battle, long id, string source, int award,
        HashSet<string> awarded, IReadOnlyDictionary<string, long> actors)
    {
        if (BattleEnd(battle, id) is not long last)
        {
            Run(db, "DELETE FROM slay_progress WHERE source=?", source);
            return;
        }
        var owners = SlayOwners(db, battle, id, source, last, actors);
        if (owners.Count == 0) return;
        long start = owners.Values.Min(owner => owner.Cursor);
        if (start >= last) return;
        var now = DateTimeOffset.UtcNow;
        long through = last;
        using var deaths = Query(battle, """
            SELECT id,session_id,observed_at,actor_id,target_id,old_force_id,new_force_id,evidence
            FROM battle_events WHERE campaign_id=? AND kind='death' AND id>? ORDER BY id
            """, id, start);
        while (deaths.ReadRow())
        {
            long row = deaths.ColumnInt64(0);
            if (!Moment(deaths.ColumnText(2), out var death) || death > now.AddMinutes(1)) continue;
            // The recorder corrects the same row in place. Keep it eligible for
            // re-reading without blocking unrelated mature events later in the stream.
            if ((now - death).TotalSeconds <= 15)
            {
                through = Math.Min(through, row - 1);
                continue;
            }
            long session = deaths.ColumnInt64(1), actor = deaths.ColumnInt64(3), victim = deaths.ColumnInt64(4);
            long oldForce = deaths.ColumnInt64(5), newForce = deaths.ColumnInt64(6);
            if (session <= 0 || victim <= 0 || actor <= 0 || actor == victim ||
                oldForce <= 0 || newForce <= 0 || oldForce == newForce ||
                !owners.TryGetValue(actor, out var owner) || row <= owner.Cursor ||
                !PointRules.ExplicitSlay(deaths.ColumnText(7), actor) ||
                !ConfirmDuel(battle, id, session, actor, victim, death, owner.Baseline)) continue;
            // Even a duplicate of a pre-binding/disabled-period death cannot earn points.
            if (Scalar(battle, """
                SELECT count(*) FROM battle_events WHERE campaign_id=? AND kind='death' AND target_id=? AND id<?
                """, id, victim, row) != 0) continue;
            Run(db, "INSERT OR IGNORE INTO slay_victims VALUES(?,?,?)", source, victim, row);
            if (db.ScalarLong("SELECT changes()") == 0) continue;
            using var person = Query(battle, """
                SELECT name FROM entities WHERE campaign_id=? AND kind='person' AND entity_id=?
                """, id, victim);
            string name = person.ReadRow() ? person.ColumnText(0) : "";
            if (string.IsNullOrWhiteSpace(name) || person.ReadRow()) name = $"#{victim}";
            Post(db, owner.Key, award, $"阵斩 · {owner.Name} 斩杀 {name} · 战绩 #{row}");
            awarded.Add(owner.Key);
        }
        Run(db, "UPDATE slay_progress SET cursor=? WHERE source=? AND paused=0 AND cursor<?", through, source, through);
    }
}
