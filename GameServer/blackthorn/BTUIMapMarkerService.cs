using System;
using System.Collections.Generic;
using System.Linq;
using Blackthorn.GS;
using DOL.Database;
using DOL.GS.Housing;
using DOL.GS.Keeps;

namespace DOL.GS
{
    public static class BTUIMapMarkerService
    {
        private static readonly List<BTUIMapMarker> StaticMarkers = new()
        {
            new BTUIMapMarker()
            {
                id = $"town_cotswold",
                name = $"Cotswold Village",
                type = EMapMarkerType.Town.GetStringValue(),
                x = 10588,
                y = 28560,
                z = 2280,
                zoneId = 0,
                metadata = new
                {
                    townInfluence = 300
                }
            }
        };

        private static readonly Dictionary<string, List<BTUIMapMarker>> ClassTrainerMapMarkerCache = new();
        private static readonly object ClassTrainerMapMarkerCacheLock = new();
        private static readonly Dictionary<int, List<BTUIMapMarker>> ServiceMerchantMapMarkerCache = new();
        private static readonly object ServiceMerchantMapMarkerCacheLock = new();
        private static readonly Dictionary<int, List<BTUIMapMarker>> ServiceNpcMapMarkerCache = new();
        private static readonly object ServiceNpcMapMarkerCacheLock = new();
        private static readonly Dictionary<int, List<BTUIMapMarker>> BindStoneMapMarkerCache = new();
        private static readonly object BindStoneMapMarkerCacheLock = new();
        private static readonly Dictionary<ushort, List<BTUIMapMarker>> NamedNpcMapMarkerCache = new();
        private static readonly object NamedNpcMapMarkerCacheLock = new();

        public static void PopulateMapMarkerCaches()
        {
            Dictionary<string, List<BTUIMapMarker>> classTrainerMarkers = BuildClassTrainerMapMarkerCache();
            Dictionary<int, List<BTUIMapMarker>> serviceMerchantMarkers = BuildServiceMerchantMapMarkerCache();
            Dictionary<int, List<BTUIMapMarker>> serviceNpcMarkers = BuildServiceNpcMapMarkerCache();
            Dictionary<int, List<BTUIMapMarker>> bindStoneMarkers = BuildBindStoneMapMarkerCache();
            Dictionary<ushort, List<BTUIMapMarker>> namedNpcMarkers = BuildNamedNpcMapMarkerCache();

            lock (ClassTrainerMapMarkerCacheLock)
            {
                ClassTrainerMapMarkerCache.Clear();
                foreach (var entry in classTrainerMarkers)
                {
                    ClassTrainerMapMarkerCache[entry.Key] = entry.Value;
                }
            }

            lock (ServiceMerchantMapMarkerCacheLock)
            {
                ServiceMerchantMapMarkerCache.Clear();
                foreach (var entry in serviceMerchantMarkers)
                {
                    ServiceMerchantMapMarkerCache[entry.Key] = entry.Value;
                }
            }

            lock (ServiceNpcMapMarkerCacheLock)
            {
                ServiceNpcMapMarkerCache.Clear();
                foreach (var entry in serviceNpcMarkers)
                {
                    ServiceNpcMapMarkerCache[entry.Key] = entry.Value;
                }
            }

            lock (BindStoneMapMarkerCacheLock)
            {
                BindStoneMapMarkerCache.Clear();
                foreach (var entry in bindStoneMarkers)
                {
                    BindStoneMapMarkerCache[entry.Key] = entry.Value;
                }
            }

            lock (NamedNpcMapMarkerCacheLock)
            {
                NamedNpcMapMarkerCache.Clear();
                foreach (var entry in namedNpcMarkers)
                {
                    NamedNpcMapMarkerCache[entry.Key] = entry.Value;
                }
            }
        }

