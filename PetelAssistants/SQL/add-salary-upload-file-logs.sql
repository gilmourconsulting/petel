-- =============================================================================
-- PetelAssistants — Log each salary file and period in a batch upload
-- Creates assist_schema.salary_upload_file_logs
-- Idempotent — safe to run multiple times.
-- =============================================================================

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT FROM pg_tables
        WHERE schemaname = 'assist_schema'
          AND tablename  = 'salary_upload_file_logs'
    ) THEN
        CREATE TABLE assist_schema.salary_upload_file_logs (
            id            SERIAL PRIMARY KEY,
            entity_id     INTEGER      NOT NULL REFERENCES shared_schema.entities(id) ON DELETE CASCADE,
            file_name     VARCHAR(255) NOT NULL,
            period_year   INTEGER      NOT NULL,
            period_month  INTEGER      NOT NULL,
            departments   TEXT         NOT NULL,
            record_count  INTEGER      NOT NULL,
            process_id    INTEGER      NULL REFERENCES assist_schema.salary_upload_processes(id) ON DELETE CASCADE,
            created_at    TIMESTAMP    NOT NULL DEFAULT CURRENT_TIMESTAMP,
            user_id       INTEGER      NULL REFERENCES assist_schema.users(id) ON DELETE SET NULL,
            updated_at    TIMESTAMP    NOT NULL DEFAULT CURRENT_TIMESTAMP,
            update_user   INTEGER      NULL REFERENCES assist_schema.users(id) ON DELETE SET NULL,
            CONSTRAINT salary_upload_file_logs_month_check CHECK (period_month BETWEEN 1 AND 12)
        );

        CREATE INDEX idx_salary_upload_file_logs_entity_id
            ON assist_schema.salary_upload_file_logs(entity_id);

        CREATE INDEX idx_salary_upload_file_logs_process_id
            ON assist_schema.salary_upload_file_logs(process_id);

        RAISE NOTICE 'Table assist_schema.salary_upload_file_logs created';
    ELSE
        RAISE NOTICE 'Table assist_schema.salary_upload_file_logs already exists';
    END IF;
END $$;
