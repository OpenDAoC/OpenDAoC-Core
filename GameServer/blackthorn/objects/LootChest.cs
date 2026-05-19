using System;
using System.Collections.Generic;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.Language;
using System.Reflection; 
using log4net;
using DOL.GS.Keeps;
using DOL.Database;
using ECS.Debug;
using System.Linq;
using DOL.GS.Quests;
using DOL.GS.API;

namespace DOL.GS
{
    public class LootChest : GameStaticItem
    {
        private static readonly Logging.Logger LootChestLog = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private const int HiddenChestSpawnChance = 25;
        private const int HiddenChestKeyDropChance = 12;
        private const int HiddenChestMobRadius = 12000;
        private const int HiddenChestLootChoices = 5;
        private const string LootedPropertyPrefix = "loot_chest_looted_";
        private static readonly object HiddenChestLock = new();
        private static readonly List<LootChest> HiddenChests = new();


        public LootChest()
            : base()
        {
        }

        public DbItemTemplate keyItem = null;
        public LootChestController controller = null;
        public string KeyItemId
        {
            get
            {
                string keySourceId = IsHiddenExplorationChest && !string.IsNullOrWhiteSpace(HiddenExploreKeySourceAreaId)
                    ? HiddenExploreKeySourceAreaId
                    : InternalID;

                return $"treasure_{keySourceId}_key";
            }
        }

        private string KeyItemName => $"{Name?.Replace(" Treasure Chest", "")}'s Key";
        public bool IsHiddenExplorationChest { get; private set; }
        public string HiddenExploreKeySourceAreaId { get; private set; }
        public string HiddenExploreKeySourceAreaName { get; private set; }
        public List<DbItemTemplate> LootChoices { get; private set; } = new();

        public bool HasBeenLootedBy(BTPlayer player)
        {
            return player?.TempProperties.GetProperty<bool>($"{LootedPropertyPrefix}{InternalID}") == true;
        }

        public bool HasKey(BTPlayer player)
        {
            return FindPlayerKey(player) != null;
        }

