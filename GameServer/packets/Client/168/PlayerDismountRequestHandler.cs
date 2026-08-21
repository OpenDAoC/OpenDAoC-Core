using System;

namespace DOL.GS.PacketHandler.Client.v168
{
    [PacketHandlerAttribute(PacketHandlerType.TCP, eClientPackets.PlayerDismountRequest, "Handles Player Dismount Request.", eClientStatus.PlayerInGame)]
    public class PlayerDismountRequestHandler : PacketHandler
    {
        protected override void HandlePacketInternal(GameClient client, GSPacketIn packet)
        {
            GamePlayer player = client.Player;

            Console.WriteLine($"Dismount request 2");
            if (!player.IsRiding)
            {
                ChatUtil.SendSystemMessage(player, "You are not riding any steed!");
                return;
            }

            player.DismountSteed(false);
        }
    }
}
