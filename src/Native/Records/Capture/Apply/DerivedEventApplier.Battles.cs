using System.Globalization;
using System.Text.Json;
using LiKanhaiTools.Native.Records.Capture.Correlators;
using LiKanhaiTools.Native.Records.Engine;

namespace LiKanhaiTools.Native.Records.Capture.Apply;

internal sealed partial class DerivedEventApplier
{
    private static void ApplyOne(SqliteConnection db, long campaignId, long sessionId, DerivedEvent item)
    {
        switch (item.Kind)
        {
            case DerivedEventKind.CityOwnerChanged:
                ApplyCityOwnerChanged(db, campaignId, sessionId, item);
                break;
            case DerivedEventKind.CityFall:
                ApplyCityFall(db, campaignId, sessionId, item);
                break;
            case DerivedEventKind.ForceFall:
                using (var insert = db.Prepare("""
                    INSERT INTO battle_events(campaign_id,session_id,observed_at,kind,actor_id,city_id,old_force_id,new_force_id,evidence)
                    SELECT ?1,?2,?3,'force_fall',?4,?5,?6,?7,?8 WHERE NOT EXISTS
                    (SELECT 1 FROM battle_events WHERE campaign_id=?1 AND session_id=?2 AND kind='force_fall'
                        AND (evidence=?8 OR (old_force_id=?6 AND ABS(julianday(observed_at)-julianday(?3))*86400 <= 15)))
                    """))
                {
                    insert.Bind(1, campaignId);
                    insert.Bind(2, sessionId);
                    insert.Bind(3, Timestamp(item.ObservedAt));
                    insert.BindNullable(4, item.ActorId);
                    insert.BindNullable(5, item.CityId);
                    insert.BindNullable(6, item.OldForceId);
                    insert.BindNullable(7, item.NewForceId);
                    insert.BindNullable(8, item.Evidence);
                    insert.Execute();
                }
                break;
            case DerivedEventKind.Death:
                ApplyDeath(db, campaignId, sessionId, item);
                break;
            case DerivedEventKind.Capture:
                ApplyCapture(db, campaignId, sessionId, item);
                break;
            case DerivedEventKind.BattleParticipant:
                ApplyParticipant(db, campaignId, item);
                break;
            case DerivedEventKind.BattleUnit:
                ApplyBattleUnit(db, campaignId, item);
                break;
            case DerivedEventKind.SiegeCapture:
                ApplySiegeCapture(db, campaignId, item);
                break;
            case DerivedEventKind.CaptureHookLink:
                ApplyCaptureHookLink(db, campaignId, item);
                break;
            default:
                ApplyRosterOrDamage(db, campaignId, sessionId, item);
                break;
        }
    }

    private static void ApplyRosterOrDamage(SqliteConnection db, long campaignId, long sessionId, DerivedEvent item)
    {
        switch (item.Kind)
        {
            case DerivedEventKind.SiegeDamageObservation:
                ApplySiegeDamage(db, campaignId, sessionId, item);
                break;
            case DerivedEventKind.ForceRoster:
                ApplyForceRoster(db, campaignId, item);
                break;
            case DerivedEventKind.ForceRulerChange:
                ApplyForceRulerChange(db, campaignId, item);
                break;
            case DerivedEventKind.ForceTitle:
                ApplyForceTitle(db, campaignId, item);
                break;
            case DerivedEventKind.PersonForce:
                ApplyPersonForce(db, campaignId, item);
                break;
            case DerivedEventKind.PersonStatus:
                ApplyPersonStatus(db, campaignId, item);
                break;
            case DerivedEventKind.PersonForceChanged:
                ApplyPersonForceChanged(db, campaignId, item);
                break;
            case DerivedEventKind.CityCurrentForce:
                ApplyCityCurrentForce(db, campaignId, item);
                break;
            default:
                throw new InvalidOperationException($"未知派生事件类型：{item.Kind}");
        }
    }

    private static void ApplyCityOwnerChanged(SqliteConnection db, long campaignId, long sessionId, DerivedEvent e)
    {
        using var insert = db.Prepare("""
            INSERT OR IGNORE INTO events(campaign_id,session_id,observed_at,kind,certainty,
                city_id,old_force_id,new_force_id,details_json,source_key)
            VALUES (?1,?2,?3,'city_owner_changed',?4,?5,?6,?7,?8,?9)
            """);
        insert.Bind(1, campaignId);
        insert.Bind(2, e.SessionId ?? sessionId);
        insert.Bind(3, Timestamp(e.ObservedAt));
        insert.Bind(4, e.Certainty ?? "event_hook");
        insert.Bind(5, e.CityId ?? throw Missing(e, "CityId"));
        insert.BindNullable(6, e.OldForceId);
        insert.Bind(7, e.NewForceId ?? throw Missing(e, "NewForceId"));
        insert.Bind(8, e.DetailsJson ?? "{}");
        insert.Bind(9, e.SourceKey ?? throw Missing(e, "SourceKey"));
        insert.Execute();
    }

