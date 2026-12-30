-- =============================================================================
-- PetelAssistants — MUTAVIM / GY003 / GY019 / GY033 ↔ entitlement matching
-- 1. Allow the new sources on meitar_entitlement_match_processes
-- 2. meitar_entitlement_share_matches: one link per Meitar row × entitlement,
--    with the entitlement's share of hours, positions, and income
-- 3. Map topic 170 to school_help
-- Idempotent — safe to run multiple times.
-- Run after add-meitar-mucarim-entitlement-matches.sql and add-meitar-gy-retrieve.sql
-- =============================================================================

-- ─── 1. Match process sources ────────────────────────────────────────────────
ALTER TABLE assist_schema.meitar_entitlement_match_processes
    DROP CONSTRAINT IF EXISTS meitar_entitlement_match_processes_source_check;

ALTER TABLE assist_schema.meitar_entitlement_match_processes
    ADD CONSTRAINT meitar_entitlement_match_processes_source_check
    CHECK (source IN ('mucarim', 'mutavim', 'gy003', 'gy019', 'gy033'));

-- ─── 2. meitar_entitlement_share_matches ─────────────────────────────────────
-- share_* = full share of the row.
-- allocated_* = change since the previous calculation of the same line and
-- effective month (summable across periods).
CREATE TABLE IF NOT EXISTS assist_schema.meitar_entitlement_share_matches (
    id                  SERIAL PRIMARY KEY,
    entity_id           INTEGER       NOT NULL REFERENCES shared_schema.entities(id) ON DELETE CASCADE,
    meitar_mutavim_id   INTEGER       NULL REFERENCES assist_schema.meitar_mutavim(id) ON DELETE CASCADE,
    meitar_gy003_id     INTEGER       NULL REFERENCES assist_schema.meitar_gy003(id) ON DELETE CASCADE,
    meitar_gy019_id     INTEGER       NULL REFERENCES assist_schema.meitar_gy019(id) ON DELETE CASCADE,
    meitar_gy033_id     INTEGER       NULL REFERENCES assist_schema.meitar_gy033(id) ON DELETE CASCADE,
    entitlement_id      INTEGER       NOT NULL REFERENCES assist_schema.entitlements(id) ON DELETE CASCADE,
    match_process_id    INTEGER       NOT NULL REFERENCES assist_schema.meitar_entitlement_match_processes(id) ON DELETE RESTRICT,
    share_hours         NUMERIC(14,4) NOT NULL DEFAULT 0,
    share_fte           NUMERIC(14,4) NOT NULL DEFAULT 0,
    share_amount        NUMERIC(14,2) NOT NULL DEFAULT 0,
    allocated_hours     NUMERIC(14,4) NOT NULL DEFAULT 0,
    allocated_fte       NUMERIC(14,4) NOT NULL DEFAULT 0,
    allocated_amount    NUMERIC(14,2) NOT NULL DEFAULT 0,
    created_at          TIMESTAMP     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    user_id             INTEGER       NULL REFERENCES assist_schema.users(id) ON DELETE SET NULL,
    updated_at          TIMESTAMP     NOT NULL DEFAULT CURRENT_TIMESTAMP,
    update_user         INTEGER       NULL REFERENCES assist_schema.users(id) ON DELETE SET NULL,
    CONSTRAINT meitar_entitlement_share_matches_one_source_check
        CHECK (num_nonnulls(meitar_mutavim_id, meitar_gy003_id, meitar_gy019_id, meitar_gy033_id) = 1)
);

CREATE UNIQUE INDEX IF NOT EXISTS uq_meitar_share_matches_mutavim
    ON assist_schema.meitar_entitlement_share_matches(meitar_mutavim_id, entitlement_id);
CREATE UNIQUE INDEX IF NOT EXISTS uq_meitar_share_matches_gy003
    ON assist_schema.meitar_entitlement_share_matches(meitar_gy003_id, entitlement_id);
CREATE UNIQUE INDEX IF NOT EXISTS uq_meitar_share_matches_gy019
    ON assist_schema.meitar_entitlement_share_matches(meitar_gy019_id, entitlement_id);
CREATE UNIQUE INDEX IF NOT EXISTS uq_meitar_share_matches_gy033
    ON assist_schema.meitar_entitlement_share_matches(meitar_gy033_id, entitlement_id);
CREATE INDEX IF NOT EXISTS idx_meitar_share_matches_entity
    ON assist_schema.meitar_entitlement_share_matches(entity_id);
CREATE INDEX IF NOT EXISTS idx_meitar_share_matches_entitlement
    ON assist_schema.meitar_entitlement_share_matches(entitlement_id);
CREATE INDEX IF NOT EXISTS idx_meitar_share_matches_process
    ON assist_schema.meitar_entitlement_share_matches(match_process_id);

-- ─── 3. Topic 170 funds school_help (סייעת תגבור מוסדית) ─────────────────────
UPDATE shared_schema.meitar_topics AS topic
SET assistant_type_id = school.id
FROM shared_schema.assistant_types AS school
WHERE school.name = 'school_help'
  AND topic.code = '170'
  AND (topic.assistant_type_id IS NULL OR topic.assistant_type_id <> school.id);
