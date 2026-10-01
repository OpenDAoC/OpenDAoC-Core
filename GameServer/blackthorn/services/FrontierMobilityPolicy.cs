using System.Collections.Generic;

namespace DOL.GS
{
    /// <summary>
    /// The <see cref="EStandingBonus.FrontierMobility"/> realm standing bonus: a holder moves about
    /// the frontier on their own terms rather than the war's. They may reinforce any home keep that
    /// sits behind the exposed one rather than only the exposed one itself, they fall back to the
    /// strongpoint their realm holds in enemy land instead of all the way home, and the porter at
    /// that strongpoint sends them home on the spot instead of at the next ceremony.
    /// </summary>
    public static class FrontierMobilityPolicy
    {
        /// <summary>
        /// Where each realm's own border keep stands in its own frontier, which is both what a home
        /// keep's distance is measured against and where the porter sends a holder back to. Taken
        /// from the teleport destinations the border keep teleporters already use.
        /// </summary>
        private static readonly Dictionary<eRealm, GameLocation> BorderKeeps = new()
        {
            [eRealm.Albion] = new GameLocation("Castle Sauvage", 239, 584151, 477177, 2600, 3058),
            [eRealm.Midgard] = new GameLocation("Svasud Faste", 240, 767242, 669591, 5736, 1198),
            [eRealm.Hibernia] = new GameLocation("Druim Ligen", 241, 334342, 419994, 5184, 355)
        };

        /// <summary>
        /// Whether the player holds the bonus themselves, or shares a group with a holder who is
        /// in an old frontier RvR zone. One such holder is enough to carry the whole group.
        /// </summary>
        public static bool HasBonus(GamePlayer player)
        {
            if (player == null)
                return false;

            if (HoldsBonus(player))
                return true;

            if (player.Group is not Group group)
                return false;

            foreach (GamePlayer member in group.GetPlayersInTheGroup())
            {
                if (member != player && IsInFrontier(member) && HoldsBonus(member))
                    return true;
            }

            return false;
        }

        private static bool HoldsBonus(GamePlayer player)
        {
            return RealmStandingBonusMgr.IsEligibleFor(player: player, bonus: EStandingBonus.FrontierMobility, value: out _);
        }

        private static bool IsInFrontier(GamePlayer player)
        {
            return player.CurrentZone?.IsOF == true;
        }

        /// <summary>The realm's own border keep, or null for a realm that has none.</summary>
        public static GameLocation GetHomeBorderKeep(eRealm realm)
        {
            return BorderKeeps.TryGetValue(realm, out GameLocation location) ? location : null;
        }

        /// <summary>
        /// Whether the player is standing in a frontier that is not their realm's own. A frontier
        /// region belongs to the realm whose border keep is in it.
        /// </summary>
        public static bool IsInEnemyFrontier(GamePlayer player)
        {
            if (player == null)
                return false;

            eRealm regionRealm = GetFrontierRealm(player.CurrentRegionID);
            return regionRealm is not eRealm.None && regionRealm != player.Realm;
        }

        /// <summary>The realm whose frontier this region is, or None for anywhere else.</summary>
        public static eRealm GetFrontierRealm(ushort regionId)
        {
            foreach (KeyValuePair<eRealm, GameLocation> pair in BorderKeeps)
            {
                if (pair.Value.RegionID == regionId)
                    return pair.Key;
            }

            return eRealm.None;
        }

        /// <summary>
        /// Where each realm holds its ground in somebody else's frontier: the strongpoint its
        /// porter stands at and its forces arrive through. These are the places the porters
        /// themselves send people to, rather than the "Portal Keep" rows in the keep table, which
        /// sit in the battleground zones and are not these at all.
        /// </summary>
        private static readonly Dictionary<(eRealm Realm, ushort Region), GameLocation> Strongpoints = new()
        {
            [(eRealm.Albion, 240)] = new GameLocation("Odin's Gate", 240, 596364, 631509, 5971),
            [(eRealm.Albion, 241)] = new GameLocation("Emain Macha", 241, 475835, 343661, 4080),
            [(eRealm.Midgard, 239)] = new GameLocation("Hadrian's Wall", 239, 655200, 293217, 4879),
            [(eRealm.Midgard, 241)] = new GameLocation("Emain Macha", 241, 474107, 295199, 3871),
            [(eRealm.Hibernia, 239)] = new GameLocation("Hadrian's Wall", 239, 605743, 293676, 4839),
            [(eRealm.Hibernia, 240)] = new GameLocation("Odin's Gate", 240, 596055, 581400, 6031)
        };

        /// <summary>Whether this realm holds a strongpoint in that frontier at all.</summary>
        public static bool HasStrongpointIn(eRealm realm, ushort regionId)
        {
            return Strongpoints.ContainsKey((realm, regionId));
        }

        /// <summary>
        /// The player's own realm's strongpoint in the frontier they are standing in, for a holder
        /// deep in enemy land. Null when they do not hold the bonus or are not in an enemy frontier.
        /// </summary>
        public static GameLocation GetEnemyFrontierStrongpoint(GamePlayer player)
        {
            if (!HasBonus(player) || !IsInEnemyFrontier(player))
                return null;

            return Strongpoints.TryGetValue((player.Realm, player.CurrentRegionID), out GameLocation strongpoint)
                ? strongpoint
                : null;
        }

        /// <summary>
        /// Whether this porter may send the player straight home: they hold the bonus, the porter
        /// serves their realm, and both are standing in somebody else's frontier.
        /// </summary>
        public static bool CanPortHomeFrom(GamePlayer player, GameNPC porter)
        {
            if (porter == null || player == null || porter.Realm != player.Realm)
                return false;

            return HasBonus(player) && IsInEnemyFrontier(player);
        }
    }
}
