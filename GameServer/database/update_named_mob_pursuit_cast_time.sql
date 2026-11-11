-- Apply to installations that already have the named mob pursuit spells.
-- CastTime is stored in seconds. Restart the server to reload the spell cache.
UPDATE `spell`
SET `CastTime` = 4
WHERE (`SpellID` = 62840 AND `Spell_ID` = 'bt-named-pursuit-hamstring')
   OR (`SpellID` = 62841 AND `Spell_ID` = 'bt-named-pursuit-disease')
   OR (`SpellID` = 62842 AND `Spell_ID` = 'bt-named-pursuit-venom')
   OR (`SpellID` = 62843 AND `Spell_ID` = 'bt-named-pursuit-strike');
