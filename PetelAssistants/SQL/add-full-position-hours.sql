-- =============================================================================
-- PetelAssistants — Shared full-position hours (שעות משרה מלאה) per Hebrew year
-- 1. shared_schema.full_position_hours (one row per hebrew_year_id, default 42.5)
-- 2. Seed 42.5 for existing Hebrew years
-- 3. Security action year_elements_full_position_hours_save
-- 4. Entitlement position_percentage becomes a 0–1 ratio (2 decimals)
-- Idempotent — safe to run multiple times.
-- =============================================================================

-- ─── 1. Full-position hours table ─────────────────────────────────────────────
DO $$
BEGIN
    IF NOT EXISTS (
        SELECT FROM pg_tables
        WHERE schemaname = 'shared_schema' AND tablename = 'full_position_hours'
    ) THEN
        CREATE TABLE shared_schema.full_position_hours (
            id              SERIAL PRIMARY KEY,
            hebrew_year_id  INTEGER NOT NULL REFERENCES shared_schema.hebrew_years(id) ON DELETE CASCADE,
            hours           NUMERIC(8,2) NOT NULL DEFAULT 42.5,
            created_at      TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP,
            user_id         INTEGER NULL,
            updated_at      TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP,
            update_user     INTEGER NULL,
            CONSTRAINT full_position_hours_positive CHECK (hours > 0),
            CONSTRAINT full_position_hours_year_unique UNIQUE (hebrew_year_id)
        );

        CREATE INDEX idx_full_position_hours_year
            ON shared_schema.full_position_hours(hebrew_year_id);

        RAISE NOTICE 'Table shared_schema.full_position_hours created';
    ELSE
        RAISE NOTICE 'Table shared_schema.full_position_hours already exists';
    END IF;
END $$;

-- ─── 2. Seed 42.5 for existing Hebrew years ───────────────────────────────────
INSERT INTO shared_schema.full_position_hours (hebrew_year_id, hours)
SELECT y.id, 42.5
FROM shared_schema.hebrew_years y
WHERE NOT EXISTS (
    SELECT 1
    FROM shared_schema.full_position_hours f
    WHERE f.hebrew_year_id = y.id
);

-- ─── 3. Security action ───────────────────────────────────────────────────────
DO $$
DECLARE
    v_button_type_id INTEGER;
    v_action_id      INTEGER;
    v_role_rec       RECORD;
BEGIN
    SELECT id INTO v_button_type_id
    FROM shared_schema.action_types
    WHERE lower(name) IN ('button', 'onclick_button')
    LIMIT 1;

    IF v_button_type_id IS NULL THEN
        RAISE EXCEPTION 'action_types row "button" not found';
    END IF;

    INSERT INTO shared_schema.actions (name, display_name, reference, description, action_type_id)
    VALUES (
        'year_elements_full_position_hours_save',
        E'\u05e9\u05de\u05d9\u05e8\u05ea \u05e9\u05e2\u05d5\u05ea \u05de\u05e9\u05e8\u05d4 \u05de\u05dc\u05d0\u05d4',
        'year_elements',
        E'\u05e9\u05de\u05d9\u05e8\u05ea \u05e9\u05e2\u05d5\u05ea \u05de\u05e9\u05e8\u05d4 \u05de\u05dc\u05d0\u05d4 \u05dc\u05e9\u05e0\u05ea \u05dc\u05d9\u05de\u05d5\u05d3\u05d9\u05dd',
        v_button_type_id
    )
    ON CONFLICT (name) DO NOTHING;

    SELECT id INTO v_action_id
    FROM shared_schema.actions
    WHERE name = 'year_elements_full_position_hours_save';

    IF v_action_id IS NOT NULL THEN
        FOR v_role_rec IN
            SELECT id AS role_id, entity_id
            FROM assist_schema.roles
        LOOP
            INSERT INTO assist_schema.roles_actions (entity_id, role_id, action_id)
            SELECT v_role_rec.entity_id, v_role_rec.role_id, v_action_id
            WHERE NOT EXISTS (
                SELECT 1 FROM assist_schema.roles_actions
                WHERE role_id = v_role_rec.role_id AND action_id = v_action_id
            );
        END LOOP;
    END IF;

    RAISE NOTICE 'Full position hours table and year_elements_full_position_hours_save action seeded';
END $$;

-- ─── 4. Entitlement position_percentage as 0–1 ratio ──────────────────────────
ALTER TABLE assist_schema.entitlements
    DROP CONSTRAINT IF EXISTS entitlements_position_percentage_check;

UPDATE assist_schema.entitlements e
SET position_percentage = ROUND(
    e.hours / COALESCE(
        (SELECT f.hours
         FROM shared_schema.full_position_hours f
         WHERE f.hebrew_year_id = e.hebrew_year_id),
        42.5
    ),
    2
);

ALTER TABLE assist_schema.entitlements
    ADD CONSTRAINT entitlements_position_percentage_check
    CHECK (
        position_percentage IS NULL
        OR position_percentage >= 0
    );
