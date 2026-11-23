using System;
using System.Collections.Generic;
using System.Numerics;
using System.Reflection; 
using Discord;
using DOL.Database;
using DOL.Events;
using DOL.GS.API;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;
using DOL.GS.Services;
using DOL.GS.Scripts;
using DOL.Language;
using ECS.Debug;
using OpenDAoC.Pathing;

namespace DOL.GS
{
    public class LootChest : GameStaticItem
    {
        private const int HiddenChestUnexploredSpawnChance = 25;
        private const int HiddenChestExploredSpawnChance = 5;
        private const int HiddenChestMinimumMobLevel = 15;
        private const int HiddenChestKeyDropChance = 7;
        private const int HiddenChestLowLevelKeyDropChance = 20;
        private const int HiddenChestMobRadius = 12000;
        private const int HiddenChestMinimumMobRadius = 1500;
        private const int HiddenChestMinimumMobCount = 6;
        private const ushort HiddenChestFriendlyNpcExclusionRadius = 1000;
        private const int HiddenChestLootChoices = 5;
        private const int HiddenChestLootLevelTolerance = 5;
        private const double HiddenChestMaxLootUtility = 60;
        private const int HiddenChestEmptyPlayerRadius = 6000;
        private const int HiddenChestEmptyCheckInterval = 30000;
        private const int HiddenChestEmptyDespawnDelay = 10 * 60 * 1000;
        private const int HiddenChestKeyPrice = 100;
        private const float GroundSnapSearchUp = 4096f;
        private const float GroundSnapSearchDown = 8192f;
        private const float GroundSnapClosestRange = 8192f;
        private const double HiddenChestAoEDotKeyDropMultiplier = 0.2;
        private const double HiddenChestAoEDotMajorityDamagePercent = 0.5;
        private const string LootedPropertyPrefix = "loot_chest_looted_";
        private static readonly System.Threading.Lock HiddenChestRegistryLock = new();
        private static LootChest[] HiddenChests = Array.Empty<LootChest>();


        public LootChest()
            : base()
        {
        }

        public DbItemTemplate keyItem = null;
        public LootChestController controller = null;
        private LootChestController _temporaryController;
        public string KeyItemId
        {
            get
            {
                string keySourceId = IsHiddenExplorationChest && HiddenExploreKeyZoneId.HasValue
                    ? $"zone_{HiddenExploreKeyZoneId.Value}"
                    : InternalID;

                return $"treasure_{keySourceId}_key";
            }
        }

        private string KeyItemName => IsHiddenExplorationChest && !string.IsNullOrWhiteSpace(HiddenExploreKeyZoneName)
            ? $"{HiddenExploreKeyZoneName} Treasure Chest Key"
            : $"{Name} Key";
        public bool IsHiddenExplorationChest { get; private set; }
        public string HiddenExploreKeySourceAreaId { get; private set; }
        public string HiddenExploreKeySourceAreaName { get; private set; }
        public ushort? HiddenExploreKeyZoneId { get; private set; }
        public string HiddenExploreKeyZoneName { get; private set; }

        /// <summary>
        /// Level of the strongest creature guarding the chest when it spawned. It sets the
        /// guaranteed Veil Dust the chest holds alongside its chosen item.
        /// </summary>
        public int SourceMobLevel { get; set; }
        public List<DbItemTemplate> LootChoices { get; private set; } = new();
        private readonly object _playerLootChoicesLock = new();
        private readonly Dictionary<string, List<DbItemTemplate>> _playerLootChoices = new(StringComparer.OrdinalIgnoreCase);
        private ECSGameTimer _emptyAreaTimer;
        private long _emptyAreaSince;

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

