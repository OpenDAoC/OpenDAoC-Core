namespace DOL.GS.PacketHandler.Client.v168
{
    [PacketHandlerAttribute(PacketHandlerType.TCP, eClientPackets.CheckLosRequest, "Handles a LoS Check Response", eClientStatus.PlayerInGame)]
    public class CheckLosResponseHandler : PacketHandler
    {
        protected override void HandlePacketInternal(GameClient client, GSPacketIn packet)
        {
            if (client?.Player == null || packet == null || packet.Length - packet.Position < 6)
                return;

            ushort sourceId = packet.ReadShort();
            ushort targetId = packet.ReadShort();
            bool visible = (packet.ReadShort() & 0x100) != 0;

            // Replies to diagnostic probes never reach gameplay listeners.
            if (ClientLosProbe.IsActive(client.Player) && ClientLosProbe.TryHandleResponse(client.Player, sourceId, targetId, visible))
                return;

            // Only answers checks sent where server LoS isn't authoritative; others have no pending timer.
            client.Player.LosCheckHandler.HandleLosResponse(sourceId, targetId, visible ? LosCheckResponse.True : LosCheckResponse.False);
        }
    }
}
