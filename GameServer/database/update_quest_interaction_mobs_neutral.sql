-- Quest dialogue targets must remain neutral until their scripted conversation
-- starts combat (where applicable). Keeping Realm = 0 leaves them attackable;
-- AggroLevel = 0 prevents proximity aggro from pre-empting the interaction.
--
-- Production values verified 2026-09-21. The predicates deliberately limit the
-- update to the exact hostile world objects referenced by Quest Director XML.

START TRANSACTION;

UPDATE mob
SET AggroLevel = 0
WHERE Realm = 0
  AND AggroLevel <> 0
  AND Mob_ID IN (
    '8bfa0b83-963c-4dcc-ad5a-71e5d21f59f6', -- Bran the Giant
    'f2a4ea82-abf2-41d4-8a6c-7eb572f2d2b8', -- Ciar
    'bbc6f10e-e829-40b9-8858-90e0fc831721', -- Edonia Rindasdottir
    '8ee1d1e5-0c6f-41a8-a557-ceedb6ff0314', -- Fressen
    '67468a7a-4770-4d76-a616-272993276678', -- Jordande
    'dc9cba7d-b5c8-43d1-b2f8-f3fd67bf60f7', -- Lucan
    '18f4d5e4-e799-460d-99b4-a8219187177f', -- Macnol
    '025ccff1-984f-4a16-978a-f902a6c6f91a', -- Sinyr
    'fe187832-1ad3-45ff-b92f-8bcb71897038'  -- Ulga
  );

-- GameNPC applies the linked template's aggro values after loading the Mob row.
-- Keep Ulga's singleton template neutral too, or the runtime value becomes
-- aggressive again even though the world-object row is neutral.
UPDATE NpcTemplate t
INNER JOIN mob m
  ON m.NPCTemplateID = t.TemplateId
SET t.AggroLevel = 0
WHERE m.Mob_ID = 'fe187832-1ad3-45ff-b92f-8bcb71897038' -- Ulga
  AND m.Realm = 0
  AND t.AggroLevel <> 0;

UPDATE NpcTemplate t
INNER JOIN mob m
  ON m.NPCTemplateID = t.TemplateId
SET t.AggroLevel = 0
WHERE m.Mob_ID IN (
    'bbc6f10e-e829-40b9-8858-90e0fc831721', -- Edonia Rindasdottir
    '025ccff1-984f-4a16-978a-f902a6c6f91a'  -- Sinyr
  )
  AND m.Realm = 0
  AND t.AggroLevel <> 0;

COMMIT;

SELECT m.Mob_ID, m.Name, m.Region, m.Realm, m.AggroLevel, m.AggroRange,
       t.TemplateId, t.AggroLevel AS TemplateAggroLevel, t.AggroRange AS TemplateAggroRange
FROM mob m
LEFT JOIN NpcTemplate t ON t.TemplateId = m.NPCTemplateID
WHERE m.Mob_ID IN (
  '8bfa0b83-963c-4dcc-ad5a-71e5d21f59f6',
  'f2a4ea82-abf2-41d4-8a6c-7eb572f2d2b8',
  'bbc6f10e-e829-40b9-8858-90e0fc831721',
  '8ee1d1e5-0c6f-41a8-a557-ceedb6ff0314',
  '67468a7a-4770-4d76-a616-272993276678',
  'dc9cba7d-b5c8-43d1-b2f8-f3fd67bf60f7',
  '18f4d5e4-e799-460d-99b4-a8219187177f',
  '025ccff1-984f-4a16-978a-f902a6c6f91a',
  'fe187832-1ad3-45ff-b92f-8bcb71897038'
)
ORDER BY m.Name;
