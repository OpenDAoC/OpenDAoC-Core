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

                var filteredSpots = teleportSpots
                    .Where(t => !new[] { "home", "hearth", "guild", "entrance" }.Contains(t.TeleportID.ToLower()))
                    .ToList();

                var groupedSpots = filteredSpots
                    .GroupBy(t => t.Realm)
                    .OrderBy(g => g.Key)
                    .ToList();

                foreach (var realmGroup in groupedSpots)
                {
                    string realmHeader = realmGroup.Key switch
                    {
                        1 => "Albion",
                        2 => "Midgard",
                        3 => "Hibernia",
                        _ => "Unknown Realm"
                    };

                    string message = $"{realmHeader}:\n";
                    int currentMessageLength = message.Length;

                    foreach (var spot in realmGroup)
                    {
                        string spotMessage = $"\n[{spot.TeleportID}]";

                        if (currentMessageLength + spotMessage.Length > 300)
                        {
                            player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_PopupWindow);
                            message = spotMessage;
                            currentMessageLength = spotMessage.Length;
                        }
                        else
                        {
                            message += spotMessage;
                            currentMessageLength += spotMessage.Length;
                        }
                    }

                    if (!string.IsNullOrEmpty(message))
                    {
                        player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_PopupWindow);
                    }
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
