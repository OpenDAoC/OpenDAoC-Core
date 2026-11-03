using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
    [DataTable(TableName = "AccountDeviceIdentity")]
    public class DbAccountDeviceIdentity : DataObject
    {
        private int m_id;
        private string m_accountName;
        private string m_hwidHash;
        private DateTime m_firstSeenAt;
        private DateTime m_lastSeenAt;
        private string m_lastIp;
        private string m_launcherVersion;
        private string m_operatingSystem;

        [PrimaryKey(AutoIncrement = true)]
        public int Id
        {
            get { return m_id; }
            set { m_id = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false, Index = true, Varchar = 255)]
        public string AccountName
        {
            get { return m_accountName; }
            set { m_accountName = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false, Index = true, Varchar = 255)]
        public string HwidHash
        {
            get { return m_hwidHash; }
            set { m_hwidHash = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false)]
        public DateTime FirstSeenAt
        {
            get { return m_firstSeenAt; }
            set { m_firstSeenAt = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false)]
        public DateTime LastSeenAt
        {
            get { return m_lastSeenAt; }
            set { m_lastSeenAt = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = true, Varchar = 64)]
        public string LastIp
        {
            get { return m_lastIp; }
            set { m_lastIp = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = true, Varchar = 32)]
        public string LauncherVersion
        {
            get { return m_launcherVersion; }
            set { m_launcherVersion = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = true, Varchar = 16)]
        public string OperatingSystem
        {
            get { return m_operatingSystem; }
            set { m_operatingSystem = value; Dirty = true; }
        }
    }
}
