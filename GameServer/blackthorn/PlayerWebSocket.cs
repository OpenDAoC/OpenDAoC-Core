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
            // Rides the same queue as the partial pushes so a full-refetch signal can't be overtaken by a
            // partial update that the client would then apply on top of the refetched state.
            QueueInventorySend(static token => LauncherSignalRNotifier.NotifyInventoryUpdatedAsync(token));
        }

        // Both calculators read only static salvage tables and the player's crafting skill, and are now only
        // touched from the game loop, so one instance per player is enough.
        SalvageCalculator calc = new SalvageCalculator();
        TrashLootSalvageCalculator trashCalc = new TrashLootSalvageCalculator();

        private readonly InventoryRevisionTracker _revisions = new InventoryRevisionTracker();

        public InventoryRevisionTracker Revisions => _revisions;

        public void SendUpdateInventorySlots(ICollection<eInventorySlot> slots)
        {
            if (slots == null || slots.Count == 0)
                return;

            // Built here, on the game loop, so the payload describes the inventory at the moment the change
            // happened rather than whenever a pool thread got around to reading it.
            PartialInventoryUpdateMessage message = new PartialInventoryUpdateMessage
            {
                Updates = BuildPartialInventorySlotUpdates(slots)
            };

            StampRevision(message, InventoryContainerKey.CharacterInventory);
            QueueInventorySend(token => LauncherSignalRNotifier.NotifyPartialInventoryUpdatedAsync(token, message));
        }

        public void SendAccountVaultUpdate(AccountVault vault, ICollection<int> dbSlots)
        {
            if (vault == null || dbSlots == null || dbSlots.Count == 0)
                return;

            AccountVaultUpdateMessage message = new AccountVaultUpdateMessage
            {
                VaultType = "account" + (vault.Index + 1),
                Updates = BuildVaultSlotUpdates(vault, dbSlots)
            };

            StampRevision(message, InventoryContainerKey.ForAccountVault(vault.Index));
            QueueInventorySend(token => LauncherSignalRNotifier.NotifyAccountVaultUpdatedAsync(token, message));
        }

        public void SendHouseVaultUpdate(GameHouseVault vault, ICollection<int> dbSlots)
        {
            if (vault?.CurrentHouse == null || dbSlots == null || dbSlots.Count == 0)
                return;

            int houseNumber = vault.CurrentHouse.HouseNumber;
            HouseVaultUpdateMessage message = new HouseVaultUpdateMessage
            {
                HouseNumber = houseNumber,
                VaultIndex = vault.Index,
                Updates = BuildVaultSlotUpdates(vault, dbSlots)
            };

            StampRevision(message, InventoryContainerKey.ForHouseVault(houseNumber, vault.Index));
            QueueInventorySend(token => LauncherSignalRNotifier.NotifyHouseVaultUpdatedAsync(token, message));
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
            ConsignmentMerchantUpdateMessage message = new ConsignmentMerchantUpdateMessage
            {
                HouseNumber = houseNumber,
                Updates = BuildVaultSlotUpdates(merchant, dbSlots)
            };

            StampRevision(message, InventoryContainerKey.ForConsignmentMerchant(houseNumber));
            QueueInventorySend(token => LauncherSignalRNotifier.NotifyConsignmentMerchantUpdatedAsync(token, message));
        }

        private void StampRevision(InventoryRevisionUpdateMessage message, in InventoryContainerKey key)
        {
            // Bumped whether or not the send below finds a connection: a push the client never received is
            // then visible to it as a PrevRevision gap on the next update it does receive.
            message.Revision = _revisions.Next(key, out int previous);
            message.PrevRevision = previous;
        }

        private readonly object _inventorySendLock = new object();
        private Task _inventorySendChain = Task.CompletedTask;

        /// <summary>
        /// Queues an inventory push behind the player's previous one. Resolving the launcher token can hit the
        /// database, so the send never runs on the game loop, and chaining keeps the revisions the client sees
        /// in the order they were stamped.
        /// </summary>
        private void QueueInventorySend(Func<string, Task> send)
        {
            lock (_inventorySendLock)
            {
                _inventorySendChain = SendAfterAsync(_inventorySendChain, send);
            }
        }

        private async Task SendAfterAsync(Task previous, Func<string, Task> send)
        {
            // Yield before touching anything else so the caller (the game loop) never runs the token lookup.
            await Task.Yield();

            try
            {
                await previous.ConfigureAwait(false);
            }
            catch
            {
                // A failed predecessor must not stall the rest of the queue; it logged its own error.
            }

            try
            {
                string token = BlackthornWebSocket.GetPlayerToken(player);
                if (string.IsNullOrEmpty(token))
                    return;

                await send(token).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                log.Error("Inventory WebSocket update failed", ex);
            }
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
            SendUpdateInventorySlots(slots);
        }

        // Goes through the same factory as the /inventory fetch, so a slot pushed as a delta and the same slot
        // fetched in full describe the item identically.
        private List<PartialInventorySlotUpdateMessage> BuildPartialInventorySlotUpdates(ICollection<eInventorySlot> slots)
        {
            List<PartialInventorySlotUpdateMessage> itemSlots = new List<PartialInventorySlotUpdateMessage>(slots.Count);
            foreach (eInventorySlot slot in slots)
            {
                DbInventoryItem item = player.Inventory.GetItem(slot);

                itemSlots.Add(new PartialInventorySlotUpdateMessage
                {
                    Slot = (int)slot,
                    Item = item == null ? null : AppInventoryItemFactory.Build(player, item, (int)slot, calc, trashCalc),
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
            string stepDisplayText = null,
            FloatingUiDamageSource source = FloatingUiDamageSource.Unknown)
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
                        Source = source,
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
                    string description = quest.QuestLogDescription ?? string.Empty;

                    var steps = quest.Goals.Select(a => new QuestProgressStepUpdateMessage
                    {
                        StepId = a.ID,
                        Current = a.Current,
                        Max = a.Target,
                        IsActive = a.IsActive,
                        IsComplete = a.Type == DQRQuestGoal.GoalType.InteractFinish || quest.IsGoalSatisfied(a),
                        StepText = a.BaseDescription,
                        StepDisplayText = a.BTUIStepDescription ?? a.Description ?? a.BaseDescription ?? string.Empty,
                        GoalGroup = a.GoalGroup,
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
                        description,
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
