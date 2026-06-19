using System;
using System.Collections.Generic;
using System.Linq;
using Blackthorn.GS;
using DOL.Database;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    public static class ExplorationProgressService
    {
        public const string MobExaminedType = "mobexamine";
        public const string NpcSeenType = "npcnear";
        public const string NamedTomeType = "namedzonetome";
        private const string AlbionFallbackRedeemerId = "85b3468b-5b92-4c69-80fa-790bf0ae3d22";
        private const string MidgardFallbackRedeemerId = "6d2f9921-babf-47b4-958d-a7665f1c745d";
        private const string HiberniaFallbackRedeemerId = "83399ca6-2b90-47e0-aceb-cf271c450cab";

        private static readonly object TomeRedeemerCacheLock = new();
        private static readonly Dictionary<ushort, GameNPC> TomeRedeemerByZoneId = new();

        public sealed class TomeRedeemerInfo
        {
            public string objectId { get; set; }
            public string name { get; set; }
            public ushort zoneId { get; set; }
            public string zoneName { get; set; }
            public int x { get; set; }
            public int y { get; set; }
            public int z { get; set; }
        }

        public sealed class NamedTomeStatus
        {
            public string status { get; set; }
            public string tomeName { get; set; }
            public int current { get; set; }
            public int max { get; set; }
            public TomeRedeemerInfo redeemer { get; set; }
        }

        public static string GetMobExaminedKey(GameNPC npc) => npc == null ? null : $"mobexamine_{npc.InternalID}";
        public static string GetNpcSeenKey(GameObject npc) => npc == null ? null : $"npcnear_{npc.InternalID}";
        public static string GetNamedTomeKey(ushort zoneId) => $"namedzonetome_{zoneId}";

        public static bool HasExplored(BTPlayer player, string key)
        {
            return player != null && !string.IsNullOrWhiteSpace(key) && player.ExploreList?.Contains(key) == true;
        }

        public static bool MarkExplored(BTPlayer player, string key, string type, bool accountWide = false)
        {
            if (player == null || string.IsNullOrWhiteSpace(key))
            {
                return false;
            }

            player.ExploreList ??= new HashSet<string>();
            if (player.ExploreList.Contains(key))
            {
                return false;
            }

            var dbEntity = new DBPlayerExplored
            {
                PlayerID = player.DBCharacter.ObjectId,
                EntityID = key,
                Type = type,
                Date = DateTime.UtcNow,
                Dirty = true
            };

            if (accountWide)
            {
                dbEntity.AccountName = player.DBCharacter.AccountName;
            }

            GameServer.Database.AddObject(dbEntity);
            player.ExploreList.Add(key);
            return true;
        }

        public static void MarkNpcSeenIfClose(BTPlayer player, GameObject npc, int range = 6000)
        {
            if (player == null || npc == null || npc.CurrentRegionID != player.CurrentRegionID)
            {
                return;
            }

            if (player.IsWithinRadius(npc, range) || npc.GetDistanceTo(player) <= range)
            {
                MarkExplored(player, GetNpcSeenKey(npc), NpcSeenType);
            }
        }

        public static void MarkMobExamined(GamePlayer player, GameNPC npc)
        {
            if (player is not BTPlayer btPlayer || npc == null || npc.Realm != eRealm.None)
            {
                return;
            }

            if (MarkExplored(btPlayer, GetMobExaminedKey(npc), MobExaminedType))
            {
                btPlayer.WebSocket?.SendPlayerInfo();
            }
        }

        public static (int current, int max) GetNamedProgress(BTPlayer player, ushort zoneId)
        {
            var named = GetNamedMobsForZone(zoneId);
            int killed = player == null
                ? 0
                : named.Select(npc => npc.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count(player.HasPlayerKilledMob);

            return (killed, named.Select(npc => npc.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        }

        public static GameNPC GetFirstUnkilledNamed(BTPlayer player, ushort zoneId)
        {
            if (player == null)
            {
                return null;
            }

            return GetNamedMobsForZone(zoneId)
                .GroupBy(npc => npc.Name, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.OrderBy(npc => npc.InternalID).First())
                .OrderBy(npc => npc.Name)
                .FirstOrDefault(npc => !player.HasPlayerKilledMob(npc.Name));
        }

        public static void SendNamedZoneTomeProgress(BTPlayer player, ushort zoneId)
        {
            Zone zone = WorldMgr.GetZone(zoneId);
            if (player == null || zone == null)
            {
                return;
            }

            var progress = GetNamedProgress(player, zoneId);
            if (progress.max <= 0)
            {
                return;
            }

            if (progress.current >= progress.max)
            {
                if (HasExplored(player, GetNamedTomeKey(zoneId)))
                {
                    player.Out.SendMessage($"Tome of {zone.Description} progress: {progress.current}/{progress.max}. You have already claimed this Tome.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    return;
                }

                TomeRedeemerInfo redeemer = CreateRedeemerInfo(GetNamedTomeRedeemer(zoneId));
                if (redeemer != null)
                {
                    player.Out.SendMessage($"Tome of {zone.Description} progress: {progress.current}/{progress.max}. Speak to {redeemer.name} in {redeemer.zoneName} to claim it.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    player.Out.SendMessage($"Tome of {zone.Description} ready: {redeemer.name} awaits in {redeemer.zoneName}.", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                    return;
                }

                player.Out.SendMessage($"Tome of {zone.Description} progress: {progress.current}/{progress.max}. You have earned this Tome, but no redeemer is configured.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return;
            }

            player.Out.SendMessage($"Tome of {zone.Description} progress: {progress.current}/{progress.max}. Kill every named creature in this zone to earn its Tome.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }

        public static void TryGrantNamedZoneTome(BTPlayer player, GameNPC killedNamed)
        {
            Zone zone = killedNamed?.CurrentZone;
            if (player == null || zone == null || killedNamed?.IsNamed != true || killedNamed.Realm != eRealm.None)
            {
                return;
            }

            SendNamedZoneTomeProgress(player, zone.ID);
        }

        public static bool TryRedeemNamedZoneTome(BTPlayer player, GameNPC redeemer)
        {
            if (player == null || redeemer == null)
            {
                return false;
            }

            List<ushort> readyZoneIds = GetRedeemableZoneIdsForRedeemer(player, redeemer);
            if (readyZoneIds.Count == 0)
            {
                ushort? nearestZoneId = GetNearestTomeZoneIdForRedeemer(redeemer);
                if (nearestZoneId.HasValue)
                {
                    Zone nearestZone = WorldMgr.GetZone(nearestZoneId.Value);
                    var progress = GetNamedProgress(player, nearestZoneId.Value);
                    if (nearestZone != null && progress.max > 0 && !HasExplored(player, GetNamedTomeKey(nearestZoneId.Value)))
                    {
                        redeemer.SayTo(player, $"You have defeated {progress.current}/{progress.max} named creatures for the Tome of {nearestZone.Description}.");
                    }
                }
                return false;
            }

            bool redeemedAny = false;
            foreach (ushort zoneId in readyZoneIds)
            {
                redeemedAny |= RedeemNamedZoneTome(player, redeemer, zoneId);
            }

            return redeemedAny;
        }

        public static NamedTomeStatus GetNamedTomeStatus(BTPlayer player, ushort zoneId)
        {
            Zone zone = WorldMgr.GetZone(zoneId);
            var progress = GetNamedProgress(player, zoneId);
            bool redeemed = HasExplored(player, GetNamedTomeKey(zoneId));
            bool ready = progress.max > 0 && progress.current >= progress.max;

            return new NamedTomeStatus
            {
                status = progress.max <= 0 ? "unavailable" : redeemed ? "redeemed" : ready ? "ready" : "incomplete",
                tomeName = $"Tome of {zone?.Description ?? "This Zone"}",
                current = progress.current,
                max = progress.max,
                redeemer = CreateRedeemerInfo(GetNamedTomeRedeemer(zoneId))
            };
        }

        private static bool RedeemNamedZoneTome(BTPlayer player, GameNPC redeemer, ushort zoneId)
        {
            Zone zone = WorldMgr.GetZone(zoneId);
            if (zone == null)
            {
                return false;
            }

            var progress = GetNamedProgress(player, zoneId);
            if (progress.max <= 0 || progress.current < progress.max)
            {
                redeemer.SayTo(player, $"You have defeated {progress.current}/{progress.max} named creatures for the Tome of {zone.Description}.");
                return false;
            }

            string rewardKey = GetNamedTomeKey(zoneId);
            if (HasExplored(player, rewardKey))
            {
                redeemer.SayTo(player, $"You have already claimed the Tome of {zone.Description}.");
                return false;
            }

            DbItemTemplate template = GameServer.Database.FindObjectByKey<DbItemTemplate>($"zonetome_{zone.ID}");
            if (template == null)
            {
                redeemer.SayTo(player, $"You have mastered the named threats of {zone.Description}, but its Tome is missing.");
                return false;
            }

            if (!MarkExplored(player, rewardKey, NamedTomeType))
            {
                return false;
            }

            GameInventoryItem tome = GameInventoryItem.Create(template);
            if (player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, tome))
            {
                redeemer.SayTo(player, $"Your record is complete. Take the {template.Name}.");
                player.Out.SendMessage($"You receive {template.Name}.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage($"Zone Tome claimed: {template.Name}", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
                player.Out.SendInventoryItemsUpdate(new[] { tome });
            }
            else
            {
                player.CreateItemOnTheGround(tome);
                player.Out.SendMessage($"Your pack is full, so the {template.Name} falls at your feet.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
            }

            player.WebSocket?.SendPlayerInfo();
            return true;
        }

        public static bool HasExaminedNamed(BTPlayer player, GameNPC npc)
        {
            return HasExplored(player, GetMobExaminedKey(npc));
        }

        public static bool HasExaminedMonsterInPolygon(BTPlayer player, ushort zoneId, int zoneX, int zoneY)
        {
            if (player == null)
            {
                return false;
            }

            IReadOnlyList<GameNPC> mobs = GetExplorationPolygons.GetHostileMobsInPolygon(zoneId, zoneX, zoneY);
            return mobs.Any(mob => HasExplored(player, GetMobExaminedKey(mob)));
        }

        private static List<GameNPC> GetNamedMobsForZone(ushort zoneId)
        {
            Zone zone = WorldMgr.GetZone(zoneId);
            if (zone == null)
            {
                return new List<GameNPC>();
            }

            return zone.GetNPCsOfZone(new[] { eRealm.None }, 0, 0, 0, 0, false)
                .Where(npc => npc.CurrentZone?.ID == zoneId && npc.IsNamed && npc.Realm == eRealm.None)
                .ToList();
        }

        private static List<ushort> GetRedeemableZoneIdsForRedeemer(BTPlayer player, GameNPC redeemer)
        {
            return WorldMgr.Zones.Values
                .Where(zone => string.Equals(GetNamedTomeRedeemer(zone.ID)?.InternalID, redeemer.InternalID, StringComparison.OrdinalIgnoreCase))
                .Where(zone =>
                {
                    var progress = GetNamedProgress(player, zone.ID);
                    return progress.max > 0
                        && progress.current >= progress.max
                        && !HasExplored(player, GetNamedTomeKey(zone.ID));
                })
                .Select(zone => zone.ID)
                .OrderBy(zoneId => zoneId)
                .ToList();
        }

        private static ushort? GetNearestTomeZoneIdForRedeemer(GameNPC redeemer)
        {
            return WorldMgr.Zones.Values
                .Where(zone => string.Equals(GetNamedTomeRedeemer(zone.ID)?.InternalID, redeemer.InternalID, StringComparison.OrdinalIgnoreCase))
                .Where(zone => GetNamedProgress(null, zone.ID).max > 0)
                .OrderBy(zone => zone.ZoneRegion != null && zone.ZoneRegion.ID == redeemer.CurrentRegionID ? 0 : 1)
                .ThenBy(zone => GetDistanceSquaredToZoneCenter(redeemer, zone))
                .Select(zone => (ushort?)zone.ID)
                .FirstOrDefault();
        }

        private static GameNPC GetNamedTomeRedeemer(ushort zoneId)
        {
            lock (TomeRedeemerCacheLock)
            {
                if (TomeRedeemerByZoneId.TryGetValue(zoneId, out GameNPC cached))
                {
                    return cached;
                }

                GameNPC redeemer = FindNamedTomeRedeemer(zoneId);
                TomeRedeemerByZoneId[zoneId] = redeemer;
                return redeemer;
            }
        }

        private static GameNPC FindNamedTomeRedeemer(ushort zoneId)
        {
            Zone zone = WorldMgr.GetZone(zoneId);
            if (zone?.ZoneRegion == null)
            {
                return null;
            }

            var regionNpcs = WorldMgr.GetNPCsFromRegion(zone.ZoneRegion.ID)
                .Where(IsPotentialTomeRedeemer)
                .ToList();

            GameNPC local = regionNpcs
                .Where(npc => npc.CurrentZone?.ID == zoneId)
                .OrderBy(npc => GetRedeemerScore(npc, zone))
                .ThenBy(npc => npc.Name)
                .FirstOrDefault();
            if (local != null)
            {
                return local;
            }

            GameNPC regional = regionNpcs
                .Where(npc => zone.Realm == eRealm.None || npc.Realm == zone.Realm || npc.Flags.HasFlag(GameNPC.eFlags.PEACE))
                .OrderBy(npc => GetRedeemerScore(npc, zone) + 2000)
                .ThenBy(npc => npc.Name)
                .FirstOrDefault();
            if (regional != null)
            {
                return regional;
            }

            return GetFallbackRedeemer(zone.Realm);
        }

        private static bool IsPotentialTomeRedeemer(GameNPC npc)
        {
            if (npc == null || string.IsNullOrWhiteSpace(npc.InternalID) || string.IsNullOrWhiteSpace(npc.Name))
            {
                return false;
            }

            if (npc.Flags.HasFlag(GameNPC.eFlags.CANTTARGET)
                || npc.Flags.HasFlag(GameNPC.eFlags.DONTSHOWNAME)
                || npc.Flags.HasFlag(GameNPC.eFlags.INVISIBLETOPLAYERS))
            {
                return false;
            }

            string name = npc.Name.ToLowerInvariant();
            if (name.Contains("remains")
                || name.Contains("camp")
                || name.Contains("portal")
                || name.Contains("stone")
                || name.Contains("passageway")
                || name.Contains("hideout"))
            {
                return false;
            }

            return npc.Realm != eRealm.None || npc.Flags.HasFlag(GameNPC.eFlags.PEACE);
        }

        private static int GetRedeemerScore(GameNPC npc, Zone zone)
        {
            int score = 0;
            string combined = $"{npc.Name} {npc.GuildName}".ToLowerInvariant();

            if (combined.Contains("librarian") || combined.Contains("loremaster") || combined.Contains("sage") || combined.Contains("scholar") || combined.Contains("historian"))
            {
                score -= 600;
            }
            if (combined.Contains("keeper") || combined.Contains("steward") || combined.Contains("emissary") || combined.Contains("herald") || combined.Contains("master"))
            {
                score -= 300;
            }
            if (combined.Contains("trainer") || combined.Contains("merchant") || combined.Contains("guard") || combined.Contains("warden") || combined.Contains("huskarl"))
            {
                score -= 120;
            }
            if (zone.Realm != eRealm.None && npc.Realm == zone.Realm)
            {
                score -= 150;
            }
            if (npc.Flags.HasFlag(GameNPC.eFlags.PEACE))
            {
                score -= 80;
            }

            score += (int)Math.Min(1000, GetDistanceSquaredToZoneCenter(npc, zone) / 1000000);
            return score;
        }

        private static long GetDistanceSquaredToZoneCenter(GameNPC npc, Zone zone)
        {
            long centerX = zone.XOffset + zone.Width / 2;
            long centerY = zone.YOffset + zone.Height / 2;
            long dx = npc.X - centerX;
            long dy = npc.Y - centerY;
            return dx * dx + dy * dy;
        }

        private static GameNPC GetFallbackRedeemer(eRealm realm)
        {
            string internalId = realm switch
            {
                eRealm.Midgard => MidgardFallbackRedeemerId,
                eRealm.Hibernia => HiberniaFallbackRedeemerId,
                _ => AlbionFallbackRedeemerId
            };

            return WorldMgr.GetNPCByInternalID(internalId);
        }

        private static TomeRedeemerInfo CreateRedeemerInfo(GameNPC redeemer)
        {
            if (redeemer?.CurrentZone == null)
            {
                return null;
            }

            return new TomeRedeemerInfo
            {
                objectId = redeemer.InternalID,
                name = redeemer.Name,
                zoneId = redeemer.CurrentZone.ID,
                zoneName = redeemer.CurrentZone.Description,
                x = redeemer.X - redeemer.CurrentZone.XOffset,
                y = redeemer.Y - redeemer.CurrentZone.YOffset,
                z = redeemer.Z
            };
        }
    }
}