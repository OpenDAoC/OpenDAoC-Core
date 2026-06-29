-- Inserts endgame loot merchants directly into mob and merchantitem.
-- Default matches the original command request: /merchants create endgame 3.
-- Merchant NPC rows are intentionally hardcoded. Item rows are grouped by the
-- zone name of mobs associated with each item's first loottemplate list, then
-- split into merchant pages by itemtemplate.Item_Type.

SET @bt_endgame_realm := 3;
SET @bt_max_pages := 5;
SET @bt_page_size := 30;
SET @bt_prefix := CONCAT('bt_sql_endgame_r', @bt_endgame_realm, '_region240_');

DROP TEMPORARY TABLE IF EXISTS bt_endgame_source_items;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_source_loot_lists;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_candidate_mob_zones;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_ranked_zone_candidates;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_item_zones;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_item_type_pages;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_ranked_items;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_merchants;

CREATE TEMPORARY TABLE bt_endgame_source_items AS
SELECT
    it.Id_nb AS ItemTemplateID,
    it.Name AS ItemName,
    it.Item_Type AS ItemType,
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

CREATE TEMPORARY TABLE bt_endgame_source_loot_lists AS
SELECT DISTINCT LootListId
FROM bt_endgame_source_items;

CREATE TEMPORARY TABLE bt_endgame_candidate_mob_zones AS
SELECT
    sl.LootListId,
    z.ZoneID,
    z.Name AS ZoneName,
    COUNT(*) AS MatchCount
FROM bt_endgame_source_loot_lists sl
JOIN mob m ON m.LootListID = sl.LootListId
JOIN zones z
    ON z.RegionID = m.Region
   AND FLOOR(m.X / 8192) >= z.OffsetX
   AND FLOOR(m.X / 8192) < z.OffsetX + z.Width
   AND FLOOR(m.Y / 8192) >= z.OffsetY
   AND FLOOR(m.Y / 8192) < z.OffsetY + z.Height
GROUP BY sl.LootListId, z.ZoneID, z.Name

UNION ALL

SELECT
    sl.LootListId,
    z.ZoneID,
    z.Name AS ZoneName,
    COUNT(*) AS MatchCount
FROM bt_endgame_source_loot_lists sl
JOIN mob m ON m.Name = sl.LootListId
JOIN zones z
    ON z.RegionID = m.Region
   AND FLOOR(m.X / 8192) >= z.OffsetX
   AND FLOOR(m.X / 8192) < z.OffsetX + z.Width
   AND FLOOR(m.Y / 8192) >= z.OffsetY
   AND FLOOR(m.Y / 8192) < z.OffsetY + z.Height
GROUP BY sl.LootListId, z.ZoneID, z.Name

UNION ALL

SELECT
    sl.LootListId,
    z.ZoneID,
    z.Name AS ZoneName,
    COUNT(*) AS MatchCount
FROM bt_endgame_source_loot_lists sl
JOIN mobxloottemplate mx ON mx.LootTemplateName = sl.LootListId
JOIN mob m ON m.Name = mx.MobName
JOIN zones z
    ON z.RegionID = m.Region
   AND FLOOR(m.X / 8192) >= z.OffsetX
   AND FLOOR(m.X / 8192) < z.OffsetX + z.Width
   AND FLOOR(m.Y / 8192) >= z.OffsetY
   AND FLOOR(m.Y / 8192) < z.OffsetY + z.Height
GROUP BY sl.LootListId, z.ZoneID, z.Name;

CREATE TEMPORARY TABLE bt_endgame_ranked_zone_candidates AS
SELECT
    totals.LootListId,
    totals.ZoneID,
    totals.ZoneName,
    totals.MatchCount,
    ROW_NUMBER() OVER (
        PARTITION BY totals.LootListId
        ORDER BY totals.MatchCount DESC, totals.ZoneName, totals.ZoneID
    ) AS ZoneRank
FROM (
    SELECT
        LootListId,
        ZoneID,
        ZoneName,
        SUM(MatchCount) AS MatchCount
    FROM bt_endgame_candidate_mob_zones
    GROUP BY LootListId, ZoneID, ZoneName
) totals;

CREATE TEMPORARY TABLE bt_endgame_item_zones AS
SELECT
    si.ItemTemplateID,
    si.ItemName,
    si.ItemType,
    COALESCE(rz.ZoneID, 0) AS ZoneID,
    COALESCE(rz.ZoneName, 'Unmapped Loot') AS ZoneName
