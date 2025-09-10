using DOL.Database;
using DOL.GS;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.GS.Services;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace Blackthorn.GS
{
    /// <summary>
    /// RoamingScoutNPC analyzes player equipment and suggests upgrades from monsters in the same zone
    /// </summary>
    public class RoamingScoutNPC : GameNPC
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public RoamingScoutNPC() : base()
        {
        }

        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            TurnTo(player, 5000);

            try
            {
                ClearChat(player);
                AnalyzePlayerEquipment(player as BTPlayer);

                string msg = $"I've also heard mumurs around {LocalTownController.Name} about monsters which haven't been killed in a while, they apparently drop items which can be consumed! Here a few names I've heard whispers about:\n";

                var rareMobsList = MobDeathTrackingService.GetRareMobsInZone(player.CurrentZone.ID);

                foreach (string mob in rareMobsList.OrderBy(a => a))
                {
                    msg += $"{mob}\n";
                }

                SayTo(player, msg);
            }
            catch (Exception ex)
            {
                log.Error($"Error analyzing equipment for player {player.Name}: {ex.Message}", ex);
                SayTo(player, "Hmm, something seems amiss with your gear. I cannot properly assess it at the moment.");
            }

            return true;
        }

        public override eQuestIndicator GetQuestIndicator(GamePlayer player)
        {
            return eQuestIndicator.Lesson;
        }

        //Keep this for the adventurer npc for now, but its being replaced by the launcher tstuff, im copy pasting this function for the launcher
        private void AnalyzePlayerEquipment(BTPlayer player)
        {
            // Get all equipped items
            var equippedItems = player.Inventory.EquippedItems?.ToList();
            var hasAnyEquipment = equippedItems != null && equippedItems.Any();

            // Calculate item "badness" score for existing items (item.Level - player.Level, lower is worse)
            var itemScores = new List<dynamic>();
            
            if (hasAnyEquipment)
            {
                itemScores = equippedItems
                    .Where(item => item != null && item.Level > 0)
                    .Select(item => new
                    {
                        Item = item,
                        Score = item.Level - player.Level,
                        // Heavily penalize under-leveled items, and give some priority to armor/weapons over jewelry.
                        BadnessScore = Math.Abs(item.Level - player.Level) + (item.Level < player.Level ? 100 : 0) + (item.Object_Type != (int)eObjectType.Magical ? 10 : 0),
                        IsMissingSlot = false
                    })
                    .OrderByDescending(x => x.BadnessScore) // Worst items first
                    .Take(5) // take 5 because we might remove some that aren't in importantSlots
                    .ToList<dynamic>();
            }

            // Check for missing equipment slots and add them as high priority items to recommend
            List<eInventorySlot> importantSlots = GetApplicableItemSlotsForCharacter(player);

            // Use importantSlots to remove any itemScores that for items we shouldn't recommend.
            // For example, if a Mercenary already has a ranged weapon that is low level, we still don't want to recommend a ranged weapon.
            itemScores = itemScores
                .Where(x =>
                    x.Item.Object_Type == (int)eObjectType.Magical ||
                    importantSlots.Contains((eInventorySlot)x.Item.Item_Type)
                )
                .ToList();

            foreach (var slot in importantSlots)
            {
                bool hasItemInSlot = hasAnyEquipment && equippedItems.Any(item => item != null && item.SlotPosition == (int)slot);
                
                if (!hasItemInSlot)
                {
                    // Create a virtual "missing" item with level 0 to trigger upgrade recommendations
                    itemScores.Add(new
                    {
                        Item = new
                        {
                            Name = GetSlotName(slot),
                            Level = 0,
                            Object_Type = GetObjectTypeForSlot(slot, player),
                            Item_Type = GetItemTypeForSlot(slot),
                            SlotPosition = (int)slot
                        },
                        Score = -player.Level, // Very bad score since level 0
                        BadnessScore = 1000 + (int)slot, // Very high badness score, but weapon slots get priority
                        IsMissingSlot = true
                    });
                }
            }

            // Re-sort by badness score with missing slots properly prioritized
            itemScores = itemScores.OrderByDescending(x => x.BadnessScore).Take(3).ToList();

            if (!itemScores.Any())
            {
                SayTo(player, $"Your equipment seems well-suited for your level, {player.Name}. I see no immediate improvements needed!");
                return;
            }

            // Special message if player has no equipment at all
            if (!hasAnyEquipment)
            {
                SayTo(player, $"Greetings {player.Name}! I see you're starting your adventure without any gear. Let me help you find some essential equipment!");
            }
            else
            {
                SayTo(player, $"Greetings {player.Name}! *examines your equipment carefully* Let me assess your gear...");
            }

            IEnumerable<GameNPC> npcList = this.GetNPCsInRadius(60000).OrderBy(a => a.GetDistanceTo(this));
            int suggestionsGiven = 0;
            List<UpgradeInfo> upgrades = new List<UpgradeInfo>();
            foreach (var itemScore in itemScores)
            {
                DbItemTemplate upgrade = null;
                string itemName = "";

                if (itemScore.IsMissingSlot)
                {
                    var upgradeInfo = FindUpgradeForItem(itemScore.Item.Object_Type, itemScore.Item.Item_Type, itemScore.Item.Level, player, npcList);
                    if (upgradeInfo != null)
                    {
                        upgrades.Add(upgradeInfo);
                        upgrade = upgradeInfo.Item;
                        itemName = itemScore.Item.Name;
                        var message = GenerateMissingSlotMessage(itemName, upgradeInfo.Monster, upgradeInfo.Town, player);
                        SayTo(player, message);
                        suggestionsGiven++;
                    }
                }
                else
                {
                    // For existing items that need upgrades
                    if (itemScore.Item.Level >= player.Level) continue;
                    var upgradeInfo = FindUpgradeForItem(itemScore.Item.Object_Type, itemScore.Item.Item_Type, itemScore.Item.Level, player, npcList);
                    if (upgradeInfo != null)
                    {
                        upgrades.Add(upgradeInfo);
                        upgrade = upgradeInfo.Item;
                        var message = GenerateRoleplayMessage(itemScore.Item, upgradeInfo.Monster, upgradeInfo.Town, player);
                        SayTo(player, message);
                        suggestionsGiven++;
                    }
                    continue; // Skip the missing slot logic below
                }

                /*
                // Handle missing slot recommendations
                if (upgrade != null)
                {
                    var upgradeInfo = FindUpgradeForItem(upgrade.Object_Type, upgrade.Item_Type, 0, player);
                    if (upgradeInfo != null)
                    {
                        var message = GenerateMissingSlotMessage(itemName, upgradeInfo.Monster, upgradeInfo.Town, player);
                        SayTo(player, message);
                        suggestionsGiven++;
                    }
                }*/ 
            }
            player.TempProperties.SetProperty($"adventurer_loot_recs", upgrades);

            if (suggestionsGiven == 0)
            {
                SayTo(player, "While some of your gear could use improvement, I'm afraid I don't know of any creatures in this area that carry suitable upgrades. You might need to venture further afield!");
            }
        }


        //currently unused
        public static List<UpgradeInfo> AnalyzePlayerEquipmentInternal(BTPlayer player)
        {
            // Get all equipped items
            var equippedItems = player.Inventory.EquippedItems?.ToList();
            var hasAnyEquipment = equippedItems != null && equippedItems.Any();

            // Calculate item "badness" score for existing items (item.Level - player.Level, lower is worse)
            var itemScores = new List<dynamic>();

            if (hasAnyEquipment)
            {
                itemScores = equippedItems
                    .Where(item => item != null && item.Level > 0)
                    .Select(item => new
                    {
                        Item = item,
                        Score = item.Level - player.Level,
                        // Heavily penalize under-leveled items, and give some priority to armor/weapons over jewelry.
                        BadnessScore = Math.Abs(item.Level - player.Level) + (item.Level < player.Level ? 100 : 0) + (item.Object_Type != (int)eObjectType.Magical ? 10 : 0),
                        IsMissingSlot = false
                    })
                    .OrderByDescending(x => x.BadnessScore) // Worst items first
                    .Take(5) // take 5 because we might remove some that aren't in importantSlots
                    .ToList<dynamic>();
            }

            // Check for missing equipment slots and add them as high priority items to recommend
            List<eInventorySlot> importantSlots = GetApplicableItemSlotsForCharacter(player);

            // Use importantSlots to remove any itemScores that for items we shouldn't recommend.
            // For example, if a Mercenary already has a ranged weapon that is low level, we still don't want to recommend a ranged weapon.
            itemScores = itemScores
                .Where(x =>
                    x.Item.Object_Type == (int)eObjectType.Magical ||
                    importantSlots.Contains((eInventorySlot)x.Item.Item_Type)
                )
                .ToList();

            foreach (var slot in importantSlots)
            {
                bool hasItemInSlot = hasAnyEquipment && equippedItems.Any(item => item != null && item.SlotPosition == (int)slot);

                if (!hasItemInSlot)
                {
                    // Create a virtual "missing" item with level 0 to trigger upgrade recommendations
                    itemScores.Add(new
                    {
                        Item = new
                        {
                            Name = GetSlotName(slot),
                            Level = 0,
                            Object_Type = GetObjectTypeForSlot(slot, player),
                            Item_Type = GetItemTypeForSlot(slot),
                            SlotPosition = (int)slot
                        },
                        Score = -player.Level, // Very bad score since level 0
                        BadnessScore = 1000 + (int)slot, // Very high badness score, but weapon slots get priority
                        IsMissingSlot = true
                    });
                }
            }

            // Re-sort by badness score with missing slots properly prioritized
            itemScores = itemScores.OrderByDescending(x => x.BadnessScore).Take(3).ToList();

            if (!itemScores.Any())
            {
                //SayTo(player, $"Your equipment seems well-suited for your level, {player.Name}. I see no immediate improvements needed!");
                return new List<UpgradeInfo>();
            }

            // Special message if player has no equipment at all
            if (!hasAnyEquipment)
            {
                //SayTo(player, $"Greetings {player.Name}! I see you're starting your adventure without any gear. Let me help you find some essential equipment!");
            }
            else
            {
                //SayTo(player, $"Greetings {player.Name}! *examines your equipment carefully* Let me assess your gear...");
            }

            List<UpgradeInfo> upgradeList = new List<UpgradeInfo>();

            IEnumerable<GameNPC> npcList = player.GetNPCsInRadius(60000).OrderBy(a => a.GetDistanceTo(player));
            int suggestionsGiven = 0;
            foreach (var itemScore in itemScores)
            {
                DbItemTemplate upgrade = null;
                string itemName = "";

                if (itemScore.IsMissingSlot)
                {
                    UpgradeInfo upgradeInfo = FindUpgradeForItem(itemScore.Item.Object_Type, itemScore.Item.Item_Type, itemScore.Item.Level, player, npcList);
                    if (upgradeInfo != null)
                    {
                        upgrade = upgradeInfo.Item;
                        itemName = itemScore.Item.Name;
                        var message = GenerateMissingSlotMessage(itemName, upgradeInfo.Monster, upgradeInfo.Town, player);

                        upgradeList.Add(upgradeInfo);
                        suggestionsGiven++;
                    }
                }
                else
                {
                    // For existing items that need upgrades
                    if (itemScore.Item.Level >= player.Level) continue;
                    var upgradeInfo = FindUpgradeForItem(itemScore.Item.Object_Type, itemScore.Item.Item_Type, itemScore.Item.Level, player, npcList);
                    if (upgradeInfo != null)
                    {
                        upgrade = upgradeInfo.Item;
                        //var message = GenerateRoleplayMessage(itemScore.Item, upgradeInfo.Monster, upgradeInfo.Town, player);
                        //SayTo(player, message);
                        upgradeList.Add(upgradeInfo);
                        suggestionsGiven++;
                    }
                    continue; // Skip the missing slot logic below
                }

                /*
                // Handle missing slot recommendations
                if (upgrade != null)
                {
                    var upgradeInfo = FindUpgradeForItem(upgrade.Object_Type, upgrade.Item_Type, 0, player);
                    if (upgradeInfo != null)
                    {
                        var message = GenerateMissingSlotMessage(itemName, upgradeInfo.Monster, upgradeInfo.Town, player);
                        SayTo(player, message);
                        suggestionsGiven++;
                    }
                }*/
            }

            if (suggestionsGiven == 0)
            {
                //SayTo(player, "While some of your gear could use improvement, I'm afraid I don't know of any creatures in this area that carry suitable upgrades. You might need to venture further afield!");
            }
            return upgradeList;
        }

        public class UpgradeInfo
        {
            public GameNPC Monster { get; set; }
            public DbItemTemplate Item { get; set; }
            public NPCArea_TownInfluence Town { get; set; }
        }

        static UpgradeInfo FindUpgradeForItem(int objectType, int slot, int level, GamePlayer player, IEnumerable<GameNPC> npcList)
        { 
            try
            {
                Stopwatch watch = Stopwatch.StartNew();
               
                // Get all NPCs in the same region as the player  
                foreach (var npc in npcList)//  npcsInRegion.Take(5).OrderBy(a => a.GetDistanceTo(this)))
                {
                    if (npc == null || string.IsNullOrEmpty(npc.LootListID)) continue;
                    if (npc.Level > player.Level + 3) continue;
                    if (npc.Level <= player.Level - 3) continue;
                    if (npc.Realm != eRealm.None) continue;
                    // Get the loot table for this mob

                    var set = LootGeneratorTemplateSets.GetSetForName(npc.LootListID); 
                    if (set == null) continue;

                    foreach (var item in set.Items)
                    {
                        var itemTemplate = item.Item;
                        // Check if this is the same type of item and an upgrade
                        if (itemTemplate.Object_Type == (int)objectType &&
                            itemTemplate.Item_Type == (int)slot &&
                            itemTemplate.Level > level)
                        {  

                            if (npc.LocalTownController == null)
                            {
                                npc.LocalTownController = QuestGenTimer.FindNearestTownInfluenceController(
                                npc.CurrentRegionID, npc.X, npc.Y, npc.Z);
                            }

                            watch.Stop();
                            log.Info($"FindUpgradeForItem took {watch.ElapsedMilliseconds}ms");
                            return new UpgradeInfo
                            {
                                Monster = npc,
                                Item = itemTemplate,
                                Town =  npc.LocalTownController
                            };
                        }
                    }
                }
                watch.Stop();
                log.Info($"FindUpgradeForItem took {watch.ElapsedMilliseconds}ms");
            }
            catch (Exception ex)
            {
                log.Error($"Error finding upgrade for item  : {ex.Message}", ex);
            }

            return null;
        }

        public void ClearChat(GamePlayer player)
        {
            GameObject obj = player.TargetObject;
            player.Out.SendChangeTarget(player);
            player.Out.SendMessage("", eChatType.CT_System, eChatLoc.CL_PopupWindow);
            player.Out.SendChangeTarget(obj);
        }
        private string GenerateRoleplayMessage(DbInventoryItem playerItem, GameNPC monster, NPCArea_TownInfluence town, GamePlayer player)
        {
            try
            {
                var bodyTypeDescription = monster.Name;// GetBodyTypeDescription(monster.BodyType);
                var itemTypeDescription = GetItemTypeDescription(playerItem.Object_Type, playerItem.Item_Type);
                var townName = town?.Name ?? "the wilderness";


                ushort heading = this.GetHeading(monster);
                string direction = BTUtils.GetDirectionFromHeading(heading); // south, east, west, north etc
                                                                             //  int distance = this.GetDistanceTo(monster);

                string monsterName = monster.Name;
                bool isBoss = monster.IsNamed;
                var messages = isBoss
                ? new[]
                {
                    $"That {playerItem.Name} isn't going to cut it. If you want a serious upgrade, you'll need to bring down {monsterName}. They're said to carry exceptional {itemTypeDescription} out to the {direction} near {townName}.",
                    $"Looking for a better {itemTypeDescription}? Word is {monsterName}, lurking to the {direction} of {townName}, guards one of the finest I've heard of.",
                    $"*glances at your gear* You won't stand a chance against {monsterName} with that. But bring them down, and you might just claim a {itemTypeDescription} that puts this to shame.",
                    $"If it's a real upgrade you're after, seek out {monsterName}. They dwell to the {direction} from {townName}, and they don't fall without dropping something worth the effort.",
                    $"*lowers voice* {monsterName} roams the {direction} of {townName}. Defeat them, and you might just come away with a {itemTypeDescription} fit for a legend."
                }
                : new[]
                {
                    $"*examines your {playerItem.Name}* That won't hold long. I've seen better {itemTypeDescription} come off the {bodyTypeDescription} out to the {direction} near {townName}.",
                    $"You should hunt the {bodyTypeDescription} that roam to the {direction} of {townName}. They're known to carry {itemTypeDescription} better than that one.",
                    $"*taps your {playerItem.Name}* That's serviceable, but the {bodyTypeDescription} out {direction} from {townName} are rumored to drop finer {itemTypeDescription}.",
                    $"The {bodyTypeDescription} to the {direction} of {townName} often carry {itemTypeDescription} a cut above what you're wearing. Worth checking out.",
                    $"If you're after an upgrade, track down the {bodyTypeDescription} near {townName}, to the {direction}. I've heard they drop high-quality {itemTypeDescription}."
                };

                return messages[Util.Random(0, messages.Length - 1)];
            }
            catch (Exception ex)
            {
                log.Error($"Error generating roleplay message: {ex.Message}", ex);
                return $"Your {playerItem.Name} could use an upgrade, {player.Name}. Perhaps you should explore the area more thoroughly.";
            }
        }

        private string GetBodyTypeDescription(int bodyType)
        {
            return bodyType switch
            {
                0 => "mysterious entities", // None
                1 => "wild beasts",         // Animal
                2 => "demonic creatures",   // Demon
                3 => "ancient dragons",     // Dragon
                4 => "elemental beings",    // Elemental
                5 => "towering giants",     // Giant
                6 => "humanoid warriors",   // Humanoid
                7 => "chittering insects",  // Insect
                8 => "magical constructs",  // Magical
                9 => "scaled reptiles",     // Reptile
                10 => "entangled plants",   // Plant
                11 => "restless undead",    // Undead
                _ => "strange creatures"
            };
        }

        private string GetItemTypeDescription(int objectType, int itemType)
        { 
            // Handle weapons
            if (objectType >= 2 && objectType <= 28)
            {
                return objectType switch
                {
                    2 => "crushing weapon",
                    3 => "slashing weapon", 
                    4 => "thrusting weapon",
                    5 => "projectile weapon",
                    6 => "two-handed weapon",
                    7 => "polearm",
                    8 => "staff",
                    9 => "longbow",
                    10 => "crossbow",
                    11 => "sword",
                    12 => "hammer",
                    13 => "axe",
                    14 => "spear",
                    15 => "composite bow",
                    16 => "thrown weapon",
                    17 => "left axe",
                    18 => "recurved bow",
                    19 => "blade",
                    20 => "blunt weapon",
                    21 => "piercing weapon",
                    22 => "large weapon",
                    23 => "celtic spear",
                    24 => "flexible weapon",
                    25 => "hand-to-hand weapon",
                    26 => "scythe",
                    27 => "fist wraps",
                    28 => "mauler staff",
                    _ => "weapon"
                };
            }

            // Handle armor
            if (objectType >= 31 && objectType <= 38)
            {
                string objectTypeName =  objectType switch
                {
                    31 => $"armor",
                    32 => $"cloth",
                    33 => $"leather",
                    34 => $"studded",
                    35 => $"chain",
                    36 => $"plate",
                    37 => "reinforced",
                    38 => $"scale",
                    _ => $"armor"
                };
                return objectTypeName + " " + GlobalConstants.SlotToName(itemType);
            }

            // Handle special items
            return objectType switch
            {
                41 => "magical item",
                42 => "shield",
                43 => "arrows",
                44 => "bolts",
                45 => "instrument",
                _ => "equipment"
            };
        }

        static string GetSlotName(eInventorySlot slot)
        {
            return slot switch
            {
                eInventorySlot.RightHandWeapon => "main weapon",
                eInventorySlot.LeftHandWeapon => "shield or off-hand weapon",
                eInventorySlot.TwoHandWeapon => "two-handed weapon",
                eInventorySlot.DistanceWeapon => "ranged weapon",
                eInventorySlot.TorsoArmor => "chest armor",
                eInventorySlot.LegsArmor => "leg armor",
                eInventorySlot.HeadArmor => "helmet",
                eInventorySlot.HandsArmor => "gloves",
                eInventorySlot.FeetArmor => "boots",
                eInventorySlot.ArmsArmor => "arm guards",
                _ => "equipment"
            };
        }

        static int GetObjectTypeForSlot(eInventorySlot slot, BTPlayer player)
        {  
            switch (slot)
            {
                case eInventorySlot.HeadArmor:
                case eInventorySlot.HandsArmor:
                case eInventorySlot.TorsoArmor:
                case eInventorySlot.ArmsArmor:
                case eInventorySlot.LegsArmor:
                case eInventorySlot.FeetArmor:
                    {

                        int bestLevel = -1;
                        bestLevel = Math.Max(bestLevel, player.GetAbilityLevel(DOL.GS.Abilities.AlbArmor));
                        bestLevel = Math.Max(bestLevel, player.GetAbilityLevel(DOL.GS.Abilities.HibArmor));
                        bestLevel = Math.Max(bestLevel, player.GetAbilityLevel(DOL.GS.Abilities.MidArmor));

                        switch (bestLevel)
                        {
                            case ArmorLevel.Cloth:
                                return (int)eObjectType.Cloth;
                            case ArmorLevel.Leather:
                                return (int)eObjectType.Leather;
                            case ArmorLevel.Studded:
                                if (player.Realm == eRealm.Hibernia)
                                {
                                    return (int)eObjectType.Reinforced;
                                }
                                return (int)eObjectType.Studded;
                            case ArmorLevel.Chain:

                                if (player.Realm == eRealm.Hibernia)
                                {
                                    return (int)eObjectType.Reinforced;
                                }
                                return (int)eObjectType.Chain;
                            case ArmorLevel.Plate:
                                return (int)eObjectType.Plate;
                            default:
                                log.Error($"Unsupported armorlevel {bestLevel}");
                                return (int)eObjectType.GenericArmor;
                        }
                    }
            }
            return slot switch
            {
                eInventorySlot.RightHandWeapon => 3, // Slashing weapon as default
                eInventorySlot.LeftHandWeapon => 42, // Shield
                eInventorySlot.TwoHandWeapon => 6, // Two-handed weapon
                eInventorySlot.DistanceWeapon => 9, // Longbow
                eInventorySlot.TorsoArmor => 31, // Generic armor
                eInventorySlot.LegsArmor => 31, // Generic armor
                eInventorySlot.HeadArmor => 31, // Generic armor
                eInventorySlot.HandsArmor => 31, // Generic armor
                eInventorySlot.FeetArmor => 31, // Generic armor
                eInventorySlot.ArmsArmor => 31, // Generic armor
                _ => 31 // Default to armor
            };
        }

        static int GetItemTypeForSlot(eInventorySlot slot)
        {
            return (int)slot; // Item_Type typically matches the slot position
        }

        static DbItemTemplate FindUpgradeForMissingSlot(int objectType, int itemType, GamePlayer player)
        {
            try
            {
                // Find any item template of the appropriate type for the player's level
                var appropriateItems = GameServer.Database.SelectObjects<DbItemTemplate>(
                    DB.Column("Object_Type").IsEqualTo(objectType)
                    .And(DB.Column("Level").IsGreaterOrEqualTo(Math.Max(1, player.Level - 2)))
                    .And(DB.Column("Level").IsLessOrEqualTo(player.Level + 3))
                );

                return appropriateItems?.FirstOrDefault();
            }
            catch (System.Exception ex)
            {
                log.Error($"Error finding item for missing slot: {ex.Message}", ex);
                return null;
            }
        }

        static string GenerateMissingSlotMessage(string slotName, GameNPC monster, NPCArea_TownInfluence town, GamePlayer player)
        {
            try
            {
                var townName = town?.Name ?? "the wilderness";
                ushort heading = player.GetHeading(monster);
                string direction = BTUtils.GetDirectionFromHeading(heading);
                string monsterName = monster.Name;
                bool isBoss = monster.IsNamed;

                switch (slotName)
                {
                    case "sword":
                    case "axe":
                    case "hammer":
                        slotName = "a " + slotName;
                        break;
                }
                var messages = isBoss
                    ? new[]
                    {
                        $"You're missing {slotName}! The legendary {monsterName} to the {direction} of {townName} is said to carry exactly what you need.",
                        $"Without {slotName}, you're at a severe disadvantage. Seek out {monsterName} in the {direction} from {townName} - they guard treasures that could serve you well.",
                        $"I notice you lack a {slotName}. {monsterName}, dwelling to the {direction} of {townName}, might just have what you're looking for.",
                    }
                    : new[]
                    {
                        $"You need {slotName}! The {monster.Name} to the {direction} of {townName} often carry suitable equipment for someone of your experience.",
                        $"Without {slotName}, you're fighting with one hand tied behind your back. Hunt the {monster.Name} {direction} of {townName} for what you need.",
                        $"I see you're missing {slotName}. The {monster.Name} roaming {direction} from {townName} are known to drop exactly that type of gear.",
                    };

                return messages[Util.Random(0, messages.Length - 1)];
            }
            catch (System.Exception ex)
            {
                log.Error($"Error generating missing slot message: {ex.Message}", ex);
                return $"You're missing a {slotName}, {player.Name}. Perhaps you should explore the area more thoroughly to find one.";
            }
        }

        // This only applies to recommendations, obviously certain characters like Mercenary can use a ranged weapon, but no one wants recommendations for that
        static List<eInventorySlot> GetApplicableItemSlotsForCharacter(GamePlayer player)
        {
            // Check for missing equipment slots and add them as high priority items to recommend
            List<eInventorySlot> importantSlots = new List<eInventorySlot>()
            {
                eInventorySlot.RightHandWeapon,  // Main weapon - highest priority
                eInventorySlot.TwoHandWeapon,    // Two-handed weapon alternative
                eInventorySlot.DistanceWeapon,   // Ranged weapon alternative
                eInventorySlot.TorsoArmor,       
                eInventorySlot.LegsArmor,        
                eInventorySlot.HeadArmor,        
                eInventorySlot.ArmsArmor,
                eInventorySlot.HandsArmor,
                eInventorySlot.FeetArmor,
                eInventorySlot.LeftHandWeapon,   // Shield/off-hand
            };

            // List casters are the quickest case to handle
            if (player.CharacterClass.ClassType == eClassType.ListCaster)
            {
                importantSlots.Remove(eInventorySlot.DistanceWeapon);
                importantSlots.Remove(eInventorySlot.LeftHandWeapon);
                importantSlots.Remove(eInventorySlot.RightHandWeapon);
                return importantSlots;
            }

            eCharacterClass classId = (eCharacterClass)player.CharacterClass.ID;

            // Remove two-handed weapon for classes that typically don't use them
            switch (classId)
            {
                case eCharacterClass.Infiltrator:
                case eCharacterClass.Shadowblade:
                case eCharacterClass.Nightshade:
                case eCharacterClass.Reaver:
                case eCharacterClass.Mercenary:
                case eCharacterClass.Blademaster:
                case eCharacterClass.Ranger:
                case eCharacterClass.Bard:
                case eCharacterClass.Druid:
                case eCharacterClass.Warden:
                case eCharacterClass.Healer:
                case eCharacterClass.Cleric:
                case eCharacterClass.Shaman:
                case eCharacterClass.Minstrel:
                case eCharacterClass.Scout:
                    importantSlots.Remove(eInventorySlot.TwoHandWeapon);
                    break;
            }

            // remove ranged weapon for classes that typically don't use them
            switch (classId)
            {
                case eCharacterClass.Infiltrator:
                case eCharacterClass.Shadowblade:
                case eCharacterClass.Nightshade:
                case eCharacterClass.Reaver:
                case eCharacterClass.Mercenary:
                case eCharacterClass.Blademaster:
                case eCharacterClass.Bard:
                case eCharacterClass.Druid:
                case eCharacterClass.Warden:
                case eCharacterClass.Healer:
                case eCharacterClass.Cleric:
                case eCharacterClass.Shaman:
                case eCharacterClass.Minstrel:
                case eCharacterClass.Armsman:
                case eCharacterClass.Friar:
                case eCharacterClass.Paladin:
                case eCharacterClass.Berserker:
                case eCharacterClass.Savage:
                case eCharacterClass.Skald:
                case eCharacterClass.Thane:
                case eCharacterClass.Warrior:
                case eCharacterClass.Valewalker:
                case eCharacterClass.Champion:
                case eCharacterClass.Hero:
                    importantSlots.Remove(eInventorySlot.DistanceWeapon);
                    break;
            }

            // remove left hand weapon for classes that typically don't use them
            switch (classId)
            {
                case eCharacterClass.Friar:
                case eCharacterClass.Hunter:
                case eCharacterClass.Valewalker:
                    importantSlots.Remove(eInventorySlot.LeftHandWeapon);
                    break;
            }

            // remove right hand weapon for classes that typically don't use them
            switch (classId)
            {
                case eCharacterClass.Friar:
                case eCharacterClass.Valewalker:
                    importantSlots.Remove(eInventorySlot.RightHandWeapon);
                    break;
            }

            // Now check weapon specs for a few specific classes:
            // Hero and Champion don't have to spec into the regular weapons, so if they didn't remove right hand weapons.
            // If they didn't spec into the two-handed lines, remove two-handed weapon.
            if (classId == eCharacterClass.Hero || classId == eCharacterClass.Champion)
            {
                int bladesSpec = player.GetBaseSpecLevel(SkillBase.GetPropertyName(eProperty.Skill_Blades));
                int piercingSpec = player.GetBaseSpecLevel(SkillBase.GetPropertyName(eProperty.Skill_Piercing));
                int bluntSpec = player.GetBaseSpecLevel(SkillBase.GetPropertyName(eProperty.Skill_Blunt));
                int largeWeaponSpec = player.GetBaseSpecLevel(SkillBase.GetPropertyName(eProperty.Skill_Large_Weapon));
                int celticSpearSpec = player.GetBaseSpecLevel(SkillBase.GetPropertyName(eProperty.Skill_Celtic_Spear));

                if ((classId == eCharacterClass.Hero && largeWeaponSpec < Properties.ROG_PLAYER_SPEC_MINIMUM && celticSpearSpec < Properties.ROG_PLAYER_SPEC_MINIMUM) 
                    || (classId == eCharacterClass.Champion && largeWeaponSpec < Properties.ROG_PLAYER_SPEC_MINIMUM))
                {
                    importantSlots.Remove(eInventorySlot.TwoHandWeapon);
                }
                else if (bladesSpec < Properties.ROG_PLAYER_SPEC_MINIMUM && piercingSpec < Properties.ROG_PLAYER_SPEC_MINIMUM && bluntSpec < Properties.ROG_PLAYER_SPEC_MINIMUM)
                {
                    importantSlots.Remove(eInventorySlot.RightHandWeapon);
                }

                return importantSlots;
            }

            // Hunter, if they have more spec in spears than swords, remove right hand weapon
            // But don't do the opposite, because they might use two-handed swords
            if (classId == eCharacterClass.Hunter)
            {
                int spearSpec = player.GetBaseSpecLevel(SkillBase.GetPropertyName(eProperty.Skill_Spear));
                int swordsSpec = player.GetBaseSpecLevel(SkillBase.GetPropertyName(eProperty.Skill_Sword));
                if (spearSpec > swordsSpec)
                {
                    importantSlots.Remove(eInventorySlot.RightHandWeapon);
                }

                return importantSlots;
            }

            if (classId == eCharacterClass.Savage)
            {
                int handToHandSpec = player.GetBaseSpecLevel(SkillBase.GetPropertyName(eProperty.Skill_HandToHand));
                int swordSpec = player.GetBaseSpecLevel(SkillBase.GetPropertyName(eProperty.Skill_Sword));
                int hammerSpec = player.GetBaseSpecLevel(SkillBase.GetPropertyName(eProperty.Skill_Hammer));
                int axeSpec = player.GetBaseSpecLevel(SkillBase.GetPropertyName(eProperty.Skill_Axe));

                if (handToHandSpec > hammerSpec && handToHandSpec > axeSpec && handToHandSpec > swordSpec)
                {
                    // If you're going h2h you don't need a two-handed weapon
                    importantSlots.Remove(eInventorySlot.TwoHandWeapon);
                }

                return importantSlots;
            }

            if (classId == eCharacterClass.Berserker)
            {
                int leftAxeSpec = player.GetBaseSpecLevel(SkillBase.GetPropertyName(eProperty.Skill_Left_Axe));
                if (leftAxeSpec < Properties.ROG_PLAYER_SPEC_MINIMUM)
                {
                    // For some reason if you have no left axe spec, you don't need left hand weapon
                    importantSlots.Remove(eInventorySlot.LeftHandWeapon);
                }

                return importantSlots;
            }

            return importantSlots;
        }
    }
} 