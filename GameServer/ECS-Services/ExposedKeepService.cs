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

        // Band 1 (closest to the enemy portal keeps) through band 5 (deepest). All realms' keeps share each band.
        private static readonly int[][] BANDS =
        {
            new int[] { 50, 75, 100 },
            new int[] { 52, 76, 101 },
            new int[] { 53, 54, 77, 78, 104, 109 },
            new int[] { 51, 79, 110 },
            new int[] { 55, 56, 80, 81, 112, 113 }
        };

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
                return true;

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
                newKeepId = SelectExposedKeepId(realm, GetFrontierRegion(realm), previousKeepId);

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

        private static int SelectExposedKeepId(eRealm realm, ushort frontierRegion, int currentKeepId)
        {
            foreach (int[] band in BANDS)
            {
                List<int> validKeepIds = GetValidKeepIds(band, realm, frontierRegion);

                if (validKeepIds.Count == 0)
                    continue;

                if (validKeepIds.Contains(currentKeepId))
                    return currentKeepId;

                return validKeepIds[Util.Random(validKeepIds.Count - 1)];
            }

            return 0;
        }

        private static List<int> GetValidKeepIds(int[] band, eRealm realm, ushort frontierRegion)
        {
            List<int> keepIds = new();

            foreach (int keepId in band)
            {
                AbstractGameKeep keep = GameServer.KeepManager.GetKeepByID(keepId);

                if (keep == null || keep.Region != frontierRegion || keep.Realm != realm)
                    continue;

                keepIds.Add(keepId);
            }

            return keepIds;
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
