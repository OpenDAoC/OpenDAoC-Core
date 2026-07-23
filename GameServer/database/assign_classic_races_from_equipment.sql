-- Assign the classic armor races to humanoid NPC templates from their worn armor.
--
-- Armor object-type mapping:
--   32 Cloth      -> classic_cloth
--   33 Leather    -> classic_leather
--   34 Studded    -> classic_studdedleather
--   35 Chain      -> classic_chain
--   36 Plate      -> classic_plate
--   37 Reinforced -> classic_studdedleather
--   38 Scale      -> classic_chain
--
-- Item_Type = Slot is intentional: Model values are reused by unrelated item
-- templates, so joining on Model alone can produce false armor-type matches.
-- If a template contains multiple armor types, prefer torso armor, then the
-- type represented by the most armor slots, then the heavier armor type.

WITH
ArmorCandidates AS
(
    SELECT
        e.TemplateID,
        i.Object_Type,
        MAX(CASE WHEN e.Slot = 25 THEN 1 ELSE 0 END) AS HasTorso,
        COUNT(DISTINCT e.Slot) AS ArmorSlotCount,
        CASE i.Object_Type
            WHEN 32 THEN 2 -- Cloth
            WHEN 33 THEN 3 -- Leather
            WHEN 34 THEN 4 -- Studded
            WHEN 37 THEN 4 -- Reinforced: same classic visual race as Studded
            WHEN 35 THEN 5 -- Chain
            WHEN 38 THEN 5 -- Scale: use the classic Chain race
            WHEN 36 THEN 7 -- Plate
        END AS ArmorPriority
    FROM npcequipment e
    JOIN itemtemplate i
        ON i.Model = e.Model
       AND i.Item_Type = e.Slot
       AND i.Object_Type IN (32, 33, 34, 35, 36, 37, 38)
    JOIN
    (
        SELECT DISTINCT EquipmentTemplateID
        FROM npctemplate
        WHERE BodyType = 6
          AND EquipmentTemplateID IS NOT NULL
          AND EquipmentTemplateID <> ''
    ) humanoid_equipment
        ON humanoid_equipment.EquipmentTemplateID = e.TemplateID
    WHERE e.Slot IN (21, 22, 23, 25, 27, 28)
    GROUP BY e.TemplateID, i.Object_Type
),
BestArmor AS
(
    SELECT c.TemplateID, c.Object_Type
    FROM ArmorCandidates c
    JOIN
    (
        SELECT
            TemplateID,
            MAX(HasTorso * 100000 + ArmorSlotCount * 100 + ArmorPriority) AS SelectionScore
        FROM ArmorCandidates
        GROUP BY TemplateID
    ) best
        ON best.TemplateID = c.TemplateID
       AND best.SelectionScore = c.HasTorso * 100000
                              + c.ArmorSlotCount * 100
                              + c.ArmorPriority
)
SELECT
    n.TemplateId,
    n.Name,
    n.Race AS CurrentRace,
    b.Object_Type,
    CASE b.Object_Type
        WHEN 32 THEN 'classic_cloth'
        WHEN 33 THEN 'classic_leather'
        WHEN 34 THEN 'classic_studdedleather'
        WHEN 35 THEN 'classic_chain'
        WHEN 36 THEN 'classic_plate'
        WHEN 37 THEN 'classic_studdedleather'
        WHEN 38 THEN 'classic_chain'
    END AS NewRace_ID,
    r.ID AS NewRace
FROM npctemplate n
JOIN BestArmor b
    ON b.TemplateID = n.EquipmentTemplateID
JOIN race r
    ON r.Race_ID = CASE b.Object_Type
        WHEN 32 THEN 'classic_cloth'
        WHEN 33 THEN 'classic_leather'
        WHEN 34 THEN 'classic_studdedleather'
        WHEN 35 THEN 'classic_chain'
        WHEN 36 THEN 'classic_plate'
        WHEN 37 THEN 'classic_studdedleather'
        WHEN 38 THEN 'classic_chain'
    END
WHERE n.BodyType = 6
ORDER BY n.TemplateId;

-- Run the preview above first, then run this update. MariaDB does not accept
-- the CTE directly in front of UPDATE on all supported server versions, so
-- materialize the assignment set in a temporary table first.
DROP TEMPORARY TABLE IF EXISTS classic_npc_race_assignments;

CREATE TEMPORARY TABLE classic_npc_race_assignments AS
WITH
ArmorCandidates AS
(
    SELECT
        e.TemplateID,
        i.Object_Type,
        MAX(CASE WHEN e.Slot = 25 THEN 1 ELSE 0 END) AS HasTorso,
        COUNT(DISTINCT e.Slot) AS ArmorSlotCount,
        CASE i.Object_Type
            WHEN 32 THEN 2
            WHEN 33 THEN 3
            WHEN 34 THEN 4
            WHEN 37 THEN 4
            WHEN 35 THEN 5
            WHEN 38 THEN 5
            WHEN 36 THEN 7
        END AS ArmorPriority
    FROM npcequipment e
    JOIN itemtemplate i
        ON i.Model = e.Model
       AND i.Item_Type = e.Slot
       AND i.Object_Type IN (32, 33, 34, 35, 36, 37, 38)
    JOIN
    (
        SELECT DISTINCT EquipmentTemplateID
        FROM npctemplate
        WHERE BodyType = 6
          AND EquipmentTemplateID IS NOT NULL
          AND EquipmentTemplateID <> ''
    ) humanoid_equipment
        ON humanoid_equipment.EquipmentTemplateID = e.TemplateID
    WHERE e.Slot IN (21, 22, 23, 25, 27, 28)
    GROUP BY e.TemplateID, i.Object_Type
),
BestArmor AS
(
    SELECT c.TemplateID, c.Object_Type
    FROM ArmorCandidates c
    JOIN
    (
        SELECT
            TemplateID,
            MAX(HasTorso * 100000 + ArmorSlotCount * 100 + ArmorPriority) AS SelectionScore
        FROM ArmorCandidates
        GROUP BY TemplateID
    ) best
        ON best.TemplateID = c.TemplateID
       AND best.SelectionScore = c.HasTorso * 100000
                              + c.ArmorSlotCount * 100
                              + c.ArmorPriority
)
SELECT DISTINCT
    n.TemplateId,
    r.ID AS Race
FROM npctemplate n
JOIN BestArmor b
    ON b.TemplateID = n.EquipmentTemplateID
JOIN race r
    ON r.Race_ID = CASE b.Object_Type
        WHEN 32 THEN 'classic_cloth'
        WHEN 33 THEN 'classic_leather'
        WHEN 34 THEN 'classic_studdedleather'
        WHEN 35 THEN 'classic_chain'
        WHEN 36 THEN 'classic_plate'
        WHEN 37 THEN 'classic_studdedleather'
        WHEN 38 THEN 'classic_chain'
    END
WHERE n.BodyType = 6;

UPDATE npctemplate n
JOIN classic_npc_race_assignments a
    ON a.TemplateId = n.TemplateId
SET n.Race = a.Race
WHERE n.BodyType = 6;

DROP TEMPORARY TABLE classic_npc_race_assignments;
