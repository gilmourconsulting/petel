-- Year-hub month and series mode, kept per user for 24 hours.
DO $$
BEGIN
    IF NOT EXISTS (
        SELECT FROM pg_tables
        WHERE schemaname = 'assist_schema' AND tablename = 'user_screen_prefs'
    ) THEN
        CREATE TABLE assist_schema.user_screen_prefs (
            id          SERIAL PRIMARY KEY,
            entity_id   INTEGER NOT NULL REFERENCES shared_schema.entities(id) ON DELETE CASCADE,
            user_id     INTEGER NOT NULL REFERENCES assist_schema.users(id) ON DELETE CASCADE,
            screen_key  VARCHAR(40) NOT NULL,
            month_year  INTEGER NOT NULL,
            month       INTEGER NOT NULL,
            series_mode VARCHAR(20) NOT NULL,
            saved_at    TIMESTAMPTZ NOT NULL DEFAULT CURRENT_TIMESTAMP,
            created_at  TIMESTAMPTZ NOT NULL DEFAULT CURRENT_TIMESTAMP,
            updated_at  TIMESTAMPTZ NOT NULL DEFAULT CURRENT_TIMESTAMP,
            update_user INTEGER NULL REFERENCES assist_schema.users(id) ON DELETE SET NULL,
            CONSTRAINT uq_user_screen_prefs UNIQUE (entity_id, user_id, screen_key)
        );
        CREATE INDEX idx_user_screen_prefs_entity_id ON assist_schema.user_screen_prefs(entity_id);
        RAISE NOTICE 'Table assist_schema.user_screen_prefs created';
    END IF;
END $$;
