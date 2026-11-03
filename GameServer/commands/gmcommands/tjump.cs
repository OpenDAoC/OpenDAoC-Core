using System;
using System.Collections.Generic;
using System.Linq;
using System.Timers;
using DOL.Database;
using DOL.GS.Commands;
using DOL.GS.PacketHandler;

namespace DOL.GS.Scripts
{
    [Cmd(
        "&tjump",
        ePrivLevel.GM,
        "Summons a teleport NPC nearby.",
        "/tjump")]
    public class JumpCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            GamePlayer player = client.Player;

            if (player == null)
            {
                client.Out.SendMessage("You must be logged in to use this command.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            TeleportNPC.SpawnTeleportNPC(player);
            client.Out.SendMessage("A teleport NPC has been summoned.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        public class TeleportNPC : GameNPC
        {
            private Timer despawnTimer;

            public override bool Interact(GamePlayer player)
            {
                if (!base.Interact(player)) return false;

                TurnTo(player, 500);

                player.Out.SendMessage($"{player.Name}, such an honor it is", eChatType.CT_Say, eChatLoc.CL_PopupWindow);

                SendTeleportOptions(player);

                return true;
            }

            private void SendTeleportOptions(GamePlayer player)
            {
                List<DbTeleport> teleportSpots = GameServer.Database.SelectAllObjects<DbTeleport>().ToList();

                // Filter out teleport spots with RegionID 0
                teleportSpots = teleportSpots.Where(t => t.RegionID != 0).ToList();

                // Group teleport spots by RegionID as per the new rules
                var groupedSpots = new Dictionary<string, List<DbTeleport>>
    {
        // Category: Capitals (RegionID 201, 10, 101)
        { "Capitals", teleportSpots.Where(t => new[] { 201, 10, 101 }.Contains(t.RegionID)).OrderBy(t => t.TeleportID, StringComparer.OrdinalIgnoreCase).DistinctBy(t => t.TeleportID).ToList() },

        // Category: Dungeons (RegionIDs: 20, 21, 22, 23, 24125, 126, 127, 128, 129, 220, 221, 222, 223, 224, 246, 248, 249, 277)
        { "Dungeons", teleportSpots.Where(t => new[] { 20, 21, 22, 23, 24,125, 126, 127, 128, 129, 220, 221, 222, 223, 224, 246, 248, 249, 276, 277 }.Contains(t.RegionID))
            .OrderBy(t => t.TeleportID, StringComparer.OrdinalIgnoreCase)
            .DistinctBy(t => t.TeleportID).ToList() },

        // Category: Albion (RegionID 239, 202)
        { "Albion", teleportSpots.Where(t => t.RegionID == 239 || t.RegionID == 202).OrderBy(t => t.TeleportID, StringComparer.OrdinalIgnoreCase).DistinctBy(t => t.TeleportID).ToList() },

        // Category: Midgard (RegionID 240, 102)
        { "Midgard", teleportSpots.Where(t => t.RegionID == 240 || t.RegionID == 102).OrderBy(t => t.TeleportID, StringComparer.OrdinalIgnoreCase).DistinctBy(t => t.TeleportID).ToList() },

        // Category: Hibernia (RegionID 241, 202)
        { "Hibernia", teleportSpots.Where(t => t.RegionID == 241 || t.RegionID == 202).OrderBy(t => t.TeleportID, StringComparer.OrdinalIgnoreCase).DistinctBy(t => t.TeleportID).ToList() },
    };

                // List to hold the "Other" category which will include any RegionIDs other than those already categorized
                var otherCategory = teleportSpots
                    .Where(t => !(new[] { 239, 240, 241, 202, 102, 201, 10, 101, 20, 21, 22, 23, 24,125, 126, 127, 128, 129, 220, 221, 222, 223, 224, 246, 248, 249, 276,277 }.Contains(t.RegionID)))
                    .OrderBy(t => t.TeleportID, StringComparer.OrdinalIgnoreCase)
                    .DistinctBy(t => t.TeleportID)
                    .ToList();

                // If there are any teleport spots in "Other", add it to the dictionary
                if (otherCategory.Any())
                {
                    groupedSpots.Add("Other", otherCategory);
                }

                // Loop through categories and send the teleport options to the player
                var categoryOrder = new[] { "Capitals", "Dungeons", "Albion", "Midgard", "Hibernia" };
                foreach (var categoryName in categoryOrder)
                {
                    if (groupedSpots.ContainsKey(categoryName) && groupedSpots[categoryName].Count > 0)
                    {
                        string message = $"{categoryName}:\n";

                        foreach (var spot in groupedSpots[categoryName])
                        {
                            message += $"\n[{spot.TeleportID}]";
                        }

                        player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_PopupWindow);
                    }
                }

                // If there are any other categories (Other), send them as well
                if (groupedSpots.ContainsKey("Other") && groupedSpots["Other"].Count > 0)
                {
                    string message = "Other:\n";

                    foreach (var spot in groupedSpots["Other"])
                    {
                        message += $"\n[{spot.TeleportID}]";
                    }

                    player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_PopupWindow);
                }
            }






            public override bool WhisperReceive(GameLiving source, string str)
            {
                if (!base.WhisperReceive(source, str)) return false;

                GamePlayer player = source as GamePlayer;
                if (player == null)
                    return false;
                List<DbTeleport> teleportSpots = GameServer.Database.SelectAllObjects<DbTeleport>().ToList();
                DbTeleport teleport = teleportSpots.Where(a => a.TeleportID.ToLower() == str.ToLower()).FirstOrDefault();
                player.MoveTo((ushort)teleport.RegionID, teleport.X, teleport.Y, teleport.Z, (ushort)teleport.Heading);
                DespawnNPC();
                return true;
            }

            private void StartDespawnTimer()
            {
                despawnTimer = new Timer(20000);
                despawnTimer.Elapsed += (sender, args) => DespawnNPC();
                despawnTimer.AutoReset = false;
                despawnTimer.Start();
            }

            private void DespawnNPC()
            {
                despawnTimer?.Stop();
                despawnTimer = null;

                if (this.ObjectState == eObjectState.Active)
                {
                    this.Delete();
                }
            }

            public static void SpawnTeleportNPC(GamePlayer player)
            {
                Point2D spawnPoint = player.GetPointFromHeading(player.Heading, 150);

                TeleportNPC npc = new TeleportNPC
                {
                    Name = "Dobby",
                    GuildName = "House Elf",
                    CurrentRegionID = player.CurrentRegionID,
                    X = spawnPoint.X,
                    Y = spawnPoint.Y,
                    Z = player.Z,
                    Heading = (ushort)((player.Heading + 2048) % 4096),
                    Realm = eRealm.None,
                    Level = 1,
                    Flags = GameNPC.eFlags.INVISIBLETOPLAYERS | GameNPC.eFlags.PEACE,
                    Model = 69
                };

                npc.AddToWorld();
                npc.StartDespawnTimer();
            }
        }
    }
}