    private static void ApplyCityFall(SqliteConnection db, long campaignId, long sessionId, DerivedEvent e)
    {
        long? sourceStateId = e.SourceStateEventId ?? e.OwnerEventId;
        if (e.Action == DerivedAction.Update)
        {
            UpdateCityFall(db, e, sourceStateId);
            return;
        }
        using var insert = db.Prepare("""
            INSERT OR IGNORE INTO battle_events(campaign_id,session_id,observed_at,kind,city_id,actor_id,
                old_force_id,new_force_id,evidence,source_state_event_id)
            VALUES (?1,?2,?3,'city_fall',?4,?5,?6,?7,?8,?9)
            """);
        insert.Bind(1, campaignId);
        insert.Bind(2, e.SessionId ?? sessionId);
        insert.Bind(3, Timestamp(e.ObservedAt));
        insert.Bind(4, e.CityId ?? throw Missing(e, "CityId"));
        insert.BindNullable(5, e.ActorId);
        insert.BindNullable(6, e.OldForceId);
        insert.Bind(7, e.NewForceId ?? throw Missing(e, "NewForceId"));
        insert.Bind(8, e.Evidence ?? "city_state_plus_named_suppression_log");
        insert.Bind(9, sourceStateId ?? throw Missing(e, "SourceStateEventId"));
        insert.Execute();
    }

    private static void UpdateCityFall(SqliteConnection db, DerivedEvent e, long? sourceStateId)
    {
        using var update = db.Prepare("""
            UPDATE battle_events SET observed_at=?1, actor_id=COALESCE(actor_id,?2),
                old_force_id=COALESCE(?3,old_force_id), evidence=?4, source_state_event_id=?5
            WHERE id=?6
            """);
        update.Bind(1, Timestamp(e.ObservedAt));
        update.BindNullable(2, e.ActorId);
        update.BindNullable(3, e.OldForceId);
        update.Bind(4, e.Evidence ?? "city_state_plus_named_suppression_log");
        update.Bind(5, sourceStateId ?? throw Missing(e, "SourceStateEventId"));
        update.Bind(6, e.TargetRowId ?? throw Missing(e, "TargetRowId"));
        update.Execute();
    }

    private static void ApplyDeath(SqliteConnection db, long campaignId, long sessionId, DerivedEvent e)
    {
        if (e.Action == DerivedAction.Update && e.TargetRowId is long targetId)
        {
            using var update = db.Prepare(
                "UPDATE battle_events SET evidence=?1, new_force_id=?2, actor_id=?3 WHERE id=?4");
            update.Bind(1, e.Evidence ?? "status_9_changed_to_dead");
            update.BindNullable(2, e.NewForceId);
            update.BindNullable(3, e.ActorId);
            update.Bind(4, targetId);
            update.Execute();
            return;
        }
        int personId = e.PersonId ?? e.TargetId ?? throw Missing(e, "PersonId");
        using var insert = db.Prepare("""
            INSERT INTO battle_events(campaign_id,session_id,observed_at,kind,actor_id,target_id,
                old_force_id,new_force_id,evidence,source_state_event_id)
            SELECT ?1,?2,?3,'death',?4,?5,?6,?7,?8,NULL
            WHERE NOT EXISTS (SELECT 1 FROM battle_events b WHERE campaign_id=?1 AND session_id=?2
                AND kind='death' AND target_id=?5 AND NOT EXISTS
                (SELECT 1 FROM possible_save_boundaries s WHERE s.campaign_id=?1 AND s.session_id=?2
                    AND julianday(s.observed_at)>julianday(b.observed_at)))
            """);
        insert.Bind(1, campaignId);
        insert.Bind(2, e.SessionId ?? sessionId);
        insert.Bind(3, Timestamp(e.ObservedAt));
        insert.BindNullable(4, e.ActorId);
        insert.Bind(5, personId);
        insert.BindNullable(6, e.OldForceId);
        insert.BindNullable(7, e.NewForceId);
        insert.Bind(8, e.Evidence ?? "status_9_changed_to_dead");
        insert.Execute();
    }

