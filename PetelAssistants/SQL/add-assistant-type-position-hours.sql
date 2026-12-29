-- Fill empty assistant_types.position_hours with weekly full-position hours (42.50).
-- Does not overwrite a value already set. Idempotent.

UPDATE shared_schema.assistant_types
SET position_hours = 42.50
WHERE is_active = true
  AND (position_hours IS NULL OR position_hours <= 0);
