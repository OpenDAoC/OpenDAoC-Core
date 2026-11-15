-- Old Thidranki: zone 299 moves into its own region 5.
--
-- The "Old Thidranki APK" clone (zone editor zone 501 / region 500, later zone 5)
-- becomes zone 299 in region 5. The original zone 299 row in region 238 is kept as
-- zone 166 (not in game) for rollback. Same offsets (64,72), so every world
-- coordinate stays the same: only the region number changes, 238 -> 5.
--
-- Works on an untouched database (zone 299 in region 238) and on one that already ran
-- the earlier zone 5 migration. Run with the game server stopped. Safe to run twice.

START TRANSACTION;

-- Region 5: from the zone editor's region 500, otherwise a copy of region 238.
UPDATE regions SET RegionID = 5, Name = 'Region5', Description = 'Old Thidranki'
WHERE RegionID = 500
  AND NOT EXISTS (SELECT 1 FROM (SELECT RegionID FROM regions WHERE RegionID = 5) r);
INSERT INTO regions (RegionID, Name, Description, IP, Port, Expansion, HousingEnabled, DivingEnabled,
                     WaterLevel, ClassType, IsFrontier, LastTimeRowUpdated, Regions_ID)
SELECT 5, 'Region5', 'Old Thidranki', r.IP, r.Port, r.Expansion, r.HousingEnabled, r.DivingEnabled,
       r.WaterLevel, r.ClassType, r.IsFrontier, NOW(), REPLACE(UUID(), '-', '')
FROM regions r
WHERE r.RegionID = 238
  AND NOT EXISTS (SELECT 1 FROM (SELECT RegionID FROM regions WHERE RegionID = 5) e);

-- Keep the original region 238 zone as zone 166, out of game.
INSERT INTO zones (ZoneID, RegionID, Name, IsLava, DivingFlag, WaterLevel, OffsetY, OffsetX, Width, Height,
                   Experience, Realmpoints, Bountypoints, Coin, Realm, LastTimeRowUpdated, Zones_ID, InGame)
SELECT 166, 238, 'Old Thidranki (region 238)', z.IsLava, z.DivingFlag, z.WaterLevel, z.OffsetY, z.OffsetX,
       z.Width, z.Height, z.Experience, z.Realmpoints, z.Bountypoints, z.Coin, z.Realm, NOW(),
       REPLACE(UUID(), '-', ''), 0
FROM zones z
WHERE z.ZoneID = 299 AND z.RegionID = 238
  AND NOT EXISTS (SELECT 1 FROM (SELECT ZoneID FROM zones WHERE ZoneID = 166) e);

-- Zone 299 now lives in region 5. Drop the interim zone 5 and the editor's zone 501.
UPDATE zones SET RegionID = 5, Name = 'Old Thidranki', InGame = 1 WHERE ZoneID = 299;
DELETE FROM zones WHERE ZoneID IN (5, 501);

-- Mobs already cloned into region 500 by the zone editor.
UPDATE mob SET Region = 5 WHERE Region = 500;
-- No clone: move zone 299's own mobs instead.
UPDATE mob SET Region = 5
WHERE Region = 238 AND X BETWEEN 524288 AND 589823 AND Y BETWEEN 589824 AND 655359
  AND NOT EXISTS (SELECT 1 FROM (SELECT Region FROM mob WHERE Region = 5 LIMIT 1) e);

-- Thidranki Faste and the three portal keeps (all inside zone 299).
UPDATE keep SET Region = 5 WHERE KeepID IN (129, 151, 152, 182) AND Region = 238;

-- Door ids are zone * 1000000 + fixture id, so the zone 299 doors stay as they are.
-- Remove the zone 5 copies the earlier migration made.
DELETE FROM door WHERE InternalID BETWEEN 5000000 AND 5999999;

-- Crafting stations inside zone 299.
UPDATE worldobject SET Region = 5
WHERE Region = 238 AND X BETWEEN 524288 AND 589823 AND Y BETWEEN 589824 AND 655359;

-- Teleport destinations (ThidAPK/MPK/HPK/CK) and the GM jump point.
UPDATE teleport SET RegionID = 5 WHERE RegionID = 238;
UPDATE jumppoint SET Region = 5 WHERE Region = 238 AND Name = 'thid';

-- Ethereal orb loot generators are per region.
INSERT INTO lootgenerator (MobName, MobGuild, MobFaction, RegionID, LootGeneratorClass, ExclusivePriority,
                           LastTimeRowUpdated, LootGenerator_ID)
SELECT g.MobName, g.MobGuild, g.MobFaction, 5, g.LootGeneratorClass, g.ExclusivePriority, NOW(),
       CONCAT(g.LootGenerator_ID, '-zone5')
FROM lootgenerator g
WHERE g.RegionID = 238
  AND NOT EXISTS (SELECT 1 FROM (SELECT LootGenerator_ID FROM lootgenerator) e
                  WHERE e.LootGenerator_ID = CONCAT(g.LootGenerator_ID, '-zone5'));

-- Battleground caps are looked up by zone id (299) and, in some places, region id (5).
INSERT INTO battleground (RegionID, MinLevel, MaxLevel, MaxRealmLevel, LastTimeRowUpdated, Battleground_ID)
SELECT 5, b.MinLevel, b.MaxLevel, b.MaxRealmLevel, NOW(), 'Old Thidranki (BT, region 5)'
FROM battleground b
WHERE b.RegionID = 299
  AND NOT EXISTS (SELECT 1 FROM (SELECT RegionID FROM battleground) e WHERE e.RegionID = 5);

-- Characters and autobots standing or bound in zone 299 keep their coordinates.
UPDATE dolcharacters SET Region = 5
WHERE Region = 238 AND Xpos BETWEEN 524288 AND 589823 AND Ypos BETWEEN 589824 AND 655359;
UPDATE dolcharacters SET BindRegion = 5
WHERE BindRegion = 238 AND BindXpos BETWEEN 524288 AND 589823 AND BindYpos BETWEEN 589824 AND 655359;
UPDATE autobot SET Region = 5
WHERE Region = 238 AND X BETWEEN 524288 AND 589823 AND Y BETWEEN 589824 AND 655359;

COMMIT;
