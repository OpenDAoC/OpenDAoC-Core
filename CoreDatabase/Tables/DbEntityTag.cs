using DOL.Database.Attributes;

namespace DOL.Database
{
    /// <summary>
    /// Defines available entity tags.
    /// </summary>
    [DataTable(TableName = "entitytag")]
    public class DbEntityTag : DataObject
    {
        private string m_key = string.Empty;

        /// <summary>
        /// Tag key.
        /// </summary>
        [DataElement(AllowDbNull = false, Unique = true, Varchar = 100)]
        public string TagKey
        {
            get => m_key;
            set
            {
                Dirty = true;
                m_key = value;
            }
        }
    }
}
