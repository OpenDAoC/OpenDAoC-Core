-- Inserts endgame loot merchants directly into mob and merchantitem.
-- Default matches the original command request: /merchants create endgame 3.
-- Change @bt_endgame_realm to 2 if you want the Midgard/Gjalpinulva set instead.

SET @bt_endgame_realm := 3;
SET @bt_spawn_region := 240;
SET @bt_capacity := 150;
SET @bt_page_size := 30;
SET @bt_spawn_spacing := 80;
SET @bt_prefix := CONCAT('bt_sql_endgame_r', @bt_endgame_realm, '_region', @bt_spawn_region, '_');

DROP TEMPORARY TABLE IF EXISTS bt_endgame_anchor;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_source_items;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_ranked_items;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_group_splits;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_normalized_names;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_source_names;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_group_names;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_merchant_source;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_merchants;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_model_pool;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_merchant_models;

CREATE TEMPORARY TABLE bt_endgame_anchor AS
SELECT
    X,
    Y,
    Z,
    Heading,
    Region
FROM mob
WHERE Region = @bt_spawn_region
  AND X <> 0
  AND Y <> 0
  AND (ClassType IS NULL OR ClassType <> 'DOL.GS.GameMerchant')
ORDER BY RAND()
LIMIT 1;

CREATE TEMPORARY TABLE bt_endgame_source_items AS
SELECT
    it.Id_nb AS ItemTemplateID,
    it.Name AS ItemName,
    first_lt.TemplateName AS LootListId
FROM itemtemplate it
JOIN (
    SELECT
        ItemTemplateID,
        MIN(TemplateName) AS TemplateName
    FROM loottemplate
    WHERE ItemTemplateID IS NOT NULL
      AND ItemTemplateID <> ''
      AND TemplateName IS NOT NULL
      AND TemplateName <> ''
    GROUP BY ItemTemplateID
) first_lt ON first_lt.ItemTemplateID = it.Id_nb
WHERE it.Realm = @bt_endgame_realm
  AND it.Utility > 60;

CREATE TEMPORARY TABLE bt_endgame_ranked_items AS
SELECT
    LootListId,
    ItemTemplateID,
    ItemName,
    ROW_NUMBER() OVER (PARTITION BY LootListId ORDER BY ItemName, ItemTemplateID) - 1 AS ItemIndex
FROM bt_endgame_source_items;

CREATE TEMPORARY TABLE bt_endgame_group_splits AS
SELECT
    LootListId,
    FLOOR(ItemIndex / @bt_capacity) AS SplitIndex,
    COUNT(*) AS ItemCount
FROM bt_endgame_ranked_items
GROUP BY LootListId, FLOOR(ItemIndex / @bt_capacity);

CREATE TEMPORARY TABLE bt_endgame_normalized_names AS
SELECT
    LootListId,
    TRIM(REPLACE(REPLACE(REPLACE(LootListId, '_', ' '), '-', ' '), '.', ' ')) AS NormalizedName,
    COUNT(*) AS SplitCount
FROM bt_endgame_group_splits
GROUP BY
    LootListId,
    TRIM(REPLACE(REPLACE(REPLACE(LootListId, '_', ' '), '-', ' '), '.', ' '));

CREATE TEMPORARY TABLE bt_endgame_source_names AS
SELECT
    LootListId,
    CASE
        WHEN NormalizedName = LOWER(NormalizedName) OR NormalizedName = UPPER(NormalizedName)
            THEN CONCAT(UPPER(LEFT(NormalizedName, 1)), LOWER(SUBSTRING(NormalizedName, 2)))
        ELSE NormalizedName
    END AS SourceName,
    SplitCount
FROM bt_endgame_normalized_names;

