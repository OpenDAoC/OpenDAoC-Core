-- Give Hibernian self AF its own client spell rows, allowing classic mode to
-- draw the green backing independently of the shared Albion shield IDs.
-- Select self haste by effect and target so targeted buffs and movement shouts
-- that share an icon retain their own presentation. Leave cast effects intact.
START TRANSACTION;

UPDATE spell
SET Icon = CASE Icon
    WHEN 1 THEN 4301 WHEN 5 THEN 4305 WHEN 7 THEN 4307
    WHEN 26 THEN 4308 WHEN 9 THEN 11010
END
WHERE Type = 'BaseArmorFactorBuff' AND Target = 'Self'
  AND (SpellID BETWEEN 4301 AND 4310 OR SpellID BETWEEN 11001 AND 11010)
  AND Icon IN (1, 5, 7, 26, 9);

UPDATE spell
SET Icon = CASE Icon
    WHEN 402 THEN 15043 WHEN 404 THEN 15044 WHEN 405 THEN 15045
    WHEN 406 THEN 15046 WHEN 407 THEN 5107 WHEN 3211 THEN 15043
END
WHERE Type = 'CombatSpeedBuff' AND Target = 'Self'
  AND Icon IN (402, 404, 405, 406, 407, 3211);

-- Proc, potion, and pet spell records also use the HasteBuff handler. Some
-- borrow damage-proc or Hunter spell IDs, so only redirect self effects.
UPDATE spell
SET Icon = CASE Icon
    WHEN 4057 THEN 5107 WHEN 5056 THEN 5107
    WHEN 13045 THEN 5101 WHEN 13046 THEN 5103 WHEN 13047 THEN 5105
    WHEN 13048 THEN 5106 WHEN 13049 THEN 5107
END
WHERE Type = 'HasteBuff' AND Target = 'Self'
  AND Icon IN (4057, 5056, 13045, 13046, 13047, 13048, 13049);

UPDATE spell
SET Icon = CASE Icon WHEN 3213 THEN 5103 ELSE 5105 END
WHERE Type = 'CelerityBuff' AND Target = 'Self' AND Icon IN (3213, 3214, 3236);

COMMIT;
