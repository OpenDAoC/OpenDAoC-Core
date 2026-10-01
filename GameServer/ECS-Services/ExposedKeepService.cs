using System.Collections.Generic;
using System.Threading;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    public class ExposedKeepService : GameServiceBase
    {
        private const ushort ALBION_FRONTIER_REGION = 239;
        private const ushort MIDGARD_FRONTIER_REGION = 240;
        private const ushort HIBERNIA_FRONTIER_REGION = 241;

        private static readonly eRealm[] REALMS = { eRealm.Albion, eRealm.Midgard, eRealm.Hibernia };

        // Ordered by priority, highest first.
        private static readonly int[] ALBION_PRIORITY = { 50, 52, 53, 54, 51 };
        private static readonly int[] MIDGARD_PRIORITY = { 75, 76, 78, 77, 79 };
        // Dun Bolg is 102 and Dun nGed 103 here; 109 and 110 are New Frontiers ids and match no keep.
        private static readonly int[] HIBERNIA_PRIORITY = { 100, 101, 102, 104, 103 };

        public static ExposedKeepService Instance { get; }

        static ExposedKeepService()
        {
            Instance = new ExposedKeepService();
        }

        private readonly Dictionary<eRealm, int> _exposedKeepIds = new()
        {
            [eRealm.Albion] = 0,
            [eRealm.Midgard] = 0,
            [eRealm.Hibernia] = 0
        };
        private readonly Lock _lock = new();
        private bool _initialRecomputeDone;

        private ExposedKeepService()
        {
        }

        public void Recompute()
        {
            foreach (eRealm realm in REALMS)
                RecomputeRealm(realm);

            _initialRecomputeDone = true;
        }

        public AbstractGameKeep GetExposedHomeKeep(eRealm realm)
        {
            int keepId;

            lock (_lock)
            {
                if (!_exposedKeepIds.TryGetValue(realm, out keepId) || keepId == 0)
                    return null;
            }

            return GameServer.KeepManager.GetKeepByID(keepId);
        }

        public bool IsExposed(AbstractGameKeep keep, eRealm viewerRealm)
        {
            if (keep == null)
                return false;

            eRealm regionRealm = GetRegionRealm(keep.Region);

            if (regionRealm == eRealm.None)
                return false;

            if (regionRealm != viewerRealm)
                return keep.Realm == viewerRealm;

            lock (_lock)
            {
                return _exposedKeepIds.TryGetValue(viewerRealm, out int keepId) && keepId == keep.KeepID;
            }
        }

        private void RecomputeRealm(eRealm realm)
        {
            int previousKeepId;
            int newKeepId;

            lock (_lock)
            {
                previousKeepId = _exposedKeepIds[realm];
                newKeepId = SelectExposedKeepId(realm, GetFrontierRegion(realm));

                if (previousKeepId == newKeepId)
                    return;

                _exposedKeepIds[realm] = newKeepId;
            }

            AbstractGameKeep previousKeep = previousKeepId == 0 ? null : GameServer.KeepManager.GetKeepByID(previousKeepId);
            AbstractGameKeep newKeep = newKeepId == 0 ? null : GameServer.KeepManager.GetKeepByID(newKeepId);

            if (_initialRecomputeDone)
                Broadcast(realm, newKeep);

            if (previousKeep != null)
                BTUIMapMarkerService.SendKeepMapMarkerUpdate(previousKeep);

            if (newKeep != null)
                BTUIMapMarkerService.SendKeepMapMarkerUpdate(newKeep);
        }

        private static int SelectExposedKeepId(eRealm realm, ushort frontierRegion)
        {
            foreach (int keepId in GetPriorityKeepIds(realm))
            {
                AbstractGameKeep keep = GameServer.KeepManager.GetKeepByID(keepId);

                if (keep == null || keep.Region != frontierRegion || keep.Realm != realm)
                    continue;

                return keepId;
            }

            return 0;
        }

        /// <summary>
        /// The keep a player of this realm may reinforce to: the highest priority one the realm
        /// still holds that is not besieged.
        /// </summary>
        public AbstractGameKeep GetPortableHomeKeep(eRealm realm)
        {
            ushort frontierRegion = GetFrontierRegion(realm);

            foreach (int keepId in GetPriorityKeepIds(realm))
            {
                AbstractGameKeep keep = GameServer.KeepManager.GetKeepByID(keepId);

                if (keep == null || keep.Region != frontierRegion || keep.Realm != realm || keep.IsUnderSiege)
                    continue;

                return keep;
            }

            return null;
        }

        /// <summary>
        /// The home keeps that stand behind the exposed one: every keep the realm still holds, is
        /// not besieging, and that sits closer to the realm's own border keep than the exposed keep
        /// does. A keep under siege is left out by the same rule that keeps one off the
        /// reinforcement list, so falling back never lands in the middle of an attack.
        ///
        /// Ordered most exposed first, the way the priority list runs.
        /// </summary>
        public List<AbstractGameKeep> GetShelteredKeeps(eRealm realm)
        {
            List<AbstractGameKeep> sheltered = new();
            AbstractGameKeep exposed = GetExposedHomeKeep(realm);
            GameLocation borderKeep = FrontierMobilityPolicy.GetHomeBorderKeep(realm);

            if (exposed == null || borderKeep == null)
                return sheltered;

            long exposedDistance = GetSquaredDistance(exposed, borderKeep);

            // The whole frontier rather than the priority list, because that list only names the
            // five keeps the exposed one is chosen from while a realm holds seven.
            foreach (AbstractGameKeep keep in GameServer.KeepManager.GetKeepsOfRegion(GetFrontierRegion(realm)))
            {
                if (!IsHomeKeep(keep, realm) || keep.IsUnderSiege)
                    continue;

                if (GetSquaredDistance(keep, borderKeep) < exposedDistance)
                    sheltered.Add(keep);
            }

            return sheltered;
        }

        /// <summary>
        /// A keep of the realm's own that can be fallen back to: not a portal keep, which nobody
        /// fights over, and not a relic keep, which is a prize rather than a position.
        /// </summary>
        private static bool IsHomeKeep(AbstractGameKeep keep, eRealm realm)
        {
            return keep is not null and not GameKeepTower
                && keep.Realm == realm
                && !keep.IsPortalKeep
                && !keep.IsRelic;
        }

        /// <summary>Squared so two keeps can be compared without a square root.</summary>
        private static long GetSquaredDistance(AbstractGameKeep keep, GameLocation location)
        {
            long deltaX = keep.X - (long) location.X;
            long deltaY = keep.Y - (long) location.Y;
            return (deltaX * deltaX) + (deltaY * deltaY);
        }

        private static int[] GetPriorityKeepIds(eRealm realm)
        {
            return realm switch
            {
                eRealm.Albion => ALBION_PRIORITY,
                eRealm.Midgard => MIDGARD_PRIORITY,
                eRealm.Hibernia => HIBERNIA_PRIORITY,
                _ => System.Array.Empty<int>()
            };
        }

        private static ushort GetFrontierRegion(eRealm realm)
        {
            return realm switch
            {
                eRealm.Albion => ALBION_FRONTIER_REGION,
                eRealm.Midgard => MIDGARD_FRONTIER_REGION,
                eRealm.Hibernia => HIBERNIA_FRONTIER_REGION,
                _ => 0
            };
        }

        private static eRealm GetRegionRealm(ushort region)
        {
            return region switch
            {
                ALBION_FRONTIER_REGION => eRealm.Albion,
                MIDGARD_FRONTIER_REGION => eRealm.Midgard,
                HIBERNIA_FRONTIER_REGION => eRealm.Hibernia,
                _ => eRealm.None
            };
        }

        private static void Broadcast(eRealm realm, AbstractGameKeep keep)
        {
            string message = keep != null ? $"{keep.Name} is now Exposed!" : "Your realm no longer has an Exposed keep!";

            foreach (GamePlayer player in ClientService.Instance.GetPlayersOfRealm(realm))
            {
                player.Out.SendMessage(message, eChatType.CT_ScreenCenter_And_CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }
        }
    }
}
