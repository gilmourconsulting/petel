-- =============================================================================
-- PetelAssistants — Entitlement approval date (Ministry letter תאריך אישור)
-- Adds:
--   assist_schema.entitlements.approval_date
-- Idempotent — safe to run multiple times.
-- =============================================================================

ALTER TABLE assist_schema.entitlements
    ADD COLUMN IF NOT EXISTS approval_date DATE NULL;
