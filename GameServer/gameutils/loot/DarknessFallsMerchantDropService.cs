using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.Logging;

namespace DOL.GS
{
    public sealed class DarknessFallsMerchantDrop : DbItemUnique
    {
        public DarknessFallsMerchantDrop(DbItemTemplate template, int merchantLevel, string sealId) : base(template)
        {
            MerchantLevel = merchantLevel;
            SealId = sealId;
            SourceItemId = template.Id_nb;
        }

        public int MerchantLevel { get; }
        public string SealId { get; }
        public string SourceItemId { get; }
    }

    public static class DarknessFallsMerchantDropService
    {
        public const string RecoveredItemPrefix = "Recovered ";
        private static readonly Logger Log = LoggerManager.Create(typeof(DarknessFallsMerchantDropService));
        private static readonly object CatalogLock = new();
        private static readonly IReadOnlyDictionary<string, List<DbItemTemplate>> EmptyCatalog =
            new Dictionary<string, List<DbItemTemplate>>(StringComparer.Ordinal);
        private static volatile Dictionary<string, List<DbItemTemplate>> _catalog;

        [GameServerStartedEvent]
        public static void OnServerStarted(DOLEvent e, object sender, EventArgs args)
        {
            Initialize();
        }

        public static void Initialize()
        {
            if (_catalog != null)
                return;

            lock (CatalogLock)
            {
                if (_catalog != null)
                    return;

                Stopwatch stopwatch = Stopwatch.StartNew();
                Dictionary<string, List<DbItemTemplate>> catalog = LoadCatalog();
                _catalog = catalog;
                stopwatch.Stop();

                int uniqueItemCount = catalog.Values
                    .SelectMany(items => items)
                    .Select(item => item.Id_nb)
                    .Distinct(StringComparer.Ordinal)
                    .Count();
                string tierCounts = string.Join(", ", catalog
                    .OrderBy(pair => GetSealTierRank(pair.Key))
                    .Select(pair => $"{pair.Key}={pair.Value.Count}"));
                Log.Info($"Preloaded {uniqueItemCount} Darkness Falls merchant items in {stopwatch.ElapsedMilliseconds}ms ({tierCounts}).");
            }
        }

        public static void TryAddDrop(List<DbItemTemplate> loot, GameNPC mob, GameObject killer)
        {
            if (loot == null || mob?.CurrentRegionID != DarknessFallsSealEnhancementService.DarknessFallsRegionId)
                return;

            BTPlayer player = SelectLootPlayer(mob, killer, max => Util.Random(max));
            if (player == null)
                return;
            HashSet<string> potentialSealIds = GetPotentialSealIds(mob);
            if (potentialSealIds.Count == 0)
                return;

            IReadOnlyDictionary<string, List<DbItemTemplate>> catalog = GetCatalog();
            DbItemTemplate selected = SelectDrop(potentialSealIds, player, catalog, max => Util.Random(max));
            if (selected == null)
                return;

            string selectedSeal = ResolveLowestEligibleSealId(selected, potentialSealIds, catalog);
            if (!Util.Chance(GetDropChancePercent(selectedSeal)))
                return;

            loot.Add(CreateDrop(selected, player.Level, selectedSeal, player.Realm));
        }

        public static DarknessFallsMerchantDrop CreateDrop(
            DbItemTemplate merchantItem,
            int playerLevel,
            string sealId,
            eRealm playerRealm)
        {
            int tierMaximumLevel = GetMaximumLevel(sealId);
            int merchantLevel = tierMaximumLevel > 0 ? tierMaximumLevel : merchantItem.Level;
            int minimumLevel = GetStartingLevelFloor(sealId);
            DarknessFallsMerchantDrop drop = new(merchantItem, merchantLevel, sealId)
            {
                Level = Math.Min(Math.Max(playerLevel, minimumLevel), merchantLevel),
                Name = RecoveredItemPrefix + merchantItem.Name,
                Realm = (int)playerRealm,
                AllowAdd = true
            };
            ApplyLevelScaledBonuses(drop, merchantItem, drop.Level, merchantLevel);
            return drop;
        }

