-- =============================================================================
-- PetelAssistants — Class assistants (סייעות כיתתיות) Excel upload actions
-- Adds:
--   yearmanagement_class_assistants_upload  (year hub)
--   entitlements_class_assistants_upload    (entitlements screen)
-- Idempotent — safe to run multiple times.
-- =============================================================================

DO $$
DECLARE
    v_button_type_id INTEGER;
    v_action_id      INTEGER;
    v_role_rec       RECORD;
    v_action_name    TEXT;
BEGIN
    SELECT id INTO v_button_type_id
    FROM shared_schema.action_types
    WHERE lower(name) IN ('button', 'onclick_button')
    LIMIT 1;

    IF v_button_type_id IS NULL THEN
        RAISE EXCEPTION 'action_types row "button" not found';
    END IF;

    FOREACH v_action_name IN ARRAY ARRAY[
        'yearmanagement_class_assistants_upload',
        'entitlements_class_assistants_upload'
    ]
    LOOP
        INSERT INTO shared_schema.actions (name, display_name, reference, description, action_type_id)
        VALUES (
            v_action_name,
            E'\u05d4\u05e2\u05dc\u05d0\u05ea \u05e1\u05d9\u05d9\u05e2\u05d5\u05ea \u05db\u05d9\u05ea\u05ea\u05d9\u05d5\u05ea',
            CASE
                WHEN v_action_name LIKE 'yearmanagement_%' THEN 'yearmanagement'
                ELSE 'entitlements'
            END,
            CASE
                WHEN v_action_name LIKE 'yearmanagement_%' THEN
                    E'\u05db\u05e4\u05ea\u05d5\u05e8 \u05d4\u05e2\u05dc\u05d0\u05ea \u05e7\u05d5\u05d1\u05e5 \u05e1\u05d9\u05d9\u05e2\u05d5\u05ea \u05db\u05d9\u05ea\u05ea\u05d9\u05d5\u05ea \u05de\u05de\u05e1\u05da \u05e0\u05d9\u05d4\u05d5\u05dc \u05e9\u05e0\u05d4'
                ELSE
                    E'\u05db\u05e4\u05ea\u05d5\u05e8 \u05d4\u05e2\u05dc\u05d0\u05ea \u05e7\u05d5\u05d1\u05e5 \u05e1\u05d9\u05d9\u05e2\u05d5\u05ea \u05db\u05d9\u05ea\u05ea\u05d9\u05d5\u05ea \u05de\u05de\u05e1\u05da \u05d6\u05db\u05d0\u05d5\u05d9\u05d5\u05ea'
            END,
            v_button_type_id
        )
        ON CONFLICT (name) DO NOTHING;

        SELECT id INTO v_action_id
        FROM shared_schema.actions
        WHERE name = v_action_name;

        IF v_action_id IS NOT NULL THEN
            FOR v_role_rec IN
                SELECT id AS role_id, entity_id
                FROM assist_schema.roles
            LOOP
                INSERT INTO assist_schema.roles_actions (entity_id, role_id, action_id)
                SELECT v_role_rec.entity_id, v_role_rec.role_id, v_action_id
                WHERE NOT EXISTS (
                    SELECT 1 FROM assist_schema.roles_actions
                    WHERE entity_id = v_role_rec.entity_id
                      AND role_id = v_role_rec.role_id
                      AND action_id = v_action_id
                );
            END LOOP;
            RAISE NOTICE 'Action % granted to all roles', v_action_name;
        END IF;
    END LOOP;
END $$;
