namespace LiKanhaiTools.Native.Records.Capture;

internal sealed partial class RecordDatabase
{
    private void Migrate()
    {
        MigrateBattleKinds();
        foreach (var (name, ddl) in new (string, string)[]
                 {
                     ("ruler_id", "INTEGER"), ("ruler_name", "TEXT"), ("title", "TEXT"),
                     ("country_name", "TEXT"),
                     ("current_cities", "INTEGER NOT NULL DEFAULT 0"),
                     ("max_cities", "INTEGER NOT NULL DEFAULT 0"),
                     ("destroyed", "INTEGER NOT NULL DEFAULT 0"),
                 })
            EnsureColumn("forces", name, ddl);
        EnsureColumn("person_status", "title_id", "INTEGER");
        EnsureColumn("person_status", "title_name", "TEXT");
        foreach (var (name, ddl) in new (string, string)[]
                 {
                     ("kind", "TEXT NOT NULL DEFAULT 'soldier'"),
                     ("leader_force_id", "INTEGER"), ("city_force_id", "INTEGER"),
                     ("attacker_id", "INTEGER"), ("attacker_city_id", "INTEGER"),
                     ("attacker_ids", "TEXT"), ("attacker_force_id", "INTEGER"),
                 })
            EnsureColumn("siege_damage_observations", name, ddl);
        _db.Exec("""
            CREATE TABLE IF NOT EXISTS force_ruler_changes (
                id INTEGER PRIMARY KEY,
                campaign_id INTEGER NOT NULL,
                force_id INTEGER NOT NULL,
                old_ruler_id INTEGER,
                new_ruler_id INTEGER,
                old_ruler_name TEXT,
                new_ruler_name TEXT,
                observed_at TEXT NOT NULL,
                source_key TEXT NOT NULL UNIQUE
            );
            CREATE INDEX IF NOT EXISTS force_ruler_campaign
                ON force_ruler_changes(campaign_id, force_id, id);
            """);
    }

    private void MigrateBattleKinds()
    {
        // 旧库 battle_events 的 kind CHECK 需要放开（records.py:_migrate_battle_events_kind）。
        string? battleSql = _db.ScalarText("SELECT sql FROM sqlite_master WHERE name='battle_events'");
        if (battleSql is not null && battleSql.Contains("CHECK (kind IN ('city_fall'", StringComparison.Ordinal))
        {
            _db.Exec("""
                BEGIN IMMEDIATE;
                ALTER TABLE battle_events RENAME TO battle_events_old;
                CREATE TABLE battle_events (
                    id INTEGER PRIMARY KEY,
                    campaign_id INTEGER NOT NULL,
                    session_id INTEGER NOT NULL,
                    observed_at TEXT NOT NULL,
                    kind TEXT NOT NULL,
                    city_id INTEGER,
                    actor_id INTEGER,
                    target_id INTEGER,
                    old_force_id INTEGER,
                    new_force_id INTEGER,
                    evidence TEXT NOT NULL,
                    source_state_event_id INTEGER UNIQUE
                );
                INSERT INTO battle_events(id,campaign_id,session_id,observed_at,kind,city_id,actor_id,
                    target_id,old_force_id,new_force_id,evidence,source_state_event_id)
                    SELECT id,campaign_id,session_id,observed_at,kind,city_id,actor_id,target_id,
                    old_force_id,new_force_id,evidence,source_state_event_id FROM battle_events_old;
                DROP TABLE battle_events_old;
                COMMIT;
                """);
        }
    }