FROM bt_endgame_source_items si
LEFT JOIN bt_endgame_ranked_zone_candidates rz
    ON rz.LootListId = si.LootListId
   AND rz.ZoneRank = 1;

CREATE TEMPORARY TABLE bt_endgame_item_type_pages AS
SELECT
    ordered.ZoneID,
    ordered.ZoneName,
    ordered.ItemType,
    FLOOR(ordered.TypeIndex / @bt_max_pages) AS SplitIndex,
    MOD(ordered.TypeIndex, @bt_max_pages) AS PageNumber
FROM (
    SELECT
        distinct_types.ZoneID,
        distinct_types.ZoneName,
        distinct_types.ItemType,
        ROW_NUMBER() OVER (
            PARTITION BY distinct_types.ZoneID, distinct_types.ZoneName
            ORDER BY distinct_types.ItemType
        ) - 1 AS TypeIndex
    FROM (
        SELECT DISTINCT ZoneID, ZoneName, ItemType
        FROM bt_endgame_item_zones
    ) distinct_types
) ordered;

CREATE TEMPORARY TABLE bt_endgame_ranked_items AS
SELECT
    iz.ZoneID,
    iz.ZoneName,
    iz.ItemType,
    iz.ItemTemplateID,
    iz.ItemName,
    itp.SplitIndex,
    itp.PageNumber,
    ROW_NUMBER() OVER (
        PARTITION BY iz.ZoneID, iz.ZoneName, iz.ItemType
        ORDER BY iz.ItemName, iz.ItemTemplateID
    ) - 1 AS SlotPosition
FROM bt_endgame_item_zones iz
JOIN bt_endgame_item_type_pages itp
    ON itp.ZoneID = iz.ZoneID
   AND itp.ZoneName = iz.ZoneName
   AND itp.ItemType = iz.ItemType;

CREATE TEMPORARY TABLE bt_endgame_merchants (
    MerchantIndex int NOT NULL,
    ItemListID varchar(255) NOT NULL,
    MobId varchar(255) NOT NULL,
    ZoneID int NOT NULL,
    ZoneName varchar(255) NOT NULL,
    SplitIndex int NOT NULL,
    ExpectedItemCount int NOT NULL,
    Name varchar(255) NOT NULL,
    GuildName varchar(255) NOT NULL,
    X int NOT NULL,
    Y int NOT NULL,
    Z int NOT NULL,
    Heading smallint unsigned NOT NULL,
    Model smallint unsigned NOT NULL,
    PRIMARY KEY (MerchantIndex),
    KEY IX_bt_endgame_merchants_zone (ZoneID, ZoneName, SplitIndex)
);

