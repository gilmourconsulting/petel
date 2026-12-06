-- =============================================================================
-- PetelAssistants — extra assistant types on a locality salary-department mapping.
-- The mapping's assistant_type_id stays the default (group header).
-- Seeded extras: גננת and עוזרת גננת on active kindergarden_main mappings.
-- Drops the shared assistant_types.rollup_to_assistant_type_id column.
-- Idempotent — safe to run multiple times.
-- =============================================================================

CREATE TABLE IF NOT EXISTS assist_schema.salary_department_mapping_types (
    id                            SERIAL PRIMARY KEY,
    entity_id                     INTEGER   NOT NULL REFERENCES shared_schema.entities(id) ON DELETE CASCADE,
    salary_department_mapping_id  INTEGER   NOT NULL REFERENCES assist_schema.salary_department_mappings(id) ON DELETE CASCADE,
    assistant_type_id             INTEGER   NOT NULL REFERENCES shared_schema.assistant_types(id) ON DELETE RESTRICT,
    created_at                    TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP,
    user_id                       INTEGER   NULL REFERENCES assist_schema.users(id) ON DELETE SET NULL,
    updated_at                    TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP,
    update_user                   INTEGER   NULL REFERENCES assist_schema.users(id) ON DELETE SET NULL,
    CONSTRAINT salary_department_mapping_types_biz_key
        UNIQUE (salary_department_mapping_id, assistant_type_id)
);

CREATE INDEX IF NOT EXISTS idx_salary_department_mapping_types_entity_id
    ON assist_schema.salary_department_mapping_types(entity_id);

INSERT INTO assist_schema.salary_department_mapping_types
    (entity_id, salary_department_mapping_id, assistant_type_id)
SELECT m.entity_id, m.id, extra.id
FROM assist_schema.salary_department_mappings m
JOIN shared_schema.assistant_types parent
    ON parent.id = m.assistant_type_id
   AND parent.name IN ('kindergarden_main', 'kindergarden_teacher')
JOIN shared_schema.assistant_types extra
    ON extra.name IN ('kindergarden_teacher', 'kindergarden_help')
   AND extra.id <> m.assistant_type_id
WHERE m.is_active
ON CONFLICT (salary_department_mapping_id, assistant_type_id) DO NOTHING;

-- Topics 003 and 033 are the גננת lines; 019 is עוזרת גננת.
-- Salary matching still uses the department's default type.
UPDATE shared_schema.meitar_topics AS topic
SET assistant_type_id = extra.id
FROM shared_schema.assistant_types AS extra
WHERE extra.name = 'kindergarden_teacher'
  AND topic.code IN ('003', '033')
  AND topic.assistant_type_id IS DISTINCT FROM extra.id;

UPDATE shared_schema.meitar_topics AS topic
SET assistant_type_id = extra.id
FROM shared_schema.assistant_types AS extra
WHERE extra.name = 'kindergarden_help'
  AND topic.code = '019'
  AND topic.assistant_type_id IS DISTINCT FROM extra.id;

ALTER TABLE shared_schema.assistant_types
    DROP CONSTRAINT IF EXISTS assistant_types_rollup_to_fk;

ALTER TABLE shared_schema.assistant_types
    DROP CONSTRAINT IF EXISTS assistant_types_rollup_not_self;

ALTER TABLE shared_schema.assistant_types
    DROP COLUMN IF EXISTS rollup_to_assistant_type_id;
