using DOL.GS;
using DOL.GS.Commands;
using DOL.GS.PacketHandler;
using Blackthorn.GS;
using static Blackthorn.GS.EchoCampNPC;

    namespace Blackthorn.Commands
    {
        [Cmd(
            "&spawnecho",
            ePrivLevel.GM,
            "Spawns an Echo Camp NPC",
            "/spawnecho"
        )]


    public class SpawnEchoNPCCommand : ICommandHandler
        {
            public void OnCommand(GameClient client, string[] args)
            {
                GamePlayer player = client.Player;
                if (player == null)
                    return;

                EchoCampNPC npc = new EchoCampNPC()
                {
                    Name = "Lost Soul debug",
                    Realm = player.Realm,
                    Model = 153,        
                    AliveModel = 153,   // trigger for camp clear
                    Level = player.Level,
                    CurrentRegionID = player.CurrentRegionID,
                    X = player.X,
                    Y = player.Y,
                    Z = player.Z,
                    Heading = player.Heading
                };
                npc.SetOwnBrain(new EchoCampNPCBrain());
                npc.AddToWorld();
                npc.Flags ^= GameNPC.eFlags.PEACE;
                npc.Inventory = NGGCommandHandler.GiveCloak();
                npc.BroadcastLivingEquipmentUpdate();
                
            client.Out.SendMessage(
                    "Echo Camp NPC spawned.",
                    eChatType.CT_System,
                    eChatLoc.CL_SystemWindow);
            }
        }
    }