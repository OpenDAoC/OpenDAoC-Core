namespace DOL.GS.PacketHandler.Client.v168
{
	/// <summary>
	/// makeproducthandler handle the crafted product start
	/// </summary>
	[PacketHandlerAttribute(PacketHandlerType.TCP, eClientPackets.CraftRequest, "Handles the crafted product answer", eClientStatus.PlayerInGame)]
	public class MakeProductHandler : PacketHandler
	{
		protected override void HandlePacketInternal(GameClient client, GSPacketIn packet)
		{
			ushort ItemID = packet.ReadShort();
            client.Player.CraftItem(ItemID);
            /*
            string token = BlackthornWebSocket.GetPlayerToken(client.Player);
            if (string.IsNullOrEmpty(token))
            {

                client.Player.CraftItem(ItemID);
                return;
            }
            WebSocketMessageDto_OpenWindow iii = new WebSocketMessageDto_OpenWindow()
            {
                WindowName = "Craft"
            };

            dynamic msg = new
            {
                Type = BTWebSocketMessageType.OpenWindow,
                Data = iii
            };
            string str = JsonConvert.SerializeObject(msg);
            bool usingLauncherUI = BlackthornWebSocket.SendToLauncherAsync(token, str).Result;
            if (!usingLauncherUI)
            {
                client.Player.CraftItem(ItemID);
            }*/

        }
	}
}
