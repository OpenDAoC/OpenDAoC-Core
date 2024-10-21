using System;
using System.Collections.Generic;
using System.Linq;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.Housing;
using DOL.GS.PacketHandler;
using Newtonsoft.Json;

namespace DOL.GS
{
	public class WorldMarketExplorerBasic : GameNPC
	{
		private static new readonly log4net.ILog log = log4net.LogManager.GetLogger(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);


        public override bool WhisperReceive(GameLiving source, string text)
        {
            if (base.WhisperReceive(source, text))
            {
                BTPlayer player = source as BTPlayer;
                if (player.Client.Account.PrivLevel >= (int)ePrivLevel.Admin && text == "fill")
                {
                   // var items = GameServer.Database.SelectAllObjects
                }
                return true;
            }
            return false;
        }

        public override bool ReceiveItem(GameLiving source, DbInventoryItem item)
        {
            if (source is not GamePlayer player)
                return false;

            if (!player.IsWithinRadius(this, 500))
            {
                player.Out.SendMessage($"You are to far away to give anything to {Name}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (item != null)
            {
                if (GameConsignmentMerchant._tokenDestinations.TryGetValue(item.Id_nb, out GameLocation destination))
                {
                    player.MoveTo(destination);
                    player.Inventory.RemoveItem(item);
                    InventoryLogging.LogInventoryAction(player, this, eInventoryActionType.Merchant, item.Template, item.Count);
                    player.SaveIntoDatabase();
                    return true;
                }
            }

            return base.ReceiveItem(source, item);
        }


        public override bool Interact(GamePlayer player)
		{
			if (!base.Interact(player))
				return false;

			player.Out.SendMessage($"{BlackthornWebSocket.AccountTokens.Count} accounttotkens", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
			string token = BlackthornWebSocket.GetPlayerToken(player);
            if (string.IsNullOrEmpty(token))
            {

                player.Out.SendMessage($"you have no token", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
                return true;
            }
            //player.Out.SendMessage($"your token is {token}", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
            WebSocketMessageDto_OpenWindow iii = new WebSocketMessageDto_OpenWindow()
            {
                WindowName = "MarketExplorer"
            };

            dynamic msg = new
            {
                Type = BTWebSocketMessageType.OpenWindow,
                Data = iii
            };
            string str = JsonConvert.SerializeObject(msg);
            BTWebSocketServer.SendTo(token, str);

           // player.Out.SendMessage($"trying to open window:) {DateTime.UtcNow.Minute}:{DateTime.UtcNow.Second}:{DateTime.UtcNow.Millisecond}", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
            return true;
		}
	}
}