        public static int GetStartingLevelFloor(string sealId) => DarknessFallsSeals.GetStartingLevelFloor(sealId);

        public static int GetMaximumLevel(string sealId) => DarknessFallsSeals.GetMaximumLevel(sealId);

        public static int GetDropChancePercent(string sealId) => DarknessFallsSeals.GetDropChancePercent(sealId);

        public static int GetSealTierRank(string sealId) => DarknessFallsSeals.GetRank(sealId);

        public static string ResolveLowestEligibleSealId(
            DbItemTemplate selectedItem,
            IEnumerable<string> potentialSealIds,
            IReadOnlyDictionary<string, List<DbItemTemplate>> catalog)
        {
            if (selectedItem == null || potentialSealIds == null || catalog == null)
                return string.Empty;

            return potentialSealIds
                .Where(seal => catalog.TryGetValue(seal, out List<DbItemTemplate> items) &&
                    items.Any(item => item.Id_nb == selectedItem.Id_nb))
                .OrderBy(GetSealTierRank)
                .FirstOrDefault() ?? string.Empty;
        }

        public static int ScaleValue(int value, int currentLevel, int merchantLevel)
        {
            if (value == 0 || merchantLevel <= 0 || currentLevel >= merchantLevel)
                return value;

            double scaled = value * Math.Max(0, currentLevel) / (double)merchantLevel;
            return value > 0 ? (int)Math.Ceiling(scaled) : (int)Math.Floor(scaled);
        }

        public static int CalculateProgressionTargetLevel(
            int startingLevel, int merchantLevel, int completedRewards, int totalRewards)
        {
            if (merchantLevel <= startingLevel || totalRewards <= 0 || completedRewards <= 0)
                return startingLevel;

            int clampedRewards = Math.Min(completedRewards, totalRewards);
            int totalLevels = merchantLevel - startingLevel;
            return Math.Min(merchantLevel,
                startingLevel + (int)Math.Ceiling(totalLevels * clampedRewards / (double)totalRewards));
        }

        public static void ApplyLevelScaledBonuses(DbItemTemplate target, DbItemTemplate merchantItem, int currentLevel, int merchantLevel)
        {
            if (target == null || merchantItem == null)
                return;

            target.Bonus1 = ScaleValue(merchantItem.Bonus1, currentLevel, merchantLevel);
            target.Bonus2 = ScaleValue(merchantItem.Bonus2, currentLevel, merchantLevel);
            target.Bonus3 = ScaleValue(merchantItem.Bonus3, currentLevel, merchantLevel);
            target.Bonus4 = ScaleValue(merchantItem.Bonus4, currentLevel, merchantLevel);
            target.Bonus5 = ScaleValue(merchantItem.Bonus5, currentLevel, merchantLevel);
            target.Bonus6 = ScaleValue(merchantItem.Bonus6, currentLevel, merchantLevel);
            target.Bonus7 = ScaleValue(merchantItem.Bonus7, currentLevel, merchantLevel);
            target.Bonus8 = ScaleValue(merchantItem.Bonus8, currentLevel, merchantLevel);
            target.Bonus9 = ScaleValue(merchantItem.Bonus9, currentLevel, merchantLevel);
            target.Bonus10 = ScaleValue(merchantItem.Bonus10, currentLevel, merchantLevel);
            target.ExtraBonus = ScaleValue(merchantItem.ExtraBonus, currentLevel, merchantLevel);
        }

