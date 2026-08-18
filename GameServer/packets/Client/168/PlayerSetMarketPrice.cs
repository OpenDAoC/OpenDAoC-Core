namespace DOL.GS.PacketHandler.Client.v168
{
    [PacketHandlerAttribute(PacketHandlerType.TCP, eClientPackets.SetMarketPrice, "Set Market/Consignment Merchant Price.", eClientStatus.PlayerInGame)]
    public class PlayerSetMarketPriceHandler : PacketHandler
    {
        protected override void HandlePacketInternal(GameClient client, GSPacketIn packet)
        {
            if (client == null || client.Player == null || client.Player.TargetObject is not IGameInventoryObject inventoryObject)
                return;

            if (!DOL.GS.CharacterModeRules.CanUseSharedEconomy(client.Player))
                return;

            int slot = packet.ReadByte();
            _ = packet.ReadByte();
            _ = packet.ReadShort();
            uint price = packet.ReadInt();
            inventoryObject.SetSellPrice(client.Player, (eInventorySlot) slot, price);
        }
    }
}
