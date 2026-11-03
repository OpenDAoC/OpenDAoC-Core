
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

namespace DOL.GS.Commands
{
    [Cmd(
        "&lootfuckups",
        ePrivLevel.GM,
        "lootfuckups.",
        "lootfuckups"
        )]
    public class LootFuckupsCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public void OnCommand(GameClient client, string[] args)
        {
            GamePlayer player = client.Player;


            GameNPC npc = FindBrokenNPC(player, args);
            //so slow


        }
        public GameNPC FindBrokenNPC(GamePlayer player, string[] args)
        {
            List<string> currentRegionLootListIDs = new List<string>();
            foreach (GameObject obj in player.CurrentRegion.Objects)
            {
                if (obj is GameNPC npc && !currentRegionLootListIDs.Contains(npc.LootListID))
                {
                    currentRegionLootListIDs.Add(npc.LootListID);
                }
            }
            List<GameNPC> worldNpcs = new List<GameNPC>();
            foreach (var region in WorldMgr.GetAllRegions())
            {
                foreach (var regionObj in region.Objects)
                {
                    if (regionObj is GameNPC npc && currentRegionLootListIDs.Contains(npc.LootListID))
                    {
                        worldNpcs.Add(npc);
                    }
                }
            }
            player.Say($"there are {worldNpcs.Count} worldNpcs");
            List<string> checkedIds = new();
            foreach (GameObject obj in player.CurrentRegion.Objects.OrderBy(a => System.Guid.NewGuid().ToString()))
            {
                if (obj is GameNPC npc)
                {
                    if (checkedIds.Contains(npc.LootListID)) continue;
                    if (npc.Realm > 0) continue;
                  
                    var outOfRangeNPC = worldNpcs.Where(a => a.LootListID == npc.LootListID && Math.Abs(a.Level - npc.Level) >= 7).FirstOrDefault();
                    if (outOfRangeNPC != null)
                    {
                        player.Say($"outOfRangeNPC {npc.Name} {npc.Level} v {outOfRangeNPC.Level}");
                        if (args.Length >= 2 && args[1] == "opp")
                        {
                            player.MoveTo(outOfRangeNPC.CurrentRegionID, outOfRangeNPC.X, outOfRangeNPC.Y, outOfRangeNPC.Z, outOfRangeNPC.Heading);

                        }
                        else
                        {
                            player.MoveTo(npc.CurrentRegionID, npc.X, npc.Y, npc.Z, npc.Heading);
                        }
                        break;
                    }
                }
            }
            /*
            List<string> checkedIds = new();
            foreach (var region in WorldMgr.GetAllRegions())
            {
                foreach (var regionObj in region.Objects)
                {
                    if (checkedIds.Contains(regionObj.LootListID)) continue;
                    if (regionObj is GameNPC regionNpc)
                    {
                        foreach (GameNPC npc in player.CurrentRegion.Objects)
                        {
                            if (checkedIds.Contains(npc.LootListID)) continue;
                            if (npc.LootListID == regionNpc.LootListID) continue;
                            if (Math.Abs(npc.Level - regionNpc.Level) >= 7)
                            {
                                return npc;
                            }

                        }
                    }
                }
            }
            */
            return null;
        }
    }
}