        public static void ApplyLevelScaledBonuses(DbInventoryItem target, DbItemTemplate merchantItem, int currentLevel, int merchantLevel)
        {
            if (target == null || merchantItem == null)
                return;

            target.Bonus1 = ScaleValue(merchantItem.Bonus1, currentLevel, merchantLevel);
            target.Bonus2 = ScaleValue(merchantItem.Bonus2, currentLevel, merchantLevel);
            target.Bonus3 = ScaleValue(merchantItem.Bonus3, currentLevel, merchantLevel);
            target.Bonus4 = ScaleValue(merchantItem.Bonus4, currentLevel, merchantLevel);
            target.Bonus5 = ScaleValue(merchantItem.Bonus5, currentLevel, merchantLevel);
            target.Bonus6 = ScaleValue(merchantItem.Bonus6, currentLevel, merchantLevel);
            target.Bonus7 = ScaleValue(merchantItem.Bonus7, currentLevel, merchantLevel);
            target.Bonus8 = ScaleValue(merchantItem.Bonus8, currentLevel, merchantLevel);
            target.Bonus9 = ScaleValue(merchantItem.Bonus9, currentLevel, merchantLevel);
            target.Bonus10 = ScaleValue(merchantItem.Bonus10, currentLevel, merchantLevel);
            target.ExtraBonus = ScaleValue(merchantItem.ExtraBonus, currentLevel, merchantLevel);
        }

        public static void ApplyCurrentLevelScaling(DbInventoryItem item)
        {
            int merchantLevel = GetLevelCap(item);
            if (!IsRecoveredDrop(item) || merchantLevel <= 0)
                return;

            string sourceItemId = GetSourceItemId(item);
            if (string.IsNullOrEmpty(sourceItemId))
                return;

            DbItemTemplate merchantItem = GetCatalog().Values
                .SelectMany(items => items)
                .FirstOrDefault(candidate => candidate.Id_nb == sourceItemId);
            if (merchantItem != null)
                ApplyLevelScaledBonuses(item, merchantItem, item.Level, merchantLevel);
        }

        public static Spell GetLevelScaledProcSpell(DbInventoryItem item, Spell procSpell)
        {
            int merchantLevel = GetLevelCap(item);
            if (procSpell == null || !IsRecoveredDrop(item) || merchantLevel <= 0 || item.Level >= merchantLevel)
                return procSpell;

            Spell scaled = new(procSpell, procSpell.SpellType)
            {
                Damage = ScaleValue((int)Math.Ceiling(procSpell.Damage), item.Level, merchantLevel),
                Value = ScaleValue((int)Math.Ceiling(procSpell.Value), item.Level, merchantLevel)
            };
            return scaled;
        }

        public static DbItemTemplate SelectDrop(
            IEnumerable<string> potentialSealIds,
            BTPlayer player,
            IReadOnlyDictionary<string, List<DbItemTemplate>> catalog,
            Func<int, int> randomIndex)
        {
            if (potentialSealIds == null || player == null || catalog == null)
                return null;

            return SelectDrop(potentialSealIds, catalog,
                item => IsAvailableToRealm(item, player.Realm)
                    && BTUtils.IsItemGoodForPlayer(player, item)
                    && IsBestArmorTierForPlayer(player, item),
                randomIndex);
        }

        public static bool IsAvailableToRealm(DbItemTemplate item, eRealm playerRealm) =>
            item != null && (item.Realm <= 0 || item.Realm == (int)playerRealm);

        public static bool IsBestArmorTierForPlayer(BTPlayer player, DbItemTemplate item)
        {
            if (player == null || item == null)
                return false;
            if (!GlobalConstants.IsArmor(item.Object_Type))
                return true;

            return IsBestArmorTier(player.Realm, player.BestArmorLevel, item);
        }

        public static bool IsBestArmorTier(eRealm realm, int armorLevel, DbItemTemplate item) =>
            item != null && (!GlobalConstants.IsArmor(item.Object_Type) ||
                (eObjectType)item.Object_Type == GetArmorTypeForAbility(realm, armorLevel));

