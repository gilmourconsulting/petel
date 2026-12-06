-- Superseded by add-salary-department-mapping-types.sql.
-- Grouping is per locality salary-department mapping, not a shared assistant-type column.
-- This script only drops the column if an older run created it.

ALTER TABLE shared_schema.assistant_types
    DROP CONSTRAINT IF EXISTS assistant_types_rollup_to_fk;

ALTER TABLE shared_schema.assistant_types
    DROP CONSTRAINT IF EXISTS assistant_types_rollup_not_self;

ALTER TABLE shared_schema.assistant_types
    DROP COLUMN IF EXISTS rollup_to_assistant_type_id;
