using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;
using DOL.Database;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;

namespace DOL.GS.Bots
{
    /// <summary>
    /// Old Thidranki: autobots roam and fight enemy players, and every so often a realm whose bots
    /// do not hold the central keep musters every bot it has in the zone to take it.
    /// State changes run on the bot service thread (<see cref="AutoBotObjectives.Tick"/>).
    /// </summary>
    internal static class ThidrankiWarfront
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        internal const ushort Region = 238;
        private const int MinBotsForRaid = 4;
        private const int RallyDistance = 3000;
        private const long RaidTimeoutMilliseconds = 20 * 60_000;

        // The realms' entry points (CeremonyTeleporter); raids rally on the side facing home.
        private static readonly Vector3[] Entries =
        {
            Vector3.Zero,
            new(554222, 635086, 5466),
            new(570761, 605899, 5760),
            new(533604, 599349, 5808),
        };

        private static readonly AutoBotObjective[] Raids = new AutoBotObjective[4];
        private static readonly ConcurrentQueue<(BotPlayer Bot, GameNPC Npc, DbInventoryItem Orb)> OrbHandIns = new();
        private static long _nextRaid;
        private static AbstractGameKeep _centralKeep;
        private static bool _keepSearched;
        private static volatile GameNPC[] _conjurers = Array.Empty<GameNPC>();
        private static long _nextConjurerScan;
        private static long _nextPresenceCheck;
        private static bool _botsPresent;

        internal static bool In(BotPlayer bot) => bot.IsAutonomous && bot.CurrentRegionID == Region;

        internal static bool Active => Raids[1] != null || Raids[2] != null || Raids[3] != null;

        internal static AutoBotObjective For(BotPlayer bot) => In(bot) && bot.Realm is eRealm.Albion or eRealm.Midgard or eRealm.Hibernia
            ? Raids[(int) bot.Realm] : null;

        internal static IEnumerable<AutoBotObjective> Objectives
        {
            get
            {
                for (int realm = 1; realm <= 3; realm++)
                    if (Raids[realm] != null)
                        yield return Raids[realm];
            }
        }

        internal static AbstractGameKeep CentralKeep
        {
            get
            {
                if (_keepSearched)
                    return _centralKeep;
                _keepSearched = true;
                ICollection<AbstractGameKeep> keeps = GameServer.KeepManager?.GetKeepsOfRegion(Region);
                if (keeps == null || keeps.Count == 0)
                    return null;
                Vector2 middle = Vector2.Zero;
                foreach (AbstractGameKeep keep in keeps)
                    middle += new Vector2(keep.X, keep.Y);
                middle /= keeps.Count;
                float best = float.MaxValue;
                foreach (AbstractGameKeep keep in keeps)
                {
                    if (keep.IsPortalKeep)
                        continue;
                    float distance = Vector2.DistanceSquared(middle, new Vector2(keep.X, keep.Y));
                    if (distance < best)
                    {
                        best = distance;
                        _centralKeep = keep;
                    }
                }
                return _centralKeep;
            }
        }

        private static readonly WorldPoint?[] BorderKeeps = new WorldPoint?[4];

        /// <summary>Where a player of <paramref name="realm"/> releases to: the realm's portal (border) keep,
        /// as <see cref="GamePlayer.Release"/> does for battlegrounds; its entry point if there is none.</summary>
        internal static WorldPoint BorderKeepSpot(eRealm realm)
        {
            int index = (int) realm;
            if (BorderKeeps[index] is WorldPoint known)
                return known;
            WorldPoint spot = new(Region, Entries[index]);
            ICollection<AbstractGameKeep> keeps = GameServer.KeepManager?.GetKeepsOfRegion(Region);
            if (keeps != null)
            {
                foreach (AbstractGameKeep keep in keeps)
                {
                    if (keep.IsPortalKeep && keep.OriginalRealm == realm)
                    {
                        spot = new WorldPoint(Region, new Vector3(keep.X, keep.Y, keep.Z));
                        break;
                    }
                }
            }
            BorderKeeps[index] = spot;
            return spot;
        }

        /// <summary>Close to another realm's way in: roaming bots keep away from enemy spawn camps.</summary>
        internal static bool NearEnemyEntry(eRealm realm, Vector3 point)
        {
            for (int other = 1; other <= 3; other++)
                if (other != (int) realm && Vector2.Distance(new Vector2(point.X, point.Y), new Vector2(Entries[other].X, Entries[other].Y)) < 5000)
                    return true;
            return false;
        }

        internal static GameNPC NearestConjurer(BotPlayer bot)
        {
            GameNPC best = null;
            long distance = long.MaxValue;
            foreach (GameNPC npc in _conjurers)
            {
                if (npc.ObjectState != GameObject.eObjectState.Active || (npc.Realm != bot.Realm && npc.Realm != eRealm.None)
                    || NearEnemyEntry(bot.Realm, new Vector3(npc.X, npc.Y, npc.Z)))
                    continue;
                long x = (long) npc.X - bot.X, y = (long) npc.Y - bot.Y;
                long d = x * x + y * y;
                // Prefer the realm's own conjurer over a neutral one.
                if (npc.Realm == bot.Realm)
                    d /= 4;
                if (d < distance)
                {
                    distance = d;
                    best = npc;
                }
            }
            return best;
        }

