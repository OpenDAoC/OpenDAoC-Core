using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
    /// <summary>
    /// When a character dug up a species (the bit itself lives in its account's DbAccountBestiary). One row per
    /// discovery, written once; discoveries made before this table existed simply have no date.
    /// </summary>
    [DataTable(TableName = "BestiaryDiscovery")]
    public class DbBestiaryDiscovery : DataObject
    {
        private string m_characterId;
        private int m_speciesId;
        private DateTime m_discoveredAt;

        [DataElement(AllowDbNull = false, Index = true, Varchar = 255)]
        public string CharacterId
        {
            get => m_characterId;
            set { Dirty = true; m_characterId = value; }
        }

        /// <summary>DbBestiarySpecies.Id.</summary>
        [DataElement(AllowDbNull = false)]
        public int SpeciesId
        {
            get => m_speciesId;
            set { Dirty = true; m_speciesId = value; }
        }

        [DataElement(AllowDbNull = false)]
        public DateTime DiscoveredAt
        {
            get => m_discoveredAt;
            set { Dirty = true; m_discoveredAt = value; }
        }
    }
}