CREATE TEMPORARY TABLE bt_endgame_group_names AS
SELECT
    LootListId,
    CASE
        WHEN LOWER(RIGHT(SourceName, 1)) = 's'
            THEN CONCAT(SourceName, ''' Merchant')
        ELSE CONCAT(SourceName, '''s Merchant')
    END AS BaseGuildName,
    SplitCount
FROM bt_endgame_source_names;

CREATE TEMPORARY TABLE bt_endgame_merchant_source AS
SELECT
    gs.LootListId,
    gs.SplitIndex,
    gs.ItemCount,
    CASE
        WHEN gn.SplitCount > 1
            THEN CONCAT(gn.BaseGuildName, ' ', gs.SplitIndex + 1)
        ELSE gn.BaseGuildName
    END AS GuildName
FROM bt_endgame_group_splits gs
JOIN bt_endgame_group_names gn ON gn.LootListId = gs.LootListId;

CREATE TEMPORARY TABLE bt_endgame_merchants AS
SELECT
    numbered.MerchantIndex,
    CONCAT(@bt_prefix, LPAD(numbered.MerchantIndex + 1, 3, '0')) AS ItemListID,
    CONCAT(@bt_prefix, 'mob_', LPAD(numbered.MerchantIndex + 1, 3, '0')) AS MobId,
    numbered.LootListId,
    numbered.SplitIndex,
    numbered.ItemCount,
    numbered.GuildName
FROM (
    SELECT
        ROW_NUMBER() OVER (ORDER BY GuildName, LootListId, SplitIndex) - 1 AS MerchantIndex,
        LootListId,
        SplitIndex,
        ItemCount,
        GuildName
    FROM bt_endgame_merchant_source
) numbered;

CREATE TEMPORARY TABLE bt_endgame_model_pool AS
SELECT
    ROW_NUMBER() OVER (ORDER BY Mob_ID) - 1 AS ModelIndex,
    Model
FROM mob
WHERE Realm <> 0
  AND Model > 0;

SET @bt_model_count := (SELECT COUNT(*) FROM bt_endgame_model_pool);

CREATE TEMPORARY TABLE bt_endgame_merchant_models AS
SELECT
    pick.MerchantIndex,
    COALESCE(mp.Model, 9) AS Model
FROM (
    SELECT
        MerchantIndex,
        CASE
            WHEN @bt_model_count > 0 THEN FLOOR(RAND() * @bt_model_count)
            ELSE NULL
        END AS ModelIndex
    FROM bt_endgame_merchants
) pick
LEFT JOIN bt_endgame_model_pool mp ON mp.ModelIndex = pick.ModelIndex;

START TRANSACTION;

DELETE FROM mob
WHERE ClassType = 'DOL.GS.GameMerchant'
  AND ItemsListTemplateID LIKE CONCAT(@bt_prefix, '%');

DELETE FROM merchantitem
WHERE ItemListID LIKE CONCAT(@bt_prefix, '%');

INSERT INTO merchantitem (
    MerchantItem_ID,
    ItemListID,
    ItemTemplateID,
    PageNumber,
    SlotPosition,
    LastTimeRowUpdated,
    Price,
    StockCount
)
SELECT
    CONCAT(m.ItemListID, '_item_', LPAD(MOD(ri.ItemIndex, @bt_capacity) + 1, 3, '0')) AS MerchantItem_ID,
    m.ItemListID,
    ri.ItemTemplateID,
    FLOOR(MOD(ri.ItemIndex, @bt_capacity) / @bt_page_size) AS PageNumber,
    MOD(MOD(ri.ItemIndex, @bt_capacity), @bt_page_size) AS SlotPosition,
    UTC_TIMESTAMP() AS LastTimeRowUpdated,
    0 AS Price,
    1 AS StockCount
FROM bt_endgame_ranked_items ri
JOIN bt_endgame_merchants m
    ON m.LootListId = ri.LootListId
   AND m.SplitIndex = FLOOR(ri.ItemIndex / @bt_capacity)
CROSS JOIN bt_endgame_anchor
ORDER BY m.MerchantIndex, PageNumber, SlotPosition;

INSERT INTO mob (
    ClassType,
    TranslationId,
    Name,
    Suffix,
    Guild,
    ExamineArticle,
    MessageArticle,
    X,
    Y,
    Z,
    Speed,
    Heading,
    Region,
    Model,
    Size,
    Strength,
    Constitution,
    Dexterity,
    Quickness,
    Intelligence,
    Piety,
    Empathy,
    Charisma,
    Level,
    Realm,
    EquipmentTemplateID,
    ItemsListTemplateID,
    NPCTemplateID,
    Race,
    Flags,
    AggroLevel,
    AggroRange,
    MeleeDamageType,
    RespawnInterval,
    FactionID,
    BodyType,
    HouseNumber,
    Brain,
    PathID,
    MaxDistance,
    OwnerID,
    RoamingRange,
    IsCloakHoodUp,
    Gender,
    PackageID,
    VisibleWeaponSlots,
    LastTimeRowUpdated,
    Mob_ID,
    GeneratedLevel,
    LootListID,
    ExplorationChestEnabled,
    ExplorationChestTag,
    LastKilledTime
)
SELECT
    'DOL.GS.GameMerchant' AS ClassType,
    '' AS TranslationId,
    CONCAT('Endgame Merchant ', m.MerchantIndex + 1) AS Name,
    '' AS Suffix,
    m.GuildName AS Guild,
    '' AS ExamineArticle,
    '' AS MessageArticle,
    CASE
        WHEN m.MerchantIndex = 0 THEN a.X
        ELSE a.X + (((m.MerchantIndex - 1) % 12) - 5) * @bt_spawn_spacing
    END AS X,
    CASE
        WHEN m.MerchantIndex = 0 THEN a.Y
        ELSE a.Y + (FLOOR((m.MerchantIndex - 1) / 12) - 4) * @bt_spawn_spacing
    END AS Y,
    a.Z AS Z,
    200 AS Speed,
    a.Heading AS Heading,
    a.Region AS Region,
    COALESCE(mm.Model, 9) AS Model,
    50 AS Size,
    30 AS Strength,
    30 AS Constitution,
    30 AS Dexterity,
    30 AS Quickness,
    30 AS Intelligence,
    30 AS Piety,
    30 AS Empathy,
    30 AS Charisma,
    50 AS Level,
    @bt_endgame_realm AS Realm,
    '' AS EquipmentTemplateID,
    m.ItemListID AS ItemsListTemplateID,
    -1 AS NPCTemplateID,
    0 AS Race,
    0 AS Flags,
    0 AS AggroLevel,
    0 AS AggroRange,
    2 AS MeleeDamageType,
    -1 AS RespawnInterval,
    0 AS FactionID,
    0 AS BodyType,
    0 AS HouseNumber,
    '' AS Brain,
    '' AS PathID,
    0 AS MaxDistance,
    '' AS OwnerID,
    0 AS RoamingRange,
    0 AS IsCloakHoodUp,
    0 AS Gender,
    '' AS PackageID,
    0 AS VisibleWeaponSlots,
    UTC_TIMESTAMP() AS LastTimeRowUpdated,
    m.MobId AS Mob_ID,
    0 AS GeneratedLevel,
    m.LootListId AS LootListID,
    0 AS ExplorationChestEnabled,
    '' AS ExplorationChestTag,
    NULL AS LastKilledTime
FROM bt_endgame_merchants m
LEFT JOIN bt_endgame_merchant_models mm ON mm.MerchantIndex = m.MerchantIndex
CROSS JOIN bt_endgame_anchor a
ORDER BY m.MerchantIndex;

COMMIT;

SELECT
    @bt_endgame_realm AS EndgameRealm,
    @bt_spawn_region AS SpawnRegion,
    @bt_prefix AS GeneratedPrefix,
    (SELECT COUNT(*) FROM bt_endgame_anchor) AS AnchorCount,
    (SELECT COUNT(*) FROM bt_endgame_model_pool) AS ModelPoolCount,
    (SELECT COUNT(*) FROM bt_endgame_merchants) AS MerchantCount,
    (SELECT SUM(ItemCount) FROM bt_endgame_merchants) AS ItemCount,
    (SELECT MIN(GuildName) FROM bt_endgame_merchants) AS FirstGuildName,
    (SELECT MAX(GuildName) FROM bt_endgame_merchants) AS LastGuildName;

DROP TEMPORARY TABLE IF EXISTS bt_endgame_anchor;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_source_items;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_ranked_items;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_group_splits;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_normalized_names;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_source_names;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_group_names;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_merchant_source;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_merchants;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_model_pool;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_merchant_models;
