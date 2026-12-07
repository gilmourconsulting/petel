-- =============================================================================
-- PetelAssistants — AI chat page: security actions + optional side menu
-- Seeds:
--   ai_chat_page_action, ai_chat_menu, ai_chat_back, ai_chat_clear, ai_chat_send
--   maindashboard_ai_chat
--   shared_schema.menu_items row "ai_chat" → /ai-chat
-- Idempotent — safe to run multiple times.
-- =============================================================================

-- ─── 1. Menu item ─────────────────────────────────────────────────────────────
INSERT INTO shared_schema.menu_items (name, reference, text, sort_order, is_active)
SELECT 'ai_chat', '#ai-chat', E'\u05e9\u05d0\u05dc\u05d5\u05ea AI', 85, true
WHERE NOT EXISTS (SELECT 1 FROM shared_schema.menu_items WHERE name = 'ai_chat');

UPDATE shared_schema.menu_items
SET reference  = '#ai-chat',
    text       = E'\u05e9\u05d0\u05dc\u05d5\u05ea AI',
    sort_order = 85,
    is_active  = true
WHERE name = 'ai_chat';

-- ─── 2. Actions + role grants ─────────────────────────────────────────────────
DO $$
DECLARE
    v_button_type_id      INTEGER;
    v_page_action_type_id INTEGER;
    v_menu_type_id        INTEGER;
    v_action_id           INTEGER;
    v_role_rec            RECORD;
    v_action_name         TEXT;
BEGIN
    SELECT id INTO v_button_type_id
    FROM shared_schema.action_types
    WHERE lower(name) IN ('button', 'onclick_button')
    LIMIT 1;

    SELECT id INTO v_page_action_type_id
    FROM shared_schema.action_types
    WHERE lower(name) IN ('page_action', 'page')
    LIMIT 1;

    SELECT id INTO v_menu_type_id
    FROM shared_schema.action_types
    WHERE lower(name) IN ('menu_item', 'menuitem')
    LIMIT 1;

    IF v_button_type_id IS NULL THEN
        RAISE EXCEPTION 'action_types row "button" not found';
    END IF;

    IF v_page_action_type_id IS NULL THEN
        RAISE EXCEPTION 'action_types row "page_action" not found';
    END IF;

    INSERT INTO shared_schema.actions (name, display_name, reference, description, action_type_id)
    VALUES
        ('ai_chat_page_action',   E'\u05d2\u05d9\u05e9\u05d4 \u05dc\u05e9\u05d0\u05dc\u05d5\u05ea AI',     'ai_chat',        'PAGE_ACCESS for /ai-chat',                    v_page_action_type_id),
        ('ai_chat_back',          E'\u05d7\u05d6\u05e8\u05d4 \u05de\u05e9\u05d0\u05dc\u05d5\u05ea AI',     'ai_chat',        'Back from AI chat',                           v_button_type_id),
        ('ai_chat_clear',         E'\u05e9\u05d9\u05d7\u05d4 \u05d7\u05d3\u05e9\u05d4 AI',                 'ai_chat',        'Clear AI chat conversation',                  v_button_type_id),
        ('ai_chat_send',          E'\u05e9\u05dc\u05d9\u05d7\u05ea \u05e9\u05d0\u05dc\u05ea AI',           'ai_chat',        'Send AI chat message',                        v_button_type_id),
        ('maindashboard_ai_chat', E'\u05e9\u05d0\u05dc\u05d5\u05ea AI',                                    'maindashboard',  'Open AI chat from main dashboard',            v_button_type_id)
    ON CONFLICT (name) DO NOTHING;

    IF v_menu_type_id IS NOT NULL THEN
        INSERT INTO shared_schema.actions (name, display_name, reference, description, action_type_id)
        VALUES (
            'ai_chat_menu',
            E'\u05e9\u05d0\u05dc\u05d5\u05ea AI',
            'ai_chat',
            'Menu item for /ai-chat',
            v_menu_type_id
        )
        ON CONFLICT (name) DO NOTHING;

        UPDATE shared_schema.menu_items mi
        SET action_id = a.id
        FROM shared_schema.actions a
        WHERE mi.name = 'ai_chat'
          AND a.name = 'ai_chat_menu'
          AND (mi.action_id IS DISTINCT FROM a.id);
    END IF;

    FOREACH v_action_name IN ARRAY ARRAY[
        'ai_chat_page_action',
        'ai_chat_back',
        'ai_chat_clear',
        'ai_chat_send',
        'ai_chat_menu',
        'maindashboard_ai_chat'
    ]
    LOOP
        SELECT id INTO v_action_id
        FROM shared_schema.actions
        WHERE name = v_action_name;

        IF v_action_id IS NOT NULL THEN
            FOR v_role_rec IN
                SELECT id AS role_id, entity_id
                FROM assist_schema.roles
            LOOP
                INSERT INTO assist_schema.roles_actions (entity_id, role_id, action_id)
                SELECT v_role_rec.entity_id, v_role_rec.role_id, v_action_id
                WHERE NOT EXISTS (
                    SELECT 1 FROM assist_schema.roles_actions
                    WHERE role_id = v_role_rec.role_id AND action_id = v_action_id
                );
            END LOOP;
        END IF;
    END LOOP;

    RAISE NOTICE 'AI chat security actions and menu seeded';
END $$;