        public static List<BTUIMapMarker> GetMapMarkers(BTPlayer player)
        {
            List<BTUIMapMarker> markers = new List<BTUIMapMarker>();

            foreach (AbstractGameKeep keep in GameServer.KeepManager.GetFrontierKeeps())
            {
                if (keep.CurrentZone == null) continue;

                var keepRelics = keep.IsRelic
                    ? RelicMgr.GetRelics()
                        .Where(relic => relic.CurrentRelicPad?.CurrentZone?.ID == keep.CurrentZone.ID)
                        .Select(relic => new
                        {
                            id = relic.InternalID,
                            name = relic.Name,
                            type = relic.RelicType.ToString(),
                            originalRealm = relic.OriginalRealm,
                            ownerRealm = relic.Realm,
                            lastRealm = relic.LastRealm,
                            isMounted = relic.IsMounted,
                            carrierName = relic.CurrentCarrier?.Name,
                            padName = relic.CurrentRelicPad?.Name,
                            padRealm = relic.CurrentRelicPad?.Realm,
                            lastCaptureDate = relic.LastCaptureDate
                        })
                        .ToList()
                    : null;

                markers.Add(new BTUIMapMarker()
                {
                    id = $"keep_{keep.KeepID}",
                    name = keep.Name,
                    type = EMapMarkerType.Keep.GetStringValue(),
                    x = keep.X - keep.CurrentZone.XOffset,
                    y = keep.Y - keep.CurrentZone.YOffset,
                    z = keep.Z,
                    zoneId = keep.CurrentZone.ID,
                    metadata = new
                    {
                        keepId = keep.KeepID,
                        level = keep.Level,
                        baseLevel = keep.BaseLevel,
                        originalRealm = keep.OriginalRealm,
                        inCombat = keep.InCombat,
                        realm = keep.Realm,
                        guildName = keep.Guild?.Name,
                        guildId = keep.Guild?.GuildID,
                        isPlayerGuildKeep = player.Guild != null && keep.Guild?.GuildID == player.Guild.GuildID,
                        capturedTime = keep.CapturedTime,
                        isPortalKeep = keep.IsPortalKeep,
                        isRelic = keep.IsRelic,
                        relics = keepRelics
                    }
                });
            }

            BTUIMapMarker gravestoneMarker = GetGravestoneMapMarker(player);
            if (gravestoneMarker != null)
            {
                markers.Add(gravestoneMarker);
            }

            markers.AddRange(StaticMarkers);
            markers.AddRange(GetClassTrainerMapMarkers(player));
            markers.AddRange(GetServiceMerchantMapMarkers(player));
            markers.AddRange(GetServiceNpcMapMarkers(player));
            markers.AddRange(GetBindStoneMapMarkers(player));
            markers.AddRange(GetNamedNpcMapMarkers(player));
            markers.AddRange(GetEmptyLotMapMarkers(player));
            markers.AddRange(GetSupplyCampMapMarkers());
            markers.AddRange(GetScoutCampMapMarkers());
            markers.AddRange(FrontierPortalService.LocationMapMarkers);
            markers.AddRange(EchoService.Instance.EchoCampMapMarkers);

            return markers;
        }

        private static List<BTUIMapMarker> GetSupplyCampMapMarkers()
        {
            return SupplyCampService.Instance.GetAllCamps()
                .Select(CreateSupplyCampMapMarker)
                .Where(marker => marker != null)
                .ToList();
        }

        private static List<BTUIMapMarker> GetScoutCampMapMarkers()
        {
            return ScoutingPostService.Instance.GetAllPosts()
                .Select(CreateScoutCampMapMarker)
                .Where(marker => marker != null)
                .ToList();
        }

        private static BTUIMapMarker GetGravestoneMapMarker(BTPlayer player)
        {
            GameGravestone gravestone = GravestoneService.GetGravestoneForOwner(player);
            Zone zone = gravestone?.CurrentZone;
            if (gravestone == null || zone == null)
            {
                return null;
            }

            return new BTUIMapMarker()
            {
                id = $"gravestone_{player.InternalID}",
                name = gravestone.Name,
                type = EMapMarkerType.Gravestone.GetStringValue(),
                x = gravestone.X - zone.XOffset,
                y = gravestone.Y - zone.YOffset,
                z = gravestone.Z,
                zoneId = zone.ID,
                objectId = gravestone.InternalID,
                metadata = new
                {
                    regionId = gravestone.CurrentRegionID,
                    model = gravestone.Model,
                    heading = gravestone.Heading,
                    xpValue = gravestone.XPValue
                }
            };
        }

