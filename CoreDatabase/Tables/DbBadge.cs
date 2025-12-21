using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
    [DataTable(TableName = "Badge")]
    public class DbBadge : DataObject
    {
        private string m_key;
        private string m_name;
        private string m_description;

        [DataElement(AllowDbNull = false, Unique = true)]
        public string Key
        {
            get { return m_key; }
            set { m_key = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false)]
        public string Name
        {
            get { return m_name; }
            set { m_name = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = true)]
        public string Description
        {
            get { return m_description; }
            set { m_description = value; Dirty = true; }
        }
    }
}
