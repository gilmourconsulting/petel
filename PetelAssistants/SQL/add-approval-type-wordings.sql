-- =============================================================================
-- PetelAssistants — Approval type wordings (מיפוי נוסח → סוג סייעת)
-- shared_schema.approval_type_wordings: Ministry wording → assistant type,
-- cancellation flag, and required field keys for approvals upload.
-- Also seeds System Data security actions for the new tab.
-- Idempotent — safe to run multiple times.
-- =============================================================================

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT FROM pg_tables
        WHERE schemaname = 'shared_schema' AND tablename = 'approval_type_wordings'
    ) THEN
        CREATE TABLE shared_schema.approval_type_wordings (
            id                 SERIAL PRIMARY KEY,
            wording            VARCHAR(200) NOT NULL,
            match_mode         VARCHAR(20) NOT NULL DEFAULT 'contains',
            assistant_type_id  INTEGER NOT NULL
                REFERENCES shared_schema.assistant_types(id) ON DELETE RESTRICT,
            is_cancellation    BOOLEAN NOT NULL DEFAULT false,
            required_fields    TEXT NOT NULL DEFAULT '[]',
            excel_label        VARCHAR(150) NULL,
            sort_order         INTEGER NOT NULL DEFAULT 100,
            is_active          BOOLEAN NOT NULL DEFAULT true,
            CONSTRAINT uq_approval_type_wordings_wording UNIQUE (wording),
            CONSTRAINT chk_approval_type_wordings_match_mode
                CHECK (match_mode IN ('contains', 'exact'))
        );
        RAISE NOTICE 'Table shared_schema.approval_type_wordings created';
    ELSE
        RAISE NOTICE 'Table shared_schema.approval_type_wordings already exists';
    END IF;
END $$;

-- Seed current hardcoded markers (skip wording if already present)
DO $$
DECLARE
    v_student_help_id INTEGER;
    v_school_help_id  INTEGER;
BEGIN
    SELECT id INTO v_student_help_id
    FROM shared_schema.assistant_types
    WHERE name = 'student_help'
    LIMIT 1;

    SELECT id INTO v_school_help_id
    FROM shared_schema.assistant_types
    WHERE name = 'school_help'
    LIMIT 1;

    IF v_student_help_id IS NULL OR v_school_help_id IS NULL THEN
        RAISE EXCEPTION 'assistant_types student_help / school_help must exist before seeding wordings';
    END IF;

    -- Cancellation markers (sort 10) — student_help + is_cancellation
    INSERT INTO shared_schema.approval_type_wordings
        (wording, match_mode, assistant_type_id, is_cancellation, required_fields, excel_label, sort_order, is_active)
    SELECT v.wording, v.match_mode, v_student_help_id, true, v.required_fields, v.excel_label, v.sort_order, true
    FROM (VALUES
        (E'\u05d1\u05d9\u05d8\u05d5\u05dc', 'contains', '["pupil_id_number"]',
         E'\u05e1\u05d9\u05d9\u05e2\u05ea \u05ea\u05dc\u05de\u05d9\u05d3 \u05d0\u05d9\u05e9\u05d9\u05ea', 10),
        (E'\u05d1\u05d5\u05d8\u05dc', 'contains', '["pupil_id_number"]',
         E'\u05e1\u05d9\u05d9\u05e2\u05ea \u05ea\u05dc\u05de\u05d9\u05d3 \u05d0\u05d9\u05e9\u05d9\u05ea', 10),
        ('cancel', 'exact', '["pupil_id_number"]',
         E'\u05e1\u05d9\u05d9\u05e2\u05ea \u05ea\u05dc\u05de\u05d9\u05d3 \u05d0\u05d9\u05e9\u05d9\u05ea', 10),
        ('cancelled', 'exact', '["pupil_id_number"]',
         E'\u05e1\u05d9\u05d9\u05e2\u05ea \u05ea\u05dc\u05de\u05d9\u05d3 \u05d0\u05d9\u05e9\u05d9\u05ea', 10)
    ) AS v(wording, match_mode, required_fields, excel_label, sort_order)
    WHERE NOT EXISTS (
        SELECT 1 FROM shared_schema.approval_type_wordings w WHERE w.wording = v.wording
    );

    -- School-help markers (sort 20)
    INSERT INTO shared_schema.approval_type_wordings
        (wording, match_mode, assistant_type_id, is_cancellation, required_fields, excel_label, sort_order, is_active)
    SELECT v.wording, v.match_mode, v_school_help_id, false, v.required_fields, v.excel_label, v.sort_order, true
    FROM (VALUES
        -- Prefer longer phrases (not bare תגבור/מוסד) so personal pages mentioning מוסד stay student_help.
        -- Include feminine "תגבור מוסדית" as used in Ministry titles (אישור הקצאה … תגבור מוסדית).
        (E'\u05ea\u05d2\u05d1\u05d5\u05e8 \u05de\u05d5\u05e1\u05d3\u05d9\u05ea', 'contains',
         '["institution_symbol","hours","start_date","end_date","authority_participation_pct"]',
         E'\u05e1\u05d9\u05d9\u05e2\u05ea \u05ea\u05d2\u05d1\u05d5\u05e8 \u05de\u05d5\u05e1\u05d3\u05d9\u05ea', 20),
        (E'\u05ea\u05d2\u05d1\u05d5\u05e8 \u05de\u05d5\u05e1\u05d3\u05d9', 'contains',
         '["institution_symbol","hours","start_date","end_date","authority_participation_pct"]',
         E'\u05e1\u05d9\u05d9\u05e2\u05ea \u05ea\u05d2\u05d1\u05d5\u05e8 \u05de\u05d5\u05e1\u05d3\u05d9\u05ea', 20),
        (E'\u05ea\u05d2\u05d1\u05d5\u05e8 \u05de\u05d5\u05e1\u05d3', 'contains',
         '["institution_symbol","hours","start_date","end_date","authority_participation_pct"]',
         E'\u05e1\u05d9\u05d9\u05e2\u05ea \u05ea\u05d2\u05d1\u05d5\u05e8 \u05de\u05d5\u05e1\u05d3\u05d9\u05ea', 20),
        (E'\u05e1\u05d9\u05d9\u05e2\u05ea \u05ea\u05d2\u05d1\u05d5\u05e8 \u05de\u05d5\u05e1\u05d3\u05d9\u05ea', 'contains',
         '["institution_symbol","hours","start_date","end_date","authority_participation_pct"]',
         E'\u05e1\u05d9\u05d9\u05e2\u05ea \u05ea\u05d2\u05d1\u05d5\u05e8 \u05de\u05d5\u05e1\u05d3\u05d9\u05ea', 20),
        ('school_help', 'exact',
         '["institution_symbol","hours","start_date","end_date","authority_participation_pct"]',
         E'\u05e1\u05d9\u05d9\u05e2\u05ea \u05ea\u05d2\u05d1\u05d5\u05e8 \u05de\u05d5\u05e1\u05d3\u05d9\u05ea', 20)
    ) AS v(wording, match_mode, required_fields, excel_label, sort_order)
    WHERE NOT EXISTS (
        SELECT 1 FROM shared_schema.approval_type_wordings w WHERE w.wording = v.wording
    );

    -- Personal approval labels (sort 30)
    -- Ministry titles often say "תומכת חינוך אישית" rather than "סייעת תלמיד אישית".
    INSERT INTO shared_schema.approval_type_wordings
        (wording, match_mode, assistant_type_id, is_cancellation, required_fields, excel_label, sort_order, is_active)
    SELECT v.wording, v.match_mode, v_student_help_id, false, v.required_fields, v.excel_label, v.sort_order, true
    FROM (VALUES
        (E'\u05e1\u05d9\u05d9\u05e2\u05ea \u05ea\u05dc\u05de\u05d9\u05d3 \u05d0\u05d9\u05e9\u05d9\u05ea', 'contains',
         '["pupil_id_number","pupil_first_name","pupil_last_name","hours"]',
         E'\u05e1\u05d9\u05d9\u05e2\u05ea \u05ea\u05dc\u05de\u05d9\u05d3 \u05d0\u05d9\u05e9\u05d9\u05ea', 30),
        (E'\u05ea\u05d5\u05de\u05db\u05ea \u05d7\u05d9\u05e0\u05d5\u05da \u05d0\u05d9\u05e9\u05d9\u05ea', 'contains',
         '["pupil_id_number","pupil_first_name","pupil_last_name","hours"]',
         E'\u05e1\u05d9\u05d9\u05e2\u05ea \u05ea\u05dc\u05de\u05d9\u05d3 \u05d0\u05d9\u05e9\u05d9\u05ea', 30),
        ('student_help', 'exact',
         '["pupil_id_number","pupil_first_name","pupil_last_name","hours"]',
         E'\u05e1\u05d9\u05d9\u05e2\u05ea \u05ea\u05dc\u05de\u05d9\u05d3 \u05d0\u05d9\u05e9\u05d9\u05ea', 30)
    ) AS v(wording, match_mode, required_fields, excel_label, sort_order)
    WHERE NOT EXISTS (
        SELECT 1 FROM shared_schema.approval_type_wordings w WHERE w.wording = v.wording
    );

    RAISE NOTICE 'approval_type_wordings seed applied';