        private static List<BTUIMapMarker> GetEmptyLotMapMarkers(BTPlayer player)
        {
            if (player.CurrentRegion?.IsHousing != true)
            {
                return new List<BTUIMapMarker>();
            }

            var houses = DOLDB<DbHouse>.SelectObjects(DB.Column("RegionID").IsEqualTo(player.CurrentRegionID));
            if (houses == null || houses.Count == 0)
            {
                return new List<BTUIMapMarker>();
            }

            return houses
                .Where(house => string.IsNullOrEmpty(house.OwnerID))
                .Select(CreateEmptyLotMapMarker)
                .Where(marker => marker != null)
                .ToList();
        }

        private static BTUIMapMarker CreateEmptyLotMapMarker(DbHouse house)
        {
            Region region = WorldMgr.GetRegion(house.RegionID);
            Zone zone = region?.GetZone(house.X, house.Y);
            if (zone == null)
            {
                return null;
            }

            return new BTUIMapMarker()
            {
                id = $"empty_lot_{house.RegionID}_{house.HouseNumber}",
                name = $"Empty Lot {house.HouseNumber}",
                type = EMapMarkerType.EmptyLot.GetStringValue(),
                x = house.X - zone.XOffset,
                y = house.Y - zone.YOffset,
                z = house.Z,
                zoneId = zone.ID,
                objectId = house.HouseNumber.ToString(),
                metadata = new
                {
                    houseNumber = house.HouseNumber,
                    regionId = house.RegionID,
                    price = HouseTemplateMgr.GetLotPrice(house)
                }
            };
        }

        private static List<BTUIMapMarker> GetClassTrainerMapMarkers(BTPlayer player)
        {
            string cacheKey = $"{(int)player.Realm}:{player.CharacterClass.ID}";
            lock (ClassTrainerMapMarkerCacheLock)
            {
                if (!ClassTrainerMapMarkerCache.TryGetValue(cacheKey, out List<BTUIMapMarker> markers))
                {
                    return new List<BTUIMapMarker>();
                }

                return markers.ToList();
            }
        }

        private static List<BTUIMapMarker> GetServiceMerchantMapMarkers(BTPlayer player)
        {
            int cacheKey = (int)player.Realm;
            lock (ServiceMerchantMapMarkerCacheLock)
            {
                if (!ServiceMerchantMapMarkerCache.TryGetValue(cacheKey, out List<BTUIMapMarker> markers))
                {
                    return new List<BTUIMapMarker>();
                }

                return markers.ToList();
            }
        }

        private static List<BTUIMapMarker> GetServiceNpcMapMarkers(BTPlayer player)
        {
            int cacheKey = (int)player.Realm;
            lock (ServiceNpcMapMarkerCacheLock)
            {
                if (!ServiceNpcMapMarkerCache.TryGetValue(cacheKey, out List<BTUIMapMarker> markers))
                {
                    return new List<BTUIMapMarker>();
                }

                return markers.ToList();
            }
        }

        private static List<BTUIMapMarker> GetBindStoneMapMarkers(BTPlayer player)
        {
            int cacheKey = (int)player.Realm;
            lock (BindStoneMapMarkerCacheLock)
            {
                if (!BindStoneMapMarkerCache.TryGetValue(cacheKey, out List<BTUIMapMarker> markers))
                {
                    return new List<BTUIMapMarker>();
                }

                return markers.ToList();
            }
        }

        private static List<BTUIMapMarker> GetNamedNpcMapMarkers(BTPlayer player)
        {
            ushort cacheKey = player.CurrentRegionID;
            lock (NamedNpcMapMarkerCacheLock)
            {
                if (!NamedNpcMapMarkerCache.TryGetValue(cacheKey, out List<BTUIMapMarker> markers))
                {
                    return new List<BTUIMapMarker>();
                }

                return markers
                    .Where(marker => ExplorationProgressService.HasExplored(player, ExplorationProgressService.GetMobExaminedKey(WorldMgr.GetNPCByInternalID(marker.objectId))))
                    .ToList();
            }
        }

