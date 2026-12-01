-- =============================================================================
-- PetelAssistants — Expand school levels + special-ed rate dimension
-- 1. Drop old school_level CHECKs, then migrate high_school → upper
-- 2. class_assistant_budget_hours: add is_special_education; allow elementary/middle/upper
-- 3. Unique key becomes (year, school_level, is_special_education, classification)
-- Idempotent — safe to run multiple times.
-- =============================================================================

-- ─── 1. Institution / roster: drop CHECK, migrate, re-add CHECK ───────────────
DO $$
BEGIN
    IF EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'institutions_school_level_check'
    ) THEN
        ALTER TABLE assist_schema.institutions
            DROP CONSTRAINT institutions_school_level_check;
    END IF;
END $$;

DO $$
BEGIN
    IF EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'institution_year_settings_school_level_check'
    ) THEN
        ALTER TABLE assist_schema.institution_year_settings
            DROP CONSTRAINT institution_year_settings_school_level_check;
    END IF;
END $$;

UPDATE assist_schema.institutions
SET school_level = 'upper'
WHERE school_level = 'high_school';

UPDATE assist_schema.institution_year_settings
SET school_level = 'upper'
WHERE school_level = 'high_school';

DO $$
BEGIN
    IF EXISTS (
        SELECT 1
        FROM information_schema.columns
        WHERE table_schema = 'assist_schema'
          AND table_name = 'institutions'
          AND column_name = 'school_level'
    ) AND NOT EXISTS (
        SELECT 1 FROM pg_constraint WHERE conname = 'institutions_school_level_check'
    ) THEN
        ALTER TABLE assist_schema.institutions
            ADD CONSTRAINT institutions_school_level_check
            CHECK (school_level IS NULL OR school_level IN ('elementary', 'middle', 'upper', 'high_school'));
    END IF;
END $$;

DO $$
BEGIN
    IF EXISTS (
        SELECT 1
        FROM information_schema.columns
        WHERE table_schema = 'assist_schema'
          AND table_name = 'institution_year_settings'
          AND column_name = 'school_level'
    ) AND NOT EXISTS (
        SELECT 1 FROM pg_constraint WHERE conname = 'institution_year_settings_school_level_check'
    ) THEN
        ALTER TABLE assist_schema.institution_year_settings
            ADD CONSTRAINT institution_year_settings_school_level_check
            CHECK (school_level IS NULL OR school_level IN ('elementary', 'middle', 'upper', 'high_school'));
    END IF;
END $$;

-- ─── 2. Rate table: special-ed flag + level values ───────────────────────────
ALTER TABLE shared_schema.class_assistant_budget_hours
    ADD COLUMN IF NOT EXISTS is_special_education BOOLEAN NOT NULL DEFAULT FALSE;

DO $$
BEGIN
    IF EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'class_assistant_budget_hours_school_level_check'
    ) THEN
        ALTER TABLE shared_schema.class_assistant_budget_hours
            DROP CONSTRAINT class_assistant_budget_hours_school_level_check;
    END IF;
END $$;

UPDATE shared_schema.class_assistant_budget_hours
SET school_level = 'upper'
WHERE school_level = 'high_school';

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'class_assistant_budget_hours_school_level_check'
    ) THEN
        ALTER TABLE shared_schema.class_assistant_budget_hours
            ADD CONSTRAINT class_assistant_budget_hours_school_level_check
            CHECK (school_level IN ('elementary', 'middle', 'upper'));
    END IF;
END $$;

DO $$
BEGIN
    IF EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'class_assistant_budget_hours_unique'
    ) THEN
        ALTER TABLE shared_schema.class_assistant_budget_hours
            DROP CONSTRAINT class_assistant_budget_hours_unique;
    END IF;
END $$;

-- Drop legacy unique indexes by truncated/prefix name (Postgres identifier limit)
DO $$
DECLARE
    idx RECORD;
BEGIN
    FOR idx IN
        SELECT schemaname, indexname
        FROM pg_indexes
        WHERE schemaname = 'shared_schema'
          AND tablename = 'class_assistant_budget_hours'
          AND (
                indexname LIKE 'class_assistant_budget_hours_hebrew_year_id_school_level_class%'
             OR indexname LIKE 'IX_class_assistant_budget_hours_hebrew_year_id_school_level_cla%'
          )
    LOOP
        EXECUTE format('DROP INDEX IF EXISTS %I.%I', idx.schemaname, idx.indexname);
    END LOOP;
END $$;

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'class_assistant_budget_hours_unique'
    ) THEN
        ALTER TABLE shared_schema.class_assistant_budget_hours
            ADD CONSTRAINT class_assistant_budget_hours_unique
            UNIQUE (hebrew_year_id, school_level, is_special_education, class_classification_id);
    END IF;
END $$;

DO $$ BEGIN RAISE NOTICE 'School levels middle/upper + special-ed rate key applied'; END $$;
