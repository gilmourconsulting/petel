-- =============================================================================
-- PetelAssistants — Seed class assistant budget hours for תשפז (תשפ"ז)
-- Same MoE matrix values as תשפו (seed-class-assistant-budget-hours-tashpu.sql).
-- MoE PDF columns (183–186):
--   elementary regular / elementary special / middle regular / middle special / upper special
-- Participation: asterisk in PDF = 100%, else 70%. Missing cell = 0 hours.
-- Requires: add-class-assistant-budget-hours.sql,
--           add-class-assistant-budget-hours-participation.sql,
--           add-school-levels-middle-upper-special-rates.sql,
--           hebrew year תשפז, classifications.
-- Idempotent — upserts; safe to run multiple times.
-- =============================================================================

DO $$
DECLARE
    v_year_id INTEGER;
    v_classification_id INTEGER;
    v_upserted INTEGER := 0;
    v_missing INTEGER := 0;
    r RECORD;
BEGIN
    SELECT id INTO v_year_id
    FROM shared_schema.hebrew_years
    WHERE hebrew_year IN (
            E'\u05ea\u05e9\u05e4\u05d6',
            E'\u05ea\u05e9\u05e4"\u05d6',
            E'\u05ea\u05e9\u05e4\u05f4\u05d6'
          )
       OR replace(replace(hebrew_year, '"', ''), E'\u05f4', '') = E'\u05ea\u05e9\u05e4\u05d6'
    ORDER BY id
    LIMIT 1;

    IF v_year_id IS NULL THEN
        RAISE EXCEPTION 'Hebrew year תשפז / תשפ"ז not found in shared_schema.hebrew_years';
    END IF;

    IF NOT EXISTS (
        SELECT 1 FROM information_schema.columns
        WHERE table_schema = 'shared_schema'
          AND table_name = 'class_assistant_budget_hours'
          AND column_name = 'is_special_education'
    ) THEN
        RAISE EXCEPTION 'Run add-school-levels-middle-upper-special-rates.sql first';
    END IF;

    -- (code, level, is_special, hours, participation) — same as תשפו
    FOR r IN
        SELECT * FROM (VALUES
            -- 11 hearing
            (11, 'elementary', false, 33.5::NUMERIC, 70::NUMERIC),
            (11, 'elementary', true,  42.5, 100),
            (11, 'middle',     false, 37.5, 70),
            (11, 'middle',     true,  42.5, 100),
            (11, 'upper',      true,  42.5, 100),
            -- 12 vision
            (12, 'elementary', false, 33.5, 70),
            (12, 'elementary', true,  42.5, 100),
            (12, 'middle',     false, 37.5, 70),
            (12, 'middle',     true,  42.5, 100),
            (12, 'upper',      true,  42.5, 100),
            -- 15 moderate intellectual
            (15, 'elementary', false, 42.5, 100),
            (15, 'elementary', true,  42.5, 100),
            (15, 'middle',     false, 42.5, 100),
            (15, 'middle',     true,  42.5, 100),
            (15, 'upper',      true,  42.5, 100),
            -- 16 mild intellectual
            (16, 'elementary', false, 24.0, 70),
            (16, 'elementary', true,  33.5, 70),
            (16, 'middle',     false, 0, 70),
            (16, 'middle',     true,  33.5, 70),
            (16, 'upper',      true,  0, 70),
            -- 17 behavior/emotional
            (17, 'elementary', false, 33.5, 70),
            (17, 'elementary', true,  33.5, 70),
            (17, 'middle',     false, 33.5, 70),
            (17, 'middle',     true,  33.5, 70),
            (17, 'upper',      true,  33.5, 70),
            -- 19 CP / physical
            (19, 'elementary', false, 42.5, 100),
            (19, 'elementary', true,  42.5, 100),
            (19, 'middle',     false, 42.5, 100),
            (19, 'middle',     true,  42.5, 100),
            (19, 'upper',      true,  42.5, 100),
            -- 20 learning disabilities
            (20, 'elementary', false, 24.0, 70),
            (20, 'elementary', true,  33.5, 70),
            (20, 'middle',     false, 0, 70),
            (20, 'middle',     true,  33.5, 70),
            (20, 'upper',      true,  0, 70),
            -- 21 autism
            (21, 'elementary', false, 56.0, 100),
            (21, 'elementary', true,  56.0, 100),
            (21, 'middle',     false, 56.0, 100),
            (21, 'middle',     true,  56.0, 100),
            (21, 'upper',      true,  56.0, 100),
            -- 23 borderline IQ
            (23, 'elementary', false, 24.0, 70),
            (23, 'elementary', true,  0, 70),
            (23, 'middle',     false, 0, 70),
            (23, 'middle',     true,  0, 70),
            (23, 'upper',      true,  0, 70),
            -- 24 severe intellectual (PDF symbol 2)
            (24, 'elementary', false, 42.5, 100),
            (24, 'elementary', true,  42.5, 100),
            (24, 'middle',     false, 42.5, 100),
            (24, 'middle',     true,  42.5, 100),
            (24, 'upper',      true,  42.5, 100),
            -- 26 complex moderate
            (26, 'elementary', false, 42.5, 100),
            (26, 'elementary', true,  42.5, 100),
            (26, 'middle',     false, 42.5, 100),
            (26, 'middle',     true,  42.5, 100),
            (26, 'upper',      true,  42.5, 100),
            -- 28 psychiatric
            (28, 'elementary', false, 50.0, 100),
            (28, 'elementary', true,  50.0, 100),
            (28, 'middle',     false, 50.0, 100),
            (28, 'middle',     true,  50.0, 100),
            (28, 'upper',      true,  50.0, 100),
            -- 29 developmental delay
            (29, 'elementary', false, 24.0, 70),
            (29, 'elementary', true,  33.5, 70),
            (29, 'middle',     false, 0, 70),
            (29, 'middle',     true,  33.5, 70),
            (29, 'upper',      true,  0, 70),
            -- 30 language delay
            (30, 'elementary', false, 24.0, 70),
            (30, 'elementary', true,  33.5, 70),
            (30, 'middle',     false, 0, 70),
            (30, 'middle',     true,  33.5, 70),
            (30, 'upper',      true,  0, 70),
            -- 31 suspected intellectual
            (31, 'elementary', false, 24.0, 70),
            (31, 'elementary', true,  0, 70),
            (31, 'middle',     false, 0, 70),
            (31, 'middle',     true,  0, 70),
            (31, 'upper',      true,  0, 70)
        ) AS t(code, school_level, is_special, hours, participation)
    LOOP
        SELECT c.id INTO v_classification_id
        FROM shared_schema.class_classifications c
        WHERE c.id = r.code
           OR c.foreign_id = r.code
        ORDER BY CASE WHEN c.id = r.code THEN 0 ELSE 1 END
        LIMIT 1;

        IF v_classification_id IS NULL THEN
            RAISE NOTICE 'Skipping characterization % — not found in class_classifications', r.code;
            v_missing := v_missing + 1;
            CONTINUE;
        END IF;

        INSERT INTO shared_schema.class_assistant_budget_hours
            (hebrew_year_id, school_level, is_special_education, class_classification_id,
             ministry_participation_pct, hours, created_at, updated_at)
        VALUES
            (v_year_id, r.school_level, r.is_special, v_classification_id,
             r.participation, r.hours, CURRENT_TIMESTAMP, CURRENT_TIMESTAMP)
        ON CONFLICT (hebrew_year_id, school_level, is_special_education, class_classification_id)
        DO UPDATE SET
            hours = EXCLUDED.hours,
            ministry_participation_pct = EXCLUDED.ministry_participation_pct,
            updated_at = CURRENT_TIMESTAMP;

        v_upserted := v_upserted + 1;
    END LOOP;

    DELETE FROM shared_schema.class_assistant_budget_hours
    WHERE hebrew_year_id = v_year_id
      AND school_level = 'high_school';

    RAISE NOTICE 'תשפז class assistant hours: upserted % row(s), missing classifications: %',
        v_upserted, v_missing;
END $$;
