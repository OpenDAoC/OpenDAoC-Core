using DOL.Database;
using DOL.Events;
using DOL.GS.API;
using DOL.GS.GameEvents;
using DOL.GS.Services;
using DOL.GS.SalvageCalc;
using System;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS.Scripts
{
    //caches db items at serverload, so multiple scripts can use them
    public class StartDbCache
    {
        private static readonly object CacheLock = new();
        private static Dictionary<(int Model, int ItemType), List<int>> ObjectTypesByModelAndItemType = new();
        private static Dictionary<(int Model, int ItemType), DbItemTemplate> ItemTemplateByModelAndItemType = new();
        private static volatile Dictionary<string, DbItemTemplate> ItemsById = new(StringComparer.OrdinalIgnoreCase);
        private static bool ItemLookupsBuilt;
        private static List<DbGuildFinderListing> GuildFinderListings = null;
        private static List<DbGuildFinderApplication> GuildFinderApplications = null;
        private static Dictionary<string, DbGuildFinderListing> GuildFinderListingsByGuildId = new(StringComparer.OrdinalIgnoreCase);
        private static Dictionary<string, DbGuildFinderApplication> GuildFinderApplicationsById = new(StringComparer.OrdinalIgnoreCase);
        private static Dictionary<string, List<DbGuildFinderApplication>> PendingGuildFinderApplicationsByGuildId = new(StringComparer.OrdinalIgnoreCase);
        private static Dictionary<(string GuildId, string CharacterId), DbGuildFinderApplication> PendingGuildFinderApplicationsByGuildAndCharacter = new();

        /// <summary>
        /// Declare a logger for this class.
        /// </summary>
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        //should prob remove this for live? might use a lot of memory
        public static List<DbItemTemplate> Items = null;

        public static List<DbItemTemplate> GetItems()
        {
            EnsureItemCache();
            return Items;
        }

        public static List<int> GetObjectTypesByModelAndItemType(int model, int itemType)
        {
            EnsureItemCache();

            if (ObjectTypesByModelAndItemType.TryGetValue((model, itemType), out List<int> objectTypes))
                return objectTypes.ToList();

            return new List<int>();
        }

        public static DbItemTemplate GetItemTemplate(string idNb)
        {
            if (string.IsNullOrWhiteSpace(idNb))
                return null;

            EnsureItemCache();
            ItemsById.TryGetValue(idNb, out DbItemTemplate item);
            return item;
        }

        // Cold authored-item synchronization. Publish fresh indexes so gameplay readers
        // never observe a Dictionary being mutated by a director reload.
        public static void AddOrUpdateItemTemplates(IReadOnlyList<DbItemTemplate> templates)
        {
            if (templates.Count == 0) return;
            EnsureItemCache();
            lock (CacheLock)
            {
                Dictionary<string, DbItemTemplate> replacements = new(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < templates.Count; i++) replacements[templates[i].Id_nb] = templates[i];
                List<DbItemTemplate> updated = new(Items.Count + replacements.Count);
                for (int i = 0; i < Items.Count; i++)
                {
                    DbItemTemplate item = Items[i];
                    if (item != null && !string.IsNullOrWhiteSpace(item.Id_nb) && replacements.Remove(item.Id_nb, out DbItemTemplate replacement))
                        updated.Add(replacement);
                    else updated.Add(item);
                }
                updated.AddRange(replacements.Values);
                Items = updated;
                RebuildItemLookups();
            }
        }

        public static DbItemTemplate GetItemTemplateByModelAndItemType(int model, int itemType)
        {
            EnsureItemCache();

            if (ItemTemplateByModelAndItemType.TryGetValue((model, itemType), out DbItemTemplate item))
                return item;

            return null;
        }

        public static List<DbGuildFinderListing> GetGuildFinderListings()
        {
            EnsureGuildFinderCache();
            lock (CacheLock)
                return GuildFinderListings.ToList();
        }

        public static DbGuildFinderListing GetGuildFinderListing(string guildId)
        {
            if (string.IsNullOrWhiteSpace(guildId))
                return null;

            EnsureGuildFinderCache();
            lock (CacheLock)
            {
                GuildFinderListingsByGuildId.TryGetValue(guildId, out DbGuildFinderListing listing);
                return listing;
            }
        }

        public static void AddOrUpdateGuildFinderListing(DbGuildFinderListing listing)
        {
            if (listing == null || string.IsNullOrWhiteSpace(listing.GuildId))
                return;

            EnsureGuildFinderCache();
            lock (CacheLock)
            {
                var index = GuildFinderListings.FindIndex(existing => string.Equals(existing.GuildId, listing.GuildId, StringComparison.OrdinalIgnoreCase));
                if (index >= 0)
                    GuildFinderListings[index] = listing;
                else
                    GuildFinderListings.Add(listing);

                GuildFinderListingsByGuildId[listing.GuildId] = listing;
            }
        }

        public static void RemoveGuildFinderListing(string guildId)
        {
            if (string.IsNullOrWhiteSpace(guildId))
                return;

            EnsureGuildFinderCache();
            lock (CacheLock)
            {
                GuildFinderListings.RemoveAll(existing =>
                    string.Equals(existing.GuildId, guildId, StringComparison.OrdinalIgnoreCase));
                GuildFinderListingsByGuildId.Remove(guildId);
            }
        }

        public static DbGuildFinderApplication GetGuildFinderApplication(string applicationId)
        {
            if (string.IsNullOrWhiteSpace(applicationId))
                return null;

            EnsureGuildFinderCache();
            lock (CacheLock)
            {
                GuildFinderApplicationsById.TryGetValue(applicationId, out DbGuildFinderApplication application);
                return application;
            }
        }

        public static List<DbGuildFinderApplication> GetPendingGuildFinderApplications(string guildId)
        {
            if (string.IsNullOrWhiteSpace(guildId))
                return new List<DbGuildFinderApplication>();

            EnsureGuildFinderCache();
            lock (CacheLock)
            {
                return PendingGuildFinderApplicationsByGuildId.TryGetValue(guildId, out List<DbGuildFinderApplication> applications)
                    ? applications.ToList()
                    : new List<DbGuildFinderApplication>();
            }
        }

        public static DbGuildFinderApplication GetPendingGuildFinderApplication(string guildId, string characterId)
        {
            if (string.IsNullOrWhiteSpace(guildId) || string.IsNullOrWhiteSpace(characterId))
                return null;

            EnsureGuildFinderCache();
            lock (CacheLock)
            {
                PendingGuildFinderApplicationsByGuildAndCharacter.TryGetValue(GetGuildApplicationKey(guildId, characterId), out DbGuildFinderApplication application);
                return application;
            }
        }

        public static void AddOrUpdateGuildFinderApplication(DbGuildFinderApplication application)
        {
            if (application == null)
                return;

            EnsureGuildFinderCache();
            lock (CacheLock)
            {
                var index = GuildFinderApplications.FindIndex(existing =>
                    !string.IsNullOrWhiteSpace(application.ObjectId) &&
                    string.Equals(existing.ObjectId, application.ObjectId, StringComparison.OrdinalIgnoreCase));

                if (index < 0)
                {
                    index = GuildFinderApplications.FindIndex(existing =>
                        existing.IsPending &&
                        string.Equals(existing.GuildId, application.GuildId, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(existing.CharacterId, application.CharacterId, StringComparison.OrdinalIgnoreCase));
                }

                if (index >= 0)
                    GuildFinderApplications[index] = application;
                else
                    GuildFinderApplications.Add(application);

                if (!string.IsNullOrWhiteSpace(application.ObjectId))
                    GuildFinderApplicationsById[application.ObjectId] = application;

                RebuildGuildFinderApplicationLookups();
            }
        }

        public static void RemoveGuildFinderApplicationsForGuild(string guildId)
        {
            if (string.IsNullOrWhiteSpace(guildId))
                return;

            EnsureGuildFinderCache();
            lock (CacheLock)
            {
                GuildFinderApplications.RemoveAll(application =>
                    string.Equals(application.GuildId, guildId, StringComparison.OrdinalIgnoreCase));
                RebuildGuildFinderLookups();
            }
        }

        private static void EnsureItemCache()
        {
            if (Items != null)
            {
                if (!ItemLookupsBuilt)
                {
                    lock (CacheLock)
                    {
                        if (!ItemLookupsBuilt)
                            RebuildItemLookups();
                    }
                }

                return;
            }

            lock (CacheLock)
            {
                if (Items != null)
                    return;

                Items = GameServer.Database.SelectAllObjects<DbItemTemplate>().ToList();
                TreasureChestKey.UpgradeTemplates(Items);
                RebuildItemLookups();
            }
        }

        private static void EnsureGuildFinderCache()
        {
            if (GuildFinderListings != null && GuildFinderApplications != null)
                return;

            lock (CacheLock)
            {
                if (GuildFinderListings != null && GuildFinderApplications != null)
                    return;

                GuildFinderListings = GameServer.Database.SelectAllObjects<DbGuildFinderListing>().ToList();
                GuildFinderApplications = GameServer.Database.SelectAllObjects<DbGuildFinderApplication>().ToList();
                RebuildGuildFinderLookups();
            }
        }

        private static void RebuildItemLookups()
        {
            ObjectTypesByModelAndItemType = Items
                .Where(item => item != null && item.Object_Type > 0)
                .GroupBy(item => (item.Model, item.Item_Type))
                .ToDictionary(
                    group => group.Key,
                    group => group
                        .Select(item => item.Object_Type)
                        .Distinct()
                        .ToList());

            ItemTemplateByModelAndItemType = Items
                .Where(item => item != null && item.Model > 0 && item.Item_Type > 0 && item.Object_Type > 0)
                .GroupBy(item => (item.Model, item.Item_Type))
                .ToDictionary(
                    group => group.Key,
                    group => group
                        .OrderBy(item => item.Level)
                        .ThenBy(item => item.Id_nb)
                        .First());

            ItemsById = Items
                .Where(item => item != null && !string.IsNullOrWhiteSpace(item.Id_nb))
                .GroupBy(item => item.Id_nb, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

            ItemLookupsBuilt = true;
            AppInventoryItemDtoCache.InvalidateAll();
        }

        private static void RebuildGuildFinderLookups()
        {
            GuildFinderListingsByGuildId = GuildFinderListings
                .Where(listing => listing != null && !string.IsNullOrWhiteSpace(listing.GuildId))
                .GroupBy(listing => listing.GuildId, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

            GuildFinderApplicationsById = GuildFinderApplications
                .Where(application => application != null && !string.IsNullOrWhiteSpace(application.ObjectId))
                .GroupBy(application => application.ObjectId, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

            RebuildGuildFinderApplicationLookups();
        }

        private static void RebuildGuildFinderApplicationLookups()
        {
            PendingGuildFinderApplicationsByGuildId = GuildFinderApplications
                .Where(application => application != null && application.IsPending && !string.IsNullOrWhiteSpace(application.GuildId))
                .GroupBy(application => application.GuildId, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.OrdinalIgnoreCase);

            PendingGuildFinderApplicationsByGuildAndCharacter = GuildFinderApplications
                .Where(application =>
                    application != null &&
                    application.IsPending &&
                    !string.IsNullOrWhiteSpace(application.GuildId) &&
                    !string.IsNullOrWhiteSpace(application.CharacterId))
                    .GroupBy(application => GetGuildApplicationKey(application.GuildId, application.CharacterId))
                .ToDictionary(group => group.Key, group => group.First());
        }

        private static (string GuildId, string CharacterId) GetGuildApplicationKey(string guildId, string characterId)
        {
            return (guildId.ToUpperInvariant(), characterId.ToUpperInvariant());
        }

        [ScriptLoadedEvent]
        public static async void OnScriptLoaded(DOLEvent e, object sender, EventArgs args)
        {
            RedisManager.InitializeConnection();
            // Update stored resource stack limits before vaults and item caches use the templates.
            KeepReforgeService.EnsureFrontierResourceTemplate(EFrontierResource.AvalonHerbs);
            KeepReforgeService.EnsureFrontierResourceTemplate(EFrontierResource.RunicOre);
            KeepReforgeService.EnsureFrontierResourceTemplate(EFrontierResource.CelticLumber);
            //log.Info("Loading db cache");
            EnsureItemCache();
            EnsureGuildFinderCache();
            DumpCraftingData.StartScript(Items);
            UpdateItemPrices.StartScript(Items);
            TrashlootLootGen.SyncTrashlootPrices(Items);
            ItemSpellTypeCache.Initialize();
            BolsterItemSpells.InitializeThidrankiCaps(Items, SkillBase.GetAllSpells());
            AutoTrinket.WarmCache();
            ItemDatabaseSearch.Initialize(Items);
            GenStaticData.Initialize(Items);
            // Gameplay needs the lookup tables, not the exhaustive diagnostic
            // that constructs a dummy player and discards every item result.
            SalvageCalculator.Init();
            //BrokenItemsGen.StartScript(Items);
        }
    }
}
