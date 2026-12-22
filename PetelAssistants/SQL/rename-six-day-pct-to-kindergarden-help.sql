-- =============================================================================
-- PetelAssistants — study-day extra percent belongs to kindergarden_help
-- Renames shared_schema.full_position_hours.second_help_six_day_extra_pct
-- to kindergarden_help_six_day_extra_pct. Idempotent.
-- =============================================================================

DO $$
BEGIN
    IF EXISTS (
        SELECT 1
        FROM information_schema.columns
        WHERE table_schema = 'shared_schema'
          AND table_name = 'full_position_hours'
          AND column_name = 'second_help_six_day_extra_pct'
    ) AND NOT EXISTS (
        SELECT 1
        FROM information_schema.columns
        WHERE table_schema = 'shared_schema'
          AND table_name = 'full_position_hours'
          AND column_name = 'kindergarden_help_six_day_extra_pct'
    ) THEN
        ALTER TABLE shared_schema.full_position_hours
            RENAME COLUMN second_help_six_day_extra_pct TO kindergarden_help_six_day_extra_pct;
    END IF;
END $$;

ALTER TABLE shared_schema.full_position_hours
    ADD COLUMN IF NOT EXISTS kindergarden_help_six_day_extra_pct NUMERIC(8,2) NOT NULL DEFAULT 17.85;

ALTER TABLE shared_schema.full_position_hours
    DROP CONSTRAINT IF EXISTS full_position_hours_second_help_six_day_pct_nonneg;

ALTER TABLE shared_schema.full_position_hours
    DROP CONSTRAINT IF EXISTS full_position_hours_kg_help_six_day_pct_nonneg;

ALTER TABLE shared_schema.full_position_hours
    ADD CONSTRAINT full_position_hours_kg_help_six_day_pct_nonneg
    CHECK (kindergarden_help_six_day_extra_pct >= 0);
