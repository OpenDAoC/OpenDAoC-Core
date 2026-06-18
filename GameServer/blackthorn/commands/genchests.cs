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

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Discord;
using DOL.Database;
using DOL.Events;
using DOL.GS.Effects;
using DOL.GS.Friends;
using DOL.GS.Housing;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;
using static System.Net.Mime.MediaTypeNames;

namespace DOL.GS.Commands
{
    [Cmd(
        "&genchests",
        ePrivLevel.Admin,
        "genchests.",
        "genchests"
        )]
    public class GenerateChestsCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public void OnCommand(GameClient client, string[] args)
        {
            GamePlayer player = client.Player;

            foreach (var npc in WorldMgr.GetNPCsFromRegion(player.CurrentRegionID))
            {
                if (npc.Name != npc.Name.ToLower() && !npc.Flags.HasFlag(GameNPC.eFlags.PEACE) && npc.Realm == eRealm.None)
                {
                    Console.WriteLine($"Adding chest at {npc.Name}");

                    LootChest chest = new LootChest();
                    chest.CurrentRegionID = player.CurrentRegionID;
                    chest.X = npc.X;
                    chest.Y = npc.Y;
                    chest.Z = npc.Z;
                    chest.Heading = npc.Heading;
                    chest.Name = $"[Test] {npc.Name}'s Chest";
                    chest.Model = 1596;
                    chest.LoadedFromScript = false;

                    chest.AddToWorld();
                    chest.SaveIntoDatabase();


                    double minUtility = (double)npc.Level * 0.8;
                    double maxUtility = (double)npc.Level * 1.5;
                    List<string> mobLootListsInRegion = WorldMgr.GetNPCsFromRegion(npc.CurrentRegionID).Where(a => Math.Abs(a.Level - npc.Level) <= 5).Select(a => a.LootListID).Distinct().ToList();
                    List<DbItemTemplate> validDrops = new List<DbItemTemplate>();
                    foreach (string lootlist in mobLootListsInRegion)
                    {
                        var lootList = LootGeneratorTemplateSets.GetLootTemplatesForName(lootlist);
                        if (lootList == null)
                        {
                        }
                        else
                        {
                           // Console.WriteLine($"Found lootlist for {lootlist}");
                            foreach (DbLootTemplate lootTemplate in lootList.Values)
                            {
                                DbItemTemplate drop = GameServer.Database.FindObjectByKey<DbItemTemplate>(lootTemplate.ItemTemplateID);
                                if (drop != null)
                                {
                                    drop.Utility = ItemUtilityCalculator.GetTotalUtility(drop);
                                    if (drop.Utility >= minUtility && drop.Utility <= maxUtility)
                                    {
                                        validDrops.Add(drop);
                                    }

                                }

                            }
                        }
                    }

                    string optional = string.Join('|', validDrops.OrderBy(a => System.Guid.NewGuid()).Take(Util.Random(3, 7)).Select(a => a.Id_nb).ToList());

                    var quest = new DBRewardQuest
                    {
                        Name = $"Chest {npc.Name}",
                        StartObject = $"{{\"Name\": \"{npc.Name}\"}}",
                        Summary = $"Open the chest to get a reward",
                        StoryText = $"Open the chest to get a reward",
                        AcceptText = "",
                        MaxCount = 1,
                        MinLevel = 1,
                        MaxLevel = 50,
                        RewardMoney = 0,
                        NumberOfOptionalRewards = 1,
                        Autocomplete = true,
                        AllowAdd = true,
                        FinishText = "",
                        FinishNPC = "",

                    };
                    GameServer.Database.AddObject(quest);
                    
                    // Add the optional rewards to the DBRewardQuestReward table
                    if (!string.IsNullOrEmpty(optional))
                    {
                        string[] items = optional.Split('|');
                        foreach (string itemId in items)
                        {
                            if (!string.IsNullOrEmpty(itemId))
                            {
                                var reward = new DBRewardQuestReward
                                {
                                    QuestID = quest.ID,
                                    ItemTemplateID = itemId,
                                    IsOptional = true
                                };
                                GameServer.Database.AddObject(reward);
                            }
                        }
                    }


                 //   GameObject.FillDQRewardQCache();
                    chest.LoadDataQuests(client.Player);
                }
            }

        }
    }
}