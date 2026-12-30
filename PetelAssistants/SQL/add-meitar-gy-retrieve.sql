-- =============================================================================
-- PetelAssistants — Meitar GY003 / GY019 / GY033 retrieve
-- Adds assist_schema.meitar_gy003, meitar_gy019, meitar_gy033 (kindergarten
-- grant files pulled alongside MUTAVIM by the existing Meitar retrieve action)
-- and best-effort tracking columns on meitar_retrieve_processes.
-- GY files are queried by symbol + period only (no TopicCode filter config).
-- Idempotent — safe to run multiple times.
-- Run after add-meitar-cheshbonit-retrieve.sql
-- =============================================================================

-- ─── 1. meitar_retrieve_processes: GY best-effort tracking columns ───────────
ALTER TABLE assist_schema.meitar_retrieve_processes
    ADD COLUMN IF NOT EXISTS gy003_row_count              INTEGER       NULL,
    ADD COLUMN IF NOT EXISTS gy003_total_calculated_sum   NUMERIC(14,2) NULL,
    ADD COLUMN IF NOT EXISTS gy003_error                  TEXT          NULL,
    ADD COLUMN IF NOT EXISTS gy019_row_count              INTEGER       NULL,
    ADD COLUMN IF NOT EXISTS gy019_total_calculated_sum   NUMERIC(14,2) NULL,
    ADD COLUMN IF NOT EXISTS gy019_error                  TEXT          NULL,
    ADD COLUMN IF NOT EXISTS gy033_row_count              INTEGER       NULL,
    ADD COLUMN IF NOT EXISTS gy033_total_calculated_sum   NUMERIC(14,2) NULL,
    ADD COLUMN IF NOT EXISTS gy033_error                  TEXT          NULL;

-- ─── 2. meitar_gy003 ──────────────────────────────────────────────────────────
DO $$
BEGIN
    IF NOT EXISTS (
        SELECT FROM pg_tables
        WHERE schemaname = 'assist_schema'
          AND tablename  = 'meitar_gy003'
    ) THEN
        CREATE TABLE assist_schema.meitar_gy003 (
            id                              SERIAL PRIMARY KEY,
            entity_id                       INTEGER       NOT NULL REFERENCES shared_schema.entities(id) ON DELETE CASCADE,
            period_year                     INTEGER       NOT NULL,
            period_month                    INTEGER       NOT NULL,
            beneficiary_code                VARCHAR(50)   NOT NULL,
            calc_date                       DATE          NOT NULL,
            effective_date                  DATE          NULL,
            settlement_code                 VARCHAR(50)   NULL,
            calc_code                       VARCHAR(50)   NULL,
            grant_eligibility               VARCHAR(100)  NULL,
            topic_code                      VARCHAR(50)   NULL,
            subtopic_description            VARCHAR(500)  NULL,
            children_count                  NUMERIC(14,4) NULL,
            cost                            NUMERIC(14,2) NULL,
            percent                         NUMERIC(9,4)  NULL,
            discount_percent                NUMERIC(9,4)  NULL,
            parent_participation            NUMERIC(14,2) NULL,
            authority_participation         NUMERIC(14,2) NULL,
            total_positions                 NUMERIC(14,4) NULL,
            positions_percent_ofek          NUMERIC(9,4)  NULL,
            positions_percent_non_ofek      NUMERIC(9,4)  NULL,
            ofek_seniority                  NUMERIC(14,4) NULL,
            non_ofek_seniority              NUMERIC(14,4) NULL,
            recovery_days_profile           VARCHAR(100)  NULL,
            age_hours                       NUMERIC(14,4) NULL,
            rank                            VARCHAR(50)   NULL,
            calculated_amount               NUMERIC(14,2) NOT NULL DEFAULT 0,
            previous_calculated_amount      NUMERIC(14,2) NULL,
            calculated_difference           NUMERIC(14,2) NULL,
            process_id                      INTEGER       NOT NULL REFERENCES assist_schema.meitar_retrieve_processes(id) ON DELETE RESTRICT,
            created_at                      TIMESTAMP     NOT NULL DEFAULT CURRENT_TIMESTAMP,
            user_id                         INTEGER       NULL REFERENCES assist_schema.users(id) ON DELETE SET NULL,
            updated_at                      TIMESTAMP     NOT NULL DEFAULT CURRENT_TIMESTAMP,
            update_user                     INTEGER       NULL REFERENCES assist_schema.users(id) ON DELETE SET NULL,
            CONSTRAINT meitar_gy003_month_check CHECK (period_month BETWEEN 1 AND 12)
        );

        CREATE INDEX idx_meitar_gy003_entity_id
            ON assist_schema.meitar_gy003(entity_id);

        CREATE INDEX idx_meitar_gy003_period
            ON assist_schema.meitar_gy003(entity_id, period_year, period_month);

        CREATE INDEX idx_meitar_gy003_process_id
            ON assist_schema.meitar_gy003(process_id);

        RAISE NOTICE 'Table assist_schema.meitar_gy003 created';
    ELSE
        RAISE NOTICE 'Table assist_schema.meitar_gy003 already exists';
    END IF;
END $$;

