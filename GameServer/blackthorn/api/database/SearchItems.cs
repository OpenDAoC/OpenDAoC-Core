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

       
        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSourc)
        {
            await base.HandleRequest(c, taskCompletionSourc);
            if (Player == null)
            {
                return;
            }

            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();

            log.Info($"API search db Attempt");

            try
            {
                MarketSearchDto searchDto = JsonConvert.DeserializeObject<MarketSearchDto>(body) ?? new MarketSearchDto();
                eRealm effectiveRealm = GetEffectiveRealm(searchDto, Player);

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
                    minQual = searchDto.quality,
                    priceMin = 0,
                    priceMax = (uint)searchDto.maxPrice,
                    playerCrafted = 0,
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
                    btProcType = searchDto.btProcType

                };

                if (SpellCrafting.HasMobDropVisibilityBonus(Player))
                    searchData.btUsableOnly = true;

                // Use MarketSearch.FindItems to get filtered results
                ItemDatabaseSearch search = new ItemDatabaseSearch(Player);
                const int maxPageSize = 100;
                int toSkip = (searchDto.page - 1) * maxPageSize;
                var query = search.FindItems(Player, searchData);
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
                            ? query.OrderBy(a => a.MobsThatDrop.FirstOrDefault()?.Name)
                            : query.OrderByDescending(a => a.MobsThatDrop.FirstOrDefault()?.Name);
                        break;
                    default:
                        sortedQuery = query.OrderByDescending(a => a.Level);
                        break;
                }

                List<ItemDatabaseItem> result = sortedQuery.Skip(toSkip).Take(maxPageSize).ToList();


                 
                 //List<ItemDatabaseItem> result = dbItems.OrderByDescending(a => a.Level).Skip(toSkip).Take(maxPageSize).ToList();

           
                var appItems = result.Select(A => new AppInventoryItem(A, Player)).ToList();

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

                    if (zoneRealm == eRealm.None || zoneRealm == effectiveRealm)
                    {
                        string zoneKey = $"zonedb_{zone.ID.ToString()}";
                        zoneData.Add(new
                        {
                            id = zone.ID,
                            name = zone.Description,
                            realm = (byte)zoneRealm,
                            unlocked = Player.ExploreList.Contains(zoneKey)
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
            if (searchDto?.realm != null)
            {
                int requestedRealmValue = searchDto.realm.Value;
                if (requestedRealmValue >= (int)eRealm._FirstPlayerRealm
                    && requestedRealmValue <= (int)eRealm._LastPlayerRealm)
                {
                    return (eRealm)(byte)requestedRealmValue;
                }
            }

            return player?.Realm ?? eRealm.None;
        }
    }
}