            if (player.Inventory.AllItems != null)
            {
                foreach (DbInventoryItem item in player.Inventory.AllItems)
                {
                    if (item != null && seen.Add(item))
                    {
                        yield return item;
                    }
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
            foreach (DbInventoryItem item in GetPlayerInventoryItems(player))
            {
                if (IsMatchingKey(item))
                {
                    return item;
                }
            }

            return null;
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

        private static bool IsChoiceLootForPlayer(DbItemTemplate template, BTPlayer player)
        {
            if (!IsChoiceLoot(template) || player == null)
            {
                return false;
            }

            if (Math.Abs(template.Level - player.Level) > HiddenChestLootLevelTolerance)
            {
                return false;
            }

            return BTUtils.IsItemGoodForPlayer(player, template);
        }

        private static List<DbItemTemplate> BuildNearbyLootChoices(GameObject origin, BTPlayer player)
        {
            Dictionary<string, DbItemTemplate> byId = new(StringComparer.OrdinalIgnoreCase);

            foreach (GameNPC mob in origin.GetNPCsInRadius(HiddenChestMobRadius))
            {
                if (mob == null || mob.Flags.HasFlag(GameNPC.eFlags.PEACE))
                {
                    continue;
                }

                foreach (DbItemTemplate item in LootMgr.GetLoot(mob, player, includeKillTriggeredRewards: false))
                {
                    if (!IsChoiceLootForPlayer(item, player) ||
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

            List<DbItemTemplate> choices = new(byId.Values);
            SortLootChoices(choices);
            if (choices.Count > HiddenChestLootChoices)
            {
                choices.RemoveRange(HiddenChestLootChoices, choices.Count - HiddenChestLootChoices);
            }

            return choices;
        }

        private List<DbItemTemplate> GetLootChoicesForPlayer(BTPlayer player)
        {
            if (!IsHiddenExplorationChest || player == null || string.IsNullOrWhiteSpace(player.InternalID))
            {
                return LootChoices;
            }

            lock (_playerLootChoicesLock)
            {
                if (!_playerLootChoices.TryGetValue(player.InternalID, out List<DbItemTemplate> choices))
                {
                    choices = BuildNearbyLootChoices(this, player);
                    _playerLootChoices[player.InternalID] = choices;
                }

                return choices;
            }
        }

        private static bool HasLootChestInArea(ExplorationAreaControllerNPC area)
        {
            int radius = 1000;
            if (area.Brain is global::Blackthorn.GS.NPCAreaBrain areaBrain)
            {
                radius = Math.Max(100, areaBrain.AggroRange);
            }

            foreach (GameObject item in area.GetItemsInRadius((ushort)Math.Min(ushort.MaxValue, radius)))
            {
                if (item is LootChest chest && chest.ObjectState == eObjectState.Active)
                {
                    return true;
                }
            }

            return false;
        }

        private static List<GameNPC> GetNearbyChestSourceMobs(GameNPC area)
        {
            List<GameNPC> mobs = new();
            if (area == null)
            {
                return mobs;
            }

            foreach (GameNPC mob in area.GetNPCsInRadius(HiddenChestMinimumMobRadius))
            {
                if (mob != null &&
                    mob.ObjectState == eObjectState.Active &&
                    !mob.Flags.HasFlag(GameNPC.eFlags.PEACE))
                {
                    mobs.Add(mob);
                }
            }

            return mobs;
        }

        private static bool HasFriendlyNpcNearby(GameNPC area)
        {
            if (area == null)
            {
                return false;
            }

            foreach (GameNPC npc in area.GetNPCsInRadius(HiddenChestFriendlyNpcExclusionRadius))
            {
                if (npc != null && npc.Realm != eRealm.None)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsInactiveHiddenChest(LootChest chest)
        {
            return chest == null || chest.ObjectState != eObjectState.Active;
        }

        private static LootChest[] GetHiddenChestSnapshot()
        {
            return System.Threading.Volatile.Read(ref HiddenChests);
        }

        private static void SetHiddenChestSnapshot(LootChest[] hiddenChests)
        {
            System.Threading.Volatile.Write(ref HiddenChests, hiddenChests);
        }

        private static void AddHiddenChestLocked(LootChest chest)
        {
            if (chest == null)
            {
                return;
            }

            LootChest[] existing = GetHiddenChestSnapshot();
            for (int i = 0; i < existing.Length; i++)
            {
                if (ReferenceEquals(existing[i], chest))
                {
                    return;
                }
            }

            LootChest[] updated = new LootChest[existing.Length + 1];
            Array.Copy(existing, updated, existing.Length);
            updated[existing.Length] = chest;
            SetHiddenChestSnapshot(updated);
        }

        private static void RemoveHiddenChest(LootChest chest)
        {
            if (chest == null)
            {
                return;
            }

            lock (HiddenChestRegistryLock)
            {
                RemoveHiddenChestLocked(chest);
            }
        }

        private static void RemoveHiddenChestLocked(LootChest chest)
        {
            LootChest[] existing = GetHiddenChestSnapshot();
            int removeIndex = -1;
            for (int i = 0; i < existing.Length; i++)
            {
                if (ReferenceEquals(existing[i], chest))
                {
                    removeIndex = i;
                    break;
                }
            }

            if (removeIndex < 0)
            {
                return;
            }

            if (existing.Length == 1)
            {
                SetHiddenChestSnapshot(Array.Empty<LootChest>());
                return;
            }

            LootChest[] updated = new LootChest[existing.Length - 1];
            if (removeIndex > 0)
            {
                Array.Copy(existing, updated, removeIndex);
            }

            int remaining = existing.Length - removeIndex - 1;
            if (remaining > 0)
            {
                Array.Copy(existing, removeIndex + 1, updated, removeIndex, remaining);
            }

            SetHiddenChestSnapshot(updated);
        }

        private static void PruneInactiveHiddenChests()
        {
            lock (HiddenChestRegistryLock)
            {
                LootChest[] existing = GetHiddenChestSnapshot();
                int activeCount = 0;
                for (int i = 0; i < existing.Length; i++)
                {
                    if (!IsInactiveHiddenChest(existing[i]))
                    {
                        activeCount++;
                    }
                }

                if (activeCount == existing.Length)
                {
                    return;
                }

                if (activeCount == 0)
                {
                    SetHiddenChestSnapshot(Array.Empty<LootChest>());
                    return;
                }

                LootChest[] updated = new LootChest[activeCount];
                int updatedIndex = 0;
                for (int i = 0; i < existing.Length; i++)
                {
                    LootChest chest = existing[i];
                    if (!IsInactiveHiddenChest(chest))
                    {
                        updated[updatedIndex++] = chest;
                    }
                }

                SetHiddenChestSnapshot(updated);
            }
        }

        private static bool HasActiveHiddenChestForArea(ExplorationAreaControllerNPC area, GameObject origin)
        {
            return HasActiveHiddenChestForArea(GetHiddenChestSnapshot(), area, origin);
        }

        private static bool HasActiveHiddenChestForArea(LootChest[] hiddenChests, ExplorationAreaControllerNPC area, GameObject origin)
        {
            if (area == null || origin == null)
            {
                return false;
            }

            for (int i = 0; i < hiddenChests.Length; i++)
            {
                LootChest hiddenChest = hiddenChests[i];
                if (!IsInactiveHiddenChest(hiddenChest) &&
                    hiddenChest.IsHiddenExplorationChest &&
                    hiddenChest.HiddenExploreKeySourceAreaId == area.InternalID &&
                    hiddenChest.IsWithinRadius(origin, HiddenChestMobRadius))
                {
                    return true;
                }
            }

            return false;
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
            Dictionary<string, int> familyCounts = new(StringComparer.OrdinalIgnoreCase);
            foreach (GameNPC mob in nearbyMobs)
            {
                string familyName = GetMobFirstName(mob?.Name);
                if (string.IsNullOrWhiteSpace(familyName))
                {
                    continue;
                }

                familyCounts.TryGetValue(familyName, out int count);
                familyCounts[familyName] = count + 1;
            }

            string mobFamily = null;
            int bestCount = 0;
            foreach (KeyValuePair<string, int> entry in familyCounts)
            {
                if (entry.Value > bestCount ||
                    (entry.Value == bestCount && (mobFamily == null || string.Compare(entry.Key, mobFamily, StringComparison.OrdinalIgnoreCase) < 0)))
                {
                    mobFamily = entry.Key;
                    bestCount = entry.Value;
                }
            }

            mobFamily = FormatChestFamilyName(mobFamily);

            return string.IsNullOrWhiteSpace(mobFamily)
                ? $"{area.Name} Treasure Chest"
                : $"{mobFamily} Treasure Chest";
        }

        private static string GetMobFirstName(string mobName)
        {
            if (string.IsNullOrWhiteSpace(mobName))
            {
                return null;
            }

            int start = 0;
            while (start < mobName.Length && char.IsWhiteSpace(mobName[start]))
            {
                start++;
            }

            int end = start;
            while (end < mobName.Length && !char.IsWhiteSpace(mobName[end]))
            {
                end++;
            }

            return end > start ? mobName.Substring(start, end - start) : null;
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

        public static void TrySpawnForDiscoveredArea(ExplorationAreaControllerNPC area, BTPlayer player, bool alreadyExplored)
        {
            int spawnChance = alreadyExplored
                ? HiddenChestExploredSpawnChance
                : HiddenChestUnexploredSpawnChance;

            if (TrySpawnForArea(area, player, false, spawnChance, out LootChest chest, out _))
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
            bool spawned = TrySpawnForArea(area, player, true, 0, out chest, out message);
            if (spawned)
            {
                message = $"Spawned {chest.Name} near {area.Name}. Key: {chest.keyItem?.Name ?? chest.KeyItemId}";
            }

            return spawned;
        }

        private static bool TrySpawnForArea(ExplorationAreaControllerNPC area, BTPlayer player, bool force, int spawnChance, out LootChest spawnedChest, out string message)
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

            if (area is global::Blackthorn.GS.NPCArea_TownInfluence)
            {
                message = "Hidden loot chests do not spawn in towns.";
                return false;
            }

            Zone zone = area.CurrentZone;
            if (zone == null)
            {
                message = "No valid zone found for the exploration area.";
                return false;
            }

            if (HasFriendlyNpcNearby(area))
            {
                message = $"Hidden loot chests do not spawn within {HiddenChestFriendlyNpcExclusionRadius} range of friendly NPCs.";
                return false;
            }

            if (!force && !Util.Chance(spawnChance))
            {
                message = "The hidden chest spawn roll failed.";
                return false;
            }

            List<GameNPC> nearbySourceMobs = GetNearbyChestSourceMobs(area);
            if (nearbySourceMobs.Count < HiddenChestMinimumMobCount)
            {
                message = $"{area.Name} needs at least {HiddenChestMinimumMobCount} nearby creatures within {HiddenChestMinimumMobRadius} range to hide a loot chest. Found {nearbySourceMobs.Count}.";
                return false;
            }

            if (!nearbySourceMobs.Exists(mob => mob.Level >= HiddenChestMinimumMobLevel))
            {
                message = $"{area.Name} needs at least one level {HiddenChestMinimumMobLevel}+ creature nearby to hide a loot chest.";
                return false;
            }

            if (HasLootChestInArea(area))
            {
                message = $"A loot chest already exists in {area.Name}.";
                return false;
            }

            if (HasActiveHiddenChestForArea(area, player))
            {
                message = $"A hidden loot chest already exists for {area.Name}.";
                return false;
            }

            string chestName = GetChestNameFromNearbyMobs(area, nearbySourceMobs);
            int sourceMobLevel = 0;
            foreach (GameNPC mob in nearbySourceMobs)
            {
                if (mob.Level > sourceMobLevel)
                    sourceMobLevel = mob.Level;
            }

            LootChest chest = new()
            {
                SourceMobLevel = sourceMobLevel,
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
                HiddenExploreKeyZoneId = zone.ID,
                HiddenExploreKeyZoneName = zone.Description
            };
            chest.SnapToGround(area.Z);

            lock (HiddenChestRegistryLock)
            {
                if (HasLootChestInArea(area))
                {
                    message = $"A loot chest already exists in {area.Name}.";
                    return false;
                }

                if (HasActiveHiddenChestForArea(GetHiddenChestSnapshot(), area, player))
                {
                    message = $"A hidden loot chest already exists for {area.Name}.";
                    return false;
                }

                chest.AddToWorld();
                AddHiddenChestLocked(chest);
                spawnedChest = chest;
                return true;
            }
        }

        private void SnapToGround(int hintZ)
        {
            Zone zone = WorldMgr.GetRegion(CurrentRegionID)?.GetZone(X, Y);
            if (zone == null || !zone.IsPathfindingEnabled)
            {
                return;
            }

            EDtPolyFlags[] filters = PathfindingProvider.Instance.DefaultFilters;
            Vector3 searchFrom = new(X, Y, hintZ + GroundSnapSearchUp);
            Vector3? fixedPos = PathfindingProvider.Instance.GetFloorBeneath(zone, searchFrom, GroundSnapSearchDown, filters)
                ?? PathfindingProvider.Instance.GetRoofAbove(zone, new Vector3(X, Y, hintZ), GroundSnapSearchUp, filters)
                ?? PathfindingProvider.Instance.GetClosestPoint(zone, new Vector3(X, Y, hintZ), 32f, 32f, GroundSnapClosestRange, filters);

            if (!fixedPos.HasValue)
            {
                return;
            }

            X = (int)Math.Round(fixedPos.Value.X);
            Y = (int)Math.Round(fixedPos.Value.Y);
            Z = (int)Math.Round(fixedPos.Value.Z);
        }

        public static DbItemTemplate TryGetKeyDropForMob(GameNPC mob, GameObject killer)
        {
            if (mob == null || killer is not BTPlayer player || player.ExploreList == null)
            {
                return null;
            }

            LootChest[] hiddenChests = GetHiddenChestSnapshot();
            bool sawInactiveChest = false;
            for (int i = 0; i < hiddenChests.Length; i++)
            {
                LootChest chest = hiddenChests[i];
                if (IsInactiveHiddenChest(chest))
                {
                    sawInactiveChest = true;
                    continue;
                }

                if (!chest.IsHiddenExplorationChest ||
                    chest.keyItem == null ||
                    string.IsNullOrEmpty(chest.HiddenExploreKeySourceAreaId) ||
                    !chest.IsWithinRadius(mob, HiddenChestMobRadius))
                {
                    continue;
                }

                List<BTPlayer> recipients = GetKeyDropRecipients(mob, player, chest);
                if (recipients.Count == 0 || !RollPercentChance(GetKeyDropChance(mob)) || IsInactiveHiddenChest(chest))
                {
                    continue;
                }

                foreach (BTPlayer recipient in recipients)
                {
                    GameInventoryItem key = GameInventoryItem.Create(chest.keyItem);
                    if (recipient.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, key))
                    {
                        recipient.Out.SendMessage($"You found {chest.keyItem.Name}. {chest.GetKeyDirections(recipient)} Use the key for directions again.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                    }
                    else
                    {
                        recipient.Out.SendMessage($"{mob.Name} was carrying {chest.keyItem.Name}, but your inventory is full.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                    }
                }

                if (sawInactiveChest)
                {
                    PruneInactiveHiddenChests();
                }

                return null;
            }

            if (sawInactiveChest)
            {
                PruneInactiveHiddenChests();
            }

            return null;
        }

        private static List<BTPlayer> GetKeyDropRecipients(GameNPC mob, BTPlayer killer, LootChest chest)
        {
            List<BTPlayer> recipients = new();
            HashSet<BTPlayer> seen = new();
            if (mob.XPGainers?.Keys != null)
            {
                foreach (GameObject candidate in mob.XPGainers.Keys)
                {
                    if (candidate is BTPlayer player &&
                        seen.Add(player) &&
                        IsEligibleKeyRecipient(player, mob, chest))
                    {
                        recipients.Add(player);
                    }
                }
            }

            if (recipients.Count == 0 && seen.Add(killer) && IsEligibleKeyRecipient(killer, mob, chest))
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

        public static bool IsTreasureKey(DbInventoryItem item)
        {
            return item != null &&
                (string.Equals(item.PackageID, "Treasure_chest_keys", StringComparison.OrdinalIgnoreCase) ||
                 (item.Id_nb?.StartsWith("treasure_", StringComparison.OrdinalIgnoreCase) == true &&
                  item.Id_nb.EndsWith("_key", StringComparison.OrdinalIgnoreCase)));
        }

        public static string GetKeyDescription(DbInventoryItem item)
        {
            return GetKeyDescription(item.Id_nb, item.Name);
        }

        public static string GetKeyDescription(string itemId, string itemName)
        {
            const string suffix = " Treasure Chest Key";
            string destination = itemName;
            if (itemId?.StartsWith("treasure_zone_", StringComparison.OrdinalIgnoreCase) == true &&
                destination?.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) == true)
            {
                destination = destination.Substring(0, destination.Length - suffix.Length);
                return $"Opens one hidden treasure chest in {destination}. Consumed when you claim a reward. Use this key for directions to an active matching chest. If none is active, keep it for a future chest in this zone.";
            }

            return "Opens its matching treasure chest. Consumed when you claim a reward. Use this key for directions to an active matching chest.";
        }

        public string GetKeyDirections(GamePlayer player)
        {
            int distance = player.GetDistanceTo(this);
            string place = IsHiddenExplorationChest
                ? $"near {HiddenExploreKeySourceAreaName} in {HiddenExploreKeyZoneName}"
                : $"in {CurrentZone?.Description ?? "this region"}";
            if (distance <= 500)
                return $"A matching chest is very near, {place}. Interact with the chest to claim your reward.";

            // World Y increases southwards; compass bearings start at north.
            double bearing = Math.Atan2((double)X - player.X, (double)player.Y - Y);
            int sector = ((int)Math.Round(bearing / (Math.PI / 4)) + 8) % 8;
            string direction = sector switch
            {
                0 => "north", 1 => "north-east", 2 => "east", 3 => "south-east",
                4 => "south", 5 => "south-west", 6 => "west", _ => "north-west"
            };
            int approximateDistance = Math.Max(100, (int)(Math.Round(distance / 100.0) * 100));
            return $"A matching chest lies {place}, to the {direction}, about {approximateDistance:N0} units away.";
        }

        public static bool TryGuideKeyHolder(GamePlayer player, DbInventoryItem key)
        {
            if (player is not BTPlayer holder || !IsTreasureKey(key))
                return false;

            LootChest nearest = null;
            int nearestDistance = int.MaxValue;
            // Hidden chests are registered in memory; key use never queries the database.
            foreach (LootChest chest in GetHiddenChestSnapshot())
            {
                if (chest.ObjectState != eObjectState.Active || chest.CurrentRegionID != holder.CurrentRegionID ||
                    !chest.IsMatchingKey(key) || chest.HasBeenLootedBy(holder))
                    continue;
                int distance = holder.GetDistanceTo(chest);
                if (distance < nearestDistance)
                {
                    nearest = chest;
                    nearestDistance = distance;
                }
            }
            // Include nearby persistent chests used by older keys as well.
            foreach (GameObject item in holder.GetItemsInRadius(ushort.MaxValue))
            {
                if (item is not LootChest chest || chest.ObjectState != eObjectState.Active ||
                    !chest.IsMatchingKey(key) || chest.HasBeenLootedBy(holder))
                    continue;
                int distance = holder.GetDistanceTo(chest);
                if (distance < nearestDistance)
                {
                    nearest = chest;
                    nearestDistance = distance;
                }
            }
            string message = nearest != null ? nearest.GetKeyDirections(holder)
                : key.Id_nb?.StartsWith("treasure_zone_", StringComparison.OrdinalIgnoreCase) == true
                    ? $"No matching chest is currently nearby. Keep {key.Name}; it can open a future hidden chest in its named zone."
                    : "No unclaimed matching chest is currently nearby. This older key only opens its original matching chest.";
            holder.Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            return true;
        }

        public static LootChest FindNearestChest(GamePlayer player, ushort radius = 5000)
        {
            if (player == null)
            {
                return null;
            }

            LootChest nearest = null;
            int nearestDistance = int.MaxValue;
            foreach (GameObject item in player.GetItemsInRadius(radius))
            {
                if (item is not LootChest chest || chest.ObjectState != eObjectState.Active)
                {
                    continue;
                }

                int distance = player.GetDistanceTo(chest);
                if (distance < nearestDistance)
                {
                    nearest = chest;
                    nearestDistance = distance;
                }
            }

            return nearest;
        }

        public static LootChest FindChestForPlayer(GamePlayer player, string chestId, ushort radius = 5000)
        {
            if (player == null || string.IsNullOrWhiteSpace(chestId))
            {
                return null;
            }

            LootChest chest = null;
            foreach (GameObject item in player.GetItemsInRadius(radius))
            {
                if (item is LootChest candidate &&
                    candidate.ObjectState == eObjectState.Active &&
                    string.Equals(candidate.InternalID, chestId, StringComparison.OrdinalIgnoreCase))
                {
                    chest = candidate;
                    break;
                }
            }

            if (chest != null)
            {
                return chest;
            }

            LootChest[] hiddenChests = GetHiddenChestSnapshot();
            bool sawInactiveChest = false;
            for (int i = 0; i < hiddenChests.Length; i++)
            {
                LootChest candidate = hiddenChests[i];
                if (IsInactiveHiddenChest(candidate))
                {
                    sawInactiveChest = true;
                    continue;
                }

                if (string.Equals(candidate.InternalID, chestId, StringComparison.OrdinalIgnoreCase) &&
                    candidate.IsWithinRadius(player, radius))
                {
                    if (sawInactiveChest)
                    {
                        PruneInactiveHiddenChests();
                    }

                    return candidate;
                }
            }

            if (sawInactiveChest)
            {
                PruneInactiveHiddenChests();
            }

            return null;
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
            controller = null;
            foreach (GameNPC npc in this.GetNPCsInRadius(500))
            {
                if (npc is LootChestController lootChestController)
                {
                    controller = lootChestController;
                    if (!ReferenceEquals(controller, _temporaryController))
                        _temporaryController = null;
                    break;
                }
            }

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
                _temporaryController = controller;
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
                    Description = GetKeyDescription(keyIdnb, keyName),
                    ClassType = typeof(TreasureChestKey).FullName,
                    PackageID = "Treasure_chest_keys",
                    Price = HiddenChestKeyPrice

                };
                keyItem.Dirty = true;
                GameServer.Database.AddObject(keyItem);
            }
            else
            {
                string keyDescription = GetKeyDescription(keyIdnb, keyName);
                if (keyItem.Name != keyName || keyItem.Description != keyDescription || keyItem.Price != HiddenChestKeyPrice ||
                    keyItem.ClassType != typeof(TreasureChestKey).FullName)
                {
                    bool previousAllowUpdate = keyItem.AllowUpdate;
                    try
                    {
                        keyItem.AllowUpdate = true;
                        keyItem.ClassType = typeof(TreasureChestKey).FullName;
                        keyItem.Name = keyName;
                        keyItem.Description = keyDescription;
                        keyItem.Price = HiddenChestKeyPrice;
                        if (!GameServer.Database.SaveObject(keyItem))
                            throw new InvalidOperationException($"Could not update treasure chest key template {keyIdnb}.");
                    }
                    finally
                    {
                        keyItem.AllowUpdate = previousAllowUpdate;
                    }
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
            RemoveHiddenChest(this);

            // Hidden chests create a temporary controller when no persisted controller is nearby.
            // The controller is a world object and points back to this chest; clear that edge and
            // remove the temporary controller when the chest expires so neither object is retained.
            LootChestController chestController = controller;
            if (chestController != null && ReferenceEquals(chestController, _temporaryController) && ReferenceEquals(chestController.chest, this))
            {
                chestController.chest = null;
                chestController.Delete();
            }
            _temporaryController = null;
            controller = null;

            lock (_playerLootChoicesLock)
                _playerLootChoices.Clear();

            return base.RemoveFromWorld();
        }

        private void StartEmptyAreaTimer()
        {
            StopEmptyAreaTimer();
            _emptyAreaSince = 0;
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
            _emptyAreaSince = 0;
        }

        private int CheckEmptyArea(ECSGameTimer timer)
        {
            if (ObjectState != eObjectState.Active)
            {
                return 0;
            }

            foreach (GamePlayer player in GetPlayersInRadius(HiddenChestEmptyPlayerRadius))
            {
                if (player != null)
                {
                    _emptyAreaSince = 0;
                    return HiddenChestEmptyCheckInterval;
                }
            }

            long now = GameLoop.GameLoopTime;
            if (_emptyAreaSince == 0)
            {
                _emptyAreaSince = now;
                return HiddenChestEmptyCheckInterval;
            }

            if (now - _emptyAreaSince < HiddenChestEmptyDespawnDelay)
            {
                return HiddenChestEmptyCheckInterval;
            }

            Delete();
            return 0;
        }

        public override bool ReceiveItem(GameLiving source, DbInventoryItem item)
        {
            bool isTreasureChestKey = item != null &&
                (string.Equals(item.PackageID, "Treasure_chest_keys", StringComparison.OrdinalIgnoreCase) ||
                 (item.Id_nb?.StartsWith("treasure_", StringComparison.OrdinalIgnoreCase) == true &&
                  item.Id_nb.EndsWith("_key", StringComparison.OrdinalIgnoreCase)));

            if (isTreasureChestKey && source is BTPlayer player)
            {
                player.Out.SendMessage("Interact with the chest to use its key.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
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
                var qq = RewardQuestTemplates.FirstOrDefault();
                if (qq == null)
                {
                    player.Out.SendMessage($"This chest has no loot!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return true;
                }
                var playerCompletedQuestIds = player.GetFinishedQuests().Where(A => A is PlayerRewardQuestProgress).Select(a => (a as PlayerRewardQuestProgress).ID).ToList();
                bool completedQuests = RewardQuestTemplates.All(A => playerCompletedQuestIds.Contains(A.ID));

                
                 foreach (AbstractQuest q in this.GetFinishedQuests())
            {
                if (q is PlayerRewardQuestProgress && (q as PlayerRewardQuestProgress).ID == quest.ID)
                
                if (completedQuests)
                {
                    player.Out.SendMessage($"You have already opened this chest!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return true;
                }
                foreach (var quest in RewardQuestTemplates)
                {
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
            List<DbItemTemplate> choices = new();
            foreach (DbItemTemplate template in GetLootChoicesForPlayer(player))
            {
                if (IsChoiceLoot(template))
                {
                    choices.Add(template);
                }
            }

            SortLootChoices(choices);
            int itemCount = Math.Min(HiddenChestLootChoices, choices.Count);
            List<AppInventoryItem> items = new(itemCount);
            for (int i = 0; i < itemCount; i++)
            {
                items.Add(new AppInventoryItem(choices[i]));
            }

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

            DbItemTemplate selected = null;
            foreach (DbItemTemplate lootChoice in GetLootChoicesForPlayer(player))
            {
                if (lootChoice != null && lootChoice.Id_nb == itemId)
                {
                    selected = lootChoice;
                    break;
                }
            }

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
            DOL.GS.Tips.TipTriggers.OnChestLooted(player);
            int veilDust = VeilDustLootGen.GiveChestReward(player, SourceMobLevel);
            AuditLogService.Record(player, AuditLogService.LootChestOpened, new
            {
                chestId = InternalID,
                chestName = Name,
                sourceAreaName = HiddenExploreKeySourceAreaName,
                key = AuditLogService.SnapshotItem(key),
                selectedItem = AuditLogService.SnapshotItem(item),
                veilDust,
                sourceMobLevel = SourceMobLevel,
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

        private static void SortLootChoices(List<DbItemTemplate> choices)
        {
            choices.Sort((left, right) =>
            {
                int utilityComparison = GetUtility(right).CompareTo(GetUtility(left));
                if (utilityComparison != 0)
                {
                    return utilityComparison;
                }

                return right.Level.CompareTo(left.Level);
            });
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
