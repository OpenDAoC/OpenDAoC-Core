using Blackthorn.GS;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS;
using DOL.GS.API;
using DOL.GS.Quests;
using DOL.GS.SalvageCalc;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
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
        SalvageCalculator calc = new SalvageCalculator();
        TrashLootSalvageCalculator trashCalc = new TrashLootSalvageCalculator();
        public void SendUpdateInventorySlots(ICollection<eInventorySlot> slots)
        {
            // WriteItemData(pak, m_gameClient.Player.Inventory.GetItem((eInventorySlot)(updatedSlot)));

            List<object> itemSlots = new List<object>();
            if (slots != null)
            {
                foreach (eInventorySlot slot in slots)
                {
                    var item = player.Inventory.GetItem(slot);
                    AppInventoryItem appItem = null;
                    if (item != null)
                    {
                        appItem = new AppInventoryItem(item);
                        appItem.slot = (int)slot;

                        var salvageReturn = calc.GetSalvage(player, item, false);
                        if (appItem.isTrash)
                        {
                            salvageReturn = trashCalc.GetSalvage(player, item);
                        }
                        if (!string.IsNullOrEmpty(salvageReturn.ID) && salvageReturn.Count >= 1)
                        {
                            DbItemTemplate materialItem = GameServer.Database.FindObjectByKey<DbItemTemplate>(salvageReturn.ID);
                            if (materialItem == null) continue;
                            appItem.salvage = new AppInventoryItemSalvageReturn()
                            {
                                count = salvageReturn.Count,
                                id_nb = salvageReturn.ID,
                                model = materialItem.Model,
                                name = materialItem.Name,
                                craftSkill = CraftingMgr.GetSkillFriendlyName(TrashLootSalvageCalculator.GetCraftSkillForLoot(item))
                            };
                        }
                    }

                    itemSlots.Add(new
                    {
                        slot = (int)slot,
                        item = item == null ? null : appItem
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
                stepId = a.ID,
                current = a.Current,
                max = a.Target,

            }).ToList();
            dynamic msg = new
            {
                Type = BTWebSocketMessageType.UpdateQuestProgress,
                Data = new
                {
                    questId = quest.ID,
                    currentStepId = quest.CurrentGoal.ID,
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

        public bool SendItemDelve(AppInventoryItem item)
        {
            string token = BlackthornWebSocket.GetPlayerToken(player);
            if (string.IsNullOrEmpty(token))
            {
                return false;
            }
            WebSocketMessageDto_OpenWindow iii = new WebSocketMessageDto_OpenWindow()
            {
                WindowName = "Delve"
            };
            dynamic msg = new
            {
                Type = BTWebSocketMessageType.OpenWindow,
                Data = iii,
                ExtraData = new
                {
                    item
                }
            };
            string str = JsonConvert.SerializeObject(msg);
            return BTWebSocketServer.SendTo(token, str).Result;
        }
        public bool OpenWindow(string window)
        {
            string token = BlackthornWebSocket.GetPlayerToken(player);
            if (string.IsNullOrEmpty(token))
            {
                return false;
            }
            WebSocketMessageDto_OpenWindow iii = new WebSocketMessageDto_OpenWindow()
            {
                WindowName = window
            };
            dynamic msg = new
            {
                Type = BTWebSocketMessageType.OpenWindow,
                Data = iii
            };
            string str = JsonConvert.SerializeObject(msg);
            return BTWebSocketServer.SendTo(token, str).Result;
        }
    }
}