    private static void ApplyCapture(SqliteConnection db, long campaignId, long sessionId, DerivedEvent e)
    {
        if (e.Action == DerivedAction.Update && e.TargetRowId is long targetId)
        {
            using var update = db.Prepare("""
                UPDATE battle_events SET actor_id=COALESCE(actor_id,?1), evidence=?2
                WHERE id=?3
                """);
            update.Bind(1, e.ActorId ?? throw Missing(e, "ActorId"));
            update.Bind(2, e.Evidence ?? "capture_hook");
            update.Bind(3, targetId);
            update.Execute();
            return;
        }
        int target = e.TargetId ?? e.PersonId ?? throw Missing(e, "TargetId");
        using var insert = db.Prepare("""
            INSERT OR IGNORE INTO battle_events(campaign_id,session_id,observed_at,kind,city_id,target_id,
                actor_id,old_force_id,new_force_id,evidence,source_state_event_id)
            VALUES (?1,?2,?3,'capture',NULL,?4,?5,?6,?7,?8,?9)
            """);
        insert.Bind(1, campaignId);
        insert.Bind(2, e.SessionId ?? sessionId);
        insert.Bind(3, Timestamp(e.ObservedAt));
        insert.Bind(4, target);
        insert.BindNullable(5, e.ActorId);
        insert.BindNullable(6, e.OldForceId);
        insert.BindNullable(7, e.NewForceId);
        insert.Bind(8, e.Evidence ?? "person_entered_prisoner_status_captor_unknown");
        insert.Bind(9, e.SourceStateEventId ?? throw Missing(e, "SourceStateEventId"));
        insert.Execute();
    }

    private static void ApplyParticipant(SqliteConnection db, long campaignId, DerivedEvent e)
    {
        long battleId = ResolveBattleId(db, campaignId, e);
        using var insert = db.Prepare("""
            INSERT OR IGNORE INTO battle_participants(battle_event_id,person_id,role,source_log_id)
            VALUES (?1,?2,?3,?4)
            """);
        insert.Bind(1, battleId);
        insert.Bind(2, e.PersonId ?? throw Missing(e, "PersonId"));
        insert.Bind(3, e.Role ?? throw Missing(e, "Role"));
        insert.BindNullable(4, e.SourceLogId);
        insert.Execute();
    }

    private static void ApplyBattleUnit(SqliteConnection db, long campaignId, DerivedEvent e)
    {
        long battleId = ResolveBattleId(db, campaignId, e);
        using var insert = db.Prepare("""
            INSERT OR IGNORE INTO battle_units(battle_event_id,unit_slot,leader_id,role,source_observation_id)
            VALUES (?1,?2,?3,?4,?5)
            """);
        insert.Bind(1, battleId);
        insert.Bind(2, e.UnitSlot ?? throw Missing(e, "UnitSlot"));
        insert.Bind(3, e.PersonId ?? throw Missing(e, "PersonId"));
        insert.Bind(4, e.Role ?? throw Missing(e, "Role"));
        insert.Bind(5, e.SourceObservationId ?? throw Missing(e, "SourceObservationId"));
        insert.Execute();
    }

    private static long ResolveBattleId(SqliteConnection db, long campaignId, DerivedEvent e)
    {
        if (e.TargetRowId is long rowId) return rowId;
        long? owner = e.BattleOwnerStateEventId ?? e.SourceStateEventId;
        if (owner is not long ownerId)
            throw new InvalidOperationException($"派生 {e.Kind} 缺少所属城陷事件 id：{e.SourceKey}");
        using var statement = db.Prepare(
            "SELECT id FROM battle_events WHERE campaign_id=?1 AND source_state_event_id=?2 " +
            "ORDER BY id LIMIT 1");
        statement.Bind(1, campaignId);
        statement.Bind(2, ownerId);
        return statement.ReadInt64() ??
            throw new InvalidOperationException($"未找到 source_state_event_id={ownerId} 的城陷战绩行（{e.SourceKey}）");
    }

