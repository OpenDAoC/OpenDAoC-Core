namespace DOL.GS.PacketHandler.Client.v168
{
    [PacketHandlerAttribute(PacketHandlerType.TCP, eClientPackets.CreateObjectRequest, "Handles creation packet requests for objects", eClientStatus.PlayerInGame)]
    public class CreateObjectRequestHandler : PacketHandler
    {
        protected override void HandlePacketInternal(GameClient client, GSPacketIn packet)
        {
            if (client.Player == null)
                return;

            Region region = client.Player.CurrentRegion;

            if (region == null)
                return;

            ushort id;

            if (client.Version >= GameClient.eClientVersion.Version1126)
                id = packet.ReadShortLowEndian(); // Dre: disassembled game.dll show a write of uint, is it a wip in the game.dll?
            else
                id = packet.ReadShort();

            GameObject obj = region.GetObject(id);

            if (obj == null || !client.Player.IsWithinRadius(obj, WorldMgr.VISIBILITY_DISTANCE))
                return;

            // [BT] A monster's body is a corpse on the client, which its id lookup skips:
            // creating it again would make it fall again.
            if (obj is MonsterCorpse)
                return;

            ClientService.CreateObjectForPlayer(client.Player, obj);
        }
    }
}