        public static eObjectType GetArmorTypeForAbility(eRealm realm, int armorLevel) => armorLevel switch
        {
            ArmorLevel.Plate when realm == eRealm.Albion => eObjectType.Plate,
            ArmorLevel.Chain when realm == eRealm.Hibernia => eObjectType.Scale,
            ArmorLevel.Chain => eObjectType.Chain,
            ArmorLevel.Studded when realm == eRealm.Hibernia => eObjectType.Reinforced,
            ArmorLevel.Studded => eObjectType.Studded,
            ArmorLevel.Leather => eObjectType.Leather,
            _ => eObjectType.Cloth
        };

        public static DbItemTemplate SelectDrop(
            IEnumerable<string> potentialSealIds,
            IReadOnlyDictionary<string, List<DbItemTemplate>> catalog,
            Func<DbItemTemplate, bool> isSuitable,
            Func<int, int> randomIndex)
        {
            if (potentialSealIds == null || catalog == null || isSuitable == null)
                return null;

            HashSet<string> eligibleSeals = potentialSealIds
                .Where(IsSeal)
                .ToHashSet(StringComparer.Ordinal);
            if (eligibleSeals.Count == 0)
                return null;

            List<DbItemTemplate> candidates = eligibleSeals
                .Where(catalog.ContainsKey)
                .SelectMany(seal => catalog[seal])
                .Where(item => GlobalConstants.IsArmor(item.Object_Type) || GlobalConstants.IsWeapon(item.Object_Type))
                .Where(isSuitable)
                .DistinctBy(item => item.Id_nb)
                .ToList();
            if (candidates.Count == 0)
                return null;

            return candidates[randomIndex(candidates.Count - 1)];
        }

        public static HashSet<string> GetPotentialSealIds(GameNPC mob)
        {
            HashSet<string> seals = new(StringComparer.Ordinal);
            if (mob == null || string.IsNullOrWhiteSpace(mob.LootListID))
                return seals;

            string lootListId = mob.LootListID;
            LootListSet set = LootGeneratorTemplateSets.GetSetForName(lootListId);
            AddPotentialSeals(seals, set?.Items?.Select(entry => entry.Item?.Id_nb));

            Dictionary<string, DbLootTemplate> setTemplates = LootGeneratorTemplateSets.GetLootTemplatesForName(lootListId);
            AddPotentialSeals(seals, setTemplates?.Values.Select(entry => entry.ItemTemplateID));

            AddPotentialSeals(seals, LootGeneratorTemplate.GetLootTemplatesForName(lootListId).Select(entry => entry.ItemTemplateID));

            Dictionary<string, DbLootTemplate> smartTemplates = LootGeneratorTemplateSmart.GetLootTemplatesForName(lootListId);
            AddPotentialSeals(seals, smartTemplates?.Values.Select(entry => entry.ItemTemplateID));
            return seals;
        }

        /// <summary>
        /// Collects the seal tiers a loot list can pay out, reduced to their canonical ids. A mob
        /// that drops a fiery seal or a Master Daemon Seal is dropping the tier those spend as, so
        /// it is recorded as that tier: everything downstream, including the item metadata this
        /// ends up stored in, speaks in canonical ids only.
        /// </summary>
        public static void AddPotentialSeals(ISet<string> seals, IEnumerable<string> itemIds)
        {
            if (seals == null || itemIds == null)
                return;

            foreach (string itemId in itemIds)
                if (DarknessFallsSeals.TryGetCanonicalId(itemId, out string canonicalId))
                    seals.Add(canonicalId);
        }

