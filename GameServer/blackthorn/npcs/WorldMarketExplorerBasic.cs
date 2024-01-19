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
            player.Out.SendMessage($"your token is {token}", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
            WebSocketMessageDto_OpenWindow iii = new WebSocketMessageDto_OpenWindow()
            {
                WindowName = "MarketExplorer"
            };

            dynamic msg = new
            {
                Type = WebSocketMessageType.OpenWindow,
                Data = JsonConvert.SerializeObject(iii)
            };
            string str = JsonConvert.SerializeObject(msg);
            WebSocketServer.SendTo(token, str);

            player.Out.SendMessage($"trying to open window:) {DateTime.UtcNow.Minute}:{DateTime.UtcNow.Second}:{DateTime.UtcNow.Millisecond}", eChatType.CT_Advise, eChatLoc.CL_SystemWindow);
            return true;
		}
	}
}