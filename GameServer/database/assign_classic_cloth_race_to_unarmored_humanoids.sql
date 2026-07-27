-- Assign classic_cloth to humanoid NPC templates that have no armor-slot
-- records in their equipment template. NULL or empty equipment template IDs
-- also qualify because they have no records in the armor slots below.

-- Preview
SELECT
    n.TemplateId,
    n.Name,
    n.EquipmentTemplateID,
    n.Race AS CurrentRace,
    r.ID AS NewRace
FROM npctemplate n
JOIN race r
    ON r.Race_ID = 'classic_cloth'
WHERE n.BodyType = 6
  AND NOT EXISTS
  (
      SELECT 1
      FROM npcequipment e
      WHERE e.TemplateID = n.EquipmentTemplateID
        AND e.Slot IN (21, 22, 23, 25, 27, 28)
  )
ORDER BY n.TemplateId;

-- Update
UPDATE npctemplate n
JOIN race r
    ON r.Race_ID = 'classic_cloth'
SET n.Race = r.ID
WHERE n.BodyType = 6
  AND NOT EXISTS
  (
      SELECT 1
      FROM npcequipment e
      WHERE e.TemplateID = n.EquipmentTemplateID
        AND e.Slot IN (21, 22, 23, 25, 27, 28)
  );
