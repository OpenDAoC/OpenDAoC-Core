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
        private static readonly int[] HIBERNIA_PRIORITY = { 100, 101, 109, 104, 110 };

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
        /// still holds that is not besieged by their reckoning. A player without the Keep Porting
        /// bonus reads the keep's own <see cref="AbstractGameKeep.DefaultSiegeStructureHealthPercent"/>.
        /// </summary>
        public AbstractGameKeep GetPortableHomeKeep(eRealm realm, int structureHealthPercent)
        {
            ushort frontierRegion = GetFrontierRegion(realm);

            foreach (int keepId in GetPriorityKeepIds(realm))
            {
                AbstractGameKeep keep = GameServer.KeepManager.GetKeepByID(keepId);

                if (keep == null || keep.Region != frontierRegion || keep.Realm != realm || keep.IsUnderSiegeAt(structureHealthPercent))
                    continue;

                return keep;
            }

            return null;
        }

        public AbstractGameKeep GetPortableHomeKeep(eRealm realm)
        {
            return GetPortableHomeKeep(realm, AbstractGameKeep.DefaultSiegeStructureHealthPercent);
        }

        /// <summary>
        /// How battered a keep this player will still reinforce, as a percentage of structure
        /// health. Keep Porting hands back the figure directly, falling a step a rank from 80 at
        /// rank 5 to 50 at rank 8.
        /// </summary>
        public static int GetStructureHealthPercent(GamePlayer player)
        {
            if (player == null || !RealmStandingBonusMgr.IsEligibleFor(player, EStandingBonus.KeepPorting, out double value))
                return AbstractGameKeep.DefaultSiegeStructureHealthPercent;

            int percent = (int) value;
            return percent < AbstractGameKeep.DefaultSiegeStructureHealthPercent ? percent : AbstractGameKeep.DefaultSiegeStructureHealthPercent;
        }

        /// <summary>
        /// The most permissive figure among a set of players, so a group reinforcing together is
        /// carried by its best standing rather than splitting across two keeps.
        /// </summary>
        public static int GetStructureHealthPercent(IEnumerable<GamePlayer> players)
        {
            int lowest = AbstractGameKeep.DefaultSiegeStructureHealthPercent;

            if (players == null)
                return lowest;

            foreach (GamePlayer player in players)
            {
                int percent = GetStructureHealthPercent(player);

                if (percent < lowest)
                    lowest = percent;
            }

            return lowest;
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