    private static void ApplySiegeCapture(SqliteConnection db, long campaignId, DerivedEvent e)
    {
        using var insert = db.Prepare("""
            INSERT OR IGNORE INTO siege_captures(campaign_id,owner_event_id,city_id,fall_time,person_id,observed_at)
            VALUES (?1,?2,?3,?4,?5,?6)
            """);
        insert.Bind(1, campaignId);
        insert.Bind(2, e.OwnerEventId ?? throw Missing(e, "OwnerEventId"));
        insert.Bind(3, e.CityId ?? throw Missing(e, "CityId"));
        insert.Bind(4, Timestamp(e.FallTime ?? e.ObservedAt));
        insert.Bind(5, e.PersonId ?? throw Missing(e, "PersonId"));
        insert.Bind(6, Timestamp(e.ObservedAt));
        insert.Execute();
        if (e.TargetRowId is not long captureId) return;
        using var check = db.Prepare("SELECT id FROM battle_events WHERE id=?1 AND campaign_id=?2 " +
                                     "AND kind='capture' AND target_id=?3");
        check.Bind(1, captureId);
        check.Bind(2, campaignId);
        check.Bind(3, e.PersonId ?? throw Missing(e, "PersonId"));
        if (!check.ReadRow()) return;
        using (var unlink = db.Prepare("UPDATE capture_hook_observations SET linked_battle_event_id=NULL " +
                                       "WHERE linked_battle_event_id=?1"))
        {
            unlink.Bind(1, captureId);
            unlink.Execute();
        }
        foreach (string table in new[] { "battle_participants", "battle_units" })
        {
            using var deleteChild = db.Prepare($"DELETE FROM {table} WHERE battle_event_id=?1");
            deleteChild.Bind(1, captureId);
            deleteChild.Execute();
        }
        using var deleteCapture = db.Prepare("DELETE FROM battle_events WHERE id=?1 AND campaign_id=?2 " +
                                            "AND kind='capture' AND target_id=?3");
        deleteCapture.Bind(1, captureId);
        deleteCapture.Bind(2, campaignId);
        deleteCapture.Bind(3, e.PersonId.Value);
        deleteCapture.Execute();
    }

    private static void ApplyCaptureHookLink(SqliteConnection db, long campaignId, DerivedEvent e)
    {
        long? battleId = e.TargetRowId;
        if (battleId is null)
        {
            long? owner = e.SourceStateEventId;
            if (owner is not long ownerId) return;
            using var find = db.Prepare(
                "SELECT id FROM battle_events WHERE campaign_id=?1 AND source_state_event_id=?2 LIMIT 1");
            find.Bind(1, campaignId);
            find.Bind(2, ownerId);
            battleId = find.ReadInt64();
            if (battleId is null) return;
        }
        using var update = db.Prepare(
            "UPDATE capture_hook_observations SET linked_battle_event_id=?1 WHERE id=?2 " +
            "AND campaign_id=?3 AND linked_battle_event_id IS NULL AND EXISTS " +
            "(SELECT 1 FROM battle_events b WHERE b.id=?1 AND b.kind='capture' AND b.campaign_id=?3 " +
            "AND b.session_id=capture_hook_observations.session_id AND b.actor_id=unit_leader_id AND b.target_id=victim_id)");
        update.Bind(1, battleId.Value);
        update.Bind(2, e.CaptureHookObservationId ?? throw Missing(e, "CaptureHookObservationId"));
        update.Bind(3, campaignId);
        update.Execute();
        using var participant = db.Prepare("INSERT OR IGNORE INTO battle_participants(battle_event_id,person_id,role) " +
            "SELECT linked_battle_event_id,unit_leader_id,'captor' FROM capture_hook_observations " +
            "WHERE campaign_id=?1 AND linked_battle_event_id=?2");
        participant.Bind(1, campaignId);
        participant.Bind(2, battleId.Value);
        participant.Execute();
        Probes.ProbeEventWriter.LinkCapturedUnit(db, campaignId, e.CaptureHookObservationId.Value, battleId.Value);
    }

    private static void ApplySiegeDamage(SqliteConnection db, long campaignId, long sessionId, DerivedEvent e)
    {
        if (e.Action == DerivedAction.Update)
        {
            using var update = db.Prepare(
                "UPDATE siege_damage_observations SET attacker_city_id=?1 WHERE id=?2");
            update.Bind(1, e.CityId ?? throw Missing(e, "CityId"));
            update.Bind(2, e.TargetRowId ?? throw Missing(e, "TargetRowId"));
            update.Execute();
            return;
        }
        using var insert = db.Prepare("""
            INSERT OR IGNORE INTO siege_damage_observations(campaign_id,session_id,observed_at,kind,city_id,
                leader_id,damage,attacker_ids,source_key)
            VALUES (?1,?2,?3,?4,?5,?6,?7,?8,?9)
            """);
        insert.Bind(1, campaignId);
        insert.Bind(2, sessionId);
        insert.Bind(3, Timestamp(e.ObservedAt));
        insert.Bind(4, e.DamageKind ?? "soldier");
        insert.Bind(5, e.CityId ?? throw Missing(e, "CityId"));
        insert.Bind(6, e.LeaderId ?? 0);
        insert.BindNullable(7, e.Damage);
        insert.BindNullable(8, e.AttackerIds);
        insert.Bind(9, e.SourceKey ?? throw Missing(e, "SourceKey"));
        insert.Execute();
    }
}
