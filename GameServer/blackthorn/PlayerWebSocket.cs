using Blackthorn.GS;
using BlackthornLauncher;
using DOL.GS;
using DOL.GS.API;
using DOL.GS.Quests;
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
        public void SendUpdateInventorySlots(ICollection<eInventorySlot> slots)
        {
            // WriteItemData(pak, m_gameClient.Player.Inventory.GetItem((eInventorySlot)(updatedSlot)));

            List<object> itemSlots = new List<object>();
            if (slots != null)
            {
                foreach (eInventorySlot slot in slots)
                {
                    var item = player.Inventory.GetItem(slot);
                    itemSlots.Add(new
                    {
                        slot = (int)slot,
                        item = item == null ? null : new AppInventoryItem(item)
                    });
                }
            }
            string token = BlackthornWebSocket.GetPlayerToken(player);
            dynamic msg = new
            {
                Type = BTWebSocketMessageType.PartialInventoryUpdate,
                Data = itemSlots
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
        public void SendPlayerInfo()
        {

            string token = BlackthornWebSocket.GetPlayerToken(player);
            if (token == null) return;
            dynamic msg = new
            {
                Type = BTWebSocketMessageType.PlayerInfo,
                Data = player.GetBTPlayerInfo()
            };
            string str = JsonConvert.SerializeObject(msg);
            BTWebSocketServer.SendTo(token, str);
        }
        public void SendAllMapObjects()
        {

            string token = BlackthornWebSocket.GetPlayerToken(player);
            if (token == null) return;

            List<BTUIMapMarker> mapMarkers = player.GetMapMarkers();
            dynamic msg = new
            {
                Type = BTWebSocketMessageType.AllMapObjects,
                Data = mapMarkers
            };
            string str = JsonConvert.SerializeObject(msg);
            BTWebSocketServer.SendTo(token, str);
        }

        public void SendUpdateMapObjects(List<BTUIMapMarker> updatedMarkers)
        {
            string token = BlackthornWebSocket.GetPlayerToken(player);
            if (token == null) return;

            dynamic msg = new
            {
                Type = BTWebSocketMessageType.UpdateMapObjects,
                Data = updatedMarkers
            };
            string str = JsonConvert.SerializeObject(msg);
            BTWebSocketServer.SendTo(token, str);
        }
        public void SendUpdateQuestProgress(DQRewardQ quest)
        {
            string token = BlackthornWebSocket.GetPlayerToken(player);

            var steps = quest.Goals.Select(a => new
            {
                stepId = a.DBStepID,
                current = a.Current,
                max = a.Target,

            }).ToList();
            dynamic msg = new
            {
                Type = BTWebSocketMessageType.UpdateQuestProgress,
                Data = new
                {
                    questId = quest.ID,
                    currentStepId = quest.CurrentGoal.DBStepID,
                    isComplete = quest.CheckGoalsCompleted(),
                    steps
                }
            };
            string str = JsonConvert.SerializeObject(msg);
            BTWebSocketServer.SendTo(token, str);

        }
        public void SendRefetchQuests()
        {
            string token = BlackthornWebSocket.GetPlayerToken(player);

            dynamic msg = new
            {
                Type = BTWebSocketMessageType.RefetchQuests,
                Data = new
                {
                }
            };
            string str = JsonConvert.SerializeObject(msg);
            BTWebSocketServer.SendTo(token, str);

        }
        
        /// <summary>
        /// Sends a dialog to the player via WebSocket
        /// </summary>
        /// <param name="dialog">The dialog to send</param>
        /// <returns>True if the dialog was sent successfully, false otherwise</returns>
        public bool SendDialog(DialogBase dialog)
        {
            if (dialog == null)
            {
                return false;
            }
            
            string token = BlackthornWebSocket.GetPlayerToken(player);
            if (string.IsNullOrEmpty(token))
            {
                return false;
            }
            
            WebSocketMessageDto_Dialog dialogDto = new WebSocketMessageDto_Dialog
            {
                Dialog = dialog
            };
            
            dynamic msg = new
            {
                Type = BTWebSocketMessageType.Dialog,
                Data = JsonConvert.SerializeObject(dialogDto)
            };
            
            string str = JsonConvert.SerializeObject(msg);
            return BTWebSocketServer.SendTo(token, str).Result;
        }
    }
}
