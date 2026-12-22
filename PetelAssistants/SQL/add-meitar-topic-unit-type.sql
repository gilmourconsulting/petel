-- =============================================================================
-- PetelAssistants — Meitar topic unit type + weeks per month
-- 1. shared_schema.meitar_topics.unit_type (position / weekly_hours / hours)
-- 2. Seed unit_type for known assistant topics
-- 3. shared_schema.full_position_hours.weeks_per_month (default 4)
-- Idempotent — safe to run multiple times. Seed fills only empty unit_type.
-- =============================================================================

-- ─── 1. Topic unit type ───────────────────────────────────────────────────────
ALTER TABLE shared_schema.meitar_topics
    ADD COLUMN IF NOT EXISTS unit_type VARCHAR(20) NULL;

ALTER TABLE shared_schema.meitar_topics
    DROP CONSTRAINT IF EXISTS meitar_topics_unit_type_check;

ALTER TABLE shared_schema.meitar_topics
    ADD CONSTRAINT meitar_topics_unit_type_check
    CHECK (
        unit_type IS NULL
        OR unit_type IN ('position', 'weekly_hours', 'hours')
    );

-- ─── 2. Seed known topics (do not overwrite a value already set) ──────────────
UPDATE shared_schema.meitar_topics
SET unit_type = 'weekly_hours'
WHERE unit_type IS NULL
  AND code IN ('80', '080', '170', '171', '345', '361', '594', '603', '690', '714');

UPDATE shared_schema.meitar_topics
SET unit_type = 'hours'
WHERE unit_type IS NULL
  AND code IN ('502');

UPDATE shared_schema.meitar_topics
SET unit_type = 'position'
WHERE unit_type IS NULL
  AND code IN ('614', '615');

-- ─── 3. Weeks per month on full-position hours ────────────────────────────────
ALTER TABLE shared_schema.full_position_hours
    ADD COLUMN IF NOT EXISTS weeks_per_month NUMERIC(8,2) NOT NULL DEFAULT 4;

ALTER TABLE shared_schema.full_position_hours
    DROP CONSTRAINT IF EXISTS full_position_hours_weeks_positive;

ALTER TABLE shared_schema.full_position_hours
    ADD CONSTRAINT full_position_hours_weeks_positive
    CHECK (weeks_per_month > 0);

UPDATE shared_schema.full_position_hours
SET weeks_per_month = 4
WHERE weeks_per_month IS NULL OR weeks_per_month <= 0;
