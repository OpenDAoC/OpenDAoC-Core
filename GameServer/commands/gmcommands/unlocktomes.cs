using System;
using System.Collections.Generic;
using System.Linq;
using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&unlocktomes",
        ePrivLevel.Admin,
        "Unlocks all zone tomes for the current character.",
        "/unlocktomes - unlocks all zone tomes for yourself or your target")]
    public class UnlockTomesCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            try
            {
                GamePlayer target = client.Player.TargetObject as GamePlayer ?? client.Player;

                if (target is not BTPlayer btPlayer)
                {
                    DisplayMessage(client, "Target is not a valid player.");
                    return;
                }

                var alreadyUnlocked = new HashSet<string>(btPlayer.ExploreList, StringComparer.Ordinal);
                var toAdd = new List<DBPlayerExplored>();
                var now = DateTime.UtcNow;
                string playerId = btPlayer.DBCharacter.ObjectId;
                string accountName = btPlayer.DBCharacter.AccountName;

                foreach (Zone zone in WorldMgr.Zones.Values)
                {
                    if (zone == null || string.IsNullOrEmpty(zone.Description) || zone.Description == "default")
                        continue;

                    string zoneKey = $"zonedb_{zone.ID}";

                    if (!alreadyUnlocked.Add(zoneKey))
                        continue;

                    btPlayer.ExploreList.Add(zoneKey);
                    toAdd.Add(new DBPlayerExplored
                    {
                        PlayerID = playerId,
                        EntityID = zoneKey,
                        Type = "zonetome",
                        Date = now,
                        AccountName = accountName
                    });
                }

                if (toAdd.Count > 0)
                    GameServer.Database.AddObject(toAdd);

                DisplayMessage(client, $"Unlocked {toAdd.Count} zone tomes for {btPlayer.Name}.");

                if (target != client.Player)
                    btPlayer.Out.SendMessage($"An admin has unlocked all zone tomes for your character.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }
            catch (Exception e)
            {
                DisplaySyntax(client);
                client.Player.Out.SendMessage(e.Message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }
    }
}
