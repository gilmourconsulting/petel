-- =============================================================================
-- PetelAssistants — municipality override of full-position hours per Hebrew year
-- Shared default remains shared_schema.full_position_hours.
-- Idempotent — safe to run multiple times.
-- =============================================================================

CREATE TABLE IF NOT EXISTS assist_schema.entity_full_position_hours (
    id              SERIAL PRIMARY KEY,
    entity_id       INTEGER NOT NULL REFERENCES shared_schema.entities(id) ON DELETE CASCADE,
    hebrew_year_id  INTEGER NOT NULL REFERENCES shared_schema.hebrew_years(id) ON DELETE CASCADE,
    hours           NUMERIC(8,2) NOT NULL,
    created_at      TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP,
    user_id         INTEGER NULL REFERENCES assist_schema.users(id) ON DELETE SET NULL,
    updated_at      TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP,
    update_user     INTEGER NULL REFERENCES assist_schema.users(id) ON DELETE SET NULL,
    CONSTRAINT entity_full_position_hours_positive CHECK (hours > 0),
    CONSTRAINT entity_full_position_hours_entity_year_unique UNIQUE (entity_id, hebrew_year_id)
);

CREATE INDEX IF NOT EXISTS idx_entity_full_position_hours_entity_id
    ON assist_schema.entity_full_position_hours(entity_id);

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
        'yearmanagement_full_position_hours_save',
        E'\u05e9\u05de\u05d9\u05e8\u05ea \u05e9\u05e2\u05d5\u05ea \u05de\u05e9\u05e8\u05d4 \u05de\u05dc\u05d0\u05d4 \u05dc\u05e8\u05e9\u05d5\u05ea',
        'yearmanagement',
        E'\u05e9\u05de\u05d9\u05e8\u05d4 \u05d0\u05d5 \u05d1\u05d9\u05d8\u05d5\u05dc \u05e9\u05dc \u05e9\u05e2\u05d5\u05ea \u05de\u05e9\u05e8\u05d4 \u05de\u05dc\u05d0\u05d4 \u05dc\u05e8\u05e9\u05d5\u05ea \u05d1\u05e9\u05e0\u05ea \u05dc\u05d9\u05de\u05d5\u05d3\u05d9\u05dd',
        v_button_type_id
    )
    ON CONFLICT (name) DO NOTHING;

    SELECT id INTO v_action_id
    FROM shared_schema.actions
    WHERE name = 'yearmanagement_full_position_hours_save';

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
END $$;
