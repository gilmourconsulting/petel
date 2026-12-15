-- =============================================================================
-- PetelAssistants — Shared mismatches (salary anomalies + Mucarim checks)
-- Table: assist_schema.data_mismatches
-- Statuses: shared_schema.statuses object data_mismatch
-- Copies current salary_anomalies rows. Leaves salary_anomalies in place.
-- Idempotent — safe to run multiple times.
-- =============================================================================

INSERT INTO shared_schema.statuses (object, code, name, sort_order, is_active)
SELECT v.object, v.code, v.name, v.sort_order, true
FROM (VALUES
    ('data_mismatch', 'new',      'חדש',  1),
    ('data_mismatch', 'approved', 'אושר', 2),
    ('data_mismatch', 'settled',  'טופל', 3),
    ('data_mismatch', 'note',     'הערה', 4),
    ('data_mismatch', 'void',     'בוטל', 5)
) AS v(object, code, name, sort_order)
WHERE NOT EXISTS (
    SELECT 1 FROM shared_schema.statuses s
    WHERE s.object = v.object AND s.code = v.code
);

-- ─── data_mismatches ─────────────────────────────────────────────────────────
DO $$
BEGIN
    IF NOT EXISTS (
        SELECT FROM pg_tables
        WHERE schemaname = 'assist_schema' AND tablename = 'data_mismatches'
    ) THEN
        CREATE TABLE assist_schema.data_mismatches (
            id                            SERIAL PRIMARY KEY,
            entity_id                     INTEGER       NOT NULL REFERENCES shared_schema.entities(id) ON DELETE CASCADE,
            source                        VARCHAR(30)   NOT NULL,
            check_code                    VARCHAR(50)   NOT NULL,
            message                       VARCHAR(500)  NOT NULL,
            period_year                   INTEGER       NOT NULL,
            period_month                  INTEGER       NOT NULL,
            actual_value                  NUMERIC(14,2) NULL,
            expected_value                NUMERIC(14,2) NULL,
            is_current                    BOOLEAN       NOT NULL DEFAULT TRUE,
            status_id                     INTEGER       NOT NULL REFERENCES shared_schema.statuses(id) ON DELETE RESTRICT,
            notes                         TEXT          NULL,
            salary_id                     INTEGER       NULL REFERENCES assist_schema.salaries(id) ON DELETE SET NULL,
            salary_process_id             INTEGER       NULL REFERENCES assist_schema.salary_upload_processes(id) ON DELETE CASCADE,
            meitar_mucarim_id             INTEGER       NULL REFERENCES assist_schema.meitar_mucarim(id) ON DELETE CASCADE,
            match_process_id              INTEGER       NULL REFERENCES assist_schema.meitar_entitlement_match_processes(id) ON DELETE RESTRICT,
            national_id                   VARCHAR(500)  NULL,
            department_id                 VARCHAR(50)   NULL,
            department_name               VARCHAR(200)  NULL,
            position_percentage           NUMERIC(8,2)  NULL,
            total_salary                  NUMERIC(14,2) NULL,
            matched_person_id             INTEGER       NULL REFERENCES assist_schema.persons(id) ON DELETE SET NULL,
            matched_allocation_id         INTEGER       NULL REFERENCES assist_schema.entitlement_allocations(id) ON DELETE SET NULL,
            mapped_assistant_type_id      INTEGER       NULL REFERENCES shared_schema.assistant_types(id) ON DELETE SET NULL,
            allocation_assistant_type_id  INTEGER       NULL REFERENCES shared_schema.assistant_types(id) ON DELETE SET NULL,
            created_at                    TIMESTAMP     NOT NULL DEFAULT CURRENT_TIMESTAMP,
            user_id                       INTEGER       NULL REFERENCES assist_schema.users(id) ON DELETE SET NULL,
            updated_at                    TIMESTAMP     NOT NULL DEFAULT CURRENT_TIMESTAMP,
            update_user                   INTEGER       NULL REFERENCES assist_schema.users(id) ON DELETE SET NULL,
            CONSTRAINT data_mismatches_source_check
                CHECK (source IN ('salary', 'mucarim')),
            CONSTRAINT data_mismatches_month_check
                CHECK (period_month BETWEEN 1 AND 12)
        );

        CREATE INDEX idx_data_mismatches_entity_period
            ON assist_schema.data_mismatches(entity_id, source, period_year, period_month);

        CREATE INDEX idx_data_mismatches_entity_check
            ON assist_schema.data_mismatches(entity_id, check_code);

        CREATE INDEX idx_data_mismatches_salary_id
            ON assist_schema.data_mismatches(salary_id);

        CREATE INDEX idx_data_mismatches_mucarim_id
            ON assist_schema.data_mismatches(meitar_mucarim_id);

        CREATE INDEX idx_data_mismatches_salary_process
            ON assist_schema.data_mismatches(salary_process_id);

        CREATE UNIQUE INDEX uq_data_mismatches_salary_open
            ON assist_schema.data_mismatches(salary_id, check_code)
            WHERE is_current AND salary_id IS NOT NULL;

        CREATE UNIQUE INDEX uq_data_mismatches_mucarim_open
            ON assist_schema.data_mismatches(meitar_mucarim_id, check_code)
            WHERE is_current AND meitar_mucarim_id IS NOT NULL;

        RAISE NOTICE 'Table assist_schema.data_mismatches created';
    ELSE
        RAISE NOTICE 'Table assist_schema.data_mismatches already exists';
    END IF;
