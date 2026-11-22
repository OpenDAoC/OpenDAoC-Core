-- Safe to rerun after the server has created BestiarySpecies.
-- IDs are permanent character bitmap positions. Let the database assign new ones.
INSERT INTO BestiarySpecies (Name, LastTimeRowUpdated)
SELECT candidate.Name, CURRENT_TIMESTAMP
FROM (
    SELECT MIN(TRIM(m.Name)) AS Name
    FROM Mob AS m
    WHERE m.Realm = 0
      AND m.Level > 0
      AND (m.Flags & 24) = 0  -- CANTTARGET (8) and PEACE (16)
      AND TRIM(m.Name) <> ''
    GROUP BY LOWER(TRIM(m.Name))
) AS candidate
WHERE NOT EXISTS (
    SELECT 1 FROM BestiarySpecies AS existing
    WHERE LOWER(existing.Name) = LOWER(candidate.Name)
)
ORDER BY candidate.Name;