-- ─── 3. meitar_gy019 ──────────────────────────────────────────────────────────
DO $$
BEGIN
    IF NOT EXISTS (
        SELECT FROM pg_tables
        WHERE schemaname = 'assist_schema'
          AND tablename  = 'meitar_gy019'
    ) THEN
        CREATE TABLE assist_schema.meitar_gy019 (
            id                                  SERIAL PRIMARY KEY,
            entity_id                           INTEGER       NOT NULL REFERENCES shared_schema.entities(id) ON DELETE CASCADE,
            period_year                         INTEGER       NOT NULL,
            period_month                        INTEGER       NOT NULL,
            beneficiary_code                    VARCHAR(50)   NOT NULL,
            calc_date                           DATE          NOT NULL,
            effective_date                      DATE          NULL,
            settlement_code                     VARCHAR(50)   NULL,
            calc_code                           VARCHAR(50)   NULL,
            grant_eligibility                   VARCHAR(100)  NULL,
            topic_code                          VARCHAR(50)   NULL,
            subtopic_description                VARCHAR(500)  NULL,
            deviation_children                  NUMERIC(14,4) NULL,
            mandatory_children_count            NUMERIC(14,4) NULL,
            mandatory_kindergarten_positions    NUMERIC(14,4) NULL,
            cost                                NUMERIC(14,2) NULL,
            calculated_amount                   NUMERIC(14,2) NOT NULL DEFAULT 0,
            previous_calculated_amount          NUMERIC(14,2) NULL,
            calculated_difference               NUMERIC(14,2) NULL,
            process_id                          INTEGER       NOT NULL REFERENCES assist_schema.meitar_retrieve_processes(id) ON DELETE RESTRICT,
            created_at                          TIMESTAMP     NOT NULL DEFAULT CURRENT_TIMESTAMP,
            user_id                             INTEGER       NULL REFERENCES assist_schema.users(id) ON DELETE SET NULL,
            updated_at                          TIMESTAMP     NOT NULL DEFAULT CURRENT_TIMESTAMP,
            update_user                         INTEGER       NULL REFERENCES assist_schema.users(id) ON DELETE SET NULL,
            CONSTRAINT meitar_gy019_month_check CHECK (period_month BETWEEN 1 AND 12)
        );

        CREATE INDEX idx_meitar_gy019_entity_id
            ON assist_schema.meitar_gy019(entity_id);

        CREATE INDEX idx_meitar_gy019_period
            ON assist_schema.meitar_gy019(entity_id, period_year, period_month);

        CREATE INDEX idx_meitar_gy019_process_id
            ON assist_schema.meitar_gy019(process_id);

        RAISE NOTICE 'Table assist_schema.meitar_gy019 created';
    ELSE
        RAISE NOTICE 'Table assist_schema.meitar_gy019 already exists';
    END IF;
END $$;

-- ─── 4. meitar_gy033 ──────────────────────────────────────────────────────────
DO $$
BEGIN
    IF NOT EXISTS (
        SELECT FROM pg_tables
        WHERE schemaname = 'assist_schema'
          AND tablename  = 'meitar_gy033'
    ) THEN
        CREATE TABLE assist_schema.meitar_gy033 (
            id                              SERIAL PRIMARY KEY,
            entity_id                       INTEGER       NOT NULL REFERENCES shared_schema.entities(id) ON DELETE CASCADE,
            period_year                     INTEGER       NOT NULL,
            period_month                    INTEGER       NOT NULL,
            beneficiary_code                VARCHAR(50)   NOT NULL,
            calc_date                       DATE          NOT NULL,
            effective_date                  DATE          NULL,
            settlement_code                 VARCHAR(50)   NULL,
            calc_code                       VARCHAR(50)   NULL,
            grant_eligibility               VARCHAR(100)  NULL,
            topic_code                      VARCHAR(50)   NULL,
            subtopic_description            VARCHAR(500)  NULL,
            reported_positions              NUMERIC(14,4) NULL,
            kindergarten_teachers_count     NUMERIC(14,4) NULL,
            total_priority_teachers         NUMERIC(14,4) NULL,
            cost                            NUMERIC(14,2) NULL,
            total_positions                 NUMERIC(14,4) NULL,
            positions_percent_ofek          NUMERIC(9,4)  NULL,
            positions_percent_non_ofek      NUMERIC(9,4)  NULL,
            ofek_seniority                  NUMERIC(14,4) NULL,
            non_ofek_seniority              NUMERIC(14,4) NULL,
            recovery_days_profile           VARCHAR(100)  NULL,
            age_hours                       NUMERIC(14,4) NULL,
            rank                            VARCHAR(50)   NULL,
            calculated_amount               NUMERIC(14,2) NOT NULL DEFAULT 0,
            previous_calculated_amount      NUMERIC(14,2) NULL,
            calculated_difference           NUMERIC(14,2) NULL,
            process_id                      INTEGER       NOT NULL REFERENCES assist_schema.meitar_retrieve_processes(id) ON DELETE RESTRICT,
            created_at                      TIMESTAMP     NOT NULL DEFAULT CURRENT_TIMESTAMP,
            user_id                         INTEGER       NULL REFERENCES assist_schema.users(id) ON DELETE SET NULL,
            updated_at                      TIMESTAMP     NOT NULL DEFAULT CURRENT_TIMESTAMP,
            update_user                     INTEGER       NULL REFERENCES assist_schema.users(id) ON DELETE SET NULL,
            CONSTRAINT meitar_gy033_month_check CHECK (period_month BETWEEN 1 AND 12)
        );

        CREATE INDEX idx_meitar_gy033_entity_id
            ON assist_schema.meitar_gy033(entity_id);

        CREATE INDEX idx_meitar_gy033_period
            ON assist_schema.meitar_gy033(entity_id, period_year, period_month);

        CREATE INDEX idx_meitar_gy033_process_id
            ON assist_schema.meitar_gy033(process_id);

        RAISE NOTICE 'Table assist_schema.meitar_gy033 created';
    ELSE
        RAISE NOTICE 'Table assist_schema.meitar_gy033 already exists';
    END IF;
END $$;
