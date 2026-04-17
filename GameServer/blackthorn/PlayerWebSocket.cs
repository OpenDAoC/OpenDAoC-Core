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
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using static DOL.GS.GameClient;
using static System.Net.WebRequestMethods;
using static System.Reflection.Metadata.BlobBuilder;

namespace DOL.GS
{
    public class PlayerWebSocket
    {
        BTPlayer player = null;
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        public PlayerWebSocket(BTPlayer p) { this.player = p; }


        public void SendUpdateInventory()
        {
            Task.Run(() =>
            {
                try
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
                    _ = BTWebSocketServer.SendTo(token, str);
                }
                catch (Exception ex)
                {
                    log.Error("WebSocket update failed", ex);

                }
            });

        }
        
        SalvageCalculator calc = new SalvageCalculator();
        TrashLootSalvageCalculator trashCalc = new TrashLootSalvageCalculator();
        public void SendUpdateInventorySlots(ICollection<eInventorySlot> slots)
        {
            if (slots == null || slots.Any() == false)
                return;

            var slotsSnapshot = slots.ToList();
            Task.Run( () =>
            {
                List<object> itemSlots = new List<object>();
                foreach (eInventorySlot slot in slotsSnapshot)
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
                string token = BlackthornWebSocket.GetPlayerToken(player);
                dynamic msg = new
                {
                    Type = BTWebSocketMessageType.PartialInventoryUpdate,
                    Data = itemSlots
                };
                string str = JsonConvert.SerializeObject(msg);
                _ = BTWebSocketServer.SendTo(token, str);
            });
        }