        public static void InitializeDroppedItem(DbInventoryItem item, DbItemTemplate source)
        {
            if (item == null || source is not DarknessFallsMerchantDrop drop)
                return;

            DbItemData data = new()
            {
                ObjectId = item.ObjectId,
                IsCrafted = false,
                ItemLevelPreEnhancement = item.Level,
                AllowAdd = true
            };
            ItemMetadata metadata = data.GetMetadata() ?? new ItemMetadata();
            metadata.OriginalLevel = item.Level;
            metadata.CurrentLevel = item.Level;
            metadata.OriginalQuality = item.Quality;
            metadata.CurrentQuality = item.Quality;
            metadata.AdditionalData.DarknessFallsMerchantDrop = true;
            metadata.AdditionalData.DarknessFallsMerchantLevelCap = drop.MerchantLevel;
            metadata.AdditionalData.DarknessFallsMerchantDropActivated = false;
            metadata.AdditionalData.DarknessFallsMerchantSealId = drop.SealId ?? string.Empty;
            metadata.AdditionalData.DarknessFallsMerchantSourceItemId = drop.SourceItemId ?? string.Empty;
            data.SetMetadata(metadata);
            item.ItemData = data;
            GameServer.Database.AddObject(data);
        }

        public static bool IsDormantDrop(DbInventoryItem item)
        {
            ItemMetadataAdditionalData data = item?.ItemData?.GetMetadata()?.AdditionalData;
            return data?.DarknessFallsMerchantDrop == true && !data.DarknessFallsMerchantDropActivated;
        }

        public static bool IsRecoveredDrop(DbInventoryItem item) =>
            item?.ItemData?.GetMetadata()?.AdditionalData?.DarknessFallsMerchantDrop == true;

        public static bool IsActivatedDrop(DbInventoryItem item)
        {
            ItemMetadataAdditionalData data = item?.ItemData?.GetMetadata()?.AdditionalData;
            return data?.DarknessFallsMerchantDrop == true && data.DarknessFallsMerchantDropActivated;
        }

        public static int GetLevelCap(DbInventoryItem item) =>
            item?.ItemData?.GetMetadata()?.AdditionalData?.DarknessFallsMerchantLevelCap ?? 0;

        public static string GetSealId(DbInventoryItem item) =>
            item?.ItemData?.GetMetadata()?.AdditionalData?.DarknessFallsMerchantSealId ?? string.Empty;

        public static string GetSourceItemId(DbInventoryItem item) =>
            item?.ItemData?.GetMetadata()?.AdditionalData?.DarknessFallsMerchantSourceItemId ?? string.Empty;

        public static void AppendRecoveredDelveInfo(ICollection<string> delve, DbInventoryItem item)
        {
            int merchantLevel = GetLevelCap(item);
            if (delve == null || !IsRecoveredDrop(item) || merchantLevel <= 0)
                return;

            int scalingPercent = Math.Min(100, (int)Math.Ceiling(item.Level * 100.0 / merchantLevel));
            delve.Add("Recovered Darkness Falls Item");
            delve.Add($"Current power: {scalingPercent}% (item level {item.Level} of {merchantLevel}).");
            delve.Add($"Maximum item level: {merchantLevel}.");
            if (IsDormantDrop(item))
            {
                string sealId = GetSealId(item);
                if (GetSealTierRank(sealId) == int.MaxValue)
                    delve.Add("This recovered item has no valid seal tier and cannot be enhanced.");
                else
                {
                    string sealName = DarknessFallsSealEnhancementService.GetSealDisplayName(sealId);
                    delve.Add($"A crafter can enhance this item for 5 {sealName}. Once enhanced, qualifying kills anywhere increase its level, bonuses, and proc strength.");
                }
            }
            else if (item.Level < merchantLevel)
                delve.Add("Qualifying kills anywhere increase its level, bonuses, and proc strength. Values are rounded up at each level.");
            else
                delve.Add("This item has reached its full merchant-level bonuses and proc strength.");
            if (GameInventoryItem.GetSalvageWornPercent(item) == 0)
                delve.Add("Unused recovered item salvage yield: 25% of normal.");
            delve.Add(" ");
        }

        private static bool IsSeal(string id) => DarknessFallsSeals.IsSeal(id);

