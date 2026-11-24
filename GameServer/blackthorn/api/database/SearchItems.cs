using BlackthornLauncher;
using DOL.Database;
using DOL.Events;
using DOL.GS.API;
using DOL.GS.API.Routes;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/db/items/search", "Search the items db")]
    public class SearchDatabaseItems : InGameRouteHandler
    { 
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public override bool RequiresPlayerInGame => false;
       
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSourc)
        {
            await base.HandleRequest(c, taskCompletionSourc);

            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();

            log.Info($"API search db Attempt");

            try
            {
                MarketSearchDto searchDto = JsonConvert.DeserializeObject<MarketSearchDto>(body) ?? new MarketSearchDto();
                string requestedAccountName = searchDto.accountName?.Trim();
                string resolvedAccountName = ResolveRequestedAccountName(requestedAccountName);

                bool hasValidRequestedRealm = HasValidRequestedRealm(searchDto);

                if (Player == null && (string.IsNullOrWhiteSpace(resolvedAccountName) || !hasValidRequestedRealm))
                {
                    await WriteNoPlayerFoundResponse(c);
                    return;
                }

                if (!string.IsNullOrWhiteSpace(requestedAccountName) && string.IsNullOrWhiteSpace(resolvedAccountName))
                {
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "Invalid accountName"
                    });
                    return;
                }

                eRealm effectiveRealm = GetEffectiveRealm(searchDto, Player);
                HashSet<ushort> unlockedZoneIds = GetUnlockedZoneIdsForSearch(accountName: resolvedAccountName);
                // Dug bestiary species are per character, so only an online character adds them.
                HashSet<string> discoveredSpecies = ExplorationProgressService.GetDiscoveredSpecies(player: Player);

                MarketSearch.SearchData searchData = new MarketSearch.SearchData
                {
                    name = searchDto.searchTerm ?? string.Empty,
                    realm = effectiveRealm,
                    slot = 0, // MarketSearchDto doesn't have slot, using default
                    bonus1 = 0,
                    bonus1Value = 0,
                    bonus2 = 0,
                    bonus2Value = 0,
                    bonus3 = 0,
                    bonus3Value = 0,
                    proc = 0,
                    armorType = 0,
                    damageType = 0,
                    levelMin = searchDto.minLevel,
                    levelMax = searchDto.maxLevel,
                    minQual = searchDto.quality > 0 ? searchDto.quality : searchDto.minQuality,
                    priceMin = 0,
                    priceMax = (uint)searchDto.maxPrice,
                    playerCrafted = searchDto.playerCrafted ? (byte)1 : (byte)0,
                    visual = 0,
                    page = (byte)searchDto.page,
                    clientVersion = string.Empty,

                    btObjectType = searchDto.objectType,
                    btItemType = searchDto.itemType,
                    btMinUtility = searchDto.minUtility,

                    btBonus1Type = searchDto.btBonus1,
                    btBonus1Value = searchDto.btBonus1Value,

                    btBonus2Type = searchDto.btBonus2,
                    btBonus2Value = searchDto.btBonus2Value,

                    btBonus3Type = searchDto.btBonus3,
                    btBonus3Value = searchDto.btBonus3Value,
                    btUsableOnly = searchDto.useableOnly,
                    btHandFilter = searchDto.handFilter,
                    btUseableInLeftHandOnly = searchDto.useableInLeftHandOnly,
                    btDamageType = searchDto.typeDamage,
                    btZoneId = searchDto.zoneId,
                    unlockedItems = searchDto.unlockedItems,

                    btChargeType = searchDto.btChargeType,
                    btProcType = searchDto.btProcType,
                    characterClass = searchDto.characterClass
                };

                if (Player != null && SpellCrafting.HasMobDropVisibilityBonus(Player))
                    searchData.btUsableOnly = true;

                bool filterUnlockedItemsOffline = Player == null && searchData.unlockedItems;
                if (Player == null)
                {
                    searchData.unlockedItems = false;
                    searchData.btUsableOnly = false;
                }

                // Use MarketSearch.FindItems to get filtered results
                ItemDatabaseSearch search = new ItemDatabaseSearch(Player);
                const int maxPageSize = 100;
                int toSkip = (searchDto.page - 1) * maxPageSize;
                var query = search.FindItems(Player, searchData);

                if (filterUnlockedItemsOffline)
                {
                    query = query.Where(item => item.IsUnlocked(unlockedZoneIds));
                }

                IEnumerable<ItemDatabaseItem> sortedQuery;

                string sortCol = (!string.IsNullOrEmpty(searchDto.sortBy) ? searchDto.sortBy : "level").ToLower();
                bool asc = (searchDto.sortByDirection ?? "").ToLower() == "asc";

                switch (sortCol)
                {
                    case "name":
                        sortedQuery = asc ? query.OrderBy(a => a.Name) : query.OrderByDescending(a => a.Name);
                        break;
                    case "level":
                    case "utility":
                        sortedQuery = asc ? query.OrderBy(a => a.Level) : query.OrderByDescending(a => a.Level);
                        break;
                    case "zone":
                        sortedQuery = asc
                            ? query.OrderBy(a => a.MobsThatDrop.FirstOrDefault()?.ZoneName)
                            : query.OrderByDescending(a => a.MobsThatDrop.FirstOrDefault()?.ZoneName);
                        break;
                    case "monster":
                        sortedQuery = asc
                            ? query.OrderBy(a => a.MobsThatDrop.FirstOrDefault()?.Name ?? a.QuestRewards.FirstOrDefault()?.QuestName)
                            : query.OrderByDescending(a => a.MobsThatDrop.FirstOrDefault()?.Name ?? a.QuestRewards.FirstOrDefault()?.QuestName);
                        break;
                    default:
                        sortedQuery = query.OrderByDescending(a => a.Level);
                        break;
                }

                List<ItemDatabaseItem> result = sortedQuery.Skip(toSkip).Take(maxPageSize).ToList();


                 
                 //List<ItemDatabaseItem> result = dbItems.OrderByDescending(a => a.Level).Skip(toSkip).Take(maxPageSize).ToList();

           
                var appItems = result
                    .Select(item => Player != null ? new AppInventoryItem(template: item, unlockedZoneIds: unlockedZoneIds, discoveredSpecies: discoveredSpecies) : new AppInventoryItem(item))
                    .ToList();

                if (Player != null)
                {
        //            Player.TempProperties.SetProperty("DB_ITEMS_SEARCH_RESULTS", result);
                }
                
                log.Info($"Got {appItems.Count} items for search db");

                List<object> zoneData = new List<object>();

                Stopwatch watch = Stopwatch.StartNew();
                foreach (var zone in WorldMgr.GetAllRegions().SelectMany(r => r.Zones).Distinct().OrderBy(a => a.Description))
                {
                    if (!BTUtils.IsRegionInGame(zone.ZoneRegion.ID)) continue;
                    if (!zone.InGame) continue;
                    if (zone.ZoneRegion.IsHousing) continue;

                    eRealm zoneRealm = zone.Realm;
                    if (zone.ZoneRegion.ID >= 245 && zone.ZoneRegion.ID <= 249)
                    {
                        zoneRealm = eRealm.None;
                    }

                    // Tome unlocks are account-wide, including enemy and shared PvP zones.
                    if (zoneRealm == eRealm.None || zoneRealm == effectiveRealm || unlockedZoneIds.Contains(zone.ID))
                    {
                        zoneData.Add(new
                        {
                            id = zone.ID,
                            name = zone.Description,
                            realm = (byte)zoneRealm,
                            unlocked = unlockedZoneIds.Contains(zone.ID)
                        });
                    }
                }
                watch.Stop();
                log.Info($"ItemDb zoneWatch took {watch.ElapsedMilliseconds} ms for {zoneData.Count} zones");
                await c.Response.WriteAsJsonAsync(new
                {
                    success = true,
                    items = appItems,
                    zoneData
                });
                }
                catch (Exception ex)
            {
                log.Error($"Item db search failed. body: {body}", ex);
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    items = new List<AppInventoryItem>()
                });
            }
        }

        private static eRealm GetEffectiveRealm(MarketSearchDto searchDto, BTPlayer player)
        {
            if (HasValidRequestedRealm(searchDto))
            {
                int requestedRealmValue = searchDto.realm.Value;
                return (eRealm)(byte)requestedRealmValue;
            }

            return player?.Realm ?? eRealm.None;
        }

        private static bool HasValidRequestedRealm(MarketSearchDto searchDto)
        {
            if (searchDto?.realm == null)
                return false;

            int requestedRealmValue = searchDto.realm.Value;
            return requestedRealmValue >= (int)eRealm._FirstPlayerRealm
                && requestedRealmValue <= (int)eRealm._LastPlayerRealm;
        }

        private string ResolveRequestedAccountName(string requestedAccountName)
        {
            string authenticatedAccountName = Player?.Client?.Account?.Name ?? AccountName;
            string normalizedAuthenticated = authenticatedAccountName?.Trim();
            string normalizedRequested = requestedAccountName?.Trim();

            if (string.IsNullOrWhiteSpace(normalizedAuthenticated))
                return null;

            if (string.IsNullOrWhiteSpace(normalizedRequested))
                return normalizedAuthenticated;

            if (!string.Equals(normalizedAuthenticated, normalizedRequested, StringComparison.OrdinalIgnoreCase))
                return null;

            return normalizedAuthenticated;
        }

        private HashSet<ushort> GetUnlockedZoneIdsForSearch(string accountName)
        {
            if (Player?.ExploreList != null)
                return ExplorationProgressService.GetUnlockedZoneTomeIds(player: Player);

            if (string.IsNullOrWhiteSpace(accountName))
                return new HashSet<ushort>();

            return ExplorationProgressService.GetUnlockedZoneTomeIds(exploredKeys: ExplorationStorageService.LoadForAccount(accountName: accountName));
        }

        private async Task WriteNoPlayerFoundResponse(HttpContext c)
        {
            var characters = BTCache.GetOrUpdate<List<AccountCharacterDto>>(AccountName + "_characters", () =>
            {
                return DOLDB<DbCoreCharacter>.SelectObjects(DB.Column("AccountName").IsEqualTo(AccountName))
                    .OrderBy(a => a.LastPlayed)
                    .Select(character => new AccountCharacterDto()
                    {
                        id = character.ObjectId,
                        name = character.Name,
                        level = character.Level,
                        realm = character.Realm,
                        classId = character.Class
                    }).ToList();

            }, 600);

            await c.Response.WriteAsJsonAsync(new
            {
                success = false,
                isValid = true,
                allCharactersInfo = characters,
                error = "no player found"
            });
        }
    }
}