        private static Dictionary<string, List<BTUIMapMarker>> BuildClassTrainerMapMarkerCache()
        {
            var markersByKey = new Dictionary<string, List<BTUIMapMarker>>();
            var trainers = WorldMgr.GetNPCsByType(typeof(GameTrainer))
                .OfType<GameTrainer>()
                .Where(trainer => trainer.CurrentZone != null)
                .ToList();

            foreach (eRealm realm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
            {
                foreach (eCharacterClass characterClass in Enum.GetValues(typeof(eCharacterClass)).Cast<eCharacterClass>())
                {
                    if (characterClass == eCharacterClass.Unknown)
                    {
                        continue;
                    }

                    int classId = (int)characterClass;
                    string cacheKey = $"{(int)realm}:{classId}";
                    markersByKey[cacheKey] = trainers
                        .Where(trainer => trainer.TrainedClass == eCharacterClass.Unknown || trainer.TrainedClass == characterClass)
                        .Select(trainer => new BTUIMapMarker()
                        {
                            id = $"class_trainer_{trainer.InternalID}",
                            name = trainer.Name,
                            type = EMapMarkerType.ClassTrainer.GetStringValue(),
                            x = trainer.X - trainer.CurrentZone.XOffset,
                            y = trainer.Y - trainer.CurrentZone.YOffset,
                            z = trainer.Z,
                            zoneId = trainer.CurrentZone.ID,
                            objectId = trainer.InternalID,
                            metadata = new
                            {
                                classId,
                                className = characterClass.ToString(),
                                guildName = trainer.GuildName
                            }
                        })
                        .ToList();
                }
            }

            return markersByKey;
        }

        private static Dictionary<int, List<BTUIMapMarker>> BuildServiceMerchantMapMarkerCache()
        {
            var markersByRealm = new Dictionary<int, List<BTUIMapMarker>>();

            foreach (eRealm realm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
            {
                var markers = new List<BTUIMapMarker>();

                foreach (GameMerchant merchant in WorldMgr.GetNPCsByType(typeof(GameMerchant)).OfType<GameMerchant>())
                {
                    if (merchant.CurrentZone == null || merchant.TradeItems == null)
                    {
                        continue;
                    }

                    if (merchant.Realm != eRealm.None && merchant.Realm != realm)
                    {
                        continue;
                    }

                    bool sellsPoison = false;
                    bool sellsAmmo = false;
                    bool sellsDye = false;
                    int poisonCount = 0;
                    int ammoCount = 0;
                    int dyeCount = 0;

                    foreach (MerchantRow row in merchant.TradeItems.GetAllMerchantData())
                    {
                        DbItemTemplate item = row.DbItemTemplate;
                        if (item == null)
                        {
                            continue;
                        }

                        switch ((eObjectType)item.Object_Type)
                        {
                            case eObjectType.Poison:
                                sellsPoison = true;
                                poisonCount++;
                                break;
                            case eObjectType.Arrow:
                            case eObjectType.Bolt:
                                sellsAmmo = true;
                                ammoCount++;
                                break;
                        }

                        if (IsDyeItem(item))
                        {
                            sellsDye = true;
                            dyeCount++;
                        }
                    }

                    if (sellsPoison)
                    {
                        markers.Add(CreateServiceMerchantMapMarker(merchant, EMapMarkerType.PoisonMerchant, "Poison Merchant", poisonCount));
                    }

                    if (sellsAmmo)
                    {
                        markers.Add(CreateServiceMerchantMapMarker(merchant, EMapMarkerType.ArrowMerchant, "Arrow Merchant", ammoCount));
                    }

                    if (sellsDye)
                    {
                        markers.Add(CreateServiceMerchantMapMarker(merchant, EMapMarkerType.DyeMerchant, "Dye Merchant", dyeCount));
                    }
                }

                markersByRealm[(int)realm] = markers;
            }

            return markersByRealm;
        }

        private static Dictionary<int, List<BTUIMapMarker>> BuildServiceNpcMapMarkerCache()
        {
            var markersByRealm = new Dictionary<int, List<BTUIMapMarker>>();
            var serviceNpcs = WorldMgr.GetNPCsByType(typeof(GameHealer))
                .OfType<GameNPC>()
                .Concat(WorldMgr.GetNPCsByType(typeof(Recharger)).OfType<GameNPC>())
                .Where(npc => npc.CurrentZone != null)
                .ToList();

            foreach (eRealm realm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
            {
                markersByRealm[(int)realm] = serviceNpcs
                    .Where(npc => npc.Realm == eRealm.None || npc.Realm == realm)
                    .Select(npc => CreateServiceNpcMapMarker(
                        npc,
                        npc is GameHealer ? EMapMarkerType.Healer : EMapMarkerType.Recharger,
                        npc is GameHealer ? "Healer" : "Recharger"))
                    .ToList();
            }

            return markersByRealm;
        }

        private static Dictionary<int, List<BTUIMapMarker>> BuildBindStoneMapMarkerCache()
        {
            var markersByRealm = new Dictionary<int, List<BTUIMapMarker>>();
            IList<DbBindPoint> bindPoints = GameServer.Database.SelectAllObjects<DbBindPoint>();

            foreach (eRealm realm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
            {
                markersByRealm[(int)realm] = bindPoints
                    .Where(bindPoint => bindPoint.Realm == 0 || bindPoint.Realm == (int)realm)
                    .Select(CreateBindStoneMapMarker)
                    .Where(marker => marker != null)
                    .ToList();
            }

            return markersByRealm;
        }

        private static Dictionary<ushort, List<BTUIMapMarker>> BuildNamedNpcMapMarkerCache()
        {
            var markersByRegion = new Dictionary<ushort, List<BTUIMapMarker>>();
            var namedNpcs = NpcMgr.GetNPCs()
                .Where(npc => npc.CurrentZone != null && npc.IsNamed && npc.Realm == eRealm.None)
                .ToList();

            foreach (IGrouping<ushort, GameNPC> regionNpcs in namedNpcs.GroupBy(npc => npc.CurrentRegionID))
            {
                markersByRegion[regionNpcs.Key] = regionNpcs
                    .Select(CreateNamedNpcMapMarker)
                    .ToList();
            }

            return markersByRegion;
        }

        private static bool IsDyeItem(DbItemTemplate item)
        {
            if (item == null)
            {
                return false;
            }

            string name = item.Name ?? string.Empty;
            string idnb = item.Id_nb ?? string.Empty;
            return name.IndexOf("dye", StringComparison.OrdinalIgnoreCase) >= 0
                || idnb.IndexOf("dye", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static BTUIMapMarker CreateServiceMerchantMapMarker(GameMerchant merchant, EMapMarkerType markerType, string serviceType, int itemCount)
        {
            return new BTUIMapMarker()
            {
                id = $"{markerType.GetStringValue().ToLowerInvariant()}_{merchant.InternalID}",
                name = merchant.Name,
                type = markerType.GetStringValue(),
                x = merchant.X - merchant.CurrentZone.XOffset,
                y = merchant.Y - merchant.CurrentZone.YOffset,
                z = merchant.Z,
                zoneId = merchant.CurrentZone.ID,
                objectId = merchant.InternalID,
                metadata = new
                {
                    serviceType,
                    itemCount,
                    guildName = merchant.GuildName
                }
            };
        }

        private static BTUIMapMarker CreateServiceNpcMapMarker(GameNPC npc, EMapMarkerType markerType, string serviceType)
        {
            return new BTUIMapMarker()
            {
                id = $"{markerType.GetStringValue().ToLowerInvariant()}_{npc.InternalID}",
                name = npc.Name,
                type = markerType.GetStringValue(),
                x = npc.X - npc.CurrentZone.XOffset,
                y = npc.Y - npc.CurrentZone.YOffset,
                z = npc.Z,
                zoneId = npc.CurrentZone.ID,
                objectId = npc.InternalID,
                metadata = new
                {
                    serviceType,
                    guildName = npc.GuildName
                }
            };
        }

        private static BTUIMapMarker CreateBindStoneMapMarker(DbBindPoint bindPoint)
        {
            Region region = WorldMgr.GetRegion((ushort)bindPoint.Region);
            Zone zone = region?.GetZone(bindPoint.X, bindPoint.Y);
            if (zone == null)
            {
                return null;
            }

            return new BTUIMapMarker()
            {
                id = $"bindstone_{bindPoint.Region}_{bindPoint.X}_{bindPoint.Y}_{bindPoint.Z}",
                name = "Bind Stone",
                type = EMapMarkerType.BindStone.GetStringValue(),
                x = bindPoint.X - zone.XOffset,
                y = bindPoint.Y - zone.YOffset,
                z = bindPoint.Z,
                zoneId = zone.ID,
                metadata = new
                {
                    serviceType = "Bind Stone",
                    realm = bindPoint.Realm,
                    radius = bindPoint.Radius,
                    regionId = bindPoint.Region
                }
            };
        }

        private static BTUIMapMarker CreateNamedNpcMapMarker(GameNPC npc)
        {
            return new BTUIMapMarker()
            {
                id = $"named_npc_{npc.InternalID}",
                name = npc.Name,
                type = EMapMarkerType.Boss.GetStringValue(),
                x = npc.X - npc.CurrentZone.XOffset,
                y = npc.Y - npc.CurrentZone.YOffset,
                z = npc.Z,
                zoneId = npc.CurrentZone.ID,
                objectId = npc.InternalID,
                metadata = new
                {
                    serviceType = "Named NPC",
                    level = npc.Level,
                    realm = (int)npc.Realm,
                    guildName = npc.GuildName
                }
            };
        }

        private static BTUIMapMarker CreateSupplyCampMapMarker(GameSupplyCamp camp)
        {
            Zone zone = camp.CurrentZone ?? WorldMgr.GetRegion(camp.CurrentRegionID)?.GetZone(camp.X, camp.Y);
            if (zone == null)
            {
                return null;
            }

            return new BTUIMapMarker()
            {
                id = $"supply_camp_{camp.CampID}",
                name = camp.CampName,
                type = EMapMarkerType.SupplyCamp.GetStringValue(),
                x = camp.X - zone.XOffset,
                y = camp.Y - zone.YOffset,
                z = camp.Z,
                zoneId = zone.ID,
                objectId = camp.CampID.ToString(),
                metadata = new
                {
                    campId = camp.CampID,
                    realm = (int)camp.Realm,
                    originalRealm = (int)camp.OriginalRealm,
                    regionId = camp.CurrentRegionID,
                    currentSupplies = camp.CurrentSupplies,
                    supplyCapacity = camp.SupplyCapacity,
                    supplyGenerationRate = camp.SupplyGenerationRate,
                    captureRadius = camp.CaptureRadius,
                    totalGuardsUnlocked = camp.TotalGuardsUnlocked,
                    lastCaptureTime = camp.LastCaptureTime,
                    serviceType = "Supply Camp"
                }
            };
        }

        private static BTUIMapMarker CreateScoutCampMapMarker(GameScoutingPost post)
        {
            Zone zone = post.CurrentZone ?? WorldMgr.GetRegion(post.CurrentRegionID)?.GetZone(post.X, post.Y);
            if (zone == null)
            {
                return null;
            }

            return new BTUIMapMarker()
            {
                id = $"scout_camp_{post.PostID}",
                name = post.PostName,
                type = EMapMarkerType.ScoutCamp.GetStringValue(),
                x = post.X - zone.XOffset,
                y = post.Y - zone.YOffset,
                z = post.Z,
                zoneId = zone.ID,
                objectId = post.PostID.ToString(),
                metadata = new
                {
                    postId = post.PostID,
                    realm = (int)post.Realm,
                    originalRealm = (int)post.OriginalRealm,
                    regionId = post.CurrentRegionID,
                    captureRadius = post.CaptureRadius,
                    refreshRadius = post.RefreshRadius,
                    lastCaptureTime = post.LastCaptureTime,
                    lastRefreshTime = post.LastRefreshTime,
                    serviceType = "Scout Camp"
                }
            };
        }
    }
}
