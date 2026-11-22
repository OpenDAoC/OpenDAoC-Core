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
        private static readonly Dictionary<string, BTUIMapMarker[]> ClassTrainerMapMarkerCache = new();
        private static readonly object ClassTrainerMapMarkerCacheLock = new();
        private static readonly Dictionary<int, BTUIMapMarker[]> ServiceMerchantMapMarkerCache = new();
        private static readonly object ServiceMerchantMapMarkerCacheLock = new();
        private static readonly Dictionary<int, BTUIMapMarker[]> ServiceNpcMapMarkerCache = new();
        private static readonly object ServiceNpcMapMarkerCacheLock = new();
        private static readonly Dictionary<int, BTUIMapMarker[]> BindStoneMapMarkerCache = new();
        private static readonly object BindStoneMapMarkerCacheLock = new();
        private static readonly Dictionary<ushort, NamedNpcMapMarkerEntry[]> NamedNpcMapMarkerCache = new();
        private static readonly Dictionary<ushort, List<BTUIMapMarker>> NamedMarkersByZone = new();
        private static readonly object NamedNpcMapMarkerCacheLock = new();
        private static readonly Dictionary<ushort, BTUIMapMarker[]> EmptyLotMapMarkerCache = new();
        private static readonly object EmptyLotMapMarkerCacheLock = new();
        private static readonly Dictionary<int, BTUIMapMarker> KeepMapMarkerTemplateCache = new();
        private static readonly object KeepMapMarkerTemplateCacheLock = new();
        private static readonly Dictionary<int, BTUIMapMarker> SupplyCampMapMarkerTemplateCache = new();
        private static readonly object SupplyCampMapMarkerTemplateCacheLock = new();
        private static readonly Dictionary<int, BTUIMapMarker> ScoutCampMapMarkerTemplateCache = new();
        private static readonly object ScoutCampMapMarkerTemplateCacheLock = new();

        public static void PopulateMapMarkerCaches()
        {
            Dictionary<string, BTUIMapMarker[]> classTrainerMarkers = BuildClassTrainerMapMarkerCache();
            Dictionary<int, BTUIMapMarker[]> serviceMerchantMarkers = BuildServiceMerchantMapMarkerCache();
            Dictionary<int, BTUIMapMarker[]> serviceNpcMarkers = BuildServiceNpcMapMarkerCache();
            Dictionary<int, BTUIMapMarker[]> bindStoneMarkers = BuildBindStoneMapMarkerCache();
            Dictionary<ushort, NamedNpcMapMarkerEntry[]> namedNpcMarkers = BuildNamedNpcMapMarkerCache();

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
                NamedMarkersByZone.Clear();
                foreach (var entry in namedNpcMarkers)
                {
                    NamedNpcMapMarkerCache[entry.Key] = entry.Value;
                    foreach (var named in entry.Value)
                    {
                        if (named.Marker.zoneId is not ushort zoneId) continue;
                        if (!NamedMarkersByZone.TryGetValue(zoneId, out var markers))
                            NamedMarkersByZone.Add(zoneId, markers = new());
                        markers.Add(named.Marker);
                    }
                }
            }

            lock (EmptyLotMapMarkerCacheLock)
            {
                EmptyLotMapMarkerCache.Clear();
            }

            lock (KeepMapMarkerTemplateCacheLock)
            {
                KeepMapMarkerTemplateCache.Clear();
            }

            lock (SupplyCampMapMarkerTemplateCacheLock)
            {
                SupplyCampMapMarkerTemplateCache.Clear();
            }

            lock (ScoutCampMapMarkerTemplateCacheLock)
            {
                ScoutCampMapMarkerTemplateCache.Clear();
            }
        }

        public static List<BTUIMapMarker> GetMapMarkers(BTPlayer player)
        {
            List<BTUIMapMarker> markers = new List<BTUIMapMarker>(128);

            foreach (AbstractGameKeep keep in GameServer.KeepManager.GetFrontierKeeps())
            {
                BTUIMapMarker keepMarker = CreateKeepMapMarker(player, keep);
                if (keepMarker != null)
                {
                    markers.Add(keepMarker);
                }
            }

            BTUIMapMarker gravestoneMarker = GetGravestoneMapMarker(player);
            if (gravestoneMarker != null)
            {
                markers.Add(gravestoneMarker);
            }

            AddClassTrainerMapMarkers(player, markers);
            AddServiceMerchantMapMarkers(player, markers);
            AddServiceNpcMapMarkers(player, markers);
            AddBindStoneMapMarkers(player, markers);
            AddNamedNpcMapMarkers(player, markers);
            AddEmptyLotMapMarkers(player, markers);
            AddSupplyCampMapMarkers(markers);
            AddScoutCampMapMarkers(markers);
            MarkEnemyPolicy.AddMapMarkers(player.Realm, markers);
            markers.AddRange(FrontierPortalService.LocationMapMarkers);
            markers.AddRange(EchoService.Instance.EchoCampMapMarkers);

            return markers;
        }

        public static void SendKeepMapMarkerUpdate(AbstractGameKeep keep)
        {
            if (keep == null)
            {
                return;
            }

            foreach (GamePlayer player in ClientService.Instance.GetPlayers())
            {
                // Only players with a launcher get the marker: do not build one for each bot.
                if (player is not BTPlayer { WebSocket: not null } btPlayer)
                {
                    continue;
                }

                BTUIMapMarker marker = CreateKeepMapMarker(btPlayer, keep);
                if (marker == null)
                {
                    continue;
                }

                btPlayer.WebSocket?.SendUpdateMapObjects(new List<BTUIMapMarker> { marker });
            }
        }

        public static void SendSupplyCampMapMarkerUpdate(GameSupplyCamp camp)
        {
            if (camp == null)
            {
                return;
            }

            BTUIMapMarker markerTemplate = GetSupplyCampMapMarkerTemplate(camp);
            if (markerTemplate == null)
            {
                return;
            }

            BroadcastMapMarkerUpdate(markerTemplate.CloneWithMetadata(CreateSupplyCampMapMarkerMetadata(camp)));
        }

        public static void SendScoutCampMapMarkerUpdate(GameScoutingPost post)
        {
            if (post == null)
            {
                return;
            }

            BTUIMapMarker markerTemplate = GetScoutCampMapMarkerTemplate(post);
            if (markerTemplate == null)
            {
                return;
            }

            BroadcastMapMarkerUpdate(markerTemplate.CloneWithMetadata(CreateScoutCampMapMarkerMetadata(post)));
        }

        /// <summary>
        /// Pushes one marker that looks the same to everyone, so it is built once
        /// rather than per recipient the way player-specific markers have to be.
        /// </summary>
        private static void BroadcastMapMarkerUpdate(BTUIMapMarker marker)
        {
            if (marker == null)
            {
                return;
            }

            List<BTUIMapMarker> payload = new List<BTUIMapMarker> { marker };

            foreach (GamePlayer player in ClientService.Instance.GetPlayers())
            {
                if (player is BTPlayer btPlayer)
                {
                    btPlayer.WebSocket?.SendUpdateMapObjects(payload);
                }
            }
        }

        /// <summary>Pushes markers that only one realm may see to every online player of that realm.</summary>
        public static void SendRealmMapMarkerUpdate(eRealm realm, List<BTUIMapMarker> markers)
        {
            if (markers == null || markers.Count == 0)
            {
                return;
            }

            foreach (GamePlayer player in ClientService.Instance.GetPlayers())
            {
                if (player.Realm == realm && player is BTPlayer btPlayer)
                {
                    btPlayer.WebSocket?.SendUpdateMapObjects(markers);
                }
            }
        }

        public static void SendNamedNpcMapMarkerUpdate(BTPlayer player, GameNPC npc)
        {
            if (player?.WebSocket == null || npc?.CurrentZone == null)
            {
                return;
            }

            if (!npc.IsNamed || npc.Realm != eRealm.None || npc.CurrentRegionID != player.CurrentRegionID)
            {
                return;
            }

            if (!ExplorationProgressService.HasExplored(player, ExplorationProgressService.GetMobExaminedKey(npc)))
            {
                return;
            }

            player.WebSocket.SendUpdateMapObjects(new List<BTUIMapMarker> { CreateNamedNpcMapMarker(npc) });
        }

        private static void AddSupplyCampMapMarkers(List<BTUIMapMarker> markers)
        {
            foreach (GameSupplyCamp camp in SupplyCampService.Instance.GetAllCamps())
            {
                BTUIMapMarker markerTemplate = GetSupplyCampMapMarkerTemplate(camp);
                if (markerTemplate != null)
                {
                    markers.Add(markerTemplate.CloneWithMetadata(CreateSupplyCampMapMarkerMetadata(camp)));
                }
            }
        }

        private static BTUIMapMarker GetKeepMapMarkerTemplate(AbstractGameKeep keep)
        {
            lock (KeepMapMarkerTemplateCacheLock)
            {
                if (KeepMapMarkerTemplateCache.TryGetValue(keep.KeepID, out BTUIMapMarker marker))
                {
                    return marker;
                }
            }

            BTUIMapMarker template = CreateKeepMapMarkerTemplate(keep);
            if (template == null)
            {
                return null;
            }

            lock (KeepMapMarkerTemplateCacheLock)
            {
                KeepMapMarkerTemplateCache[keep.KeepID] = template;
            }

            return template;
        }

        private static BTUIMapMarker CreateKeepMapMarker(BTPlayer player, AbstractGameKeep keep)
        {
            BTUIMapMarker keepTemplate = GetKeepMapMarkerTemplate(keep);
            if (keepTemplate == null)
            {
                return null;
            }

            return keepTemplate.CloneWithMetadata(new KeepMapMarkerMetadata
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
                isExposed = ExposedKeepService.Instance.IsExposed(keep, player.Realm),
                relics = BuildKeepRelicMetadata(keep)
            });
        }

        private static BTUIMapMarker CreateKeepMapMarkerTemplate(AbstractGameKeep keep)
        {
            Zone zone = keep.CurrentZone;
            if (zone == null)
            {
                return null;
            }

            return new BTUIMapMarker()
            {
                id = $"keep_{keep.KeepID}",
                name = keep.Name,
                type = EMapMarkerType.Keep.GetStringValue(),
                x = keep.X - zone.XOffset,
                y = keep.Y - zone.YOffset,
                z = keep.Z,
                zoneId = zone.ID
            };
        }

        private static List<KeepRelicMapMarkerMetadata> BuildKeepRelicMetadata(AbstractGameKeep keep)
        {
            if (!keep.IsRelic || keep.CurrentZone == null)
            {
                return null;
            }

            List<KeepRelicMapMarkerMetadata> keepRelics = new List<KeepRelicMapMarkerMetadata>();
            foreach (var relic in RelicMgr.GetRelics())
            {
                if (relic.CurrentRelicPad?.CurrentZone?.ID != keep.CurrentZone.ID)
                {
                    continue;
                }

                keepRelics.Add(new KeepRelicMapMarkerMetadata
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
                });
            }

            return keepRelics;
        }

        private static void AddScoutCampMapMarkers(List<BTUIMapMarker> markers)
        {
            foreach (GameScoutingPost post in ScoutingPostService.Instance.GetAllPosts())
            {
                BTUIMapMarker markerTemplate = GetScoutCampMapMarkerTemplate(post);
                if (markerTemplate != null)
                {
                    markers.Add(markerTemplate.CloneWithMetadata(CreateScoutCampMapMarkerMetadata(post)));
                }
            }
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
                metadata = new GravestoneMapMarkerMetadata
                {
                    regionId = gravestone.CurrentRegionID,
                    model = gravestone.Model,
                    heading = gravestone.Heading,
                    xpValue = gravestone.XPValue
                }
            };
        }

        private static void AddEmptyLotMapMarkers(BTPlayer player, List<BTUIMapMarker> markers)
        {
            if (player.CurrentRegion?.IsHousing != true)
            {
                return;
            }

            markers.AddRange(GetEmptyLotMapMarkers(player.CurrentRegionID));
        }

        public static void InvalidateEmptyLotMapMarkers(ushort regionId)
        {
            lock (EmptyLotMapMarkerCacheLock)
            {
                EmptyLotMapMarkerCache.Remove(regionId);
            }
        }

        private static BTUIMapMarker[] GetEmptyLotMapMarkers(ushort regionId)
        {
            lock (EmptyLotMapMarkerCacheLock)
            {
                if (EmptyLotMapMarkerCache.TryGetValue(regionId, out BTUIMapMarker[] cachedMarkers))
                {
                    return cachedMarkers;
                }
            }

            BTUIMapMarker[] markers = BuildEmptyLotMapMarkers(regionId);
            lock (EmptyLotMapMarkerCacheLock)
            {
                EmptyLotMapMarkerCache[regionId] = markers;
            }

            return markers;
        }

        private static BTUIMapMarker[] BuildEmptyLotMapMarkers(ushort regionId)
        {
            var houses = DOLDB<DbHouse>.SelectObjects(DB.Column("RegionID").IsEqualTo(regionId));
            if (houses == null || houses.Count == 0)
            {
                return Array.Empty<BTUIMapMarker>();
            }

            List<BTUIMapMarker> markers = new();
            foreach (DbHouse house in houses)
            {
                if (!string.IsNullOrEmpty(house.OwnerID))
                {
                    continue;
                }

                BTUIMapMarker marker = CreateEmptyLotMapMarker(house);
                if (marker != null)
                {
                    markers.Add(marker);
                }
            }

            return markers.ToArray();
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
                metadata = new EmptyLotMapMarkerMetadata
                {
                    houseNumber = house.HouseNumber,
                    regionId = house.RegionID,
                    price = HouseTemplateMgr.GetLotPrice(house)
                }
            };
        }

        private static void AddClassTrainerMapMarkers(BTPlayer player, List<BTUIMapMarker> target)
        {
            string cacheKey = $"{(int)player.Realm}:{player.CharacterClass.ID}";
            AddCachedMapMarkers(ClassTrainerMapMarkerCache, ClassTrainerMapMarkerCacheLock, cacheKey, target);
        }

        private static void AddServiceMerchantMapMarkers(BTPlayer player, List<BTUIMapMarker> target)
        {
            int cacheKey = (int)player.Realm;
            AddCachedMapMarkers(ServiceMerchantMapMarkerCache, ServiceMerchantMapMarkerCacheLock, cacheKey, target);
        }

        private static void AddServiceNpcMapMarkers(BTPlayer player, List<BTUIMapMarker> target)
        {
            int cacheKey = (int)player.Realm;
            AddCachedMapMarkers(ServiceNpcMapMarkerCache, ServiceNpcMapMarkerCacheLock, cacheKey, target);
        }

        private static void AddBindStoneMapMarkers(BTPlayer player, List<BTUIMapMarker> target)
        {
            int cacheKey = (int)player.Realm;
            AddCachedMapMarkers(BindStoneMapMarkerCache, BindStoneMapMarkerCacheLock, cacheKey, target);
        }

        internal static IReadOnlyList<BTUIMapMarker> GetZoneNamedMarkers(ushort zoneId)
        {
            lock (NamedNpcMapMarkerCacheLock)
                return NamedMarkersByZone.TryGetValue(zoneId, out var markers) ? markers : Array.Empty<BTUIMapMarker>();
        }

        private static void AddNamedNpcMapMarkers(BTPlayer player, List<BTUIMapMarker> target)
        {
            ushort cacheKey = player.CurrentRegionID;
            lock (NamedNpcMapMarkerCacheLock)
            {
                if (!NamedNpcMapMarkerCache.TryGetValue(cacheKey, out NamedNpcMapMarkerEntry[] markers))
                {
                    return;
                }

                foreach (NamedNpcMapMarkerEntry entry in markers)
                {
                    if (ExplorationProgressService.HasExplored(player, entry.ExplorationKey)
                        || (entry.Marker.zoneId is ushort zoneId && ExplorationProgressService.HasZoneTome(player, zoneId)))
                    {
                        target.Add(entry.Marker);
                    }
                }
            }
        }

        private static void AddCachedMapMarkers<TKey>(Dictionary<TKey, BTUIMapMarker[]> cache, object cacheLock, TKey cacheKey, List<BTUIMapMarker> target)
        {
            lock (cacheLock)
            {
                if (cache.TryGetValue(cacheKey, out BTUIMapMarker[] markers))
                {
                    target.AddRange(markers);
                }
            }
        }

        private static Dictionary<string, BTUIMapMarker[]> BuildClassTrainerMapMarkerCache()
        {
            var markersByKey = new Dictionary<string, BTUIMapMarker[]>();
            var trainers = new List<GameTrainer>();
            foreach (GameNPC npc in WorldMgr.GetNPCsByType(typeof(GameTrainer)))
            {
                if (npc is GameTrainer trainer && trainer.CurrentZone != null)
                {
                    trainers.Add(trainer);
                }
            }

            foreach (eRealm realm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
            {
                foreach (eCharacterClass characterClass in Enum.GetValues(typeof(eCharacterClass)))
                {
                    if (characterClass == eCharacterClass.Unknown)
                    {
                        continue;
                    }

                    int classId = (int)characterClass;
                    string cacheKey = $"{(int)realm}:{classId}";
                    List<BTUIMapMarker> markers = new();
                    foreach (GameTrainer trainer in trainers)
                    {
                        if (trainer.Realm != eRealm.None && trainer.Realm != realm)
                        {
                            continue;
                        }

                        if (trainer.TrainedClass != eCharacterClass.Unknown && trainer.TrainedClass != characterClass)
                        {
                            continue;
                        }

                        markers.Add(new BTUIMapMarker()
                        {
                            id = $"class_trainer_{trainer.InternalID}",
                            name = trainer.Name,
                            type = EMapMarkerType.ClassTrainer.GetStringValue(),
                            x = trainer.X - trainer.CurrentZone.XOffset,
                            y = trainer.Y - trainer.CurrentZone.YOffset,
                            z = trainer.Z,
                            zoneId = trainer.CurrentZone.ID,
                            objectId = trainer.InternalID,
                            metadata = new ClassTrainerMapMarkerMetadata
                            {
                                classId = classId,
                                className = characterClass.ToString(),
                                guildName = trainer.GuildName
                            }
                        });
                    }

                    markersByKey[cacheKey] = markers.ToArray();
                }
            }

            return markersByKey;
        }

        private static Dictionary<int, BTUIMapMarker[]> BuildServiceMerchantMapMarkerCache()
        {
            var markersByRealm = new Dictionary<int, BTUIMapMarker[]>();

            foreach (eRealm realm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
            {
                var markers = new List<BTUIMapMarker>();

                foreach (GameNPC npc in WorldMgr.GetNPCsByType(typeof(GameMerchant)))
                {
                    if (npc is not GameMerchant merchant)
                    {
                        continue;
                    }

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

                markersByRealm[(int)realm] = markers.ToArray();
            }

            return markersByRealm;
        }

        private static Dictionary<int, BTUIMapMarker[]> BuildServiceNpcMapMarkerCache()
        {
            var markersByRealm = new Dictionary<int, BTUIMapMarker[]>();
            var serviceNpcs = new List<GameNPC>();
            foreach (GameNPC npc in WorldMgr.GetNPCsByType(typeof(GameHealer)))
            {
                if (npc?.CurrentZone != null)
                {
                    serviceNpcs.Add(npc);
                }
            }

            foreach (GameNPC npc in WorldMgr.GetNPCsByType(typeof(Recharger)))
            {
                if (npc?.CurrentZone != null)
                {
                    serviceNpcs.Add(npc);
                }
            }

            foreach (eRealm realm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
            {
                List<BTUIMapMarker> markers = new();
                foreach (GameNPC npc in serviceNpcs)
                {
                    if (npc.Realm != eRealm.None && npc.Realm != realm)
                    {
                        continue;
                    }

                    markers.Add(CreateServiceNpcMapMarker(
                        npc,
                        npc is GameHealer ? EMapMarkerType.Healer : EMapMarkerType.Recharger,
                        npc is GameHealer ? "Healer" : "Recharger"));
                }

                markersByRealm[(int)realm] = markers.ToArray();
            }

            return markersByRealm;
        }

        private static Dictionary<int, BTUIMapMarker[]> BuildBindStoneMapMarkerCache()
        {
            var markersByRealm = new Dictionary<int, BTUIMapMarker[]>();
            IList<DbBindPoint> bindPoints = GameServer.Database.SelectAllObjects<DbBindPoint>();

            foreach (eRealm realm in new[] { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia })
            {
                List<BTUIMapMarker> markers = new();
                foreach (DbBindPoint bindPoint in bindPoints)
                {
                    if (bindPoint.Realm != 0 && bindPoint.Realm != (int)realm)
                    {
                        continue;
                    }

                    BTUIMapMarker marker = CreateBindStoneMapMarker(bindPoint);
                    if (marker != null)
                    {
                        markers.Add(marker);
                    }
                }

                markersByRealm[(int)realm] = markers.ToArray();
            }

            return markersByRealm;
        }

        private static Dictionary<ushort, NamedNpcMapMarkerEntry[]> BuildNamedNpcMapMarkerCache()
        {
            var markersByRegion = new Dictionary<ushort, List<NamedNpcMapMarkerEntry>>();
            foreach (GameNPC npc in NpcMgr.GetNPCs())
            {
                if (npc?.CurrentZone == null || !npc.IsAlive || !npc.IsNamed || npc.Realm != eRealm.None)
                {
                    continue;
                }

                if (!markersByRegion.TryGetValue(npc.CurrentRegionID, out List<NamedNpcMapMarkerEntry> markers))
                {
                    markers = new List<NamedNpcMapMarkerEntry>();
                    markersByRegion[npc.CurrentRegionID] = markers;
                }

                markers.Add(new NamedNpcMapMarkerEntry
                {
                    Marker = CreateNamedNpcMapMarker(npc),
                    ExplorationKey = ExplorationProgressService.GetMobExaminedKey(npc)
                });
            }

            Dictionary<ushort, NamedNpcMapMarkerEntry[]> result = new Dictionary<ushort, NamedNpcMapMarkerEntry[]>();
            foreach (var entry in markersByRegion)
            {
                result[entry.Key] = entry.Value.ToArray();
            }

            return result;
        }

        private sealed class NamedNpcMapMarkerEntry
        {
            public BTUIMapMarker Marker { get; set; }
            public string ExplorationKey { get; set; }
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
                metadata = new ServiceMerchantMapMarkerMetadata
                {
                    serviceType = serviceType,
                    itemCount = itemCount,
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
                metadata = new ServiceNpcMapMarkerMetadata
                {
                    serviceType = serviceType,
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
                metadata = new BindStoneMapMarkerMetadata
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
            GetNamedNpcMarkerPosition(npc, out int markerX, out int markerY, out int markerZ, out Zone markerZone);

            return new BTUIMapMarker()
            {
                id = $"named_npc_{npc.InternalID}",
                name = npc.Name,
                type = EMapMarkerType.Boss.GetStringValue(),
                x = markerX - markerZone.XOffset,
                y = markerY - markerZone.YOffset,
                z = markerZ,
                zoneId = markerZone.ID,
                objectId = npc.InternalID,
                metadata = new NamedNpcMapMarkerMetadata
                {
                    serviceType = "Named NPC",
                    level = npc.Level,
                    realm = (int)npc.Realm,
                    guildName = npc.GuildName
                }
            };
        }

        private static void GetNamedNpcMarkerPosition(GameNPC npc, out int x, out int y, out int z, out Zone zone)
        {
            Point3D spawnPoint = npc.SpawnPoint;
            if (spawnPoint != null && (spawnPoint.X != 0 || spawnPoint.Y != 0))
            {
                Zone spawnZone = WorldMgr.GetRegion(npc.CurrentRegionID)?.GetZone(spawnPoint.X, spawnPoint.Y);
                if (spawnZone != null)
                {
                    x = spawnPoint.X;
                    y = spawnPoint.Y;
                    z = spawnPoint.Z;
                    zone = spawnZone;
                    return;
                }
            }

            x = npc.X;
            y = npc.Y;
            z = npc.Z;
            zone = npc.CurrentZone;
        }

        private static BTUIMapMarker GetSupplyCampMapMarkerTemplate(GameSupplyCamp camp)
        {
            lock (SupplyCampMapMarkerTemplateCacheLock)
            {
                if (SupplyCampMapMarkerTemplateCache.TryGetValue(camp.CampID, out BTUIMapMarker marker))
                {
                    return marker;
                }
            }

            BTUIMapMarker template = CreateSupplyCampMapMarkerTemplate(camp);
            if (template == null)
            {
                return null;
            }

            lock (SupplyCampMapMarkerTemplateCacheLock)
            {
                SupplyCampMapMarkerTemplateCache[camp.CampID] = template;
            }

            return template;
        }

        private static BTUIMapMarker CreateSupplyCampMapMarkerTemplate(GameSupplyCamp camp)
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
                objectId = camp.CampID.ToString()
            };
        }

        private static SupplyCampMapMarkerMetadata CreateSupplyCampMapMarkerMetadata(GameSupplyCamp camp)
        {
            return new SupplyCampMapMarkerMetadata
            {
                campId = camp.CampID,
                realm = (int)camp.Realm,
                originalRealm = (int)camp.OriginalRealm,
                regionId = camp.CurrentRegionID,
                captureRadius = camp.CaptureRadius,
                lastCaptureTime = camp.LastCaptureTime,
                currentSupplies = FrontierResourceStore.GetCampTotal(camp),
                supplyCapacity = FrontierResourceStore.GetCampCapacity(),
                serviceType = "Supply Camp"
            };
        }

        private static BTUIMapMarker GetScoutCampMapMarkerTemplate(GameScoutingPost post)
        {
            lock (ScoutCampMapMarkerTemplateCacheLock)
            {
                if (ScoutCampMapMarkerTemplateCache.TryGetValue(post.PostID, out BTUIMapMarker marker))
                {
                    return marker;
                }
            }

            BTUIMapMarker template = CreateScoutCampMapMarkerTemplate(post);
            if (template == null)
            {
                return null;
            }

            lock (ScoutCampMapMarkerTemplateCacheLock)
            {
                ScoutCampMapMarkerTemplateCache[post.PostID] = template;
            }

            return template;
        }

        private static BTUIMapMarker CreateScoutCampMapMarkerTemplate(GameScoutingPost post)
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
                objectId = post.PostID.ToString()
            };
        }

        private static ScoutCampMapMarkerMetadata CreateScoutCampMapMarkerMetadata(GameScoutingPost post)
        {
            return new ScoutCampMapMarkerMetadata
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
            };
        }
    }

    internal sealed class TownMapMarkerMetadata
    {
        public int townInfluence { get; set; }
    }

    internal sealed class KeepRelicMapMarkerMetadata
    {
        public string id { get; set; }
        public string name { get; set; }
        public string type { get; set; }
        public eRealm originalRealm { get; set; }
        public eRealm ownerRealm { get; set; }
        public eRealm lastRealm { get; set; }
        public bool isMounted { get; set; }
        public string carrierName { get; set; }
        public string padName { get; set; }
        public eRealm? padRealm { get; set; }
        public DateTime lastCaptureDate { get; set; }
    }

    internal sealed class KeepMapMarkerMetadata
    {
        public int keepId { get; set; }
        public int level { get; set; }
        public int baseLevel { get; set; }
        public eRealm originalRealm { get; set; }
        public bool inCombat { get; set; }
        public eRealm realm { get; set; }
        public string guildName { get; set; }
        public string guildId { get; set; }
        public bool isPlayerGuildKeep { get; set; }
        public DateTime capturedTime { get; set; }
        public bool isPortalKeep { get; set; }
        public bool isRelic { get; set; }
        public bool isExposed { get; set; }
        public List<KeepRelicMapMarkerMetadata> relics { get; set; }
    }

    internal sealed class GravestoneMapMarkerMetadata
    {
        public ushort regionId { get; set; }
        public ushort model { get; set; }
        public ushort heading { get; set; }
        public long xpValue { get; set; }
    }

    internal sealed class EmptyLotMapMarkerMetadata
    {
        public int houseNumber { get; set; }
        public int regionId { get; set; }
        public long price { get; set; }
    }

    internal sealed class ClassTrainerMapMarkerMetadata
    {
        public int classId { get; set; }
        public string className { get; set; }
        public string guildName { get; set; }
    }

    internal sealed class ServiceMerchantMapMarkerMetadata
    {
        public string serviceType { get; set; }
        public int itemCount { get; set; }
        public string guildName { get; set; }
    }

    internal sealed class ServiceNpcMapMarkerMetadata
    {
        public string serviceType { get; set; }
        public string guildName { get; set; }
    }

    internal sealed class BindStoneMapMarkerMetadata
    {
        public string serviceType { get; set; }
        public int realm { get; set; }
        public int radius { get; set; }
        public int regionId { get; set; }
    }

    internal sealed class NamedNpcMapMarkerMetadata
    {
        public string serviceType { get; set; }
        public byte level { get; set; }
        public int realm { get; set; }
        public string guildName { get; set; }
    }

    internal sealed class SupplyCampMapMarkerMetadata
    {
        public int campId { get; set; }
        public int realm { get; set; }
        public int originalRealm { get; set; }
        public ushort regionId { get; set; }
        public int captureRadius { get; set; }
        public DateTime lastCaptureTime { get; set; }
        public int currentSupplies { get; set; }
        public int supplyCapacity { get; set; }
        public string serviceType { get; set; }
    }

    internal sealed class ScoutCampMapMarkerMetadata
    {
        public int postId { get; set; }
        public int realm { get; set; }
        public int originalRealm { get; set; }
        public ushort regionId { get; set; }
        public int captureRadius { get; set; }
        public int refreshRadius { get; set; }
        public DateTime lastCaptureTime { get; set; }
        public DateTime lastRefreshTime { get; set; }
        public string serviceType { get; set; }
    }
}
