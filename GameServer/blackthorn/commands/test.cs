/*
 * DAWN OF LIGHT - The first free open source DAoC server emulator
 * 
 * This program is free software; you can redistribute it and/or
 * modify it under the terms of the GNU General Public License
 * as published by the Free Software Foundation; either version 2
 * of the License, or (at your option) any later version.
 * 
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 * 
 * You should have received a copy of the GNU General Public License
 * along with this program; if not, write to the Free Software
 * Foundation, Inc., 59 Temple Place - Suite 330, Boston, MA  02111-1307, USA.
 * 
 */

using Blackthorn.GS;
using Blackthorn.GS.QuestDirector;
using BlackthornLauncher;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS.API;
using DOL.GS.Effects;
using DOL.GS.Friends;
using DOL.GS.GameEvents;
using DOL.GS.Housing;
using DOL.GS.Keeps;
using DOL.GS.Movement;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;
using DOL.GS.Scripts;
using DOL.GS.ServerProperties;
using DOL.GS.Services;
using DOL.GS.Spells;
using Newtonsoft.Json;
using OpenDAoC.Pathing;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using WebSocketSharp.Server; 

namespace DOL.GS.Commands
{
    [Cmd(
        "&test",
        ePrivLevel.Admin,
        "test random differnet things.",
        "test"
        )]
    public class testcommandhandler : AbstractCommandHandler, ICommandHandler
    {
        public enum I50RewardMockMode
        {
            None,
            Trailblazer,
            RaceWinner
        }

