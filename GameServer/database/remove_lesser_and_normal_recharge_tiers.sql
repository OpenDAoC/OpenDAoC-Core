-- One recharge tier: remove Lesser and plain Recharge Stones/Fragments everywhere and call the Greater ones
-- "Recharge Stone" / "Recharge Fragment".
-- The greater ids (greater_recharge_stone[2|3], greater_recharge_fragment) stay as they are, so their drops,
-- recipe, charges and price are unchanged; Pattern.cs only checks that the id contains "recharge_stone".
-- Mobs that only dropped the removed fragments drop no fragment afterwards; the bounty merchant slot is left empty.

START TRANSACTION;

-- Drops
DELETE FROM loottemplate WHERE ItemTemplateID IN ('lesser_recharge_fragment', 'recharge_fragment');
DELETE FROM droptemplatexitemtemplate WHERE ItemTemplateID IN ('lesser_recharge_fragment', 'recharge_fragment');
DELETE FROM loototd WHERE ItemTemplateID IN ('lesser_recharge_fragment', 'recharge_fragment');
DELETE FROM characterxonetimedrop WHERE ItemTemplateID IN ('lesser_recharge_fragment', 'recharge_fragment');

-- Bounty merchants (Elaine, Vear, Saer) sold recharge_fragment
DELETE FROM merchantitem WHERE ItemTemplateID IN (
    'lesser_recharge_fragment', 'recharge_fragment',
    'lesser_recharge_stone', 'lesser_recharge_stone2', 'lesser_recharge_stone3',
    'recharge_stone', 'recharge_stone2', 'recharge_stone3');

-- Alchemy recipes for the lesser and plain stones
DELETE FROM craftedxitem WHERE CraftedItemId_nb IN (
    'lesser_recharge_stone', 'lesser_recharge_stone2', 'lesser_recharge_stone3',
    'recharge_stone', 'recharge_stone2', 'recharge_stone3');
DELETE FROM crafteditem WHERE Id_nb IN (
    'lesser_recharge_stone', 'lesser_recharge_stone2', 'lesser_recharge_stone3',
    'recharge_stone', 'recharge_stone2', 'recharge_stone3');

-- Items players already hold (backpacks, vaults, consignment)
DELETE FROM inventory WHERE ITemplate_Id IN (
    'lesser_recharge_fragment', 'recharge_fragment',
    'lesser_recharge_stone', 'lesser_recharge_stone2', 'lesser_recharge_stone3',
    'recharge_stone', 'recharge_stone2', 'recharge_stone3');

-- Templates
DELETE FROM itemtemplate WHERE Id_nb IN (
    'lesser_recharge_fragment', 'recharge_fragment',
    'lesser_recharge_stone', 'lesser_recharge_stone2', 'lesser_recharge_stone3',
    'recharge_stone', 'recharge_stone2', 'recharge_stone3');

-- Greater becomes the only tier
UPDATE itemtemplate SET Name = 'Recharge Stone'
WHERE Id_nb IN ('greater_recharge_stone', 'greater_recharge_stone2', 'greater_recharge_stone3');
UPDATE itemtemplate SET Name = 'Recharge Fragment' WHERE Id_nb = 'greater_recharge_fragment';

COMMIT;
