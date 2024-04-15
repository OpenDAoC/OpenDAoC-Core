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
using System.Linq;
using System.Collections.Generic;
using DOL.Database;
using DOL.Events;
using DOL.GS.Effects;
using DOL.GS.Housing;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;
using DOL.GS.Friends;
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
        private static readonly log4net.ILog log = log4net.LogManager.GetLogger(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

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
                                    drop.Utility = drop.GetTotalUtility();
                                    if (drop.Utility >= minUtility && drop.Utility <= maxUtility)
                                    {
                                        validDrops.Add(drop);
                                    }

                                }

                            }
                        }
                    }

                    string optional = string.Join('|', validDrops.OrderBy(a => System.Guid.NewGuid()).Take(Util.Random(3, 7)).Select(a => a.Id_nb).ToList());

                    DBRewardQuest quest = new DBRewardQuest()
                    {
                        Name = $"Treasure Chest",
                        StartNPC = chest.InternalID,
                        StartRegionID = chest.CurrentRegionID,
                        StoryText = "",
                        Summary = "Pick an item from this chest!",
                        AcceptText = "",
                        MaxCount = 1,
                        MinLevel = 1,
                        MaxLevel = 50,
                        RewardMoney = 0,
                        NumberOfOptionalRewards = 1,
                        Autocomplete = true,
                        AllowAdd = true,
                        OptionalRewardItemTemplates = optional,
                        FinishText = "",
                        FinishNPC = "",

                    };
                    GameServer.Database.AddObject(quest);


                    GameObject.FillDQRewardQCache();
                    chest.LoadDQRewardQs(client.Player);
                }
            }

        }
    }
}