END $$;

-- System Data security actions
DO $$
DECLARE
    v_button_type_id INTEGER;
    v_action_id      INTEGER;
    v_action_name    TEXT;
    v_role_rec       RECORD;
BEGIN
    SELECT id INTO v_button_type_id
    FROM shared_schema.action_types
    WHERE lower(name) = 'button'
    LIMIT 1;

    IF v_button_type_id IS NULL THEN
        RAISE EXCEPTION 'action_types row "button" not found';
    END IF;

    INSERT INTO shared_schema.actions (name, display_name, reference, description, action_type_id)
    VALUES
        ('system_data_approval_wordings_add',
         E'\u05d4\u05d5\u05e1\u05e4\u05ea \u05e0\u05d5\u05e1\u05d7 \u05d0\u05d9\u05e9\u05d5\u05e8',
         'system_data',
         E'\u05d4\u05d5\u05e1\u05e4\u05ea \u05de\u05d9\u05e4\u05d5\u05d9 \u05e0\u05d5\u05e1\u05d7 \u05dc\u05e1\u05d5\u05d2 \u05e1\u05d9\u05d9\u05e2\u05ea',
         v_button_type_id),
        ('system_data_approval_wordings_edit',
         E'\u05e2\u05e8\u05d9\u05db\u05ea \u05e0\u05d5\u05e1\u05d7 \u05d0\u05d9\u05e9\u05d5\u05e8',
         'system_data',
         E'\u05e2\u05e8\u05d9\u05db\u05ea \u05de\u05d9\u05e4\u05d5\u05d9 \u05e0\u05d5\u05e1\u05d7 \u05dc\u05e1\u05d5\u05d2 \u05e1\u05d9\u05d9\u05e2\u05ea',
         v_button_type_id)
    ON CONFLICT (name) DO NOTHING;

    FOREACH v_action_name IN ARRAY ARRAY[
        'system_data_approval_wordings_add',
        'system_data_approval_wordings_edit'
    ]
    LOOP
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
                    WHERE role_id = v_role_rec.role_id AND action_id = v_action_id
                );
            END LOOP;
        END IF;
    END LOOP;

    RAISE NOTICE 'approval type wordings security actions seeded';
END $$;
