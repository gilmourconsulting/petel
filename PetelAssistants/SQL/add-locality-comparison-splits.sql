-- =============================================================================
-- PetelAssistants — tenant comparison splits
-- A locality can peel one salary department + institute symbol out of the
-- standard assistant-type totals (hub display + salary matching).
-- Idempotent — safe to run multiple times.
-- =============================================================================

CREATE TABLE IF NOT EXISTS assist_schema.locality_comparison_splits (
    id                   SERIAL PRIMARY KEY,
    entity_id            INTEGER      NOT NULL REFERENCES shared_schema.entities(id) ON DELETE CASCADE,
    name                 VARCHAR(200) NOT NULL,
    department_id        VARCHAR(50)  NOT NULL,
    institution_symbol   VARCHAR(20)  NOT NULL,
    is_active            BOOLEAN      NOT NULL DEFAULT true,
    created_at           TIMESTAMP    NOT NULL DEFAULT CURRENT_TIMESTAMP,
    user_id              INTEGER      NULL REFERENCES assist_schema.users(id) ON DELETE SET NULL,
    updated_at           TIMESTAMP    NOT NULL DEFAULT CURRENT_TIMESTAMP,
    update_user          INTEGER      NULL REFERENCES assist_schema.users(id) ON DELETE SET NULL
);

CREATE INDEX IF NOT EXISTS idx_locality_comparison_splits_entity_id
    ON assist_schema.locality_comparison_splits(entity_id);

CREATE UNIQUE INDEX IF NOT EXISTS ux_locality_comparison_splits_active_department
    ON assist_schema.locality_comparison_splits(entity_id, department_id)
    WHERE is_active;

CREATE UNIQUE INDEX IF NOT EXISTS ux_locality_comparison_splits_active_symbol
    ON assist_schema.locality_comparison_splits(entity_id, institution_symbol)
    WHERE is_active;