        public void SendWSSTest(ICollection<eInventorySlot> slots)
        {
            if (slots == null || slots.Any() == false)
                return;

            var slotsSnapshot = slots.ToList();
            Task.Run(() =>
            {
                List<object> itemSlots = new List<object>();
                foreach (eInventorySlot slot in slotsSnapshot)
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
                string token = BlackthornWebSocket.GetPlayerToken(player);
                dynamic msg = new
                {
                    Type = BTWebSocketMessageType.PartialInventoryUpdate,
                    Data = itemSlots
                };
                string str = JsonConvert.SerializeObject(msg);
                _ = BTWebSocketServer.SendTo(token, str);
            });
        }
        public void SendUpdateClientState(eClientState state)
        {
            Task.Run(() =>
            {
                try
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
                    _ = BTWebSocketServer.SendTo(token, str);
                }
                catch (Exception ex)
                {

                    log.Error("WebSocket update failed", ex);
                }
            });
        }

        public void SendSpecSwap(string characterName, int previousSpecSwapId, int newSpecSwapId)
        {
            Task.Run(() =>
            {
                try
                {
                    string token = BlackthornWebSocket.GetPlayerToken(player);
                    if (token == null) return;

                    dynamic msg = new
                    {
                        Type = BTWebSocketMessageType.SpecSwap,
                        Data = new
                        {
                            characterName,
                            previousSpecSwapId,
                            newSpecSwapId
                        }
                    };
                    string str = JsonConvert.SerializeObject(msg);
                    _ = BTWebSocketServer.SendTo(token, str);
                }
                catch (Exception ex)
                {
                    log.Error("WebSocket spec swap update failed", ex);
                }
            });
        }

        public void SendPlayerInfo()
        {
            var data = player.GetBTPlayerInfo();
            Task.Run( () =>
            {
                try
                {
                    string token = BlackthornWebSocket.GetPlayerToken(player);
                    if (token == null) return;
                    dynamic msg = new
                    {
                        Type = BTWebSocketMessageType.PlayerInfo,
                        Data = data
                    };
                    string str = JsonConvert.SerializeObject(msg);
                    _ = BTWebSocketServer.SendTo(token, str);
                }
                catch (Exception ex)
                {

                    log.Error("WebSocket update failed", ex);
                }
            });
        }
        public void SendAllMapObjects()
        {
            List<BTUIMapMarker> mapMarkers = player.GetMapMarkers().ToList();
            Task.Run( () =>
            {
                try
                {

                    string token = BlackthornWebSocket.GetPlayerToken(player);
                    if (token == null) return;

                    dynamic msg = new
                    {
                        Type = BTWebSocketMessageType.AllMapObjects,
                        Data = mapMarkers
                    };
                    string str = JsonConvert.SerializeObject(msg);
                    _ = BTWebSocketServer.SendTo(token, str);
                }
                catch (Exception ex)
                {

                    log.Error("WebSocket update failed", ex);
                }
            });
        }

        public void SendAllMapObjects(List<BTUIMapMarker> mapMarkers)
        {
            Task.Run(() =>
            {
                try
                {

                    string token = BlackthornWebSocket.GetPlayerToken(player);
                    if (token == null) return;

                    dynamic msg = new
                    {
                        Type = BTWebSocketMessageType.AllMapObjects,
                        Data = mapMarkers
                    };
                    string str = JsonConvert.SerializeObject(msg);
                    _ = BTWebSocketServer.SendTo(token, str);
                }
                catch (Exception ex)
                {

                    log.Error("WebSocket update failed", ex);
                }
            });
        }
        public void SendUpdateMapObjects(List<BTUIMapMarker> updatedMarkers)
        {
            Task.Run( () =>
            {
                try
                {
                    string token = BlackthornWebSocket.GetPlayerToken(player);
                    if (token == null) return;

                    dynamic msg = new
                    {
                        Type = BTWebSocketMessageType.UpdateMapObjects,
                        Data = updatedMarkers
                    };
                    string str = JsonConvert.SerializeObject(msg);
                    _ = BTWebSocketServer.SendTo(token, str);
                }
                catch (Exception ex)
                {

                    log.Error("WebSocket update failed", ex);
                }
            });
        }
        public void  SendUpdateQuestProgress(DQRewardQ quest)
        {
            Task.Run( () =>
            {
                try
                {
                    string token = BlackthornWebSocket.GetPlayerToken(player);
                    quest.RefreshActiveGoals();
                    var activeStepIds = quest.GetActiveGoalIds();

                    var steps = quest.Goals.Select(a => new
                    {
                        stepId = a.ID,
                        current = a.Current,
                        max = a.Target,
                        isActive = a.IsActive,

                    }).ToList();
                    dynamic msg = new
                    {
                        Type = BTWebSocketMessageType.UpdateQuestProgress,
                        Data = new
                        {
                            questId = quest.ID,
                            currentStepId = quest.CurrentGoal.ID,
                            activeStepIds,
                            isComplete = quest.CheckGoalsCompleted(),
                            steps
                        }
                    };
                    string str = JsonConvert.SerializeObject(msg);
                    _ = BTWebSocketServer.SendTo(token, str);
                }
                catch (Exception ex)
                {
                    log.Error("WebSocket update failed", ex);

                }
            });

        }
        public void SendRefetchQuests()
        {
            Task.Run( () =>
            {
                try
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
                    _ = BTWebSocketServer.SendTo(token, str);
                }
                catch (Exception ex)
                {
                    log.Error("WebSocket update failed", ex);

                }
            });

        }
        
        /// <summary>
        /// Sends a dialog to the player via WebSocket
        /// </summary>
        /// <param name="dialog">The dialog to send</param>
        /// <returns>True if the dialog was sent successfully, false otherwise</returns>
        public void SendDialog(DialogBase dialog)
        {
            Task.Run( () =>
            {
                try
                {
                    if (dialog == null)
                    {
                        return;
                    }

                    string token = BlackthornWebSocket.GetPlayerToken(player);
                    if (string.IsNullOrEmpty(token))
                    {
                        return;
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
                    _ = BTWebSocketServer.SendTo(token, str);
                }
                catch (Exception ex)
                {
                    log.Error("WebSocket update failed", ex);

                }
            });
        }
         
        public void OpenWindow(string window, object extraData = null)
        {
            Task.Run( () =>
            {
                try
                {
                    string token = BlackthornWebSocket.GetPlayerToken(player);
                    if (string.IsNullOrEmpty(token))
                    {
                        return;
                    }
                    WebSocketMessageDto_OpenWindow iii = new WebSocketMessageDto_OpenWindow()
                    {
                        WindowName = window
                    };
                    dynamic msg = new
                    {
                        Type = BTWebSocketMessageType.OpenWindow,
                        Data = iii,
                        ExtraData = extraData
                    };
                    string str = JsonConvert.SerializeObject(msg);
                    _ = BTWebSocketServer.SendTo(token, str);
                }
                catch (Exception ex)
                {
                    log.Error("WebSocket update failed", ex);

                }
            });
        }
        public void SendCraftQueue(List<string> idnbs)
        {
            Task.Run(() =>
            {
                try
                {
                    string token = BlackthornWebSocket.GetPlayerToken(player);
                    dynamic msg = new
                    {
                        Type = BTWebSocketMessageType.CurrentCraftQueue,
                        Data = new
                        {
                            idnbs
                        }
                    };
                    string str = JsonConvert.SerializeObject(msg);
                    _ = BTWebSocketServer.SendTo(token, str);
                }
                catch (Exception ex)
                {
                    log.Error("WebSocket update failed", ex);

                }
            });

        }
    }
}
