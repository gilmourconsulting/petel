-- =============================================================================
-- PetelAssistants — External (out-of-locality) institutions + source name snapshot
-- Adds:
--   assist_schema.institutions.is_external, locality_name
--   assist_schema.institution_year_settings.is_external, locality_name
--   assist_schema.entitlements.source_institution_name, source_council_name
-- Idempotent — safe to run multiple times.
-- =============================================================================

ALTER TABLE assist_schema.institutions
    ADD COLUMN IF NOT EXISTS is_external BOOLEAN NOT NULL DEFAULT FALSE;

ALTER TABLE assist_schema.institutions
    ADD COLUMN IF NOT EXISTS locality_name VARCHAR(200) NULL;

ALTER TABLE assist_schema.institution_year_settings
    ADD COLUMN IF NOT EXISTS is_external BOOLEAN NOT NULL DEFAULT FALSE;

ALTER TABLE assist_schema.institution_year_settings
    ADD COLUMN IF NOT EXISTS locality_name VARCHAR(200) NULL;

ALTER TABLE assist_schema.entitlements
    ADD COLUMN IF NOT EXISTS source_institution_name VARCHAR(200) NULL;

ALTER TABLE assist_schema.entitlements
    ADD COLUMN IF NOT EXISTS source_council_name VARCHAR(200) NULL;
