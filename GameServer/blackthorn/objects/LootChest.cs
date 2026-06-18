using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection; 
using Discord;
using DOL.Database;
using DOL.Events;
using DOL.GS.API;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;
using DOL.GS.Services;
using DOL.Language;
using ECS.Debug;

namespace DOL.GS
{
    public class LootChest : GameStaticItem
    {
        private const int HiddenChestSpawnChance = 25;
        private const int HiddenChestKeyDropChance = 7;
        private const int HiddenChestLowLevelKeyDropChance = 20;
        private const int HiddenChestMobRadius = 12000;
        private const int HiddenChestMinimumMobRadius = 1500;
        private const int HiddenChestMinimumMobCount = 6;
        private const int HiddenChestLootChoices = 5;
        private const double HiddenChestMaxLootUtility = 60;
        private const int HiddenChestEmptyPlayerRadius = 6000;
        private const int HiddenChestEmptyCheckInterval = 30000;
        private const int HiddenChestKeyPrice = 100;
        private const double HiddenChestAoEDotKeyDropMultiplier = 0.2;
        private const double HiddenChestAoEDotMajorityDamagePercent = 0.5;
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

        private string KeyItemName => $"{Name} Key";
        public bool IsHiddenExplorationChest { get; private set; }
        public string HiddenExploreKeySourceAreaId { get; private set; }
        public string HiddenExploreKeySourceAreaName { get; private set; }
        public List<DbItemTemplate> LootChoices { get; private set; } = new();
        private ECSGameTimer _emptyAreaTimer;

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
                return ItemUtilityCalculator.GetTotalUtility(template);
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
                    if (!IsChoiceLoot(item) ||
                        string.IsNullOrWhiteSpace(item.Id_nb) ||
                        GetUtility(item) > HiddenChestMaxLootUtility)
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

        private static List<GameNPC> GetNearbyChestSourceMobs(GameNPC area)
        {
            return area?.GetNPCsInRadius(HiddenChestMinimumMobRadius)
                .Where(mob => mob != null &&
                              mob.ObjectState == eObjectState.Active &&
                              !mob.Flags.HasFlag(GameNPC.eFlags.PEACE))
                .ToList() ?? new List<GameNPC>();
        }

        private static double GetKeyDropChance(GameNPC mob)
        {
            double chance = mob?.Level < 15 ? HiddenChestLowLevelKeyDropChance : HiddenChestKeyDropChance;

            if (IsMostlyAoEDotKill(mob))
            {
                chance *= HiddenChestAoEDotKeyDropMultiplier;
            }

            return chance;
        }

        private static bool IsMostlyAoEDotKill(GameNPC mob)
        {
            return mob?.AoEDoTDamageReceivedPercent > HiddenChestAoEDotMajorityDamagePercent;
        }

        private static bool RollPercentChance(double chancePercent)
        {
            return chancePercent > Util.RandomDouble() * 100;
        }

        private static string GetChestNameFromNearbyMobs(ExplorationAreaControllerNPC area, List<GameNPC> nearbyMobs)
        {
            string mobFamily = nearbyMobs
                .Select(mob => GetMobFirstName(mob?.Name))
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .GroupBy(name => name, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(group => group.Count())
                .ThenBy(group => group.Key)
                .Select(group => FormatChestFamilyName(group.Key))
                .FirstOrDefault();

            return string.IsNullOrWhiteSpace(mobFamily)
                ? $"{area.Name} Treasure Chest"
                : $"{mobFamily} Treasure Chest";
        }

        private static string GetMobFirstName(string mobName)
        {
            return mobName?.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault();
        }

        private static string FormatChestFamilyName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return name;
            }

            string lower = name.ToLowerInvariant();
            return char.ToUpperInvariant(lower[0]) + lower.Substring(1);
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
            return TryForceSpawnForArea(area, player, out _, out message);
        }

