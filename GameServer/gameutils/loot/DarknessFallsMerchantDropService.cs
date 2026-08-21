using System;
using System.Collections.Generic;
using System.Linq;
using DOL.AI.Brain;
using DOL.Database;

namespace DOL.GS
{
    public sealed class DarknessFallsMerchantDrop : DbItemUnique
    {
        public DarknessFallsMerchantDrop(DbItemTemplate template, int merchantLevel) : base(template)
        {
            MerchantLevel = merchantLevel;
        }

        public int MerchantLevel { get; }
    }

    public static class DarknessFallsMerchantDropService
    {
        public const int DropChancePercent = 5;
        public const string RecoveredItemPrefix = "Recovered ";
        private static readonly object CatalogLock = new();
        private static Dictionary<string, List<DbItemTemplate>> _catalog;

        public static void TryAddDrop(List<DbItemTemplate> loot, GameNPC mob, GameObject killer)
        {
            if (loot == null || mob?.CurrentRegionID != DarknessFallsSealEnhancementService.DarknessFallsRegionId)
                return;

            BTPlayer player = GetPlayer(killer);
            if (player == null)
                return;
            HashSet<string> potentialSealIds = GetPotentialSealIds(mob);
            if (potentialSealIds.Count == 0 || !Util.Chance(DropChancePercent))
                return;

            IReadOnlyDictionary<string, List<DbItemTemplate>> catalog = GetCatalog();
            DbItemTemplate selected = SelectDrop(potentialSealIds, player, catalog, max => Util.Random(max));
            if (selected == null)
                return;

            string selectedSeal = potentialSealIds.First(seal =>
                catalog.TryGetValue(seal, out List<DbItemTemplate> items) &&
                items.Any(item => item.Id_nb == selected.Id_nb));
            loot.Add(CreateDrop(selected, player.Level, selectedSeal));
        }

        public static DarknessFallsMerchantDrop CreateDrop(DbItemTemplate merchantItem, int playerLevel)
            => CreateDrop(merchantItem, playerLevel, null);

        public static DarknessFallsMerchantDrop CreateDrop(DbItemTemplate merchantItem, int playerLevel, string sealId)
        {
            int merchantLevel = merchantItem.Level;
            int minimumLevel = GetStartingLevelFloor(sealId);
            DarknessFallsMerchantDrop drop = new(merchantItem, merchantLevel)
            {
                Level = Math.Min(Math.Max(playerLevel, minimumLevel), merchantLevel),
                Name = RecoveredItemPrefix + merchantItem.Name,
                AllowAdd = true
            };
            ApplyLevelScaledBonuses(drop, merchantItem, drop.Level, merchantLevel);
            return drop;
        }

        public static int GetStartingLevelFloor(string sealId) => sealId switch
        {
            "EmeraldSeal" => 20,
            "SapphireSeal" => 30,
            "DiamondSeal" => 40,
            _ => 0
        };

        public static int ScaleValue(int value, int currentLevel, int merchantLevel)
        {
            if (value == 0 || merchantLevel <= 0 || currentLevel >= merchantLevel)
                return value;

            double scaled = value * Math.Max(0, currentLevel) / (double)merchantLevel;
            return value > 0 ? (int)Math.Ceiling(scaled) : (int)Math.Floor(scaled);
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

            DbItemTemplate merchantItem = GetCatalog().Values
                .SelectMany(items => items)
                .FirstOrDefault(candidate => candidate.Id_nb == item.Id_nb);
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

            return SelectDrop(potentialSealIds, catalog, item => BTUtils.IsItemGoodForPlayer(player, item), randomIndex);
        }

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
                .Where(isSuitable)
                .DistinctBy(item => item.Id_nb)
                .ToList();
            return candidates.Count == 0 ? null : candidates[randomIndex(candidates.Count - 1)];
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

        public static void AddPotentialSeals(ISet<string> seals, IEnumerable<string> itemIds)
        {
            if (seals == null || itemIds == null)
                return;

            foreach (string itemId in itemIds)
                if (IsSeal(itemId))
                    seals.Add(itemId);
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
                delve.Add("A crafter can enhance this item. Once enhanced, qualifying kills anywhere increase its level, bonuses, and proc strength.");
            else if (item.Level < merchantLevel)
                delve.Add("Qualifying kills anywhere increase its level, bonuses, and proc strength. Values are rounded up at each level.");
            else
                delve.Add("This item has reached its full merchant-level bonuses and proc strength.");
            delve.Add(" ");
        }

        private static bool IsSeal(string id) =>
            id is "EmeraldSeal" or "SapphireSeal" or "DiamondSeal";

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
            if (_catalog != null)
                return _catalog;
            lock (CatalogLock)
            {
                _catalog ??= LoadCatalog();
                return _catalog;
            }
        }

        private static Dictionary<string, List<DbItemTemplate>> LoadCatalog()
        {
            Dictionary<string, string> classToSeal = new(StringComparer.Ordinal)
            {
                ["DOL.GS.GameEmeraldSealsMerchant"] = "EmeraldSeal",
                ["DOL.GS.GameSapphireSealsMerchant"] = "SapphireSeal",
                ["DOL.GS.GameDiamondSealsMerchant"] = "DiamondSeal"
            };
            List<DbMob> merchants = GameServer.Database.SelectObjects<DbMob>(
                    DB.Column("Region").IsEqualTo(DarknessFallsSealEnhancementService.DarknessFallsRegionId))
                .Where(mob => classToSeal.ContainsKey(mob.ClassType) && !string.IsNullOrEmpty(mob.ItemsListTemplateID))
                .ToList();
            HashSet<string> listIds = merchants
                .Where(mob => classToSeal.ContainsKey(mob.ClassType) && !string.IsNullOrEmpty(mob.ItemsListTemplateID))
                .Select(mob => mob.ItemsListTemplateID)
                .ToHashSet(StringComparer.Ordinal);
            Dictionary<string, HashSet<string>> itemToSeals = GameServer.Database.SelectAllObjects<DbMerchantItem>()
                .Where(row => listIds.Contains(row.ItemListID))
                .Join(merchants,
                    row => row.ItemListID, mob => mob.ItemsListTemplateID,
                    (row, mob) => new { row.ItemTemplateID, Seal = classToSeal.GetValueOrDefault(mob.ClassType) })
                .Where(entry => entry.Seal != null)
                .GroupBy(entry => entry.ItemTemplateID)
                .ToDictionary(
                    group => group.Key,
                    group => group.Select(entry => entry.Seal).ToHashSet(StringComparer.Ordinal),
                    StringComparer.Ordinal);
            Dictionary<string, List<DbItemTemplate>> result = classToSeal.Values
                .ToDictionary(seal => seal, _ => new List<DbItemTemplate>(), StringComparer.Ordinal);
            foreach (DbItemTemplate item in GameServer.Database.SelectObjects<DbItemTemplate>(DB.Column("PackageID").IsEqualTo("darknessfallsmerchants")))
                if (itemToSeals.TryGetValue(item.Id_nb, out HashSet<string> seals))
                    foreach (string seal in seals)
                        result[seal].Add(item);
            return result;
        }
    }
}
