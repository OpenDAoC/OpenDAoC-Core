using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;

namespace DOL.GS.Bots
{
    /// <summary>Loaded world facilities, shared by all parties. No database reads.</summary>
    internal static class BotWorkshopSites
    {
        private const int SearchRadius = 6000;
        private const long RefreshMilliseconds = 60_000;
        private const long PruneMilliseconds = 60_000;
        private static readonly ConcurrentDictionary<Region, RegionSites> Regions = new();
        private static long _nextPrune;

        private sealed class RegionSites
        {
            internal readonly object Gate = new();
            internal long RefreshAt;
            internal GameStaticItem[] Stations = Array.Empty<GameStaticItem>();
            internal GameMerchant[] Merchants = Array.Empty<GameMerchant>();
        }

        internal static int StationMask(eCraftingSkill skill) => skill switch
        {
            eCraftingSkill.WeaponCrafting or eCraftingSkill.ArmorCrafting or eCraftingSkill.Tailoring => 1,
            eCraftingSkill.Fletching => 2,
            eCraftingSkill.Alchemy or eCraftingSkill.SpellCrafting => 4,
            _ => 0
        };

        internal static int ItemMask(GameStaticItem item)
        {
            if (item.Model == 478 || string.Equals(item.Name, "forge", StringComparison.OrdinalIgnoreCase)) return 1;
            if (item.Model == 481 || string.Equals(item.Name, "lathe", StringComparison.OrdinalIgnoreCase)) return 2;
            if (item.Model == 820 || string.Equals(item.Name, "alchemy table", StringComparison.OrdinalIgnoreCase)) return 4;
            return 0;
        }

        internal static WorldPoint? Choose(BotPlayer leader, IReadOnlyList<BotPlayer> members, WorldPoint home, long now)
        {
            int required = 0;
            foreach (BotPlayer member in members)
                if (member.Economy.Role == BotEconomyRole.Crafter) required |= StationMask(member.Economy.Profession);
            if (required == 0) return null;
            Region homeRegion = WorldMgr.GetRegion(home.Region);
            if (homeRegion != null && Covers(homeRegion, home.Position, required, leader.Realm, now)) return null;

            // Prefer a real workshop in the current region, so a remote spawn point
            // does not send a party home and then on a second journey to the tools.
            WorldPoint? site = Find(leader.CurrentRegion, new(leader.X, leader.Y, leader.Z), required, leader.Realm, now);
            return site ?? Find(homeRegion, home.Position, required, leader.Realm, now);
        }

        internal static bool Covers(Region region, Vector3 point, int required, eRealm realm, long now)
        {
            if (region == null || region.IsInstance) return false;
            RegionSites sites = Get(region, now);
            lock (sites.Gate) return Covers(sites, point, required, realm);
        }

        internal static WorldPoint? Find(Region region, Vector3 from, int required, eRealm realm, long now)
        {
            if (region == null || region.IsInstance || required == 0) return null;
            RegionSites sites = Get(region, now);
            lock (sites.Gate)
            {
                GameStaticItem best = null;
                float distance = float.MaxValue;
                foreach (GameStaticItem station in sites.Stations)
                {
                    if (station.ObjectState != GameObject.eObjectState.Active || (ItemMask(station) & required) == 0) continue;
                    Vector3 point = new(station.X, station.Y, station.Z);
                    float candidate = Vector3.DistanceSquared(from, point);
                    if (candidate >= distance || !Covers(sites, point, required, realm)) continue;
                    best = station; distance = candidate;
                }
                return best == null ? null : new WorldPoint(region.ID, new(best.X, best.Y, best.Z), "crafting workshop");
            }
        }

        private static bool Covers(RegionSites sites, Vector3 point, int required, eRealm realm)
        {
            int found = 0;
            foreach (GameStaticItem station in sites.Stations)
                if (station.ObjectState == GameObject.eObjectState.Active
                    && Vector3.DistanceSquared(point, new(station.X, station.Y, station.Z)) <= SearchRadius * SearchRadius)
                    found |= ItemMask(station);
            if ((found & required) != required) return false;
            foreach (GameMerchant merchant in sites.Merchants)
                if (merchant.ObjectState == GameObject.eObjectState.Active && merchant.IsAlive
                    && (merchant.Realm == realm || merchant.Realm == eRealm.None)
                    && Vector3.DistanceSquared(point, new(merchant.X, merchant.Y, merchant.Z)) <= SearchRadius * SearchRadius) return true;
            return false;
        }

        private static RegionSites Get(Region region, long now)
        {
            Prune(now);
            RegionSites sites = Regions.GetOrAdd(region, static _ => new());
            lock (sites.Gate)
            {
                if (now < sites.RefreshAt) return sites;
                List<GameStaticItem> stations = new();
                foreach (GameStaticItem item in WorldMgr.GetStaticItemFromRegion(region.ID))
                    if (item.ObjectState == GameObject.eObjectState.Active && ItemMask(item) != 0) stations.Add(item);
                List<GameMerchant> merchants = new();
                foreach (GameNPC npc in WorldMgr.GetNPCsFromRegion(region.ID))
                    if (npc is GameMerchant merchant && merchant.ClassType == typeof(GameMerchant).FullName
                        && merchant.ObjectState == GameObject.eObjectState.Active && merchant.IsAlive && merchant.TradeItems != null) merchants.Add(merchant);
                sites.Stations = stations.ToArray(); sites.Merchants = merchants.ToArray();
                sites.RefreshAt = now + RefreshMilliseconds;
                return sites;
            }
        }

        private static void Prune(long now)
        {
            long next = Volatile.Read(ref _nextPrune);
            if (now < next || Interlocked.CompareExchange(ref _nextPrune, now + PruneMilliseconds, next) != next)
                return;

            foreach (Region cached in Regions.Keys)
            {
                if (!ReferenceEquals(WorldMgr.GetRegion(cached.ID), cached))
                    Regions.TryRemove(cached, out _);
            }
        }

        internal static void Invalidate(Region region) => Regions.TryRemove(region, out _);
    }
}
