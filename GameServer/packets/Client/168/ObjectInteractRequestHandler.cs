namespace DOL.GS.PacketHandler.Client.v168
{
    [PacketHandlerAttribute(PacketHandlerType.TCP, eClientPackets.ObjectInteractRequest, "Handles Client Interact Request", eClientStatus.PlayerInGame)]
    public class ObjectInteractRequestHandler : PacketHandler
    {
        protected override void HandlePacketInternal(GameClient client, GSPacketIn packet)
        {
            // TODO: Utilize these client-sent coordinates to possibly check for exploits which are spoofing position packets but not spoofing them everywhere.
            uint playerX = packet.ReadInt();
            uint playerY = packet.ReadInt();
            int sessionId = packet.ReadShort();
            ushort targetId = packet.ReadShort();
            GamePlayer player = client.Player;
            Region region = player.CurrentRegion;

            if (region == null)
                return;

            using (var measure = BTUtils.MeasurePerformance($"ObjectInteractRequest", 30))
            {
                measure.Start($"GetObject");
                GameObject targeObject = region.GetObject(targetId);
                measure.End($"GetObject");

                string interactkey = $"Interact_{targeObject?.GetType().Name}_{targeObject?.Name}";
                measure.Start(interactkey);
                if (targeObject == null || !player.IsWithinRadius(targeObject, WorldMgr.VISIBILITY_DISTANCE))
                    player.Out.SendObjectDelete(targetId);
                else
                    targeObject.Interact(player);
                measure.End(interactkey);
            }

            return;
        }
    }
}