        private const string MockI50Usage = "Usage: /test mocki50 <trailblazer|racewinner|none>";
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public void OnCommand(GameClient client, string[] args)
        {
            BTPlayer player = client.Player as BTPlayer;
            if (player == null)
                return;

            if (args.Length < 2)
            {
                player.Out.SendMessage("Usage: /test namedport", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                return;
            }

            switch (args[1])
            {
                case "mocki50":
                    if (args.Length < 3 || !TryParseMockI50Mode(args[2], out I50RewardMockMode mockMode))
                    {
                        player.Out.SendMessage(MockI50Usage, eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                        return;
                    }

                    string mockValue = mockMode switch
                    {
                        I50RewardMockMode.Trailblazer => "trailblazer",
                        I50RewardMockMode.RaceWinner => "racewinner",
                        _ => "none"
                    };
                    player.TempProperties.SetProperty(CharacterModeRules.I50RewardMockPropertyKey, mockValue);
                    string mockDescription = mockMode switch
                    {
                        I50RewardMockMode.Trailblazer => "Trailblazer (RR6)",
                        I50RewardMockMode.RaceWinner => "race winner (RR7)",
                        _ => "none (RR5 default)"
                    };
                    player.Out.SendMessage($"i50 reward mock set to {mockDescription}.", eChatType.CT_Staff, eChatLoc.CL_SystemWindow);
                    break;
                case "killevent":
                    if (PvPKillLogService.TryQueueTestKillFeedEvent(out string killDescription))
                    {
                        player.Out.SendMessage(
                            $"Queued test RvR kill event: {killDescription}",
                            eChatType.CT_Staff,
                            eChatLoc.CL_SystemWindow);
                    }
                    else
                    {
                        player.Out.SendMessage(
                            "Could not queue a test kill event. Check the kill-feed URL/secret and delivery queue.",
                            eChatType.CT_Advise,
                            eChatLoc.CL_SystemWindow);
                    }
                    break;
                case "aggro":
                    ShowAggroDiagnostics(player);
                    break;

                /*
                case "priceupdate":
                    {
                        player.Out.SendMessage($"grabbingdd", eChatType.CT_Items, eChatLoc.CL_ChatWindow);
                        //    List<DbItemTemplate> items = GameServer.Database.SelectObjects<DbItemTemplate>(DB.Column("Object_Type").IsEqualTo(11)).ToList();

                        var items = StartDbCache.Items;
                        player.Out.SendMessage($"Got {items.Count} swords", eChatType.CT_Items, eChatLoc.CL_ChatWindow);
                        UpdateItemPrices.StartScript(items);
                        break;
                    }*/

                case "cloakt":
                {
                    var clokids = new List<int>() { 557, 1722, 1725, 1724 };
                    DbInventoryItem cloak = new DbInventoryItem()
                    {
                        Item_Type = (int)eInventorySlot.Cloak,
                        Object_Type = (int)eObjectType.Magical,
                        Name = "Preview",
                        Model = clokids[Util.Random(0, clokids.Count - 1)],
                        SlotPosition = (int)eInventorySlot.Cloak
                    };
                    player.TempProperties.SetProperty($"visual_item_{(int)eInventorySlot.Cloak}", cloak);
                    player.Out.SendInventoryItemsUpdate(new List<DbInventoryItem>() { cloak });
                    player.Out.SendMessage($"Sen t", eChatType.CT_Action, eChatLoc.CL_ChatWindow);
                    break;
                }
                case "myquests":
                {
                    foreach (var quest in player.QuestList.Keys)
                    {

                        if (quest is PlayerRewardQuestProgress dataQuest)
                        {
                            string tetext = quest.Name += "\n";
                            foreach (var goal in dataQuest.Goals)
                            {
                                tetext += $"{goal.Current}/{goal.Target} - {goal.Description}";
                            }
                            player.Out.SendMessage(tetext, eChatType.CT_Action, eChatLoc.CL_ChatWindow);
                        }
                    }
                    break;
                }
                case "icq":
                IntroductionToCraftingQuest.InitializeIntroductionToCraftingQuest();
                player.Out.SendMessage($"Done", eChatType.CT_Staff, eChatLoc.CL_PopupWindow);
                break;
                case "yellowxp":
                    if (player.TargetObject == null)
                    {

                        player.Out.SendMessage($"need target", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                        return;
                    }
                    long baseExp = GameServer.ServerRules.GetExperienceForLiving(Math.Max((byte)1, (byte)player.TargetObject.Level));
                     long neededForLevel = GamePlayer.GetExperienceAmountForLevel(player.Level + 1) - GamePlayer.GetExperienceAmountForLevel(player.Level);


                    double v = (double)(baseExp / (double)neededForLevel);
                    player.Out.SendMessage($"Thate's {v * 100}% baseExp: {baseExp.ToString("N0")}/{neededForLevel.ToString("N0")}", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    break;
                case "hello":
                    player.Say($"world");
                    break;
                case "areacheat":
                {
                    ExplorationAreaControllerNPC nearestArea = ExplorationAreaControllerNPC.Areas
                        .Where(area => area != null &&
                                       area.ObjectState == GameObject.eObjectState.Active &&
                                       area.CurrentRegionID == player.CurrentRegionID)
                        .OrderBy(area => player.GetDistanceTo(area))
                        .FirstOrDefault();

                    if (nearestArea == null)
                    {
                        player.Out.SendMessage("No exploration NPC area found in your current region.", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                        return;
                    }

                    bool spawned = LootChest.TryForceSpawnForArea(nearestArea, player, out LootChest chest, out string cheatMessage);
                    player.Out.SendMessage(cheatMessage, spawned ? eChatType.CT_Important : eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                    if (spawned && chest != null)
                    {
                        player.MoveTo(chest.CurrentRegionID, chest.X, chest.Y, chest.Z, chest.Heading);
                    }
                    break;
                }
                case "chestkey":
                {
                    LootChest chest = LootChest.FindNearestChest(player, 5000);
                    if (chest == null)
                    {
                        player.Out.SendMessage("No loot chest found within 5000 range.", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                        return;
                    }

                    bool gaveKey = chest.TryGiveKey(player, out string keyMessage);
                    player.Out.SendMessage(keyMessage, gaveKey ? eChatType.CT_Important : eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                    break;
                }
                case "genquest":
                    RoamingQuestManager.TryGenerateQuestForNpc(player.TargetObject as GameNPC);
                    break;
                case "zonelevels":
                    foreach (var clump in player.CurrentZone.GetNPCsOfZone(eRealm.None).GroupBy(a => (a.Level / 5) * 5).OrderBy(a => a.Key))
                    {
                        player.Out.SendMessage($"{player.CurrentZone.Description} has {clump.ToList().Count} monsters level {clump.Key}-{clump.Key + 4}", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    }
                    break;
                case "questlist":
                    {
                        player.Out.SendMessage($"THere are {GameObject.DataQuestCache.Count} quests", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                        foreach (var quest in GameObject.DataQuestCache.Where(a => (int)Math.Abs(player.Level - a.Level) <= 3))
                        {
                            player.Out.SendMessage($"{quest.Name} is {quest.Level}-{quest.MaxLevel}", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                        }
                        break;
                    }
                case "roamingnuke":
                    {
                        var roamingNPCs = NpcMgr.GetNPCOfZoneID(player.CurrentZone.ID).OfType<InvisibleQuestStarterNPC>().ToList();
                        foreach (GameNPC nn in roamingNPCs)
                        {
                            nn.Delete();
                            nn.DeleteFromDatabase();
                            NpcMgr.RemoveNPC(nn);
                            log.Info($"removed");
                        }
                        break;
                    }
                case "roamingjump":
                    {

                        var roamingNPCs = NpcMgr.GetNPCOfZoneID(player.CurrentZone.ID).OfType<InvisibleQuestStarterNPC>().ToList();
                        if (roamingNPCs.Count == 0)
                        {
                            player.Out.SendMessage($"No roaming npcs in this zone", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                            return;
                        }
                        var randomNpc = roamingNPCs[Util.Random(0, roamingNPCs.Count - 1)];
                        player.MoveTo(randomNpc.CurrentRegionID, randomNpc.X, randomNpc.Y, randomNpc.Z, 100);
                        break;
                    }
                case "jump":
                    player.MoveTo(player.TargetObject.CurrentRegionID, player.TargetObject.X, player.TargetObject.Y, player.TargetObject.Z, player.TargetObject.Heading);
                    break;
                case "nukeexcept":
                    if (player.TargetObject == null)
                    {
                        return;
                    }
                    foreach (GameNPC npc in player.GetNPCsInRadius(2000))
                    {
                        if (player.TargetObject.ObjectID != npc.ObjectID)
                        {
                            npc.Die(player);
                        }
                    }
                    break;
                case "keepc":
                    if (player.TargetObject is GameKeepGuard guard && guard.Component != null)
                    {
                        player.Out.SendMessage($"Guard {guard.Name} is in {guard.Component.Keep.Name}", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    } else
                    {
                        player.Out.SendMessage($"No keepcomponent", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    }
                    break;
                case "disableautobolster":
                    player.TempProperties.SetProperty("DISABLE_AUTO_BOLSTER", true);
                    player.Out.SendMessage($"DISABLE_AUTO_BOLSTER", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    break;
                case "forcebolster":
                    player.StartOFBolsterEffect();
                    break;
                case "wss":
                    for (int i = 1; i <= 20; i++)
                    {
                        player.WebSocket.SendWSSTest(new List<eInventorySlot>() { (eInventorySlot)40, (eInventorySlot)41, (eInventorySlot)42 });


                    }
                    player.Out.SendMessage($"sent", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    break;
                case "achieve":
                    if (player.Client.Account.Badges != null)
                    {
                        player.Out.SendMessage($"You currently haveee {player.Client.Account.Badges.Length} badges", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    } else
                    {

                        player.Achieve(AchievementUtils.AchievementNames.Alb_Deathblows, 1);
                    }
                    break;
                case "effect":
                    {
                        ushort id = ushort.Parse(args[2]);
                        player.Out.SendSpellEffectAnimation(player, player, id, 0, false, 1);
                    }
                    break;
                case "effect--":
                    {
                        ushort id = player.TempProperties.GetProperty<ushort>("effectidtest", 11306);
                        id -= 1;
                        player.TempProperties.SetProperty("effectidtest", id);
                        player.Out.SendSpellEffectAnimation(player, player, id, 0, false, 1);
                        player.Out.SendMessage($"Showing id {id}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }
                    break;
                case "effect++":
                    {
                        ushort id = player.TempProperties.GetProperty<ushort>("effectidtest", 11306);
                        id += 1;
                        player.TempProperties.SetProperty("effectidtest", id);
                        player.Out.SendSpellEffectAnimation(player, player, id, 0, false, 1);
                        player.Out.SendMessage($"Showing id {id}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }
                    break;
                case "scbuff":
                    {
                        const string sourceName = "Spellcraft Test Buff";
                        const string sourceKey = "TEST_SPELLCRAFT_BUFF";

                        if (args.Length < 3)
                        {
                            player.Out.SendMessage("Usage: /test scbuff <1|2|3|clear>", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                            return;
                        }

                        SpellCrafting.RemoveSpellcraftEnhancementBuffs(player, 3, sourceName, sourceKey);

                        if (args[2].Equals("clear", StringComparison.OrdinalIgnoreCase))
                        {
                            player.Out.SendMessage("Cleared spellcraft test buffs.", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                            break;
                        }

                        if (!int.TryParse(args[2], out int tier) || tier < 1 || tier > 3)
                        {
                            player.Out.SendMessage("Usage: /test scbuff <1|2|3|clear>", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                            return;
                        }

                        SpellCrafting.ApplySpellcraftEnhancementBuffs(player, tier, sourceName, sourceKey);
                        player.Out.SendMessage($"Applied spellcraft test buff tier {tier}.", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                    }
                    break;
                case "loadpostings":
                    LFGPostingService.LoadPostingsFromDatabase();
                    player.Out.SendMessage($"done", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    break;
                case "echon":
                    {
                        GameNPC npc = new GameNPC()
                        {
                            Name = "Belinda",
                            Model = 10,
                            CurrentRegionID = player.CurrentRegionID,
                            X = player.X,
                            Y = player.Y,
                            Z = player.Z,
                            Flags = GameNPC.eFlags.PEACE,
                            Level = player.Level,
                        };
                        npc.AddToWorld();
                        npc.Flags ^= GameNPC.eFlags.PEACE;
                        npc.Inventory = NGGCommandHandler.GiveCloak();
                        npc.BroadcastLivingEquipmentUpdate();
                        break;
                    }
                case "echotest":
                    EchoService.Instance.RotateEchoedCamps();
                    player.Out.SendMessage($"rotate", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    break;
                case "echoscan":
                    EchoService.Instance.ScanForCamps();
                    player.Out.SendMessage($"rotate", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    break;
                case "echoport":
                    foreach (var gamenpc in player.CurrentZone.GetNPCsOfZone(eRealm.None))
                    {
                        if (gamenpc.EchoCamp != null)
                        {
                            player.MoveTo(gamenpc.CurrentRegionID, gamenpc.X, gamenpc.Y, gamenpc.Z, 0);
                        }
                    }
                    player.Out.SendMessage($"rotate", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    break;
                case "dlt":
                    DeleteLootTemplates.Start();
                    player.Out.SendMessage($"DLT done", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    break;
                case "gearme":
                    {
                        List<string> keysGiven = new List<string>();
                        foreach (var item2 in LootGeneratorTemplateSets.GetAllItems())
                        {
                            if (item2.Realm != (int)eRealm.None && item2.Realm != (int)player.Realm) continue;
                            if (!BTUtils.IsItemGoodForPlayer(player as BTPlayer, item2)) continue;
                            if (item2.Utility < player.Level + 5) continue;
                            if (item2.Level > player.Level + 8) continue;
                            if (item2.Level < player.Level) continue;
                        if (args.Length > 2 && item2.Level > int.Parse(args[2])) continue;

                            ConColor itemConLevel = ItemConLevelGrid.GetConColor(ItemConLevelGrid.GetConLevel(player.Level, item2.Level));
                            if (itemConLevel >= ConColor.Purple)
                            {
                              //  continue;
                            }


                            string key = item2.Object_Type + "_" + item2.Item_Type;
                            if (keysGiven.Contains(key)) continue;
                            keysGiven.Add(key);


                            DbInventoryItem invitem = GameInventoryItem.Create(item2);
                            player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, invitem);

                        }
                        break;
                    }
                case "ibs":
                    {
                        for (eProperty prop = eProperty.Stat_First; prop <= eProperty.Stat_Last; prop++)
                        {
                            player.ItemBonus[prop] = 100;
                        }
                        player.ItemBonus[eProperty.MaxHealth] = 200;

                        player.Out.SendUpdatePlayer();
                        player.Out.SendMessage($"IBS activated", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                        break;
                    }
                case "cmtq":
                    { 
                        break;
                    }
                case "ce":
                    {
                        byte ll = player.TargetObject.Level;
                        int minLoot = ServerProperties.Properties.LARGECHEST_MULTIPLIER * (ll * ll * ll);
                        long moneyCount = minLoot + Util.Random(minLoot >> 1);
                        moneyCount = (long)((double)moneyCount * ServerProperties.Properties.MONEY_DROP);
                        moneyCount = moneyCount / 2;
                        player.Out.SendMessage($"moneyCount: {moneyCount}    .... {Money.GetShortString(moneyCount)}", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);

                        break;
                    }
                case "realmtaskalb":
                    RealmWideTaskManager.CreateRandomObjectivesForRealm(eRealm.Albion);
                    player.Out.SendMessage($"Created objectives for alb", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                    break;
                case "realmtaskmid":
                    RealmWideTaskManager.CreateRandomObjectivesForRealm(eRealm.Midgard);
                    player.Out.SendMessage($"Created objectives for Midgard", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                    break;
                case "realmtaskhib":
                    RealmWideTaskManager.CreateRandomObjectivesForRealm(eRealm.Hibernia);
                    player.Out.SendMessage($"Created objectives for Hibernia", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                    break;
                case "realmtaskclear":
                    {
                        int count = 0;
                        foreach (GamePlayer pp in ClientService.Instance.GetPlayers())
                        {
                            var existingQuest = pp.QuestList.Keys.FirstOrDefault(q => q is RealmWideTask) as RealmWideTask;
                            if (existingQuest != null)
                            {
                                existingQuest.AbortQuest();
                                count += 1;
                            }
                        }
                        player.Out.SendMessage($"cleared {count}", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                        break;
                    }
                case "dance":
                    foreach (GamePlayer p in player.GetPlayersInRadius(3000))
                    {
                        p.Emote(eEmote.Dance);
                    }
                    GameLiving f;
                    break;
                case "who":
                    {
                        int soloPlayerCount = 0;
                        int groupedPlayerCount = 0;
                        foreach (var p in ClientService.Instance.GetPlayers())
                        {
                            if (p.Group != null) groupedPlayerCount += 1;
                            if (p.Group == null) soloPlayerCount += 1;
                        }
                        player.Out.SendMessage($"There are {soloPlayerCount} players soloing and {groupedPlayerCount} players grouped!", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                        break;
                    }
                case "eff":
                    {
                        player.Effectiveness = 100;
                        break;
                    }
                case "exptest":
                    {
                        int count = int.Parse(args[2]);

                        long yellowMobExperienceValue = GameServer.ServerRules.GetExperienceForLiving(player.Level);
                        player.GainExperience(eXPSource.Other, yellowMobExperienceValue * count, false);
                        break;
                    }
                case "npcsnear":
                    {
                        bool moved = false;
                        foreach (GameNPC npc in player.GetNPCsInRadius(700))
                        {
                            player.Out.SendMessage($"{npc.Name} is nearby", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                            if (!moved)
                            {
                                player.MoveTo(npc.CurrentRegionID, npc.X, npc.Y, npc.Z, npc.Heading);
                                moved = true;
                            }
                        }
                        break;
                    }
                case "npcareamove":
                    {
                        // /test npcareamove <x|y> <value>: shift every NPC within 6000 along one axis.
                        const int radius = 6000;
                        string axis = args.Length > 2 ? args[2].ToLowerInvariant() : null;
                        if (args.Length < 4 || (axis != "x" && axis != "y") || !int.TryParse(args[3], out int delta))
                        {
                            player.Out.SendMessage("Usage: /test npcareamove <x|y> <value>", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                            break;
                        }

                        int dx = axis == "x" ? delta : 0;
                        int dy = axis == "y" ? delta : 0;
                        int count = 0;
                        foreach (GameNPC npc in player.GetNPCsInRadius(radius))
                        {
                            if (npc == null || npc.ObjectState != GameObject.eObjectState.Active)
                                continue;

                            // Shift the spawn point too so the NPC doesn't walk straight back.
                            Point3D spawn = npc.SpawnPoint;
                            if (spawn != null)
                                npc.SpawnPoint = new Point3D(spawn.X + dx, spawn.Y + dy, spawn.Z);

                            npc.MoveTo(npc.CurrentRegionID, npc.X + dx, npc.Y + dy, npc.Z, npc.Heading);
                            count++;
                        }

                        player.Out.SendMessage($"Moved {count} NPCs within {radius} by {axis} {delta}.", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                        break;
                    }
                case "thidxp":
                    {
                        int lvl = int.Parse(args[2]);
                        long exp = player.GetExperienceValueForLevel(lvl);

                        long xpCap = GameServer.ServerRules.GetExperienceForLiving(20);
                        long calcXpCap = (long)(xpCap * Properties.XP_CAP_PERCENT / 100.0 * 1.0);
                        player.Out.SendMessage($"exp {exp:N0}, xpCap {calcXpCap:N0}", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);

                        long mobExperienceValue = GameServer.ServerRules.GetExperienceForLiving(lvl);

                        if (true)
                        {
                            var highestConLvl = CharacterConLevelGrid.GetConLevel(35, 35);
                            int lvlFromCon = CharacterConLevelGrid.GetLevelFromCharacterConLevel(player.Level, highestConLvl);
                            var conColorForHighestLevelPlayerInGroup = CharacterConLevelGrid.GetConColor(highestConLvl);

                            mobExperienceValue = GameServer.ServerRules.GetExperienceForLiving(lvlFromCon);
                            long reward = (long)Math.Ceiling((double)mobExperienceValue / 3);
                            player.Out.SendMessage($"REWARD: {reward:N0}", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                            player.Out.SendMessage($" ", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                        }


                        break;
                    }
                case "questsdebug":
                    {
                        var validQuests = GameObject.DataQuestCache.ToList();
                        int count = 0;
                        foreach (var quest in validQuests)
                        {
                            if (quest.Type == EQuestType.DynamicTimed && quest.EndTime.Year > 1 && DateTime.UtcNow.AddMinutes(2) > quest.EndTime)
                            {
                                continue;
                            }
                            count += 1;
                        }
                        player.Out.SendMessage($"There are {count} active quests!", eChatType.CT_Items, eChatLoc.CL_ChatWindow);
                        break;
                    }
                case "zonemarkers":
                    {
                        List<BTUIMapMarker> markers = new List<BTUIMapMarker>();
                        foreach (GameNPC npc in player.GetNPCsInRadius(80000))
                        {
                            markers.Add(new BTUIMapMarker()
                            {
                                id = $"npc_{npc.InternalID}",
                                type = EMapMarkerType.Dot.GetStringValue(),
                                x = npc.X - (npc.CurrentZone.XOffset),
                                y = npc.Y - (npc.CurrentZone.YOffset),
                                z = npc.Z,
                                zoneId = npc.CurrentZone.ID,
                            });
                        }
                        player.Out.SendMessage($"Sent {markers.Count} markers", eChatType.CT_Items, eChatLoc.CL_ChatWindow);
                        player.WebSocket.SendAllMapObjects(markers);
                        break;
                    }
                case "playercreate":
                    player.Out.SendPlayerCreate(player.TargetObject as GamePlayer);
                    break;
                case "craftdump":
                    {
                        foreach (var skillItem in DumpCraftingData.SkillData.OrderBy(a => a.type).ThenBy(a => a.realm))
                        {
                            player.Out.SendMessage($"{CraftingMgr.GetSkillFriendlyName((eCraftingSkill)skillItem.type)} has {skillItem.response.recipes.Count} recipes on {GlobalConstants.RealmToName((eRealm)skillItem.realm)}", eChatType.CT_Items, eChatLoc.CL_ChatWindow);

                        }
                        break;
                    }
                case "craftrefresh":
                    {
                        DumpCraftingData.StartScript(null);
                        break;
                    }
                case "questused":
                    string txt = args[2];
                    player.Out.SendMessage($"{txt} IsMobNameUsed: {QuestGenBase.IsMobNameUsed(txt)}", eChatType.CT_Items, eChatLoc.CL_ChatWindow);
                    break;
                case "namedport":
                    TeleportToFirstUnkilledNamed(player);
                    break;
                case "named":
                    {
                        int count = 0;
                        foreach (GameNPC mob in player.GetNPCsInRadius(50000))
                        {
                            if (mob.Realm != eRealm.None) continue;
                            if (!mob.AfterAddToWorldHook)
                            {
                                mob.OnAfterAddToWorld();
                            }
                            if (mob.IsNamed)
                            {
                                player.Out.SendMessage($"{mob.Name}", eChatType.CT_Items, eChatLoc.CL_SystemWindow);
                                count += 1;
                            }
                        }
                        player.Out.SendMessage($"{count} named", eChatType.CT_Items, eChatLoc.CL_SystemWindow);
                        break;
                    }
                case "questgiver":
                    List<GameNPC> regionPotentialGiversNPCs = new();
                    int maxRadius = 80000;
                    for (int i = 5; i >= 1; i--)
                    {
                        regionPotentialGiversNPCs = player.GetNPCsInRadius(maxRadius / i).Where(a => a.Realm > 0 && a.ActiveRewardQuestTemplateCount < 2 && QuestGenBase.IsQuestGiverOk(a)).ToList();
                        if (regionPotentialGiversNPCs.Count > 1) break;
                    }
                    if (regionPotentialGiversNPCs.Count ==0)
                    {

                        player.Out.SendMessage($"no givers found", eChatType.CT_Items, eChatLoc.CL_SystemWindow);
                        return;
                    }

                    var questGiver = regionPotentialGiversNPCs[Util.Random(0, regionPotentialGiversNPCs.Count - 1)];
                    if (questGiver != null)
                    {
                        player.Out.SendMessage($"Found giver {questGiver.Name} in {questGiver.CurrentZone.Description}", eChatType.CT_Items, eChatLoc.CL_SystemWindow);
                    }
                    break;
                case "redislist":
                    player.Out.SendMessage($"Getting redis list", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    var list = RedisManager.GetListAsync($"FIRST_MOB_KILLS_{player.InternalID}").Result;
                    player.Out.SendMessage($"got redis list", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);

                    break;
                case "path":
                    Vector3 playerPos = new(player.X, player.Y, player.Z);
                    EDtPolyFlags[] filters = PathfindingProvider.Instance.DefaultFilters;
                    Vector3? roof = PathfindingProvider.Instance.GetRoofAbove(player.CurrentZone, playerPos, WorldMgr.VISIBILITY_DISTANCE, filters);
                    Vector3? floor = PathfindingProvider.Instance.GetFloorBeneath(player.CurrentZone, playerPos, WorldMgr.VISIBILITY_DISTANCE, filters);

                    List<string> parts = [];

                    if (roof != null)
                        parts.Add($"Roof={roof.Value.Z} (diff={Math.Abs(roof.Value.Z - player.Z)})");

                    if (floor != null)
                        parts.Add($"Floor={floor.Value.Z} (diff={Math.Abs(player.Z - floor.Value.Z)})");

                    string message = string.Join(" | ", parts);

                    if (message.Length > 0)
                    {
                        player.Out.SendMessage(message, eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                        RingQueue<WrappedPathfindingNode> WrappedPathfindingNodes = new(2);

                        if (roof != null)
                            WrappedPathfindingNodes.Enqueue(new WrappedPathfindingNode(roof.Value, EDtPolyFlags.Jump));

                        if (floor != null)
                            WrappedPathfindingNodes.Enqueue(new WrappedPathfindingNode(floor.Value, EDtPolyFlags.Walk));

                        PathVisualization pathVisualization = new();
                        pathVisualization.Visualize(WrappedPathfindingNodes, player.CurrentRegion);
                        pathVisualization.StartCleanupTimer(10000);
                    }
                    else
                        player.Out.SendMessage("No roof or floor found within visibility distance.", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);

                    break;
                case "stat":
                    eInventorySlot slot = eInventorySlot.Cloak;
                    if (args.Length >= 2) { 
                    
                        foreach (eInventorySlot slott in Enum.GetValues(typeof(eInventorySlot)))
                        {
                            if (slott.ToString().ToLower() == args[2].ToLower())
                            {
                                slot = slott;
                            }
                        }
                    }
                    if (slot == eInventorySlot.Cloak)
                    {
                        string msg = "";
                        foreach (eInventorySlot slott in Enum.GetValues(typeof(eInventorySlot)))
                        {
                            if (slott >= eInventorySlot.MinEquipable && slott <= eInventorySlot.MaxEquipable)
                            {
                                msg += slott.ToString() + ",";
                            }
                        }
                        player.Out.SendMessage($"Valid slots: {msg}", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    }
                    var baseItem = player.Inventory.GetItem(slot);
                    if (baseItem == null)
                    {
                        player.Out.SendMessage($"No item in {slot.ToString()}", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                        return;

                    }
                    var item = new GameInventoryItem(baseItem);
                    var result = SpellCrafting.GetLackingStatForPlayer(player, item);
                    player.Out.SendMessage($"You would gain +{result.value} to {result.propertyName} to your {slot.ToString()}", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    break;
                case "epic":
                    TeleportToNextEpicObjective(player);
                    break;
            }
        }

        /// <summary>
        /// Sends the player to the next epic quest objective they should act on, or to the quest
        /// giver of the next epic they should pick up. Read-only: never advances quest progress.
        /// </summary>
        private static void TeleportToNextEpicObjective(BTPlayer player)
        {
            if (player?.CurrentRegion == null)
            {
                player?.Out.SendMessage("You must be in the world before epic navigation can place you.", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                return;
            }

            if (!QuestDirectorNavigationService.TryResolveNextTarget(player, out QuestDirectorNavigationTarget target, out string message))
            {
                player.Out.SendMessage(message ?? "No epic travel target is available.", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                return;
            }

            player.MoveTo(target.RegionId, target.X, target.Y, target.Z, target.Heading);
            player.Out.SendMessage($"{target.QuestName}: {target.Action} — {target.Destination}.", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
        }

        private static void TeleportToFirstUnkilledNamed(BTPlayer player)
        {
            if (player?.CurrentZone == null)
            {
                player?.Out.SendMessage("You are not currently in a zone.", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                return;
            }

            GameNPC named = ExplorationProgressService.GetFirstUnkilledNamed(player, player.CurrentZone.ID);
            if (named == null)
            {
                var progress = ExplorationProgressService.GetNamedProgress(player, player.CurrentZone.ID);
                player.Out.SendMessage($"No unkilled named monsters found in {player.CurrentZone.Description}. Named Tome progress: {progress.current}/{progress.max}.", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                return;
            }

            player.MoveTo(named.CurrentRegionID, named.X, named.Y, named.Z, named.Heading);
            var namedProgress = ExplorationProgressService.GetNamedProgress(player, player.CurrentZone.ID);
            player.Out.SendMessage($"Teleported to unkilled named: {named.Name}. Named Tome progress in {player.CurrentZone.Description}: {namedProgress.current}/{namedProgress.max}.", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
        }

        private static void ShowAggroDiagnostics(BTPlayer player)
        {
            if (player.TargetObject is not GameNPC npc)
            {
                player.Out.SendMessage("Target a monster first.", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                return;
            }

            long now = GameLoop.GameLoopTime;
            List<string> text = new()
            {
                $"Now: {now}",
                $"NPC: {npc.Name} (OID {npc.ObjectID}, ID {npc.InternalID})",
                $"Brain: {npc.Brain?.GetType().Name ?? "none"}",
                $"FSM: {npc.Brain?.FSM?.GetCurrentState()?.GetType().Name ?? "none"}",
                $"Alive: {npc.IsAlive}  Active: {npc.ObjectState == GameObject.eObjectState.Active}",
                $"Moving: {npc.IsMoving}  MovingOnPath: {npc.IsMovingOnPath}",
                $"AttackState: {npc.attackComponent.AttackState}  IsAttacking: {npc.IsAttacking}",
                $"Target: {DescribeLivingTarget(npc, npc.TargetObject)}",
                "",
                "Combat timers:",
                $"LastAttack PvE: {FormatTick(now, npc.LastAttackTickPvE)}",
                $"LastAttacked PvE: {FormatTick(now, npc.LastAttackedByEnemyTickPvE)}",
                $"LastAttack PvP: {FormatTick(now, npc.LastAttackTickPvP)}",
                $"LastAttacked PvP: {FormatTick(now, npc.LastAttackedByEnemyTickPvP)}",
                $"LastCombat PvE: {FormatTick(now, npc.LastCombatTickPvE)}",
                $"LastCombat PvP: {FormatTick(now, npc.LastCombatTickPvP)}",
                $"InCombat: {npc.InCombat}  InCombatLast25s: {npc.InCombatInLast(25000)}",
                $"CrowdControlled: {npc.IsCrowdControlled}  Confused: {npc.IsConfused}"
            };

            ECSGameEffect movementSpeedDebuff = EffectListService.GetEffectOnTarget(npc, eEffect.MovementSpeedDebuff);
            ISpellHandler speedDebuffHandler = (movementSpeedDebuff as ECSGameSpellEffect)?.SpellHandler;
            text.Add($"SpeedDebuff: {(movementSpeedDebuff == null ? "none" : $"{speedDebuffHandler?.Spell.Name} (value {speedDebuffHandler?.Spell.Value})")}");

            if (npc.Brain is StandardMobBrain brain)
            {
                text.Add("");
                text.Add($"HasAggro: {brain.HasAggro}  PendingLOS: {brain.PendingAggroLosCheckCount}");
                text.Add("Aggro list:");

                List<(GameLiving, long)> aggroList = brain.GetAggroListDebug();
                if (aggroList.Count == 0)
                    text.Add("  (empty)");
                else
                {
                    foreach ((GameLiving living, long amount) in aggroList)
                        text.Add($"  {living.Name} (OID {living.ObjectID}): threat {amount}, alive {living.IsAlive}, distance {npc.GetDistanceTo(living)}");
                }
            }

            text.Add("");
            text.Add($"Attacker tracker ({npc.attackComponent.AttackerTracker.Count}):");
            if (npc.attackComponent.AttackerTracker.Count == 0)
                text.Add("  (empty)");
            else
            {
                foreach (GameLiving attacker in npc.attackComponent.AttackerTracker.Attackers)
                    text.Add($"  {attacker.Name} (OID {attacker.ObjectID}), distance {npc.GetDistanceTo(attacker)}");
            }

            player.Out.SendCustomTextWindow("Aggro Diagnostics", text);
        }

        public static bool TryParseMockI50Mode(string option, out I50RewardMockMode mode)
        {
            if (option.Equals("trailblazer", StringComparison.OrdinalIgnoreCase))
            {
                mode = I50RewardMockMode.Trailblazer;
                return true;
            }

            if (option.Equals("racewinner", StringComparison.OrdinalIgnoreCase))
            {
                mode = I50RewardMockMode.RaceWinner;
                return true;
            }

            if (option.Equals("none", StringComparison.OrdinalIgnoreCase))
            {
                mode = I50RewardMockMode.None;
                return true;
            }

            mode = I50RewardMockMode.None;
            return false;
        }

        private static string FormatTick(long now, long tick) =>
            tick <= 0 ? "never" : $"{tick} ({Math.Max(0, now - tick)} ms ago)";

        private static string DescribeLivingTarget(GameNPC npc, GameObject target) =>
            target == null ? "none" : $"{target.Name} (OID {target.ObjectID}), distance {npc.GetDistanceTo(target)}";
    } 
}
