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

using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using BlackthornLauncher;
using DOL.GS;
using DOL.GS.Housing;

namespace DOL.Database
{
    /// <summary>
    /// Class for storing ticket metadata in a structured format
    /// </summary>
    public class DBTicketMetadata
    {
        /// <summary>
        /// The reporting character name
        /// </summary>
        [JsonProperty("Name")]
        public string Name { get; set; }

        /// <summary>
        /// The reporting character's personal house number, when they own one
        /// </summary>
        [JsonProperty("HouseNumber", NullValueHandling = NullValueHandling.Ignore)]
        public int? HouseNumber { get; set; }

        /// <summary>
        /// The character class ID
        /// </summary>
        [JsonProperty("ClassID")]
        public int ClassID { get; set; }

        /// <summary>
        /// The reporting character's trained class specializations.
        /// </summary>
        [JsonProperty("ClassSpecs")]
        public Dictionary<string, int> ClassSpecs { get; set; } = new();

        /// <summary>
        /// The realm ID
        /// </summary>
        [JsonProperty("RealmID")]
        public int RealmID { get; set; }

        /// <summary>
        /// The character level
        /// </summary>
        [JsonProperty("Level")]
        public int Level { get; set; }

        /// <summary>
        /// The region where the character submitted the report.
        /// </summary>
        [JsonProperty("RegionID", NullValueHandling = NullValueHandling.Ignore)]
        public int? RegionID { get; set; }

        /// <summary>
        /// The display name of the region where the character submitted the report.
        /// </summary>
        [JsonProperty("RegionName", NullValueHandling = NullValueHandling.Ignore)]
        public string RegionName { get; set; }

        /// <summary>
        /// The client-visible zone ID where the character submitted the report.
        /// </summary>
        [JsonProperty("ZoneID", NullValueHandling = NullValueHandling.Ignore)]
        public int? ZoneID { get; set; }

        /// <summary>
        /// The display name of the zone where the character submitted the report.
        /// </summary>
        [JsonProperty("ZoneName", NullValueHandling = NullValueHandling.Ignore)]
        public string ZoneName { get; set; }

        /// <summary>
        /// The character's position relative to the current zone.
        /// </summary>
        [JsonProperty("Position", NullValueHandling = NullValueHandling.Ignore)]
        public DBTicketCoordinates Position { get; set; }

        /// <summary>
        /// The character's server region coordinates. GameObject X/Y values are global
        /// within the region, while Z is shared by both coordinate representations.
        /// </summary>
        [JsonProperty("GlobalCoordinates", NullValueHandling = NullValueHandling.Ignore)]
        public DBTicketCoordinates GlobalCoordinates { get; set; }

        /// <summary>
        /// Optional screenshots attached to the ticket (data URLs).
        /// </summary>
        [JsonProperty("Screenshots")]
        public List<string> Screenshots { get; set; } = new();

        /// <summary>
        /// Creates a new DBTicketMetadata instance
        /// </summary>
        public DBTicketMetadata()
        {
        }

        /// <summary>
        /// Creates a new DBTicketMetadata instance from a player
        /// </summary>
        /// <param name="player">The player to create metadata from</param>
        public DBTicketMetadata(BTPlayer player)
        {
            if (player != null)
            {
                Name = player.Name;
                ClassID = player.CharacterClass?.ID ?? 0;
                ClassSpecs = player.GetSpecList()
                    .Where(spec => spec.Trainable)
                    .GroupBy(spec => string.IsNullOrWhiteSpace(spec.Name) ? spec.KeyName : spec.Name)
                    .ToDictionary(group => group.Key, group => group.Max(spec => spec.Level));
                RealmID = (int)player.Realm;
                Level = player.Level;

                Region region = player.CurrentRegion;
                Zone zone = player.CurrentZone;
                RegionID = region?.ID;
                RegionName = region?.Description;
                ZoneID = zone?.ZoneSkinID;
                ZoneName = zone?.Description;

                int positionX = player.X;
                int positionY = player.Y;
                if (region != null && zone != null)
                {
                    positionX = region.GetXOffInZone(player.X, player.Y);
                    positionY = region.GetYOffInZone(player.X, player.Y);
                }

                Position = new DBTicketCoordinates
                {
                    X = positionX,
                    Y = positionY,
                    Z = player.Z
                };
                GlobalCoordinates = new DBTicketCoordinates
                {
                    X = player.X,
                    Y = player.Y,
                    Z = player.Z
                };

                int houseNumber = HouseMgr.GetHouseNumberByPlayer(player);
                if (houseNumber > 0)
                {
                    HouseNumber = houseNumber;
                }
            }
        }

        /// <summary>
        /// Serializes this metadata object to JSON
        /// </summary>
        /// <returns>JSON string representation of this metadata</returns>
        public string ToJson()
        {
            return JsonConvert.SerializeObject(this);
        }

        /// <summary>
        /// Deserializes a JSON string to a DBTicketMetadata object
        /// </summary>
        /// <param name="json">The JSON string to deserialize</param>
        /// <returns>A DBTicketMetadata object, or null if deserialization fails</returns>
        public static DBTicketMetadata FromJson(string json)
        {
            if (string.IsNullOrEmpty(json))
                return null;

            try
            {
                return JsonConvert.DeserializeObject<DBTicketMetadata>(json);
            }
            catch (Exception)
            {
                return null;
            }
        }
    }

    /// <summary>
    /// A three-dimensional coordinate captured with a bug report.
    /// </summary>
    public class DBTicketCoordinates
    {
        [JsonProperty("X")]
        public int X { get; set; }

        [JsonProperty("Y")]
        public int Y { get; set; }

        [JsonProperty("Z")]
        public int Z { get; set; }
    }
}
