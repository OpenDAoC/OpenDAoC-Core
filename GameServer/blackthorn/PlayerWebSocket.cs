using BlackthornLauncher;
using DOL.GS;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using static DOL.GS.GameClient;

namespace DOL.GS
{
    public class PlayerWebSocket
    {
        BTPlayer player = null;
        public PlayerWebSocket(BTPlayer p) { this.player = p; }
        public void SendUpdateInventory()
        {
            string token = BlackthornWebSocket.GetPlayerToken(player);
            dynamic msg = new
            {
                Type = BTWebSocketMessageType.UpdateInventory,
                Data = new
                {

                }
            };
            string str = JsonConvert.SerializeObject(msg);
            BTWebSocketServer.SendTo(token, str);

        }
        public void SendUpdateClientState(eClientState state)
        {

            string token = BlackthornWebSocket.GetPlayerToken(player);
            if (token == null) return;
            dynamic msg = new
            {
                Type = BTWebSocketMessageType.ClientState,
                Data = new
                {
                    state
                }
            };
            string str = JsonConvert.SerializeObject(msg);
            BTWebSocketServer.SendTo(token, str);
        }
    }
}