        public static bool TryForceSpawnForArea(ExplorationAreaControllerNPC area, BTPlayer player, out LootChest chest, out string message)
        {
            bool spawned = TrySpawnForArea(area, player, true, out chest, out message);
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

            if (area.CurrentZone?.IsRvR == true)
            {
                message = "Hidden loot chests do not spawn in RvR zones.";
                return false;
            }

            if (!force && !Util.Chance(HiddenChestSpawnChance))
            {
                message = "The hidden chest spawn roll failed.";
                return false;
            }

            lock (HiddenChestLock)
            {
                List<GameNPC> nearbySourceMobs = GetNearbyChestSourceMobs(area);
                if (nearbySourceMobs.Count < HiddenChestMinimumMobCount)
                {
                    message = $"{area.Name} needs at least {HiddenChestMinimumMobCount} nearby creatures within {HiddenChestMinimumMobRadius} range to hide a loot chest. Found {nearbySourceMobs.Count}.";
                    return false;
                }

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

                string chestName = GetChestNameFromNearbyMobs(area, nearbySourceMobs);
                LootChest chest = new()
                {
                    InternalID = $"hidden_loot_chest_{area.InternalID}_{Guid.NewGuid():N}",
                    X = area.X + Util.Random(-350, 350),
                    Y = area.Y + Util.Random(-350, 350),
                    Z = area.Z,
                    Heading = area.Heading,
                    CurrentRegionID = area.CurrentRegionID,
                    Name = chestName,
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
                        !chest.IsWithinRadius(mob, HiddenChestMobRadius))
                    {
                        continue;
                    }

                    List<BTPlayer> recipients = GetKeyDropRecipients(mob, player, chest);
                    if (recipients.Count == 0 || !RollPercentChance(GetKeyDropChance(mob)))
                    {
                        continue;
                    }

                    foreach (BTPlayer recipient in recipients)
                    {
                        GameInventoryItem key = GameInventoryItem.Create(chest.keyItem);
                        if (recipient.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, key))
                        {
                            recipient.Out.SendMessage($"{mob.Name} was carrying a key for the hidden chest near {chest.HiddenExploreKeySourceAreaName}.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                        }
                        else
                        {
                            recipient.Out.SendMessage($"{mob.Name} was carrying {chest.keyItem.Name}, but your inventory is full.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                        }
                    }

                    return null;
                }
            }

            return null;
        }

        private static List<BTPlayer> GetKeyDropRecipients(GameNPC mob, BTPlayer killer, LootChest chest)
        {
            IEnumerable<BTPlayer> candidates = mob.XPGainers?.Keys
                .OfType<BTPlayer>() ?? Enumerable.Empty<BTPlayer>();

            List<BTPlayer> recipients = candidates
                .Where(player => IsEligibleKeyRecipient(player, mob, chest))
                .Distinct()
                .ToList();

            if (recipients.Count == 0 && IsEligibleKeyRecipient(killer, mob, chest))
            {
                recipients.Add(killer);
            }

            return recipients;
        }

        private static bool IsEligibleKeyRecipient(BTPlayer player, GameNPC mob, LootChest chest)
        {
            return player?.ExploreList != null &&
                   player.ObjectState == eObjectState.Active &&
                   player.CurrentRegionID == mob.CurrentRegionID &&
                   player.IsWithinRadius(mob, WorldMgr.MAX_EXPFORKILL_DISTANCE) &&
                   player.ExploreList.Contains(chest.HiddenExploreKeySourceAreaId) &&
                   !chest.HasBeenLootedBy(player) &&
                   !chest.HasKey(player);
        }

        public static LootChest FindNearestChest(GamePlayer player, ushort radius = 5000)
        {
            if (player == null)
            {
                return null;
            }

            return player.GetItemsInRadius(radius)
                .OfType<LootChest>()
                .Where(chest => chest.ObjectState == eObjectState.Active)
                .OrderBy(chest => player.GetDistanceTo(chest))
                .FirstOrDefault();
        }

        public static LootChest FindChestForPlayer(GamePlayer player, string chestId, ushort radius = 5000)
        {
            if (player == null || string.IsNullOrWhiteSpace(chestId))
            {
                return null;
            }

            LootChest chest = player.GetItemsInRadius(radius)
                .OfType<LootChest>()
                .FirstOrDefault(candidate => candidate.ObjectState == eObjectState.Active &&
                                             string.Equals(candidate.InternalID, chestId, StringComparison.OrdinalIgnoreCase));

            if (chest != null)
            {
                return chest;
            }

            lock (HiddenChestLock)
            {
                HiddenChests.RemoveAll(candidate => candidate == null || candidate.ObjectState != eObjectState.Active);
                return HiddenChests.FirstOrDefault(candidate =>
                    string.Equals(candidate.InternalID, chestId, StringComparison.OrdinalIgnoreCase) &&
                    candidate.IsWithinRadius(player, radius));
            }
        }

        public bool TryGiveKey(BTPlayer player, out string message)
        {
            message = null;
            if (player == null)
            {
                message = "No player found.";
                return false;
            }

            UpdateStuff();
            if (keyItem == null)
            {
                message = $"No key template found for {Name}.";
                return false;
            }

            if (HasKey(player))
            {
                message = $"You already have {keyItem.Name}.";
                return false;
            }

            GameInventoryItem key = GameInventoryItem.Create(keyItem);
            if (!player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, key))
            {
                message = "Your inventory is full.";
                return false;
            }

            message = $"Added {keyItem.Name} for {Name}.";
            return true;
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
            string keyName = KeyItemName;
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
                    Price = HiddenChestKeyPrice

                };
                keyItem.Dirty = true;
                GameServer.Database.AddObject(keyItem);
            }
            else
            {
                if (keyItem.Name != keyName || keyItem.Price != HiddenChestKeyPrice)
                {
                    keyItem.Name = keyName;
                    keyItem.Price = HiddenChestKeyPrice;
                    keyItem.Dirty = true;
                    GameServer.Database.SaveObject(keyItem);
                }
            }

        }
        public override bool AddToWorld()
        {
            UpdateStuff();
            bool added = base.AddToWorld();
            if (added && IsHiddenExplorationChest)
            {
                StartEmptyAreaTimer();
            }

            return added;
        }

        public override bool RemoveFromWorld()
        {
            StopEmptyAreaTimer();
            lock (HiddenChestLock)
            {
                HiddenChests.Remove(this);
            }

            return base.RemoveFromWorld();
        }

        private void StartEmptyAreaTimer()
        {
            StopEmptyAreaTimer();
            _emptyAreaTimer = new ECSGameTimer(this)
            {
                Callback = new ECSGameTimer.ECSTimerCallback(CheckEmptyArea)
            };
            _emptyAreaTimer.Start(HiddenChestEmptyCheckInterval);
        }

        private void StopEmptyAreaTimer()
        {
            _emptyAreaTimer?.Stop();
            _emptyAreaTimer = null;
        }

        private int CheckEmptyArea(ECSGameTimer timer)
        {
            if (ObjectState != eObjectState.Active)
            {
                return 0;
            }

            if (GetPlayersInRadius(HiddenChestEmptyPlayerRadius).Any())
            {
                return HiddenChestEmptyCheckInterval;
            }

            Delete();
            return 0;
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
                return false;
            }

            if (HasBeenLootedBy(player))
            {
                player.Out.SendMessage("This chest has already been claimed.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return true;
            }

            object windowData = GetWindowData(player);
            player.WebSocket.OpenWindow("LootChest", windowData);
            return true;
        }

        public override bool Interact(GamePlayer p)
        {
            BTPlayer player = p as BTPlayer;
            if (base.Interact(player))
            {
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
            player.Out.SendMessage($"You take {item.GetName(1, false)} from the chest.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            player.OnDoAction(EPlayerAction.LootItem, new LootItemEventArgs(item));
            AuditLogService.Record(player, AuditLogService.LootChestOpened, new
            {
                chestId = InternalID,
                chestName = Name,
                sourceAreaName = HiddenExploreKeySourceAreaName,
                key = AuditLogService.SnapshotItem(key),
                selectedItem = AuditLogService.SnapshotItem(item),
                player = AuditLogService.SnapshotPlayer(player)
            });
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
        public LootChest chest = null;
        public override bool Interact(GamePlayer player)
        {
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

        public override bool IsAttackable => false;
        public override bool IsVisibleToPlayers => base.IsVisibleToPlayers;

        public override bool AddToWorld()
        {

            Flags = GameNPC.eFlags.INVISIBLETOPLAYERS |
                    GameNPC.eFlags.CANTTARGET |
                    GameNPC.eFlags.DONTSHOWNAME |
                    GameNPC.eFlags.PEACE;
            return base.AddToWorld();
        }
    }
}
