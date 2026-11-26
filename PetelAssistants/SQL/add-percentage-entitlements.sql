-- =============================================================================
-- PetelAssistants — Percentage-based entitlements
-- 1. entitlements.position_percentage
-- 2. assistant_types.ministry_participation_pct (wire/ensure)
-- Idempotent.
-- =============================================================================

ALTER TABLE assist_schema.entitlements
    ADD COLUMN IF NOT EXISTS position_percentage NUMERIC(5,2) NULL;

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'entitlements_position_percentage_check'
    ) THEN
        ALTER TABLE assist_schema.entitlements
            ADD CONSTRAINT entitlements_position_percentage_check
            CHECK (
                position_percentage IS NULL
                OR (position_percentage >= 0 AND position_percentage <= 100)
            );
    END IF;
END $$;

ALTER TABLE shared_schema.assistant_types
    ADD COLUMN IF NOT EXISTS ministry_participation_pct NUMERIC(5,2) NULL;

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'assistant_types_ministry_participation_pct_check'
    ) THEN
        ALTER TABLE shared_schema.assistant_types
            ADD CONSTRAINT assistant_types_ministry_participation_pct_check
            CHECK (
                ministry_participation_pct IS NULL
                OR (ministry_participation_pct >= 0 AND ministry_participation_pct <= 100)
            );
    END IF;
END $$;

DO $$ BEGIN RAISE NOTICE 'add-percentage-entitlements.sql completed'; END $$;