        /// <summary>The tier a seal merchant trades in, or null when the class is not one.</summary>
        private static string GetMerchantSealId(string merchantClassType)
        {
            return DarknessFallsSeals.TryGetTierForMerchantClass(merchantClassType, out DarknessFallsSealTier tier) ? tier.Id : null;
        }

        // Pick a player before filtering items so every nearby party member has the same
        // chance to influence the drop, regardless of who dealt damage or landed the kill.
        internal static BTPlayer SelectLootPlayer(GameNPC mob, GameObject killer, Func<int, int> randomIndex)
        {
            BTPlayer player = GetPlayer(killer);
            if (player?.Group == null)
                return player;

            List<GamePlayer> members = player.Group.GetPlayersInTheGroup();
            int eligibleCount = 0;
            for (int i = 0; i < members.Count; i++)
            {
                if (members[i] is BTPlayer member && member.Realm == player.Realm &&
                    member.ObjectState == GameObject.eObjectState.Active &&
                    member.IsWithinRadius(mob, WorldMgr.MAX_EXPFORKILL_DISTANCE))
                {
                    members[eligibleCount++] = member;
                }
            }

            return eligibleCount == 0 ? null : (BTPlayer)members[randomIndex(eligibleCount - 1)];
        }

        private static BTPlayer GetPlayer(GameObject killer)
        {
            if (killer is BTPlayer player)
                return player;
            if (killer is GameNPC npc && npc.Brain is IControlledBrain controlled)
                return controlled.GetPlayerOwner() as BTPlayer;
            return null;
        }

        private static IReadOnlyDictionary<string, List<DbItemTemplate>> GetCatalog()
        {
            Dictionary<string, List<DbItemTemplate>> catalog = _catalog;
            if (catalog == null)
            {
                Log.Error("Darkness Falls merchant item catalog was not initialized at server startup; recovered item drops are disabled.");
                return EmptyCatalog;
            }

            return catalog;
        }

        private static Dictionary<string, List<DbItemTemplate>> LoadCatalog()
        {
            // Which merchant sells which tier is part of the seal definition, so it is read from
            // there rather than restated here.
            List<DbMob> merchants = GameServer.Database.SelectObjects<DbMob>(
                    DB.Column("Region").IsEqualTo(DarknessFallsSealEnhancementService.DarknessFallsRegionId))
                .Where(mob => DarknessFallsSeals.TryGetTierForMerchantClass(mob.ClassType, out _) && !string.IsNullOrEmpty(mob.ItemsListTemplateID))
                .ToList();
            HashSet<string> listIds = merchants
                .Select(mob => mob.ItemsListTemplateID)
                .ToHashSet(StringComparer.Ordinal);
            Dictionary<string, HashSet<string>> itemToSeals = GameServer.Database
                .SelectObjects<DbMerchantItem>(DB.Column("ItemListID").IsIn(listIds))
                .Join(merchants,
                    row => row.ItemListID, mob => mob.ItemsListTemplateID,
                    (row, mob) => new { row.ItemTemplateID, Seal = GetMerchantSealId(mob.ClassType) })
                .Where(entry => entry.Seal != null)
                .GroupBy(entry => entry.ItemTemplateID)
                .ToDictionary(
                    group => group.Key,
                    group => group.Select(entry => entry.Seal).ToHashSet(StringComparer.Ordinal),
                    StringComparer.Ordinal);
            Dictionary<string, List<DbItemTemplate>> result = DarknessFallsSeals.CanonicalIds
                .ToDictionary(seal => seal, _ => new List<DbItemTemplate>(), StringComparer.Ordinal);
            foreach (DbItemTemplate item in GameServer.Database.SelectObjects<DbItemTemplate>(DB.Column("PackageID").IsEqualTo("darknessfallsmerchants")))
                if (itemToSeals.TryGetValue(item.Id_nb, out HashSet<string> seals))
                    foreach (string seal in seals)
                        result[seal].Add(item);
            return result;
        }
    }
}
