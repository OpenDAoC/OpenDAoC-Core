using Blackthorn.GS;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS;
using DOL.GS.API;
using DOL.GS.API.Realtime;
using DOL.GS.Quests;
using DOL.GS.SalvageCalc;
using DOL.GS.Scripts;
using DOL.GS.ServerProperties;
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
                    if (string.IsNullOrEmpty(token)) return;

                    _ = LauncherSignalRNotifier.NotifyInventoryUpdatedAsync(token);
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
                string token = BlackthornWebSocket.GetPlayerToken(player);
                if (string.IsNullOrEmpty(token)) return;

                _ = LauncherSignalRNotifier.NotifyPartialInventoryUpdatedAsync(token, BuildPartialInventorySlotUpdates(slotsSnapshot));
            });
        }

        public void SendAccountVaultUpdate(AccountVault vault, ICollection<int> dbSlots)
        {
            if (vault == null || dbSlots == null || dbSlots.Count == 0)
                return;

            string vaultType = "account" + (vault.Index + 1);
            var slotsSnapshot = dbSlots.ToList();

            Task.Run(() =>
            {
                try
                {
                    string token = BlackthornWebSocket.GetPlayerToken(player);
                    if (string.IsNullOrEmpty(token)) return;

                    _ = LauncherSignalRNotifier.NotifyAccountVaultUpdatedAsync(token, vaultType, BuildVaultSlotUpdates(vault, slotsSnapshot));
                }
                catch (Exception ex)
                {
                    log.Error("Account vault WebSocket update failed", ex);
                }
            });
        }

        public void SendHouseVaultUpdate(GameHouseVault vault, ICollection<int> dbSlots)
        {
            if (vault?.CurrentHouse == null || dbSlots == null || dbSlots.Count == 0)
                return;

            int houseNumber = vault.CurrentHouse.HouseNumber;
            int vaultIndex = vault.Index;
            var slotsSnapshot = dbSlots.ToList();

            Task.Run(() =>
            {
                try
                {
                    string token = BlackthornWebSocket.GetPlayerToken(player);
                    if (string.IsNullOrEmpty(token)) return;

                    _ = LauncherSignalRNotifier.NotifyHouseVaultUpdatedAsync(token, houseNumber, vaultIndex, BuildVaultSlotUpdates(vault, slotsSnapshot));
                }
                catch (Exception ex)
                {
                    log.Error("House vault WebSocket update failed", ex);
                }
            });
        }

        public void SendHouseVaultSelected(GameHouseVault vault)
        {
            if (vault?.CurrentHouse == null)
                return;

            int houseNumber = vault.CurrentHouse.HouseNumber;
            int vaultIndex = vault.Index;

            Task.Run(() =>
            {
                try
                {
                    string token = BlackthornWebSocket.GetPlayerToken(player);
                    if (string.IsNullOrEmpty(token)) return;

                    _ = LauncherSignalRNotifier.NotifyHouseVaultSelectedAsync(token, houseNumber, vaultIndex);
                }
                catch (Exception ex)
                {
                    log.Error("House vault selected WebSocket update failed", ex);
                }
            });
        }

        public void SendConsignmentMerchantUpdate(GameConsignmentMerchant merchant, ICollection<int> dbSlots)
        {
            if (merchant == null || dbSlots == null || dbSlots.Count == 0)
                return;

            int houseNumber = merchant.HouseNumber;
            var slotsSnapshot = dbSlots.ToList();

            Task.Run(() =>
            {
                try
                {
                    string token = BlackthornWebSocket.GetPlayerToken(player);
                    if (string.IsNullOrEmpty(token)) return;

                    _ = LauncherSignalRNotifier.NotifyConsignmentMerchantUpdatedAsync(token, houseNumber, BuildVaultSlotUpdates(merchant, slotsSnapshot));
                }
                catch (Exception ex)
                {
                    log.Error("Consignment merchant WebSocket update failed", ex);
                }
            });
        }

        public void SendConsignmentMerchantSelected(GameConsignmentMerchant merchant)
        {
            if (merchant == null)
                return;

            int houseNumber = merchant.HouseNumber;

            Task.Run(() =>
            {
                try
                {
                    string token = BlackthornWebSocket.GetPlayerToken(player);
                    if (string.IsNullOrEmpty(token)) return;

                    _ = LauncherSignalRNotifier.NotifyConsignmentMerchantSelectedAsync(token, houseNumber);
                }
                catch (Exception ex)
                {
                    log.Error("Consignment merchant selected WebSocket update failed", ex);
                }
            });
        }

        // Works for any housing-slot inventory object (house/account vaults and consignment merchants):
        // the cache/state is keyed by client (housing) slot, but the message uses DB slots to match the fetch.
        private List<PartialInventorySlotUpdateMessage> BuildVaultSlotUpdates(IGameInventoryObject inventoryObject, ICollection<int> dbSlots)
        {
            List<PartialInventorySlotUpdateMessage> itemSlots = new List<PartialInventorySlotUpdateMessage>(dbSlots.Count);
            foreach (int dbSlot in dbSlots)
            {
                int clientSlot = dbSlot - inventoryObject.FirstDbSlot + (int)inventoryObject.FirstClientSlot;
                AppInventoryItem appItem = null;

                if (inventoryObject.TryGetItem(player, clientSlot, out DbInventoryItem item) && item != null)
                    appItem = AppInventoryItemFactory.Build(player, item, dbSlot, calc, trashCalc, useBaseSellPrice: inventoryObject is GameConsignmentMerchant);

                itemSlots.Add(new PartialInventorySlotUpdateMessage
                {
                    Slot = dbSlot,
                    Item = appItem,
                });
            }

            return itemSlots;
        }

        public void SendWSSTest(ICollection<eInventorySlot> slots)
        {
            if (slots == null || slots.Any() == false)
                return;

            var slotsSnapshot = slots.ToList();
            Task.Run(() =>
            {
                string token = BlackthornWebSocket.GetPlayerToken(player);
                if (string.IsNullOrEmpty(token)) return;

                _ = LauncherSignalRNotifier.NotifyPartialInventoryUpdatedAsync(token, BuildPartialInventorySlotUpdates(slotsSnapshot));
            });
        }

        private List<PartialInventorySlotUpdateMessage> BuildPartialInventorySlotUpdates(ICollection<eInventorySlot> slots)
        {
            List<PartialInventorySlotUpdateMessage> itemSlots = new List<PartialInventorySlotUpdateMessage>();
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
                        DbItemTemplate materialItem = StartDbCache.GetItemTemplate(salvageReturn.ID);
                        if (materialItem == null)
                        {
                            continue;
                        }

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

                itemSlots.Add(new PartialInventorySlotUpdateMessage
                {
                    Slot = (int)slot,
                    Item = appItem,
                });
            }

            return itemSlots;
        }

        public void SendUpdateClientState(eClientState state)
        {
            Task.Run(() =>
            {
                try
                {
                    string token = BlackthornWebSocket.GetPlayerToken(player);
                    if (string.IsNullOrEmpty(token)) return;

                    _ = LauncherSignalRNotifier.NotifyClientStateAsync(token, (int)state);
                }
                catch (Exception ex)
                {

                    log.Error("WebSocket update failed", ex);
                }
            });
        }

        public void SendStatusEffects(StatusEffectsUpdateMessage message)
        {
            Task.Run(() =>
            {
                try
                {
                    string token = BlackthornWebSocket.GetPlayerToken(player);
                    if (string.IsNullOrEmpty(token)) return;

                    _ = LauncherSignalRNotifier.NotifyStatusEffectsAsync(token, message);
                }
                catch (Exception ex)
                {
                    log.Error("WebSocket status effects update failed", ex);
                }
            });
        }

        public void SendStatusEffectsChanged(StatusEffectsChangeMessage message)
        {
            Task.Run(() =>
            {
                try
                {
                    string token = BlackthornWebSocket.GetPlayerToken(player);
                    if (string.IsNullOrEmpty(token)) return;

                    _ = LauncherSignalRNotifier.NotifyStatusEffectsChangedAsync(token, message);
                }
                catch (Exception ex)
                {
                    log.Error("WebSocket status effects change failed", ex);
                }
            });
        }

        public void SendActiveWeaponSlot(eActiveWeaponSlot slot)
        {
            int slotValue = (int) slot;

            Task.Run(() =>
            {
                try
                {
                    string token = BlackthornWebSocket.GetPlayerToken(player);
                    if (string.IsNullOrEmpty(token)) return;

                    _ = LauncherSignalRNotifier.NotifyActiveWeaponSlotAsync(token, slotValue);
                }
                catch (Exception ex)
                {
                    log.Error("WebSocket active weapon slot update failed", ex);
                }
            });
        }

        public void SendFloatingUiEvent(
            FloatingUiEventType type,
            long amount = 0,
            bool crit = false,
            int goalType = 0,
            int current = 0,
            int target = 0,
            string stepText = null,
            string stepDisplayText = null)
        {
            Task.Run(() =>
            {
                try
                {
                    string token = BlackthornWebSocket.GetPlayerToken(player);
                    if (string.IsNullOrEmpty(token))
                    {
                        return;
                    }

                    _ = LauncherSignalRNotifier.NotifyFloatingUiEventAsync(token, new FloatingUiEventMessage
                    {
                        Type = type,
                        Amount = amount,
                        Crit = crit,
                        GoalType = goalType,
                        Current = current,
                        Target = target,
                        StepText = stepText,
                        StepDisplayText = stepDisplayText,
                    });
                }
                catch (Exception ex)
                {
                    log.Error("WebSocket floating UI event failed", ex);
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
                    if (string.IsNullOrEmpty(token)) return;

                    _ = LauncherSignalRNotifier.NotifySpecSwapAsync(token, characterName, previousSpecSwapId, newSpecSwapId);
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
                    _ = BlackthornWebSocket.SendToLauncherAsync(token, str);
                }
                catch (Exception ex)
                {

                    log.Error("WebSocket update failed", ex);
                }
            });
        }
        public void SendPlayerMoneyWeight()
        {
            var data = player.GetBTPlayerMoneyWeightInfo();
            Task.Run(() =>
            {
                try
                {
                    string token = BlackthornWebSocket.GetPlayerToken(player);
                    if (token == null) return;
                    dynamic msg = new
                    {
                        Type = BTWebSocketMessageType.PlayerMoneyWeight,
                        Data = data
                    };
                    string str = JsonConvert.SerializeObject(msg);
                    _ = BlackthornWebSocket.SendToLauncherAsync(token, str);
                }
                catch (Exception ex)
                {
                    log.Error("WebSocket update failed", ex);
                }
            });
        }

        public void SendAllMapObjects()
        {
            List<BTUIMapMarker> mapMarkers = player.GetMapMarkers();
            SendMapObjects(BTWebSocketMessageType.AllMapObjects, mapMarkers);
        }

        public void SendAllMapObjects(List<BTUIMapMarker> mapMarkers)
        {
            SendMapObjects(BTWebSocketMessageType.AllMapObjects, mapMarkers);
        }
        public void SendUpdateMapObjects(List<BTUIMapMarker> updatedMarkers)
        {
            SendMapObjects(BTWebSocketMessageType.UpdateMapObjects, updatedMarkers);
        }

        private void SendMapObjects(BTWebSocketMessageType messageType, List<BTUIMapMarker> mapMarkers)
        {
            Task.Run(async () =>
            {
                try
                {
                    string token = BlackthornWebSocket.GetPlayerToken(player);
                    if (string.IsNullOrEmpty(token)) return;

                    await LauncherSignalRNotifier.NotifyMapObjectsAsync(token, messageType, mapMarkers);
                }
                catch (Exception ex)
                {

                    log.Error("WebSocket update failed", ex);
                }
            });
        }
        public void  SendUpdateQuestProgress(PlayerRewardQuestProgress quest)
        {
            Task.Run( () =>
            {
                try
                {
                    string token = BlackthornWebSocket.GetPlayerToken(player);
                    if (string.IsNullOrEmpty(token)) return;

                    quest.RefreshActiveGoals();
                    var activeStepIds = quest.GetActiveGoalIds();

                    var steps = quest.Goals.Select(a => new QuestProgressStepUpdateMessage
                    {
                        StepId = a.ID,
                        Current = a.Current,
                        Max = a.Target,
                        IsActive = a.IsActive,
                        IsComplete = a.Type == DQRQuestGoal.GoalType.InteractFinish || a.Current >= a.Target,
                        StepText = a.BaseDescription,
                        StepDisplayText = a.BTUIStepDescription ?? a.Description ?? a.BaseDescription ?? string.Empty,
                    }).ToList();

                    List<BTUIMapMarker> questMarkers = BTUIQuest.BuildQuestMarkers(quest);
                    List<MapObjectMessageMarker> markers = new List<MapObjectMessageMarker>(questMarkers.Count);
                    foreach (BTUIMapMarker questMarker in questMarkers)
                    {
                        if (questMarker == null)
                        {
                            continue;
                        }

                        markers.Add(MapObjectMessageMarker.From(questMarker));
                    }

                    _ = LauncherSignalRNotifier.NotifyQuestProgressUpdatedAsync(
                        token,
                        quest.ID,
                        quest.CurrentGoal?.ID ?? -1,
                        activeStepIds,
                        quest.CheckGoalsCompleted(),
                        steps,
                        markers);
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
                    if (string.IsNullOrEmpty(token)) return;

                    _ = LauncherSignalRNotifier.NotifyRefetchQuestsAsync(token);
                }
                catch (Exception ex)
                {
                    log.Error("WebSocket update failed", ex);

                }
            });

        }

        public void SendRefetchExplorationPolygons(ushort zoneId)
        {
            Task.Run(() =>
            {
                try
                {
                    string token = BlackthornWebSocket.GetPlayerToken(player);
                    if (string.IsNullOrEmpty(token)) return;
                    _ = LauncherSignalRNotifier.NotifyRefetchExplorationPolygonsAsync(token, zoneId);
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
                    _ = BlackthornWebSocket.SendToLauncherAsync(token, str);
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
                    log.Info($"[LootChestDebug] PlayerWebSocket.OpenWindow requested player='{player?.Name}' window='{window}' tokenEmpty={string.IsNullOrEmpty(token)} extraDataNull={extraData == null}.");
                    player?.Out.SendMessage($"[LootChestDebug] PlayerWebSocket.OpenWindow('{window}') tokenEmpty={string.IsNullOrEmpty(token)} extraDataNull={extraData == null}", DOL.GS.PacketHandler.eChatType.CT_System, DOL.GS.PacketHandler.eChatLoc.CL_SystemWindow);
                    if (string.IsNullOrEmpty(token))
                    {
                        log.Warn($"[LootChestDebug] PlayerWebSocket.OpenWindow aborting because token is empty for player='{player?.Name}' window='{window}'.");
                        player?.Out.SendMessage("[LootChestDebug] OpenWindow aborted: player token is empty.", DOL.GS.PacketHandler.eChatType.CT_System, DOL.GS.PacketHandler.eChatLoc.CL_SystemWindow);
                        return;
                    }
                    WebSocketMessageDto_OpenWindow iii = new WebSocketMessageDto_OpenWindow()
                    {
                        WindowName = window
                    };

                    bool hasLauncherConnection = BlackthornWebSocket.HasActiveLauncherConnection(token);
                    log.Info($"[LootChestDebug] PlayerWebSocket.OpenWindow pushing SignalR OpenWindow player='{player?.Name}' window='{window}' hasLauncherConnection={hasLauncherConnection}.");
                    player?.Out.SendMessage($"[LootChestDebug] Pushing OpenWindow to launcher. hasLauncherConnection={hasLauncherConnection}", DOL.GS.PacketHandler.eChatType.CT_System, DOL.GS.PacketHandler.eChatLoc.CL_SystemWindow);
                    BlackthornWebSocket.PushOpenWindow(token, iii, extraData);
                }
                catch (Exception ex)
                {
                    player?.Out.SendMessage($"[LootChestDebug] WebSocket.OpenWindow failed: {ex.Message}", DOL.GS.PacketHandler.eChatType.CT_System, DOL.GS.PacketHandler.eChatLoc.CL_SystemWindow);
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
                    BlackthornWebSocket.PushCurrentCraftQueue(token, idnbs);
                }
                catch (Exception ex)
                {
                    log.Error("WebSocket update failed", ex);

                }
            });

        }

        public void OverwriteBTChatTab(string tabName, string jsxSource, string label = null)
        {
            if (!Properties.ENABLE_BTCHAT)
            {
                return;
            }

            Task.Run(() =>
            {
                try
                {
                    string token = BlackthornWebSocket.GetPlayerToken(player);
                    if (string.IsNullOrEmpty(token)) return;

                    _ = LauncherSignalRNotifier.NotifyBTChatTabOverwrittenAsync(token, tabName, jsxSource, label);
                }
                catch (Exception ex)
                {
                    log.Error("WebSocket BTChat tab update failed", ex);
                }
            });
        }
    }
}