INSERT INTO bt_endgame_merchants (
    MerchantIndex,
    ItemListID,
    MobId,
    ZoneID,
    ZoneName,
    SplitIndex,
    ExpectedItemCount,
    Name,
    GuildName,
    X,
    Y,
    Z,
    Heading,
    Model
) VALUES
    (0,  CONCAT(@bt_prefix, '001'), CONCAT(@bt_prefix, 'mob_001'), 205, 'Bog of Cullen',        0, 9,  'Branwen Mirekeep',    'Bog of Cullen Merchant I',       611425, 772575, 4469, 3578, 338),
    (1,  CONCAT(@bt_prefix, '002'), CONCAT(@bt_prefix, 'mob_002'), 205, 'Bog of Cullen',        1, 4,  'Eleri Reedbinder',    'Bog of Cullen Merchant II',      611545, 772575, 4469, 3578, 552),
    (2,  CONCAT(@bt_prefix, '003'), CONCAT(@bt_prefix, 'mob_003'), 212, 'Breifine',             0, 11, 'Aedhan Valehand',     'Breifine Merchant I',            611305, 772575, 4469, 3578, 748),
    (3,  CONCAT(@bt_prefix, '004'), CONCAT(@bt_prefix, 'mob_004'), 212, 'Breifine',             1, 2,  'Mairead Hillledger',  'Breifine Merchant II',           611425, 772695, 4469, 3578, 1109),
    (4,  CONCAT(@bt_prefix, '005'), CONCAT(@bt_prefix, 'mob_005'), 208, 'Cursed Forest',        0, 17, 'Morna Darkbough',     'Cursed Forest Merchant I',       611425, 772455, 4469, 3578, 719),
    (5,  CONCAT(@bt_prefix, '006'), CONCAT(@bt_prefix, 'mob_006'), 208, 'Cursed Forest',        1, 12, 'Cian Shadowcache',    'Cursed Forest Merchant II',      611545, 772695, 4469, 3578, 678),
    (6,  CONCAT(@bt_prefix, '007'), CONCAT(@bt_prefix, 'mob_007'), 208, 'Cursed Forest',        2, 2,  'Nuala Rootkeeper',    'Cursed Forest Merchant III',     611305, 772695, 4469, 3578, 1158),
    (7,  CONCAT(@bt_prefix, '008'), CONCAT(@bt_prefix, 'mob_008'), 249, 'Darkness Falls',       0, 51, 'Velan Duskscrip',     'Darkness Falls Merchant I',      611545, 772455, 4469, 3578, 5),
    (8,  CONCAT(@bt_prefix, '009'), CONCAT(@bt_prefix, 'mob_009'), 249, 'Darkness Falls',       1, 11, 'Sariel Ashledger',    'Darkness Falls Merchant II',     611305, 772455, 4469, 3578, 963),
    (9,  CONCAT(@bt_prefix, '010'), CONCAT(@bt_prefix, 'mob_010'), 246, 'Dodens Gruva',         0, 8,  'Hrolf Deepdelver',    'Dodens Gruva Merchant I',        611665, 772575, 4469, 3578, 137),
    (10, CONCAT(@bt_prefix, '011'), CONCAT(@bt_prefix, 'mob_011'), 246, 'Dodens Gruva',         1, 1,  'Astrid Veinward',     'Dodens Gruva Merchant II',       611185, 772575, 4469, 3578, 801),
    (11, CONCAT(@bt_prefix, '012'), CONCAT(@bt_prefix, 'mob_012'), 214, 'Emain Macha',          0, 3,  'Siofra Spearleaf',    'Emain Macha Merchant',           611425, 772815, 4469, 3578, 221),
    (12, CONCAT(@bt_prefix, '013'), CONCAT(@bt_prefix, 'mob_013'), 180, 'Fomor',                0, 3,  'Brennus Tidebound',   'Fomor Merchant',                 611425, 772335, 4469, 3578, 344),
    (13, CONCAT(@bt_prefix, '014'), CONCAT(@bt_prefix, 'mob_014'), 11,  'Forest Sauvage',       0, 2,  'Ysane Thornward',     'Forest Sauvage Merchant',        611665, 772695, 4469, 3578, 449),
    (14, CONCAT(@bt_prefix, '015'), CONCAT(@bt_prefix, 'mob_015'), 277, 'Hall of the Corrupt',  0, 8,  'Caldus Sinwarden',    'Hall of the Corrupt Merchant',   611185, 772695, 4469, 3578, 365),
    (15, CONCAT(@bt_prefix, '016'), CONCAT(@bt_prefix, 'mob_016'), 276, 'Marfach Caverns',      0, 11, 'Nessa Stonewhisper',  'Marfach Caverns Merchant',       611665, 772455, 4469, 3578, 184),
    (16, CONCAT(@bt_prefix, '017'), CONCAT(@bt_prefix, 'mob_017'), 115, 'Odin''s Gate',         0, 3,  'Eirik Snowward',      'Odin''s Gate Merchant',          611185, 772455, 4469, 3578, 338),
    (17, CONCAT(@bt_prefix, '018'), CONCAT(@bt_prefix, 'mob_018'), 244, 'Passage of Conflict',  0, 5,  'Maelduin Warledger',  'Passage of Conflict Merchant',   611665, 772815, 4469, 3578, 552),
    (18, CONCAT(@bt_prefix, '019'), CONCAT(@bt_prefix, 'mob_019'), 216, 'Sheeroe Hills',        0, 16, 'Caerwyn Hillweave',   'Sheeroe Hills Merchant I',       611185, 772815, 4469, 3578, 748),
    (19, CONCAT(@bt_prefix, '020'), CONCAT(@bt_prefix, 'mob_020'), 216, 'Sheeroe Hills',        1, 15, 'Oran Briarvault',     'Sheeroe Hills Merchant II',      611425, 772935, 4469, 3578, 1109),
    (20, CONCAT(@bt_prefix, '021'), CONCAT(@bt_prefix, 'mob_021'), 248, 'Summoner''s Hall',     0, 17, 'Orlaith Runeveil',    'Summoner''s Hall Merchant I',    611425, 772215, 4469, 3578, 719),
    (21, CONCAT(@bt_prefix, '022'), CONCAT(@bt_prefix, 'mob_022'), 248, 'Summoner''s Hall',     1, 5,  'Faelan Starbinder',   'Summoner''s Hall Merchant II',   611545, 772815, 4469, 3578, 678),
    (22, CONCAT(@bt_prefix, '023'), CONCAT(@bt_prefix, 'mob_023'), 190, 'Tur Suil',             0, 5,  'Fintan Spirekeeper',  'Tur Suil Merchant',              611305, 772815, 4469, 3578, 1158),
    (23, CONCAT(@bt_prefix, '024'), CONCAT(@bt_prefix, 'mob_024'), 0,   'Unmapped Loot',        0, 38, 'Arawn Lostledger',    'Unmapped Loot Merchant I',       611545, 772335, 4469, 3578, 5),
    (24, CONCAT(@bt_prefix, '025'), CONCAT(@bt_prefix, 'mob_025'), 0,   'Unmapped Loot',        1, 12, 'Etain Greycache',     'Unmapped Loot Merchant II',      611305, 772335, 4469, 3578, 963),
    (25, CONCAT(@bt_prefix, '026'), CONCAT(@bt_prefix, 'mob_026'), 0,   'Unmapped Loot',        2, 6,  'Ruairi Nullward',     'Unmapped Loot Merchant III',     611665, 772335, 4469, 3578, 137);

