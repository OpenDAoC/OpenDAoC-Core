-- Install before starting a server with named mob pursuit enabled.
-- Rerunning this script preserves existing tuning. Conflicting spell IDs fail the insert.
START TRANSACTION;

INSERT INTO `spell`
    (`Spell_ID`, `SpellID`, `Name`, `Description`, `Target`, `Type`, `Range`,
     `Duration`, `Frequency`, `RecastDelay`, `Damage`, `DamageType`, `Value`,
     `MoveCast`, `ClientEffect`, `Icon`, `TooltipId`, `Message1`, `CastTime`)
SELECT pursuit.*
FROM (
    SELECT 'bt-named-pursuit-hamstring' AS `Spell_ID`, 62840 AS `SpellID`,
           'Hamstring' AS `Name`, 'Slows the target.' AS `Description`,
           'ENEMY' AS `Target`, 'SpeedDecrease' AS `Type`, 1200 AS `Range`,
           6 AS `Duration`, 0 AS `Frequency`, 12 AS `RecastDelay`,
           0 AS `Damage`, 10 AS `DamageType`, 50 AS `Value`, 1 AS `MoveCast`,
           5208 AS `ClientEffect`, 5208 AS `Icon`, 0 AS `TooltipId`,
           'Your pursuer hamstrings you, slowing your movement!' AS `Message1`, 4 AS `CastTime`
    UNION ALL
    SELECT 'bt-named-pursuit-disease', 62841, 'Pursuit Disease', 'Diseases the target.',
           'ENEMY', 'Disease', 1200, 10, 0, 12, 0, 10, 0, 1, 4375, 4375, 0,
           'Your pursuer leaves you diseased!', 4
    UNION ALL
    SELECT 'bt-named-pursuit-venom', 62842, 'Pursuit Venom', 'Deals matter damage over time.',
           'ENEMY', 'DamageOverTime', 1200, 6, 20, 12, 4, 14, 0, 1, 3411, 3411, 0,
           'Your pursuer''s venom seeps into your wounds!', 4
    UNION ALL
    SELECT 'bt-named-pursuit-strike', 62843, 'Pursuit Strike', 'Deals direct body damage.',
           'ENEMY', 'DirectDamage', 1200, 0, 0, 12, 12, 10, 0, 1, 310, 310, 0, '', 4
) AS pursuit
WHERE NOT EXISTS (
    SELECT 1 FROM `spell` AS existing
    WHERE existing.`Spell_ID` = pursuit.`Spell_ID` AND existing.`SpellID` = pursuit.`SpellID`
);

-- Custom snare immunity duration is in milliseconds.
INSERT INTO `spellxcustomvalues` (`CustomParamID`, `SpellXCustomValuesID`, `SpellID`, `KeyName`, `Value`)
SELECT 62840, 62840, 62840, 'SnareImmunityDuration', '15000'
FROM `spell`
WHERE `Spell_ID` = 'bt-named-pursuit-hamstring' AND `SpellID` = 62840
  AND NOT EXISTS (
      SELECT 1 FROM `spellxcustomvalues`
      WHERE `SpellID` = 62840 AND `KeyName` = 'SnareImmunityDuration'
  );

COMMIT;