        private IEnumerable<DbInventoryItem> GetPlayerInventoryItems(BTPlayer player)
        {
            if (player?.Inventory == null)
            {
                yield break;
            }

            HashSet<DbInventoryItem> seen = new();

            foreach (DbInventoryItem item in player.Inventory.AllItems ?? Enumerable.Empty<DbInventoryItem>())
            {
                if (item != null && seen.Add(item))
                {
                    yield return item;
                }
            }

            foreach (DbInventoryItem item in player.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {
                if (item != null && seen.Add(item))
                {
                    yield return item;
                }
            }
        }

        private bool IsMatchingKey(DbInventoryItem item)
        {
            if (item == null)
            {
                return false;
            }

            if (string.Equals(item.Id_nb, KeyItemId, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(item.Id_nb, keyItem?.Id_nb, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            string expectedName = keyItem?.Name ?? KeyItemName;
            if (string.IsNullOrWhiteSpace(expectedName) ||
                !string.Equals(item.Name, expectedName, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return string.Equals(item.PackageID, "Treasure_chest_keys", StringComparison.OrdinalIgnoreCase) ||
                   (item.Id_nb?.StartsWith("treasure_", StringComparison.OrdinalIgnoreCase) == true &&
                    item.Id_nb.EndsWith("_key", StringComparison.OrdinalIgnoreCase));
        }

        private DbInventoryItem FindPlayerKey(BTPlayer player)
        {
            return GetPlayerInventoryItems(player).FirstOrDefault(IsMatchingKey);
        }

        private string DescribePlayerKeyCandidates(BTPlayer player)
        {
            List<string> candidates = GetPlayerInventoryItems(player)
                .Where(item => item.Id_nb?.Contains("treasure_", StringComparison.OrdinalIgnoreCase) == true ||
                               item.Name?.Contains("Key", StringComparison.OrdinalIgnoreCase) == true)
                .Take(8)
                .Select(item => $"{item.Name ?? "<no name>"} [{item.Id_nb ?? "<no id>"}] package={item.PackageID ?? "<no package>"}")
                .ToList();

            return candidates.Count == 0 ? "none" : string.Join("; ", candidates);
        }

        private void MarkLooted(BTPlayer player)
        {
            player?.TempProperties.SetProperty($"{LootedPropertyPrefix}{InternalID}", true);
        }

        private static double GetUtility(DbItemTemplate template)
        {
            if (template == null)
            {
                return 0;
            }

            if (template.Utility > 0)
            {
                return template.Utility;
            }

            try
            {
                return template.GetTotalUtility();
            }
            catch
            {
                return 0;
            }
        }

        private static bool IsChoiceLoot(DbItemTemplate template)
        {
            if (template == null || GameMoney.IsItemMoney(template.Name))
            {
                return false;
            }

            return GlobalConstants.IsArmor(template.Object_Type) ||
                   GlobalConstants.IsWeapon(template.Object_Type) ||
                   GlobalConstants.IsInstrument(template.Object_Type) ||
                   template.PackageID?.Contains("pattern", StringComparison.OrdinalIgnoreCase) == true;
        }

        private static List<DbItemTemplate> BuildNearbyLootChoices(GameNPC area, BTPlayer player)
        {
            Dictionary<string, DbItemTemplate> byId = new(StringComparer.OrdinalIgnoreCase);

            foreach (GameNPC mob in area.GetNPCsInRadius(HiddenChestMobRadius).Where(mob => mob != null && !mob.Flags.HasFlag(GameNPC.eFlags.PEACE)))
            {
                foreach (DbItemTemplate item in LootMgr.GetLoot(mob, player))
                {
                    if (!IsChoiceLoot(item) || string.IsNullOrWhiteSpace(item.Id_nb))
                    {
                        continue;
                    }

                    if (!byId.TryGetValue(item.Id_nb, out DbItemTemplate existing) || GetUtility(item) > GetUtility(existing))
                    {
                        byId[item.Id_nb] = item;
                    }
                }
            }

            return byId.Values
                .OrderByDescending(GetUtility)
                .ThenByDescending(item => item.Level)
                .Take(HiddenChestLootChoices)
                .ToList();
        }

        private static bool HasLootChestInArea(ExplorationAreaControllerNPC area)
        {
            int radius = 1000;
            if (area.Brain is global::Blackthorn.GS.NPCAreaBrain areaBrain)
            {
                radius = Math.Max(100, areaBrain.AggroRange);
            }

            return area.GetItemsInRadius((ushort)Math.Min(ushort.MaxValue, radius))
                .OfType<LootChest>()
                .Any(chest => chest.ObjectState == eObjectState.Active);
        }

        public static void TrySpawnForDiscoveredArea(ExplorationAreaControllerNPC area, BTPlayer player)
        {
            if (TrySpawnForArea(area, player, false, out LootChest chest, out _))
            {
                player.Out.SendMessage($"You notice signs of a hidden treasure near {area.Name}. Nearby creatures may carry its key.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }
        }

        public static bool TryForceSpawnForArea(ExplorationAreaControllerNPC area, BTPlayer player, out string message)
        {
            bool spawned = TrySpawnForArea(area, player, true, out LootChest chest, out message);
            if (spawned)
            {
                message = $"Spawned {chest.Name} near {area.Name}. Key: {chest.keyItem?.Name ?? chest.KeyItemId}";
            }

            return spawned;
        }

        private static bool TrySpawnForArea(ExplorationAreaControllerNPC area, BTPlayer player, bool force, out LootChest spawnedChest, out string message)
        {
            spawnedChest = null;
            message = null;

            if (area == null || player == null || area.CurrentRegion == null)
            {
                message = "No valid exploration area found.";
                return false;
            }

            if (!force && !Util.Chance(HiddenChestSpawnChance))
            {
                message = "The hidden chest spawn roll failed.";
                return false;
            }

            lock (HiddenChestLock)
            {
                if (HasLootChestInArea(area))
                {
                    message = $"A loot chest already exists in {area.Name}.";
                    return false;
                }

                if (HiddenChests.Any(chest => chest.ObjectState == eObjectState.Active &&
                                              chest.HiddenExploreKeySourceAreaId == area.InternalID &&
                                              chest.IsWithinRadius(player, HiddenChestMobRadius)))
                {
                    message = $"A hidden loot chest already exists for {area.Name}.";
                    return false;
                }

                List<DbItemTemplate> lootChoices = BuildNearbyLootChoices(area, player);
                if (lootChoices.Count == 0)
                {
                    message = $"No nearby monster loot choices were found for {area.Name}.";
                    return false;
                }

                LootChest chest = new()
                {
                    InternalID = $"hidden_loot_chest_{area.InternalID}_{Guid.NewGuid():N}",
                    X = area.X + Util.Random(-350, 350),
                    Y = area.Y + Util.Random(-350, 350),
                    Z = area.Z,
                    Heading = area.Heading,
                    CurrentRegionID = area.CurrentRegionID,
                    Name = $"{area.Name} Treasure Chest",
                    LoadedFromScript = true,
                    IsHiddenExplorationChest = true,
                    HiddenExploreKeySourceAreaId = area.InternalID,
                    HiddenExploreKeySourceAreaName = area.Name,
                    LootChoices = lootChoices
                };

                chest.AddToWorld();
                HiddenChests.Add(chest);
                spawnedChest = chest;
                return true;
            }
        }

        public static DbItemTemplate TryGetKeyDropForMob(GameNPC mob, GameObject killer)
        {
            if (mob == null || killer is not BTPlayer player || player.ExploreList == null)
            {
                return null;
            }

            lock (HiddenChestLock)
            {
                HiddenChests.RemoveAll(chest => chest == null || chest.ObjectState != eObjectState.Active);

                foreach (LootChest chest in HiddenChests)
                {
                    if (!chest.IsHiddenExplorationChest ||
                        chest.keyItem == null ||
                        string.IsNullOrEmpty(chest.HiddenExploreKeySourceAreaId) ||
                        !player.ExploreList.Contains(chest.HiddenExploreKeySourceAreaId) ||
                        chest.HasBeenLootedBy(player) ||
                        chest.HasKey(player) ||
                        !chest.IsWithinRadius(mob, HiddenChestMobRadius) ||
                        !Util.Chance(HiddenChestKeyDropChance))
                    {
                        continue;
                    }

                    player.Out.SendMessage($"{mob.Name} was carrying a key for the hidden chest near {chest.HiddenExploreKeySourceAreaName}.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                    return chest.keyItem;
                }
            }

            return null;
        }
        public void UpdateStuff()
        {
            controller = this.GetNPCsInRadius(500).Where(a => a is LootChestController).FirstOrDefault() as LootChestController;
            if (controller == null)
            {
                controller = new LootChestController()
                {
                    X = this.X,
                    Y = this.Y,
                    Z = this.Z,
                    Heading = this.Heading,
                    CurrentRegionID = this.CurrentRegionID,
                    Name = "Chest Controller",
                    Size = 1
                };
                controller.SaveIntoDatabase();
                controller.AddToWorld();
            }
            else
            {
                controller.X = this.X;
                controller.Y = this.Y;
                controller.Z = this.Z;
                controller.SaveIntoDatabase();

            }
            controller.Model = 667;
            controller.Size = 25;
            controller.chest = this;

            //Bogmen Treasure Chest
            string keyIdnb = KeyItemId;
            string keyName = this.Name.Replace(" Treasure Chest", "") + "'s Key";
            keyItem = GameServer.Database.FindObjectByKey<DbItemTemplate>(keyIdnb);
            if (keyItem == null)
            {
                keyItem = new DbItemTemplate()
                {
                    Id_nb = keyIdnb,
                    Model = 583,
                    Name = keyName,
                    Description = $"Opens the {this.Name}!",
                    PackageID = "Treasure_chest_keys",
                    Price = 10

                };
                keyItem.Dirty = true;
                GameServer.Database.AddObject(keyItem);
            }
            else
            {
                if (keyItem.Name != keyName)
                {
                    keyItem.Name = keyName;
                    keyItem.Dirty = true;
                    GameServer.Database.SaveObject(keyItem);
                }
            }

        }
        public override bool AddToWorld()
        {
            UpdateStuff();
            return base.AddToWorld();
        } 
        public override bool ReceiveItem(GameLiving source, DbInventoryItem item)
        {
            Console.WriteLine($"ReceiveItem {item.Id_nb} v {keyItem.Id_nb}");
             
            Console.WriteLine($"tru");
            if (item.Id_nb == keyItem.Id_nb)
            {
                BTPlayer player = source as BTPlayer;
                player.Inventory.RemoveItem(item);
                controller.SayTo(player, $"Key");
                return true;
            } 
            return false;
        }

        public bool OpenLootWindow(BTPlayer player)
        {
            if (player == null)
            {
                LootChestLog.Warn($"[LootChestDebug] OpenLootWindow called for chest='{Name}' internalId='{InternalID}' with null/non-BT player.");
                return false;
            }

            bool hasKey = HasKey(player);
            LootChestLog.Info($"[LootChestDebug] OpenLootWindow start chest='{Name}' internalId='{InternalID}' player='{player.Name}' objectState={ObjectState} choices={LootChoices?.Count ?? 0} keyItem='{keyItem?.Id_nb}' expectedKeyId='{KeyItemId}' expectedKeyName='{keyItem?.Name ?? KeyItemName}' hasKey={hasKey} websocketNull={player.WebSocket == null}");
            player.Out.SendMessage($"[LootChestDebug] Opening chest '{Name}' ({InternalID}). choices={LootChoices?.Count ?? 0}, hasKey={hasKey}, websocketNull={player.WebSocket == null}", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            if (!hasKey)
            {
                string candidates = DescribePlayerKeyCandidates(player);
                LootChestLog.Info($"[LootChestDebug] Chest key missing player='{player.Name}' chest='{InternalID}' expectedKeyId='{KeyItemId}' expectedKeyName='{keyItem?.Name ?? KeyItemName}' keyCandidates='{candidates}'.");
                player.Out.SendMessage($"[LootChestDebug] Expected key: {keyItem?.Name ?? KeyItemName} [{KeyItemId}]. Key candidates: {candidates}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

            if (HasBeenLootedBy(player))
            {
                LootChestLog.Info($"[LootChestDebug] Chest already looted for player='{player.Name}' chest='{InternalID}'.");
                player.Out.SendMessage("This chest has already been claimed.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return true;
            }

            object windowData = GetWindowData(player);
            LootChestLog.Info($"[LootChestDebug] Calling player.WebSocket.OpenWindow window='LootChest' chest='{InternalID}' player='{player.Name}'.");
            player.Out.SendMessage("[LootChestDebug] Calling WebSocket.OpenWindow('LootChest').", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            player.WebSocket.OpenWindow("LootChest", windowData);
            return true;
        }

        public override bool Interact(GamePlayer p)
        {
            BTPlayer player = p as BTPlayer;
            LootChestLog.Info($"[LootChestDebug] LootChest.Interact chest='{Name}' internalId='{InternalID}' rawPlayer='{p?.Name}' isBTPlayer={player != null}.");
            if (base.Interact(player))
            {
                player?.Out.SendMessage("[LootChestDebug] LootChest.Interact fired and base.Interact returned true.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                OpenLootWindow(player);
                /*
                var qq = this.DataQuestList.FirstOrDefault();
                if (qq == null)
                {
                    player.Out.SendMessage($"This chest has no loot!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return true;
                }
                var playerCompletedQuestIds = player.GetFinishedQuests().Where(A => A is DQRewardQ).Select(a => (a as DQRewardQ).ID).ToList();
                bool completedQuests = this.DataQuestList.All(A => playerCompletedQuestIds.Contains(A.ID));

                
                 foreach (AbstractQuest q in this.GetFinishedQuests())
            {
                if (q is DQRewardQ && (q as DQRewardQ).ID == quest.ID)
                
                Console.WriteLine($"Has {this.DataQuestList.Count} Quests");
                if (completedQuests)
                {
                    player.Out.SendMessage($"You have already opened this chest!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return true;
                }
                foreach (var quest in DataQuestList)
                {
                    Console.WriteLine($"Completed {quest.Name} ? {player.HasFinishedQuest(quest)}");
                }
                return true;
                if (player.LootObjectTimer != null)
                {
                    player.LootObjectTimer.Stop();
                    player.LootObjectTimer = null;
                    player.Out.SendCloseTimerWindow();
                }

                player.Out.SendTimerWindow("Looting: " + this.Name, 3);
                player.LootObjectTimer = new ECSGameTimer(player);
                player.LootObjectTimer.Callback = new ECSGameTimer.ECSTimerCallback(LootChestEnd);
                player.LootObjectTimer.Properties.SetProperty("player", player);
                player.LootObjectTimer.Properties.SetProperty("target", this);
                player.LootObjectTimer.Start(3 * 1000);
                */
                return true;
            }
            LootChestLog.Warn($"[LootChestDebug] LootChest.Interact base.Interact returned false chest='{Name}' internalId='{InternalID}' rawPlayer='{p?.Name}'.");
            player?.Out.SendMessage("[LootChestDebug] LootChest.Interact fired but base.Interact returned false.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            return false;
        }

        public object GetWindowData(BTPlayer player)
        {
            bool locked = !HasKey(player);
            List<AppInventoryItem> items = LootChoices
                .Where(IsChoiceLoot)
                .OrderByDescending(GetUtility)
                .Take(HiddenChestLootChoices)
                .Select(template => new AppInventoryItem(template))
                .ToList();

            return new
            {
                chestId = InternalID,
                chestName = Name,
                sourceAreaName = HiddenExploreKeySourceAreaName,
                keyName = keyItem?.Name,
                locked,
                alreadyLooted = HasBeenLootedBy(player),
                oneItemOnly = true,
                items
            };
        }

        public bool TryTakeLoot(BTPlayer player, string itemId, out string error)
        {
            error = null;
            if (player == null)
            {
                error = "no player";
                return false;
            }

            if (HasBeenLootedBy(player))
            {
                error = "This chest has already been claimed.";
                return false;
            }

            DbInventoryItem key = FindPlayerKey(player);
            if (key == null)
            {
                error = "The chest is locked.";
                return false;
            }

            DbItemTemplate selected = LootChoices.FirstOrDefault(item => item.Id_nb == itemId);
            if (selected == null)
            {
                error = "That item is not in this chest.";
                return false;
            }

            GameInventoryItem item = GameInventoryItem.Create(selected);
            if (!player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, item))
            {
                error = "Your inventory is full.";
                return false;
            }

            player.Inventory.RemoveItem(key);
            MarkLooted(player);
            player.Out.SendMessage($"You take {item.GetName(1, false)} from the chest. The chest's magic fades.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            player.OnDoAction(EPlayerAction.LootItem, new LootItemEventArgs(item));
            Delete();
            return true;
        }

        public override ushort Model
        {
            get
            {
                return 1596;
            }
            set
            {
                base.Model = value;
            }
        }



    }

    public class LootChestController : GameNPC
    {
        private static readonly Logging.Logger LootChestControllerLog = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        public LootChest chest = null;
        public override bool Interact(GamePlayer player)
        {
            LootChestControllerLog.Info($"[LootChestDebug] LootChestController.Interact controller='{Name}' chest='{chest?.Name}' chestId='{chest?.InternalID}' rawPlayer='{player?.Name}' isBTPlayer={player is BTPlayer}.");
            player?.Out.SendMessage($"[LootChestDebug] LootChestController.Interact fired. chestLinked={chest != null}", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            if (chest != null && player is BTPlayer btPlayer)
            {
                return chest.OpenLootWindow(btPlayer);
            }

            SayTo(player, "Do you want to [update] the stuff?");
            return base.Interact(player);
        }
        public override eQuestIndicator GetQuestIndicator(GamePlayer player)
        {
            BTPlayer btplayer = player as BTPlayer;
            if (chest == null)
            {
                return eQuestIndicator.None;
            }
            if (!btplayer.ExploreList.Contains(chest.InternalID))
            {
                return eQuestIndicator.Pending;
            }
            return eQuestIndicator.None;
        }
        public override bool WhisperReceive(GameLiving source, string text)
        {
            switch (text)
            {
                case "update":
                    foreach (var obj in this.GetItemsInRadius(1000))
                    {
                        if (obj is LootChest lc)
                        {
                            lc.UpdateStuff();
                        }
                    }
                    break;
            }
            return base.WhisperReceive(source, text);
        }

        public override bool IsVisibleToPlayers => base.IsVisibleToPlayers;
    }
}
