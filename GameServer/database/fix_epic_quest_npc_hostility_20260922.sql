-- Apply with the Epic Quest update. IDs and current positions were checked
-- against production on 2026-09-22. The Director definitions carry matching
-- changes for fresh databases and later reloads.
START TRANSACTION;

-- The naked Director Creeper overlaps the equipped original used by the quest.
DELETE FROM mob
WHERE Mob_ID = 'epic-hibernia-essence-creeper';

-- Harkin is a friendly captive; he must not clear the surrounding camp.
UPDATE mob SET AggroLevel = 0, AggroRange = 0, Flags = Flags | 16
WHERE Mob_ID = 'c0982b15-d36d-442a-b3bc-da853a66ef59';

-- These actors must allow conversation before combat or rescue.
UPDATE mob SET AggroLevel = 0, AggroRange = 0
WHERE Mob_ID IN ('100030893', '100030675');

-- These actors now bind to existing production Mob_IDs; remove the obsolete
-- script-owned rows so their former spawns are not duplicated.
DELETE FROM mob
WHERE Mob_ID IN ('epic-hibernia-harmony-old-hermit-lough-gur',
                 'epic-hibernia-harmony-riocard-connacht');

-- These neutral combat targets were persisted with the PEACE bit set.
UPDATE mob SET Realm = 0, AggroLevel = 0, AggroRange = 0, Flags = Flags & ~16
WHERE Mob_ID IN ('epic-hibernia-focus-bas',
                 'a7bfb7b6-21dd-4216-b88b-d38104968b4b',
                 '9cf7df67-0d7f-467a-8699-0d4efc2975b4');

-- The faerie witnesses must wait for the player to start dialogue.
UPDATE mob SET AggroLevel = 0, AggroRange = 0, Flags = Flags & ~16
WHERE Mob_ID IN ('epic-hibernia-tree-faerie', 'epic-hibernia-cadoc');

-- Midgard's Danica and Tir na Nog's Harkin are friendly quest contacts.
UPDATE mob SET Realm = 2, AggroLevel = 0, AggroRange = 0, Flags = Flags | 16
WHERE Mob_ID = 'epic-midgard-mystic-danica';
UPDATE mob SET AggroLevel = 0, AggroRange = 0, Flags = Flags | 16
WHERE Mob_ID = 'epic-hibernia-harmony-harkin';

COMMIT;