        internal static void QueueOrbHandIn(BotPlayer bot, GameNPC npc, DbInventoryItem orb)
        {
            if (bot != null && npc != null && orb != null)
                OrbHandIns.Enqueue((bot, npc, orb));
        }

        internal static bool IsOrb(DbInventoryItem item) => item?.Id_nb is "ethereal_orb_jewelry" or "rare_ethereal_orb_jewelry"
            or "ethereal_orb_armor" or "rare_ethereal_orb_armor" or "ethereal_orb_weaponry" or "rare_ethereal_orb_weaponry";

        internal static void Tick(long now)
        {
            while (OrbHandIns.TryDequeue(out (BotPlayer Bot, GameNPC Npc, DbInventoryItem Orb) handIn))
                HandInOrb(handIn.Bot, handIn.Npc, handIn.Orb);

            // Idle (and never touch the keep manager) until some autobot is actually in the zone.
            if (now >= _nextPresenceCheck)
            {
                _nextPresenceCheck = now + 5000;
                _botsPresent = false;
                foreach (BotParty party in AutoBotManager.LiveParties)
                {
                    foreach (BotPlayer bot in party.Members)
                    {
                        if (In(bot))
                        {
                            _botsPresent = true;
                            break;
                        }
                    }
                    if (_botsPresent)
                        break;
                }
            }
            if (!_botsPresent && !Active)
                return;

            if (now >= _nextConjurerScan)
            {
                _nextConjurerScan = now + 60_000;
                _conjurers = WorldMgr.GetNPCsByType(typeof(EtherealOrbsHandInNPC), Region).ToArray();
            }

            AbstractGameKeep keep = CentralKeep;
            for (int realm = 1; realm <= 3; realm++)
            {
                AutoBotObjective raid = Raids[realm];
                if (raid != null && (raid.Phase == BotObjectivePhase.Complete || now - raid.Started > RaidTimeoutMilliseconds))
                    Raids[realm] = null;
            }

            if (keep == null)
                return;
            if (_nextRaid == 0)
            {
                // Let bots roam a while after start-up before the first muster.
                _nextRaid = now + Util.Random(3, 8) * 60_000L;
                return;
            }
            if (now < _nextRaid)
                return;
            _nextRaid = now + Util.Random(10, 20) * 60_000L;

            int[] bots = new int[4];
            foreach (BotParty party in AutoBotManager.LiveParties)
                foreach (BotPlayer bot in party.Members)
                    if (In(bot) && bot.Realm is eRealm.Albion or eRealm.Midgard or eRealm.Hibernia)
                        bots[(int) bot.Realm]++;

            for (int realm = 1; realm <= 3; realm++)
            {
                if (Raids[realm] != null || bots[realm] < MinBotsForRaid || keep.Realm == (eRealm) realm)
                    continue;
                Raids[realm] = new AutoBotObjective((eRealm) realm, RallyPoint(keep, (eRealm) realm), null, keep, warfront: true, now);
                AnnounceInZone($"The {GlobalConstants.RealmToName((eRealm) realm)} army is massing to assault {keep.Name}!");
            }
        }

        private static WorldPoint RallyPoint(AbstractGameKeep keep, eRealm realm)
        {
            Vector3 centre = new(keep.X, keep.Y, keep.Z);
            Vector3 towardHome = Entries[(int) realm] - centre;
            towardHome.Z = 0;
            Vector3 guess = towardHome.LengthSquared() > 1 ? centre + Vector3.Normalize(towardHome) * RallyDistance : centre + new Vector3(RallyDistance, 0, 0);
            Zone zone = WorldMgr.GetRegion(Region)?.GetZone((int) guess.X, (int) guess.Y);
            Vector3? snapped = zone == null ? null
                : PathfindingProvider.Instance.GetClosestPoint(zone, guess, 512, 512, 4000, PathfindingProvider.Instance.DefaultFilters);
            return new WorldPoint(Region, snapped ?? guess);
        }

        private static void HandInOrb(BotPlayer bot, GameNPC npc, DbInventoryItem orb)
        {
            if (!bot.IsAlive || bot.ObjectState != GameObject.eObjectState.Active || npc.ObjectState != GameObject.eObjectState.Active
                || !bot.IsWithinRadius(npc, 500) || orb.OwnerID != bot.InternalID || !IsOrb(orb))
                return;
            var before = new HashSet<DbInventoryItem>(bot.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack));
            string orbName = orb.Name;
            if (!npc.ReceiveItem(bot, orb))
                return;
            DbInventoryItem reward = null;
            foreach (DbInventoryItem item in bot.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                if (!before.Contains(item))
                    reward = item;
            string message = reward == null
                ? $"{bot.Name} of {GlobalConstants.RealmToName(bot.Realm)} has used {orbName} at {npc.Name} in Old Thidranki!"
                : $"{bot.Name} of {GlobalConstants.RealmToName(bot.Realm)} has used {orbName} at {npc.Name} in Old Thidranki and received {reward.Name}!";
            log.Info(message);
            foreach (GamePlayer player in ClientService.Instance.GetPlayers())
            {
                if (player is BotPlayer)
                    continue;
                player.Out.SendMessage(message, eChatType.CT_Broadcast, eChatLoc.CL_ChatWindow);
            }
        }

        private static void AnnounceInZone(string message)
        {
            foreach (GamePlayer player in ClientService.Instance.GetPlayers())
                if (player is not BotPlayer && player.CurrentRegionID == Region)
                    player.Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
        }
    }
}
