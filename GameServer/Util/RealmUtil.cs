/*
 * DAWN OF LIGHT - The first free open source DAoC server emulator
 *
 * This program is free software; you can redistribute it and/or
 * modify it under the terms of the GNU General Public License
 * as published by the Free Software Foundation; either version 2
 * of the License, or (at your option) any later version.
 *
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 *
 * You should have received a copy of the GNU General Public License
 * along with this program; if not, write to the Free Software
 * Foundation, Inc., 59 Temple Place - Suite 330, Boston, MA  02111-1307, USA.
 *
 */

using System.Collections.Generic;
using System.Linq;

namespace DOL.GS
{
    /// <summary>
    /// Utility class for realm-related operations
    /// </summary>
    public static class RealmUtil
    {
        /// <summary>
        /// Region IDs that belong to Albion
        /// </summary>
        public static readonly HashSet<int> ALBION_REGION_IDS = new HashSet<int>
        {
            239,
            249, // df
            10,  // camelot
            23,  // catacombs of cardova
            277, // halls of corrupt
            2,   // housing
            22,  // keltoi
            21,  // mithdra
            20,  // stonehenge
            24,  // tepok
        };

        /// <summary>
        /// Region IDs that belong to Midgard
        /// </summary>
        public static readonly HashSet<int> MIDGARD_REGION_IDS = new HashSet<int>
        {
            240,
            249, // df
            129, // nisse
            128, // cursed tomb
            102, // mid housing
            101, // jordheim
            126, // vendo
            125, // spindel
            127, // varulv
        };

        /// <summary>
        /// Region IDs that belong to Hibernia
        /// </summary>
        public static readonly HashSet<int> HIBERNIA_REGION_IDS = new HashSet<int>
        {
            241,
            249, // df
            220, // CM
            223, // KOALINTH
            222, // SPRAGGON
            224, // TREIBH
            202, // HOUSING
            201, // TNN
            276, // MARFACH
            221, // MUIRE
        };

        /// <summary>
        /// Gets the realm for a given region ID
        /// </summary>
        /// <param name="regionId">The region ID to check</param>
        /// <returns>The realm that owns the region, or eRealm.None if not found</returns>
        public static eRealm GetRealmFromRegionId(int regionId)
        {
            if (ALBION_REGION_IDS.Contains(regionId))
                return eRealm.Albion;
            
            if (MIDGARD_REGION_IDS.Contains(regionId))
                return eRealm.Midgard;
            
            if (HIBERNIA_REGION_IDS.Contains(regionId))
                return eRealm.Hibernia;
            
            return eRealm.None;
        }

        /// <summary>
        /// Checks if a region ID belongs to a specific realm
        /// </summary>
        /// <param name="regionId">The region ID to check</param>
        /// <param name="realm">The realm to check against</param>
        /// <returns>True if the region belongs to the realm, false otherwise</returns>
        public static bool IsRegionInRealm(int regionId, eRealm realm)
        {
            return GetRealmFromRegionId(regionId) == realm;
        }

        /// <summary>
        /// Gets all region IDs for a specific realm
        /// </summary>
        /// <param name="realm">The realm to get regions for</param>
        /// <returns>HashSet of region IDs for the realm, or empty set if realm not found</returns>
        public static HashSet<int> GetRegionIdsForRealm(eRealm realm)
        {
            return realm switch
            {
                eRealm.Albion => ALBION_REGION_IDS,
                eRealm.Midgard => MIDGARD_REGION_IDS,
                eRealm.Hibernia => HIBERNIA_REGION_IDS,
                _ => new HashSet<int>()
            };
        }

        /// <summary>
        /// Gets all region IDs across all realms
        /// </summary>
        /// <returns>HashSet containing all region IDs</returns>
        public static HashSet<int> GetAllRegionIds()
        {
            var allRegions = new HashSet<int>();
            allRegions.UnionWith(ALBION_REGION_IDS);
            allRegions.UnionWith(MIDGARD_REGION_IDS);
            allRegions.UnionWith(HIBERNIA_REGION_IDS);
            return allRegions;
        }

        /// <summary>
        /// Gets the realm for a given region ID.
        /// </summary>
        /// <param name="regionId">The region ID to check.</param>
        /// <returns>The realm that owns the region, or eRealm.None if not found.</returns>
        public static eRealm GetRealmForRegionId(int regionId)
        {
            if (ALBION_REGION_IDS.Contains(regionId))
                return eRealm.Albion;
            if (MIDGARD_REGION_IDS.Contains(regionId))
                return eRealm.Midgard;
            if (HIBERNIA_REGION_IDS.Contains(regionId))
                return eRealm.Hibernia;
            return eRealm.None;
        }
    }
} 