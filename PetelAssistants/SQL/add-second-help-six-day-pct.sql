-- =============================================================================
-- PetelAssistants — second-help FTE by kindergarten study days
-- 1. shared_schema.full_position_hours.second_help_six_day_extra_pct (default 17.85)
-- 2. Widen entitlement and yearly-budget FTE columns so 1.1785 survives
-- Idempotent — safe to run multiple times.
-- =============================================================================

-- ─── 1. Year six-day extra percent ────────────────────────────────────────────
ALTER TABLE shared_schema.full_position_hours
    ADD COLUMN IF NOT EXISTS second_help_six_day_extra_pct NUMERIC(8,2) NOT NULL DEFAULT 17.85;

ALTER TABLE shared_schema.full_position_hours
    DROP CONSTRAINT IF EXISTS full_position_hours_second_help_six_day_pct_nonneg;

ALTER TABLE shared_schema.full_position_hours
    ADD CONSTRAINT full_position_hours_second_help_six_day_pct_nonneg
    CHECK (second_help_six_day_extra_pct >= 0);

UPDATE shared_schema.full_position_hours
SET second_help_six_day_extra_pct = 17.85
WHERE second_help_six_day_extra_pct IS NULL;

-- ─── 2. Widen FTE storage to 4 decimal places ─────────────────────────────────
ALTER TABLE assist_schema.entitlements
    ALTER COLUMN position_percentage TYPE NUMERIC(8,4);

ALTER TABLE assist_schema.yearly_budget_details
    ALTER COLUMN fte TYPE NUMERIC(10,4);

ALTER TABLE assist_schema.yearly_budget_comparisons
    ALTER COLUMN budget_fte TYPE NUMERIC(10,4);

ALTER TABLE assist_schema.data_mismatches
    ALTER COLUMN actual_value TYPE NUMERIC(14,4);

ALTER TABLE assist_schema.data_mismatches
    ALTER COLUMN expected_value TYPE NUMERIC(14,4);