END $$;

-- ─── Copy salary anomalies (ciphertext national_id is copied as stored) ─────
INSERT INTO assist_schema.data_mismatches (
    entity_id, source, check_code, message,
    period_year, period_month,
    actual_value, expected_value, is_current,
    status_id, notes,
    salary_id, salary_process_id, meitar_mucarim_id, match_process_id,
    national_id, department_id, department_name, position_percentage, total_salary,
    matched_person_id, matched_allocation_id,
    mapped_assistant_type_id, allocation_assistant_type_id,
    created_at, user_id, updated_at, update_user
)
SELECT
    sa.entity_id, 'salary', sa.reason_code, sa.message,
    p.period_year, p.period_month,
    NULL, NULL, TRUE,
    new_status.id, sa.notes,
    sa.salary_id, sa.process_id, NULL, NULL,
    sa.national_id, sa.department_id, sa.department_name, sa.position_percentage, sa.total_salary,
    sa.matched_person_id, sa.matched_allocation_id,
    sa.mapped_assistant_type_id, sa.allocation_assistant_type_id,
    sa.created_at, sa.user_id, sa.updated_at, sa.update_user
FROM assist_schema.salary_anomalies sa
JOIN assist_schema.salary_upload_processes p ON p.id = sa.process_id
JOIN shared_schema.statuses old_status ON old_status.id = sa.status_id
JOIN shared_schema.statuses new_status
    ON new_status.object = 'data_mismatch' AND new_status.code = old_status.code
WHERE NOT EXISTS (
    SELECT 1 FROM assist_schema.data_mismatches dm
    WHERE dm.source = 'salary'
      AND dm.salary_process_id = sa.process_id
      AND dm.check_code = sa.reason_code
      AND dm.created_at = sa.created_at
      AND (dm.salary_id = sa.salary_id OR (dm.salary_id IS NULL AND sa.salary_id IS NULL))
);

-- ─── Security actions ────────────────────────────────────────────────────────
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
    VALUES
        ('meitardata_mismatch_recheck',
         'בדיקת אי-התאמות מוכרים מחדש',
         'meitardata',
         'כפתור הרצה מחדש של בדיקת יחידות מול שעות בשורות מוכרים',
         v_button_type_id),
        ('meitardata_mismatch_approve',
         'אישור אי-התאמת מוכרים',
         'meitardata',
         'אישור או ביטול אישור של אי-התאמת יחידות בשורת מוכרים',
         v_button_type_id)
    ON CONFLICT (name) DO NOTHING;

    FOR v_action_id IN
        SELECT id FROM shared_schema.actions
        WHERE name IN (
            'meitardata_mismatch_recheck',
            'meitardata_mismatch_approve'
        )
    LOOP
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
    END LOOP;

    RAISE NOTICE 'Data mismatch security actions seeded';
END $$;
