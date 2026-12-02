-- =============================================================================
-- PetelAssistants — meitar_topics.match_by_percent
-- When true, MUCARIM entitlement matching also requires percent equality.
-- Seeded on for topic codes 171 and 361 (class-assistant topics).
-- Idempotent — safe to run multiple times.
-- =============================================================================

ALTER TABLE shared_schema.meitar_topics
    ADD COLUMN IF NOT EXISTS match_by_percent BOOLEAN NOT NULL DEFAULT false;

UPDATE shared_schema.meitar_topics
SET match_by_percent = true
WHERE code IN ('171', '361');