    private const string Schema = """
        CREATE TABLE IF NOT EXISTS campaigns (
            id INTEGER PRIMARY KEY,
            name TEXT NOT NULL UNIQUE,
            created_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP
        );
        CREATE TABLE IF NOT EXISTS sessions (
            id INTEGER PRIMARY KEY,
            campaign_id INTEGER NOT NULL,
            pid INTEGER NOT NULL,
            exe_sha256 TEXT NOT NULL,
            started_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP
        );
        CREATE TABLE IF NOT EXISTS possible_save_boundaries (
            id INTEGER PRIMARY KEY,
            campaign_id INTEGER NOT NULL,
            session_id INTEGER NOT NULL,
            observed_at TEXT NOT NULL,
            changed_cities INTEGER NOT NULL,
            changed_people INTEGER NOT NULL,
            before_fingerprint TEXT NOT NULL,
            after_fingerprint TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS entities (
            campaign_id INTEGER NOT NULL,
            kind TEXT NOT NULL CHECK (kind IN ('city', 'person')),
            entity_id INTEGER NOT NULL,
            name TEXT NOT NULL,
            PRIMARY KEY (campaign_id, kind, entity_id)
        );
        CREATE TABLE IF NOT EXISTS events (
            id INTEGER PRIMARY KEY,
            campaign_id INTEGER NOT NULL,
            session_id INTEGER,
            observed_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,
            kind TEXT NOT NULL,
            certainty TEXT NOT NULL CHECK (certainty IN ('state_only', 'event_hook', 'manual')),
            city_id INTEGER,
            person_id INTEGER,
            actor_id INTEGER,
            target_id INTEGER,
            old_force_id INTEGER,
            new_force_id INTEGER,
            old_status INTEGER,
            new_status INTEGER,
            details_json TEXT NOT NULL DEFAULT '{}',
            source_key TEXT,
            UNIQUE(campaign_id, source_key)
        );
        CREATE INDEX IF NOT EXISTS events_campaign_kind ON events(campaign_id, kind, id);
        CREATE INDEX IF NOT EXISTS events_session_kind ON events(session_id, kind, id);
        CREATE INDEX IF NOT EXISTS events_campaign_person ON events(campaign_id, person_id, kind, id);
        CREATE TABLE IF NOT EXISTS log_events (
            id INTEGER PRIMARY KEY,
            campaign_id INTEGER NOT NULL,
            session_id INTEGER NOT NULL,
            observed_at TEXT NOT NULL,
            kind TEXT NOT NULL,
            subject TEXT,
            text TEXT NOT NULL,
            source_log_id INTEGER NOT NULL UNIQUE
        );
        CREATE INDEX IF NOT EXISTS log_events_campaign ON log_events(campaign_id, kind, id);
        CREATE TABLE IF NOT EXISTS game_logs (
            id INTEGER PRIMARY KEY,
            campaign_id INTEGER NOT NULL,
            session_id INTEGER NOT NULL,
            observed_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,
            slot INTEGER NOT NULL,
            first_text TEXT NOT NULL,
            second_text TEXT NOT NULL,
            codes_hex TEXT NOT NULL,
            source_key TEXT NOT NULL UNIQUE
        );
        CREATE INDEX IF NOT EXISTS game_logs_campaign ON game_logs(campaign_id, id);
        CREATE TABLE IF NOT EXISTS unit_observations (
            id INTEGER PRIMARY KEY,
            campaign_id INTEGER NOT NULL,
            session_id INTEGER NOT NULL,
            observed_at TEXT NOT NULL,
            slot INTEGER NOT NULL,
            record_data BLOB,
            source_key TEXT NOT NULL UNIQUE
        );
        CREATE INDEX IF NOT EXISTS unit_observations_session_slot ON unit_observations(session_id, slot, id);
        CREATE TABLE IF NOT EXISTS city_observations (
            id INTEGER PRIMARY KEY,
            campaign_id INTEGER NOT NULL,
            session_id INTEGER NOT NULL,
            observed_at TEXT NOT NULL,
            city_id INTEGER NOT NULL,
            record_data BLOB,
            source_key TEXT NOT NULL UNIQUE
        );
        CREATE INDEX IF NOT EXISTS city_observations_session_city ON city_observations(session_id, city_id, id);
        CREATE TABLE IF NOT EXISTS unit_target_observations (
            id INTEGER PRIMARY KEY,
            campaign_id INTEGER NOT NULL,
            session_id INTEGER NOT NULL,
            observed_at TEXT NOT NULL,
            unit_slot INTEGER NOT NULL,
            leader_id INTEGER NOT NULL,
            target_kind TEXT NOT NULL CHECK (target_kind IN ('city', 'unit')),
            target_id INTEGER NOT NULL,
            target_leader_id INTEGER,
            source_observation_id INTEGER NOT NULL,
            source_key TEXT NOT NULL UNIQUE
        );
        CREATE TABLE IF NOT EXISTS battle_events (
            id INTEGER PRIMARY KEY,
            campaign_id INTEGER NOT NULL,
            session_id INTEGER NOT NULL,
            observed_at TEXT NOT NULL,
            kind TEXT NOT NULL,
            city_id INTEGER,
            actor_id INTEGER,
            target_id INTEGER,
            old_force_id INTEGER,
            new_force_id INTEGER,
            evidence TEXT NOT NULL,
            source_state_event_id INTEGER UNIQUE
        );
        CREATE TABLE IF NOT EXISTS battle_participants (
            battle_event_id INTEGER NOT NULL,
            person_id INTEGER NOT NULL,
            role TEXT NOT NULL,
            source_log_id INTEGER,
            PRIMARY KEY (battle_event_id, person_id, role)
        );
        CREATE TABLE IF NOT EXISTS battle_units (
            battle_event_id INTEGER NOT NULL,
            unit_slot INTEGER NOT NULL,
            leader_id INTEGER NOT NULL,
            role TEXT NOT NULL,
            source_observation_id INTEGER NOT NULL,
            PRIMARY KEY (battle_event_id, unit_slot, role)
        );
        CREATE TABLE IF NOT EXISTS siege_captures (
            campaign_id INTEGER NOT NULL,
            owner_event_id INTEGER NOT NULL,
            city_id INTEGER NOT NULL,
            fall_time TEXT NOT NULL,
            person_id INTEGER NOT NULL,
            observed_at TEXT NOT NULL,
            PRIMARY KEY (campaign_id, owner_event_id, person_id)
        );
        CREATE INDEX IF NOT EXISTS siege_captures_campaign ON siege_captures(campaign_id, owner_event_id);
        CREATE TABLE IF NOT EXISTS capture_hook_observations (
            id INTEGER PRIMARY KEY,
            campaign_id INTEGER NOT NULL,
            session_id INTEGER,
            observed_at TEXT NOT NULL,
            victim_id INTEGER NOT NULL,
            unit_leader_id INTEGER NOT NULL,
            unit_slot INTEGER,
            person_pointer TEXT NOT NULL,
            unit_pointer TEXT NOT NULL,
            pid INTEGER NOT NULL,
            source_key TEXT NOT NULL UNIQUE,
            linked_battle_event_id INTEGER
        );
        CREATE INDEX IF NOT EXISTS battle_events_campaign_kind ON battle_events(campaign_id, kind, id);
        CREATE INDEX IF NOT EXISTS battle_events_campaign_target ON battle_events(campaign_id, kind, target_id, observed_at);
        CREATE INDEX IF NOT EXISTS capture_hook_campaign_victim ON capture_hook_observations(campaign_id, victim_id, observed_at);
        CREATE TABLE IF NOT EXISTS forces (
            campaign_id INTEGER NOT NULL,
            force_id INTEGER NOT NULL,
            name TEXT NOT NULL,
            color INTEGER NOT NULL DEFAULT 0,
            updated_at TEXT NOT NULL,
            destroyed INTEGER NOT NULL DEFAULT 0,
            ruler_id INTEGER,
            ruler_name TEXT,
            title TEXT,
            country_name TEXT,
            current_cities INTEGER NOT NULL DEFAULT 0,
            max_cities INTEGER NOT NULL DEFAULT 0,
            PRIMARY KEY (campaign_id, force_id)
        );
        CREATE TABLE IF NOT EXISTS city_current_force (
            campaign_id INTEGER NOT NULL,
            city_id INTEGER NOT NULL,
            force_id INTEGER NOT NULL,
            updated_at TEXT NOT NULL,
            PRIMARY KEY (campaign_id, city_id)
        );
        CREATE TABLE IF NOT EXISTS person_forces (
            campaign_id INTEGER NOT NULL,
            person_id INTEGER NOT NULL,
            force_id INTEGER NOT NULL,
            updated_at TEXT NOT NULL,
            PRIMARY KEY (campaign_id, person_id)
        );
        CREATE TABLE IF NOT EXISTS person_status (
            campaign_id INTEGER NOT NULL,
            person_id INTEGER NOT NULL,
            status INTEGER NOT NULL,
            force_id INTEGER,
            title_id INTEGER,
            title_name TEXT,
            updated_at TEXT NOT NULL,
            PRIMARY KEY (campaign_id, person_id)
        );
        CREATE TABLE IF NOT EXISTS siege_damage_observations (
            id INTEGER PRIMARY KEY,
            campaign_id INTEGER NOT NULL,
            session_id INTEGER NOT NULL,
            observed_at TEXT NOT NULL,
            kind TEXT NOT NULL DEFAULT 'soldier',
            city_id INTEGER NOT NULL,
            leader_id INTEGER NOT NULL,
            leader_force_id INTEGER,
            city_force_id INTEGER,
            attacker_id INTEGER,
            attacker_city_id INTEGER,
            attacker_ids TEXT,
            alt_leader_id INTEGER,
            person_id INTEGER,
            damage INTEGER,
            source_key TEXT NOT NULL UNIQUE,
            linked_battle_event_id INTEGER
        );
        CREATE INDEX IF NOT EXISTS siege_damage_city_time ON siege_damage_observations(campaign_id, city_id, observed_at);
        CREATE TABLE IF NOT EXISTS duel_hook_observations (
            id INTEGER PRIMARY KEY,
            campaign_id INTEGER NOT NULL,
            session_id INTEGER NOT NULL,
            observed_at TEXT NOT NULL,
            first_id INTEGER NOT NULL,
            second_id INTEGER NOT NULL,
            first_pointer TEXT NOT NULL,
            second_pointer TEXT NOT NULL,
            pid INTEGER NOT NULL,
            source_key TEXT NOT NULL UNIQUE
        );
        CREATE TABLE IF NOT EXISTS duel_resolution_observations (
            id INTEGER PRIMARY KEY,
            campaign_id INTEGER NOT NULL,
            session_id INTEGER NOT NULL,
            observed_at TEXT NOT NULL,
            first_id INTEGER NOT NULL,
            second_id INTEGER NOT NULL,
            winner_id INTEGER,
            loser_id INTEGER,
            first_result INTEGER NOT NULL,
            second_result INTEGER NOT NULL,
            first_hp INTEGER NOT NULL,
            second_hp INTEGER NOT NULL,
            pid INTEGER NOT NULL,
            source_key TEXT NOT NULL UNIQUE,
            linked_battle_event_id INTEGER
        );
        """;
}
