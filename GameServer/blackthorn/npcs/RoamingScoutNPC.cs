using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS;
using DOL.GS.PacketHandler;
using Blackthorn.GS;
using System.Diagnostics;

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
                AnalyzePlayerEquipment(player);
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
        private void AnalyzePlayerEquipment(GamePlayer player)
        {
            // Get all equipped items
            var equippedItems = player.Inventory.EquippedItems?.ToList();
            if (equippedItems == null || !equippedItems.Any())
            {
                SayTo(player, $"Greetings {player.Name}! I see you have no equipment to assess. Come back when you have some gear, and I'll help you find better alternatives!");
                return;
            }

            // Calculate item "badness" score (item.Level - player.Level, lower is worse)
            var itemScores = equippedItems
                .Where(item => item != null && item.Level > 0)
                .Select(item => new
                {
                    Item = item,
                    Score = item.Level - player.Level,
                    BadnessScore = Math.Abs(item.Level - player.Level) + (item.Level < player.Level ? 100 : 0) // Heavily penalize under-leveled items
                })
                .OrderByDescending(x => x.BadnessScore) // Worst items first
                .Take(3)
                .ToList();
            /*
            List<eInventorySlot> equipSlots = new List<eInventorySlot>()
            {
                eInventorySlot.TorsoArmor,
                eInventorySlot.LegsArmor,
                eInventorySlot.HandsArmor,
                eInventorySlot.FeetArmor,
                eInventorySlot.HeadArmor,
                eInventorySlot.ArmsArmor,
            };
            foreach (var equipSlot in equipSlots)
            {
                if (!equippedItems.Any(a => a.SlotPosition == (int)equipSlot))
                {
                    itemScores.Add(new
                    {
                        ObjectType = equipSlot,

                    }
                }
            }*/

            if (!itemScores.Any())
            {
                SayTo(player, $"Your equipment seems well-suited for your level, {player.Name}. I see no immediate improvements needed!");
                return;
            }

            SayTo(player, $"Greetings {player.Name}! *examines your equipment carefully* Let me assess your gear...");

            int suggestionsGiven = 0;
            foreach (var itemScore in itemScores)
            {
                if (itemScore.Item.Level >= player.Level) continue;
                var upgrade = FindUpgradeForItem(itemScore.Item.Object_Type, itemScore.Item.Item_Type, itemScore.Item.Level, player);
                if (upgrade != null)
                {
                    var message = GenerateRoleplayMessage(itemScore.Item, upgrade.Monster, upgrade.Town, player);
                    SayTo(player, message);
                    suggestionsGiven++;
                }
            }

            if (suggestionsGiven == 0)
            {
                SayTo(player, "While some of your gear could use improvement, I'm afraid I don't know of any creatures in this area that carry suitable upgrades. You might need to venture further afield!");
            }
        }

        private class UpgradeInfo
        {
            public GameNPC Monster { get; set; }
            public DbItemTemplate Item { get; set; }
            public NPCArea_TownInfluence Town { get; set; }
        }

        private UpgradeInfo FindUpgradeForItem(int objectType, int slot, int level, GamePlayer player)
        { 
            try
            {
                Stopwatch watch = new Stopwatch();
                // Get all NPCs in the same region as the player
                var npcsInRegion = WorldMgr.GetNPCsFromRegion(player.CurrentRegionID);

                foreach (var npc in npcsInRegion.OrderBy(a => a.GetDistanceTo(this)))
                {
                    if (npc == null || string.IsNullOrEmpty(npc.LootListID)) continue;
                    if (npc.Level > player.Level + 3) continue;
                    if (npc.Level <= player.Level - 3) continue;
                    // Get the loot table for this mob
                    var lootTemplates = LootGeneratorTemplateSets.GetLootTemplatesForName(npc.LootListID.ToLower());
                    if (lootTemplates == null) continue;

                    foreach (var lootTemplate in lootTemplates.Values)
                    {
                        var itemTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>(lootTemplate.ItemTemplateID);
                        if (itemTemplate == null) continue;

                        // Check if this is the same type of item and an upgrade
                        if (itemTemplate.Object_Type == (int)objectType &&
                            itemTemplate.Item_Type == (int)slot &&
                            itemTemplate.Level > level)
                        {
                            // Find the nearest town to this monster
                            var nearestTown = DynamicQuestGenService.FindNearestTownInfluenceController(
                                npc.CurrentRegionID, npc.X, npc.Y, npc.Z);

                            if (npc.LocalTownController == null)
                            {
                                npc.LocalTownController = DynamicQuestGenService.FindNearestTownInfluenceController(
                                npc.CurrentRegionID, npc.X, npc.Y, npc.Z);
                            }  

                            return new UpgradeInfo
                            {
                                Monster = npc,
                                Item = itemTemplate,
                                Town = npc.LocalTownController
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
                    $"That {playerItem.Name} isn't going to cut it. If you want a serious upgrade, you'll need to bring down {monsterName}. They’re said to carry exceptional {itemTypeDescription} out to the {direction} near {townName}.",
                    $"Looking for a better {itemTypeDescription}? Word is {monsterName}, lurking to the {direction} of {townName}, guards one of the finest I've heard of.",
                    $"*glances at your gear* You won’t stand a chance against {monsterName} with that. But bring them down, and you might just claim a {itemTypeDescription} that puts this to shame.",
                    $"If it’s a real upgrade you’re after, seek out {monsterName}. They dwell to the {direction} from {townName}, and they don’t fall without dropping something worth the effort.",
                    $"*lowers voice* {monsterName} roams the {direction} of {townName}. Defeat them, and you might just come away with a {itemTypeDescription} fit for a legend."
                }
                : new[]
                {
                    $"*examines your {playerItem.Name}* That won’t hold long. I’ve seen better {itemTypeDescription} come off the {bodyTypeDescription} out to the {direction} near {townName}.",
                    $"You should hunt the {bodyTypeDescription} that roam to the {direction} of {townName}. They're known to carry {itemTypeDescription} better than that one.",
                    $"*taps your {playerItem.Name}* That’s serviceable, but the {bodyTypeDescription} out {direction} from {townName} are rumored to drop finer {itemTypeDescription}.",
                    $"The {bodyTypeDescription} to the {direction} of {townName} often carry {itemTypeDescription} a cut above what you’re wearing. Worth checking out.",
                    $"If you’re after an upgrade, track down the {bodyTypeDescription} near {townName}, to the {direction}. I’ve heard they drop high-quality {itemTypeDescription}."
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
    }
} 