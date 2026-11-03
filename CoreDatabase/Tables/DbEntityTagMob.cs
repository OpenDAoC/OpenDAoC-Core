
using DOL.Database.Attributes;

namespace DOL.Database
{
    /// <summary>
    /// Stores tag values assigned to mobs.
    /// </summary>
    [DataTable(TableName = "entitytag_mob")]
    public class DbEntityTagMob : DataObject
    {
        private string m_tagId = string.Empty;
        private string m_mobId = string.Empty;
        private string m_value = string.Empty;

        /// <summary>
        /// Tag identifier (references entitytag key).
        /// </summary>
        [DataElement(AllowDbNull = false, Index = true, Varchar = 100)]
        public string TagID
        {
            get => m_tagId;
            set
            {
                Dirty = true;
                m_tagId = value;
            }
        }

        /// <summary>
        /// Related mob ObjectId.
        /// </summary>
        [DataElement(AllowDbNull = false, Index = true, Varchar = 255)]
        public string MobID
        {
            get => m_mobId;
            set
            {
                Dirty = true;
                m_mobId = value;
            }
        }

        /// <summary>
        /// Tag value for this mob.
        /// </summary>
        [DataElement(AllowDbNull = true, Varchar = 255)]
        public string Value
        {
            get => m_value;
            set
            {
                Dirty = true;
                m_value = value;
            }
        }
    }
}
