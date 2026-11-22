-- Give the two Cure Disease ranks distinct client spell IDs. The 3071 and
-- 3125 entries have identical modern artwork and animation data.
START TRANSACTION;

UPDATE spell SET Icon = 3071
WHERE SpellID = 3125 AND Name = 'Cure Disease' AND Icon = 3125;

UPDATE spell SET Icon = 3125
WHERE Name = 'Cure Disease II' AND (
    (SpellID = 48 AND Icon = 1372) OR
    (SpellID = 49 AND Icon = 3071) OR
    (SpellID = 50 AND Icon = 4869)
);

COMMIT;
