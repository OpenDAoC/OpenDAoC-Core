-- Move Old Thidranki from zone 299 (region 238) to zone 5 (region 5).
--
-- Zone 5 is the "Old Thidranki APK" clone (built as zone 501 / region 500 in the
-- zone editor). game1127 only loads zone IDs 0-499, so it was renumbered to 5.
-- Zone 5 sits in region 5 at the same offsets (64,72) as zone 299 in region 238,
-- so every world coordinate stays the same: only the region number changes.
--
-- Run with the game server stopped (characters are moved). Safe to run twice.
-- Zone 299 data in region 238 is left in place for rollback; nothing routes there.

START TRANSACTION;

-- Region 500 -> region 5.
UPDATE regions SET RegionID = 5, Name = 'Region5', Description = 'Old Thidranki'
WHERE RegionID = 500
  AND NOT EXISTS (SELECT 1 FROM (SELECT RegionID FROM regions WHERE RegionID = 5) r);

-- Zone 501 -> zone 5, in game.
UPDATE zones SET ZoneID = 5, RegionID = 5, Name = 'Old Thidranki', InGame = 1
WHERE ZoneID = 501
  AND NOT EXISTS (SELECT 1 FROM (SELECT ZoneID FROM zones WHERE ZoneID = 5) z);
UPDATE zones SET InGame = 0 WHERE ZoneID = 299;

-- Mobs already cloned into region 500 by the zone editor.
UPDATE mob SET Region = 5 WHERE Region = 500;

-- Thidranki Faste and the three portal keeps (all inside zone 299).
UPDATE keep SET Region = 5 WHERE KeepID IN (129, 151, 152, 182) AND Region = 238;

-- Keep doors: door ids are zone * 1000000 + fixture id.
INSERT INTO door (Name, Type, Z, Y, X, Heading, InternalID, Guild, Level, Realm, Flags, Locked,
                  Health, MaxHealth, LastTimeRowUpdated, Door_ID, IsPostern, State)
SELECT d.Name, d.Type, d.Z, d.Y, d.X, d.Heading, d.InternalID - 294000000, d.Guild, d.Level, d.Realm,
       d.Flags, d.Locked, d.Health, d.MaxHealth, NOW(), REPLACE(UUID(), '-', ''), d.IsPostern, d.State
FROM door d
WHERE d.InternalID BETWEEN 299000000 AND 299999999
  AND d.X BETWEEN 524288 AND 589823 AND d.Y BETWEEN 589824 AND 655359
  AND NOT EXISTS (SELECT 1 FROM (SELECT InternalID FROM door) e WHERE e.InternalID = d.InternalID - 294000000);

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

-- Battleground caps are looked up by zone id for Old Thidranki.
INSERT INTO battleground (RegionID, MinLevel, MaxLevel, MaxRealmLevel, LastTimeRowUpdated, Battleground_ID)
SELECT 5, b.MinLevel, b.MaxLevel, b.MaxRealmLevel, NOW(), 'Old Thidranki (BT, zone 5)'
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
