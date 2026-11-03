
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
using DOL.GS.API;
using log4net;
using System.Drawing;
using System.Security.Policy;

namespace DOL.GS.Commands
{
    [Cmd(
        "&lootchance",
        ePrivLevel.Admin,
        "lootchance.",
        "lootchance"
        )]
    public class LootChanceCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public void OnCommand(GameClient client, string[] args)
        {
            GamePlayer player = client.Player;

            List<DbLootTemplate> allLootTemplates = GameServer.Database.SelectAllObjects<DbLootTemplate>().ToList();
            player.Out.SendMessage($"got {allLootTemplates.Count} allLootTemplates", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
            List<GameNPC> allNpcs = WorldMgr.GetAllRegions().SelectMany(A => A.Objects.Where(A => A is GameNPC).Select(A => A as GameNPC)).ToList();
            bool isAOE = false;
            if (args.Length > 1 && args[1] == "aoe")
            {
                allNpcs = player.GetNPCsInRadius(500).ToList();
                isAOE = true;
            }
            player.Out.SendMessage($"got {allNpcs.Count} allNpcs", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);

            List<string> doneIds = new List<string>();
            int done = 0;
            foreach (var grp in allNpcs.GroupBy(a => a.LootListID))
            {
                if (string.IsNullOrEmpty(grp.Key))
                {
                    foreach (GameNPC npc in grp.ToList())
                    {
                        npc.LootListID = npc.Name;
                        npc.SaveIntoDatabase();
                    }

                    player.Out.SendMessage($"Updated {grp.ToList().Count} npcs that didn't have a lootlist", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    continue;
                }
                int smallestLevel = grp.Min(A => A.Level);
                List<DbLootTemplate> lootTemplates = allLootTemplates.Where(A => A.TemplateName.ToLower() == grp.Key.ToLower()).ToList();
                if (isAOE)
                {
                    player.Out.SendMessage($"checking {grp.Key} - {grp.ToList().Count} npcs smallestLevel: {smallestLevel} has {lootTemplates.Count} lootTemplates", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                }
                if (lootTemplates.Count == 0)
                {
                    player.Out.SendMessage($"Missing {grp.Key} loottemplate in db... hmm mob has no loot?", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                } else
                {
                    foreach (var lootTemplate in lootTemplates)
                    {
                        if (doneIds.Contains(lootTemplate.ObjectId)) continue;
                        double newChance = 5;
                        if (smallestLevel >= 0 && smallestLevel <= 5)
                        {
                            newChance = 20;
                        }
                        else if (smallestLevel >= 6 && smallestLevel <= 15)
                        {
                            newChance = 15;
                        }
                        else if (smallestLevel >= 16 && smallestLevel <= 30)
                        {
                            newChance = 10;
                        }
                        else
                        {
                            newChance = 5;
                        }
                        if (isAOE)
                        {
                            player.Out.SendMessage($"{grp.Key} has {newChance} chance to drop, it was {lootTemplate.Chance}", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                        }
                        if (newChance != lootTemplate.Chance)
                        {
                            done += 1;
                            doneIds.Add(lootTemplate.ObjectId);
                            GameServer.Database.ExecuteNonQuery($"update loottemplate set Chance = {newChance}, LastTimeRowUpdated = now() where LootTemplate_ID = '{GameServer.Database.Escape(lootTemplate.ObjectId)}'");
                            if (done % 50 == 0)
                            {
                                player.Out.SendMessage($"{done} Upgraded loottemplate to {newChance} chance from {lootTemplate.Chance}", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                            }
                        }
                    }
                }
            }
            player.Out.SendMessage($"Updated {done} loottemplates", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
        }
    }
}