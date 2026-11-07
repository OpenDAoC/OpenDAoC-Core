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

        /// <summary>
        /// Whether a launcher is connected for this player's account. Allocation free, so the pushes below check it
        /// on the calling thread (usually the game loop) and skip the closure, the pool hop, the token lookup and any
        /// payload building when nothing could receive them, which is the case for most players most of the time.
        /// </summary>
        private bool HasLauncherConnection()
        {
            return LauncherHubConnectionStore.HasConnectionsForAccount(player?.Client?.Account?.Name);
        }

        public void SendUpdateInventory()
        {
            if (!HasLauncherConnection())
                return;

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
            if (slots == null || slots.Count == 0 || !HasLauncherConnection())
                return;

            // Built here, on the game loop, so the payload describes the inventory at the moment the change
            // happened rather than whenever a pool thread got around to reading it.
            PartialInventoryUpdateMessage message = new PartialInventoryUpdateMessage
            {
                Updates = BuildPartialInventorySlotUpdates(slots)
            };

            StampRevision(message, InventoryContainerKey.CharacterInventory);
            QueueInventorySend(token => LauncherSignalRNotifier.NotifyPartialInventoryUpdatedAsync(token, message));

            // The Character window's doll figure dresses from the sheet; a worn item that changes no stat (a plain
            // cloak, a dye) sends no stats packet and would otherwise never reach it. Only a change to what the figure
            // wears counts: condition loss in combat updates worn slots too, and changes nothing the doll shows.
            if (IsCharacterSheetWatched() && FigureChanged(slots))
                SendCharacterSheetImmediately();
        }

        public void SendAccountVaultUpdate(AccountVault vault, ICollection<int> dbSlots)
        {
            if (vault == null || dbSlots == null || dbSlots.Count == 0 || !HasLauncherConnection())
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
            if (vault?.CurrentHouse == null || dbSlots == null || dbSlots.Count == 0 || !HasLauncherConnection())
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

            if (!HasLauncherConnection())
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
            if (merchant == null || dbSlots == null || dbSlots.Count == 0 || !HasLauncherConnection())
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
            // Calls reach here only when a launcher connection exists. A client that reconnects after a
            // disconnected update receives a full state fetch, so there is no revision gap to preserve.
            message.Revision = _revisions.Next(key, out int previous);
            message.PrevRevision = previous;
        }

        private readonly object _inventorySendLock = new object();
        private readonly Queue<(Func<string, Task> send, long queuedAt)> _inventorySendQueue = new();
        private Task _inventorySendWorker;

        /// <summary>
        /// Queues an inventory push behind the player's previous one. Resolving the launcher token can hit the
        /// database, so the send never runs on the game loop, and one worker keeps the revisions the client sees
        /// in the order they were stamped without retaining a completed-task chain.
        /// </summary>
        private void QueueInventorySend(Func<string, Task> send)
        {
            // Bots and disconnected players have no launcher recipient.  Do this check again here because a
            // launcher can disconnect between the caller's guard and taking the queue lock.
            if (!HasLauncherConnection())
                return;

            lock (_inventorySendLock)
            {
                _inventorySendQueue.Enqueue((send, System.Diagnostics.Stopwatch.GetTimestamp()));
                if (_inventorySendWorker == null)
                    _inventorySendWorker = Task.Run(DrainInventorySendQueueAsync);
            }
        }

        // Started with Task.Run, not an await of Task.Yield: on the game loop the yield is posted back to the
        // calling game service by its synchronization context, so the token lookup and serialization stayed there.
        private async Task DrainInventorySendQueueAsync()
        {
            while (true)
            {
                Func<string, Task> send;
                long queuedAt;
                lock (_inventorySendLock)
                {
                    if (_inventorySendQueue.Count == 0)
                    {
                        _inventorySendWorker = null;
                        return;
                    }

                    (send, queuedAt) = _inventorySendQueue.Dequeue();
                }
                long startedAt = System.Diagnostics.Stopwatch.GetTimestamp();

                try
                {
                    string token = BlackthornWebSocket.GetPlayerToken(player);
                    if (string.IsNullOrEmpty(token))
                        continue;

                    await send(token).ConfigureAwait(false);

                    // A push that reaches the launcher late shows as a BTUI slot that fills in late.
                    double waitedMs = System.Diagnostics.Stopwatch.GetElapsedTime(queuedAt, startedAt).TotalMilliseconds;
                    double sentMs = System.Diagnostics.Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds;
                    if (waitedMs + sentMs > 300 && log.IsWarnEnabled)
                        log.Warn($"Slow inventory push for {player?.Name}: queued {waitedMs:0} ms, sent in {sentMs:0} ms");
                }
                catch (Exception ex)
                {
                    log.Error("Inventory WebSocket update failed", ex);
                }
            }
        }

        public void SendConsignmentMerchantSelected(GameConsignmentMerchant merchant)
        {
            if (merchant == null)
                return;

            if (!HasLauncherConnection())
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
            if (!HasLauncherConnection())
                return;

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
            if (!HasLauncherConnection())
                return;

            QueueSend(message, static (token, value) => LauncherSignalRNotifier.NotifyStatusEffectsAsync(token, value),
                "WebSocket status effects update failed");
        }

        public void SendStatusEffectsChanged(StatusEffectsChangeMessage message)
        {
            if (!HasLauncherConnection())
                return;

            QueueSend(message, static (token, value) => LauncherSignalRNotifier.NotifyStatusEffectsChangedAsync(token, value),
                "WebSocket status effects change failed");
        }

        public void SendActiveWeaponSlot(eActiveWeaponSlot slot)
        {
            if (!HasLauncherConnection())
                return;

            QueueSend((int) slot, static (token, value) => LauncherSignalRNotifier.NotifyActiveWeaponSlotAsync(token, value),
                "WebSocket active weapon slot update failed");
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
            // Runs for the attacker and the defender on every hit, miss, block and parry.
            if (!HasLauncherConnection())
                return;

            FloatingUiEventMessage message = new FloatingUiEventMessage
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
            };

            QueueSend(message, static (token, value) => LauncherSignalRNotifier.NotifyFloatingUiEventAsync(token, value),
                "WebSocket floating UI event failed");
        }

        /// <summary>
        /// Resolves the launcher token and sends on a pool thread. The callers capture nothing themselves, because C#
        /// allocates a lambda's captured parameters on entry to the method, which would be before the
        /// HasLauncherConnection check that is meant to make the no-launcher case free.
        /// </summary>
        private void QueueSend<TState>(TState state, Func<string, TState, Task> send, string failureMessage)
        {
            Task.Run(() =>
            {
                try
                {
                    string token = BlackthornWebSocket.GetPlayerToken(player);
                    if (string.IsNullOrEmpty(token)) return;

                    _ = send(token, state);
                }
                catch (Exception ex)
                {
                    log.Error(failureMessage, ex);
                }
            });
        }

        private static Task<bool> SendServerMessageAsync(string token, BTWebSocketMessageType type, object data)
        {
            string str = JsonConvert.SerializeObject(new
            {
                Type = type,
                Data = data
            });
            return BlackthornWebSocket.SendToLauncherAsync(token, str);
        }

        public void SendSpecSwap(string characterName, int previousSpecSwapId, int newSpecSwapId)
        {
            if (!HasLauncherConnection())
                return;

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

        // SendUpdatePlayer fires for every realm point award, stat change and so on, often several times a
        // tick, and each push rebuilds and serializes the whole player info. Within this window the calls
        // collapse into one trailing push that carries the latest state.
        private const int PlayerInfoMinIntervalMs = 500;
        private readonly object _playerInfoLock = new object();
        private long _nextPlayerInfoTick;
        private ECSGameTimer _playerInfoTimer;

        public void SendPlayerInfo()
        {
            if (!HasLauncherConnection())
                return;

            long now = GameLoop.GameLoopTime;

            lock (_playerInfoLock)
            {
                if (now < _nextPlayerInfoTick)
                {
                    _playerInfoTimer ??= new ECSGameTimer(player, SendDeferredPlayerInfo);
                    if (!_playerInfoTimer.IsAlive)
                        _playerInfoTimer.Start((int)Math.Max(1, _nextPlayerInfoTick - now));

                    return;
                }

                _nextPlayerInfoTick = now + PlayerInfoMinIntervalMs;
            }

            SendPlayerInfoNow();
        }

        private int SendDeferredPlayerInfo(ECSGameTimer timer)
        {
            lock (_playerInfoLock)
                _nextPlayerInfoTick = GameLoop.GameLoopTime + PlayerInfoMinIntervalMs;

            if (HasLauncherConnection())
                SendPlayerInfoNow();

            return 0;
        }

        private void SendPlayerInfoNow()
        {
            // Built here on the calling thread, serialized on the pool thread.
            QueueSend(player.GetBTPlayerInfo(), static (token, data) => SendServerMessageAsync(token, BTWebSocketMessageType.PlayerInfo, data),
                "WebSocket update failed");
        }
        // The stats and resists packets go out in bursts (equip, buff, level), several per tick. Collapse them
        // into one trailing character sheet push, like the player info push above.
        private const int CharacterSheetMinIntervalMs = 250;
        private readonly object _characterSheetLock = new object();
        private long _nextCharacterSheetTick;
        private ECSGameTimer _characterSheetTimer;

        // The sheet is pushed only while a Character window reads it: the window asks for it (GET /character-sheet)
        // when it shows and again every 15 s while it stays shown, and each ask holds the pushes on for this long.
        // A player without the window open costs nothing when their stats, resists or armour change.
        private const int CharacterSheetWatchLeaseMs = 40_000;
        private long _characterSheetWatchedUntil;

        // What the figure wore in the last sheet built, by slot, so a worn-slot update can tell whether the doll
        // needs a new one.
        private readonly Dictionary<int, CharacterSheet.FigureKey> _builtFigure = new();

        private bool IsCharacterSheetWatched() =>
            GameLoop.GameLoopTime < System.Threading.Volatile.Read(ref _characterSheetWatchedUntil);

        /// <summary>
        /// The sheet for GET /character-sheet, which (re)starts the window's watch. Call on the game loop.
        /// </summary>
        public CharacterSheetDto BuildCharacterSheetForWindow()
        {
            System.Threading.Volatile.Write(ref _characterSheetWatchedUntil, GameLoop.GameLoopTime + CharacterSheetWatchLeaseMs);
            return BuildCharacterSheet();
        }

        private CharacterSheetDto BuildCharacterSheet()
        {
            CharacterSheetDto sheet = CharacterSheet.Build(player);

            lock (_characterSheetLock)
            {
                _builtFigure.Clear();
                foreach (CharacterSheetFigureItemDto item in sheet.figure.items)
                    _builtFigure[item.slot] = new CharacterSheet.FigureKey(item.model, item.color, item.extension, item.emblem);
            }

            return sheet;
        }

        private bool FigureChanged(ICollection<eInventorySlot> slots)
        {
            lock (_characterSheetLock)
            {
                foreach (eInventorySlot slot in slots)
                {
                    if (!CharacterSheet.IsFigureSlot((int) slot))
                        continue;

                    DbInventoryItem item = player.Inventory.GetItem(slot);
                    bool built = _builtFigure.TryGetValue((int) slot, out CharacterSheet.FigureKey before);

                    if (item == null ? built : !built || before != CharacterSheet.FigureKeyOf(item))
                        return true;
                }
            }

            return false;
        }

        public void SendCharacterSheet()
        {
            if (!IsCharacterSheetWatched() || !HasLauncherConnection())
                return;

            long now = GameLoop.GameLoopTime;

            lock (_characterSheetLock)
            {
                if (now < _nextCharacterSheetTick)
                {
                    _characterSheetTimer ??= new ECSGameTimer(player, SendDeferredCharacterSheet);
                    if (!_characterSheetTimer.IsAlive)
                        _characterSheetTimer.Start((int)Math.Max(1, _nextCharacterSheetTick - now));

                    return;
                }

                _nextCharacterSheetTick = now + CharacterSheetMinIntervalMs;
            }

            SendCharacterSheetNow();
        }

        private int SendDeferredCharacterSheet(ECSGameTimer timer)
        {
            lock (_characterSheetLock)
                _nextCharacterSheetTick = GameLoop.GameLoopTime + CharacterSheetMinIntervalMs;

            if (IsCharacterSheetWatched() && HasLauncherConnection())
                SendCharacterSheetNow();

            return 0;
        }

        /// <summary>
        /// Pushes the sheet now, outside the throttle, for a change the window should show at once (what the figure
        /// wears, the helm / cloak / hood switches). Call on the game loop.
        /// </summary>
        public void SendCharacterSheetImmediately()
        {
            if (!IsCharacterSheetWatched() || !HasLauncherConnection())
                return;

            lock (_characterSheetLock)
            {
                _nextCharacterSheetTick = GameLoop.GameLoopTime + CharacterSheetMinIntervalMs;

                // This push carries whatever the pending trailing one would have.
                if (_characterSheetTimer is { IsAlive: true })
                    _characterSheetTimer.Stop();
            }

            SendCharacterSheetNow();
        }

        private void SendCharacterSheetNow()
        {
            CharacterSheetDto sheet;
            try
            {
                sheet = BuildCharacterSheet();
            }
            catch (Exception ex)
            {
                log.Error("Character sheet build failed", ex);
                return;
            }

            QueueSend(sheet, static (token, data) => SendServerMessageAsync(token, BTWebSocketMessageType.CharacterSheet, data),
                "WebSocket character sheet update failed");
        }

        public void SendPlayerMoneyWeight()
        {
            if (!HasLauncherConnection())
                return;

            QueueSend(player.GetBTPlayerMoneyWeightInfo(), static (token, data) => SendServerMessageAsync(token, BTWebSocketMessageType.PlayerMoneyWeight, data),
                "WebSocket update failed");
        }

        public void SendAllMapObjects()
        {
            if (!HasLauncherConnection())
                return;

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
            if (!HasLauncherConnection())
                return;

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
            if (!HasLauncherConnection())
                return;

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
            if (!HasLauncherConnection())
                return;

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

        public void SendTimeTrialQuestProgress(int killed, int total, int wavesCompleted, int waveCount, string objectiveType)
        {
            if (!HasLauncherConnection())
                return;

            string token = BlackthornWebSocket.GetPlayerToken(player);
            if (string.IsNullOrEmpty(token)) return;

            bool clear = objectiveType == "kill_all_mobs";
            bool waves = objectiveType == "wave_survival";
            int current = waves ? wavesCompleted : killed;
            int target = waves ? waveCount : clear ? total : 0;
            string progress = TimeTrialService.DescribeJournalProgress(objectiveType, killed, total, wavesCompleted, waveCount);

            _ = LauncherSignalRNotifier.NotifyQuestProgressUpdatedAsync(token,
                TimeTrialService.JournalQuestId, 1, new List<int> { 1 }, false,
                TimeTrialService.DescribeForJournal(objectiveType),
                new List<QuestProgressStepUpdateMessage>
                {
                    new() { StepId = 1, Current = current, Max = target, IsActive = true,
                        IsComplete = false, StepText = progress, StepDisplayText = progress }
                }, new List<MapObjectMessageMarker>());
        }

        public void SendRefetchExplorationPolygons(ushort zoneId)
        {
            if (!HasLauncherConnection())
                return;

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
            if (!HasLauncherConnection())
                return;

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
            if (!HasLauncherConnection())
                return;

            Task.Run( () =>
            {
                try
                {
                    string token = BlackthornWebSocket.GetPlayerToken(player);
                    if (string.IsNullOrEmpty(token))
                        return;

                    BlackthornWebSocket.PushOpenWindow(
                        token: token,
                        dto: new WebSocketMessageDto_OpenWindow { WindowName = window },
                        extraData: extraData);
                }
                catch (Exception ex)
                {
                    log.Error($"OpenWindow '{window}' failed for {player?.Name}", ex);
                }
            });
        }
        public void SendCraftQueue(List<string> idnbs)
        {
            if (!HasLauncherConnection())
                return;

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

            if (!HasLauncherConnection())
                return;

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
