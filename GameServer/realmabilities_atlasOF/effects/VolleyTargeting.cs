using System.Collections.Generic;
using DOL.GS.ServerProperties;
using OpenDAoC.Pathing;

namespace DOL.GS.Effects
{
    /// <summary>
    /// Target-selection rules shared by the real Volley RA ('AtlasOF_VolleyECSEffect') and the hybrid
    /// (spell-cast-bar) Volley ability ('HybridVolleySpellHandler'), so both always pick targets identically.
    /// </summary>
    public static class VolleyTargeting
    {
        public static List<GameLiving> SelectTargets(GamePlayer owner, ushort radius)
        {
            List<GameLiving> potentialTargets = GameLoop.GetListForTick<GameLiving>();

            foreach (GamePlayer playerTarget in WorldMgr.GetPlayersCloseToSpot(owner.CurrentRegionID, owner.GroundTarget, radius))
            {
                if (IsValidTarget(owner, playerTarget))
                    potentialTargets.Add(playerTarget);
            }

            foreach (GameNPC npcTarget in WorldMgr.GetNPCsCloseToSpot(owner.CurrentRegionID, owner.GroundTarget, radius))
            {
                if (npcTarget is GameSiegeWeapon)
                    continue;

                if (IsValidTarget(owner, npcTarget))
                    potentialTargets.Add(npcTarget);
            }

            return potentialTargets;
        }

        private static bool IsValidTarget(GameLiving attacker, GameLiving target)
        {
            const int TARGET_SELECTION_CHANCE = 50;
            const float ROOF_SEARCH_MAX_HEIGHT = 1024f;

            if (!Util.Chance(TARGET_SELECTION_CHANCE))
                return false;

            if (!GameServer.ServerRules.IsAllowedToAttack(attacker, target, true))
                return false;

            if (Properties.VOLLEY_ROOF_CHECK)
            {
                Zone zone = target.CurrentZone;

                if (zone.IsPathfindingEnabled)
                {
                    EDtPolyFlags[] filters = PathfindingProvider.Instance.DefaultFilters;

                    if (PathfindingProvider.Instance.GetRoofAbove(zone, new(target.X, target.Y, target.Z), ROOF_SEARCH_MAX_HEIGHT, filters).HasValue)
                        return false;
                }
            }

            return true;
        }
    }
}