START TRANSACTION;

DELETE FROM mob
WHERE Mob_ID LIKE CONCAT(@bt_prefix, 'mob_%')
   OR (
        ClassType = 'DOL.GS.GameMerchant'
        AND ItemsListTemplateID LIKE CONCAT(@bt_prefix, '%')
   );

DELETE FROM merchantitem
WHERE ItemListID LIKE CONCAT(@bt_prefix, '%')
   OR MerchantItem_ID LIKE CONCAT(@bt_prefix, '%');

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
    CONCAT(
        m.ItemListID,
        '_p',
        LPAD(ri.PageNumber + 1, 2, '0'),
        '_s',
        LPAD(ri.SlotPosition + 1, 2, '0')
    ) AS MerchantItem_ID,
    m.ItemListID,
    ri.ItemTemplateID,
    ri.PageNumber,
    ri.SlotPosition,
    UTC_TIMESTAMP() AS LastTimeRowUpdated,
    0 AS Price,
    1 AS StockCount
FROM bt_endgame_ranked_items ri
JOIN bt_endgame_merchants m
    ON m.ZoneID = ri.ZoneID
   AND m.ZoneName = ri.ZoneName
   AND m.SplitIndex = ri.SplitIndex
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
    Name,
    '' AS Suffix,
    GuildName AS Guild,
    '' AS ExamineArticle,
    '' AS MessageArticle,
    X,
    Y,
    Z,
    200 AS Speed,
    Heading,
    240 AS Region,
    Model,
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
    ItemListID AS ItemsListTemplateID,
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
    MobId AS Mob_ID,
    0 AS GeneratedLevel,
    ZoneName AS LootListID,
    0 AS ExplorationChestEnabled,
    '' AS ExplorationChestTag,
    NULL AS LastKilledTime
FROM bt_endgame_merchants
ORDER BY MerchantIndex;

COMMIT;

SELECT
    @bt_endgame_realm AS EndgameRealm,
    @bt_prefix AS GeneratedPrefix,
    (SELECT COUNT(*) FROM bt_endgame_merchants) AS HardcodedMerchantCount,
    (SELECT SUM(ExpectedItemCount) FROM bt_endgame_merchants) AS ExpectedItemCount,
    (
        SELECT COUNT(*)
        FROM bt_endgame_ranked_items ri
        JOIN bt_endgame_merchants m
            ON m.ZoneID = ri.ZoneID
           AND m.ZoneName = ri.ZoneName
           AND m.SplitIndex = ri.SplitIndex
    ) AS MatchedItemCount,
    (
        SELECT COUNT(*)
        FROM bt_endgame_ranked_items ri
        LEFT JOIN bt_endgame_merchants m
            ON m.ZoneID = ri.ZoneID
           AND m.ZoneName = ri.ZoneName
           AND m.SplitIndex = ri.SplitIndex
        WHERE m.MerchantIndex IS NULL
    ) AS UnmatchedItemCount,
    (SELECT MIN(GuildName) FROM bt_endgame_merchants) AS FirstGuildName,
    (SELECT MAX(GuildName) FROM bt_endgame_merchants) AS LastGuildName;

DROP TEMPORARY TABLE IF EXISTS bt_endgame_source_items;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_source_loot_lists;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_candidate_mob_zones;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_ranked_zone_candidates;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_item_zones;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_item_type_pages;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_ranked_items;
DROP TEMPORARY TABLE IF EXISTS bt_endgame_merchants;
