-- =============================================================================
-- PetelAssistants — Security action for kindergarden_teacher entitlement sync
-- Assumes shared_schema.assistant_types already has name = 'kindergarden_teacher'.
-- Idempotent.
-- =============================================================================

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
        'entitlements_kindergarden_teacher',
        E'\u05e1\u05e0\u05db\u05e8\u05d5\u05df \u05d6\u05db\u05d0\u05d5\u05d9\u05d5\u05ea \u05d2\u05e0\u05e0\u05ea',
        'entitlements',
        E'\u05e1\u05e0\u05db\u05e8\u05d5\u05df \u05d6\u05db\u05d0\u05d5\u05d9\u05d5\u05ea \u05d2\u05e0\u05e0\u05ea \u05dc\u05db\u05dc \u05d2\u05e0\u05d9 \u05d4\u05e9\u05e0\u05d4',
        v_button_type_id
    )
    ON CONFLICT (name) DO NOTHING;

    SELECT id INTO v_action_id
    FROM shared_schema.actions
    WHERE name = 'entitlements_kindergarden_teacher';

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

    RAISE NOTICE 'entitlements_kindergarden_teacher security action seeded';
END $$;

DO $$ BEGIN RAISE NOTICE 'add-kindergarden-teacher-entitlements-action.sql completed'; END $$;
