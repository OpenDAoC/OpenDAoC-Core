using DOL.Database.Attributes;

namespace DOL.Database
{
    /// <summary>
    /// Stores weapon set configurations for players
    /// </summary>
    [DataTable(TableName = "CharacterWeaponSet")]
    public class DbCharacterWeaponSet : DataObject
    {
        private string m_characterId;
        private int m_setNumber;
        private string m_rightHandItemId;
        private string m_leftHandItemId;
        private string m_twoHandItemId;
        private string m_rangedItemId;
        private byte m_activeSlot;

        /// <summary>
        /// Character ID reference
        /// </summary>
        [DataElement(AllowDbNull = false, Index = true, Varchar = 255)]
        public string CharacterId
        {
            get { return m_characterId; }
            set { Dirty = true; m_characterId = value; }
        }

        /// <summary>
        /// Weapon set number (1-10)
        /// </summary>
        [DataElement(AllowDbNull = false)]
        public int SetNumber
        {
            get { return m_setNumber; }
            set { Dirty = true; m_setNumber = value; }
        }

        /// <summary>
        /// Right hand weapon inventory item ObjectId
        /// </summary>
        [DataElement(AllowDbNull = true, Varchar = 255)]
        public string RightHandItemId
        {
            get { return m_rightHandItemId; }
            set { Dirty = true; m_rightHandItemId = value; }
        }

        /// <summary>
        /// Left hand weapon/shield inventory item ObjectId
        /// </summary>
        [DataElement(AllowDbNull = true, Varchar = 255)]
        public string LeftHandItemId
        {
            get { return m_leftHandItemId; }
            set { Dirty = true; m_leftHandItemId = value; }
        }

        /// <summary>
        /// Two hand weapon inventory item ObjectId
        /// </summary>
        [DataElement(AllowDbNull = true, Varchar = 255)]
        public string TwoHandItemId
        {
            get { return m_twoHandItemId; }
            set { Dirty = true; m_twoHandItemId = value; }
        }

        /// <summary>
        /// Ranged weapon inventory item ObjectId
        /// </summary>
        [DataElement(AllowDbNull = true, Varchar = 255)]
        public string RangedItemId
        {
            get { return m_rangedItemId; }
            set { Dirty = true; m_rangedItemId = value; }
        }

        /// <summary>
        /// The active weapon slot configuration when this set was saved
        /// </summary>
        [DataElement(AllowDbNull = false)]
        public byte ActiveSlot
        {
            get { return m_activeSlot; }
            set { Dirty = true; m_activeSlot = value; }
        }

        /// <summary>
        /// Create new instance of <see cref="DbCharacterWeaponSet"/>
        /// </summary>
        public DbCharacterWeaponSet()
        {
        }
    }
}