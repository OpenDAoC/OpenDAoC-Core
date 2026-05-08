using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
    [DataTable(TableName = "AccountRealmLoyalty")]
    public class DbAccountRealmLoyalty : DataObject
    {
        private int m_id;
        private string m_accountName;
        private int m_realm;
        private string m_status;
        private DateTime m_declaredAt;
        private DateTime m_brokenAt;
        private DateTime m_canRedeclareSameRealmAt;
        private DateTime m_canDeclareOtherRealmAt;
        private string m_revocationReason;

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

        [DataElement(AllowDbNull = false, Index = true)]
        public int Realm
        {
            get { return m_realm; }
            set { m_realm = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false, Index = true, Varchar = 32)]
        public string Status
        {
            get { return m_status; }
            set { m_status = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false)]
        public DateTime DeclaredAt
        {
            get { return m_declaredAt; }
            set { m_declaredAt = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = true)]
        public DateTime BrokenAt
        {
            get { return m_brokenAt; }
            set { m_brokenAt = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = true)]
        public DateTime CanRedeclareSameRealmAt
        {
            get { return m_canRedeclareSameRealmAt; }
            set { m_canRedeclareSameRealmAt = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = true)]
        public DateTime CanDeclareOtherRealmAt
        {
            get { return m_canDeclareOtherRealmAt; }
            set { m_canDeclareOtherRealmAt = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = true, Varchar = 255)]
        public string RevocationReason
        {
            get { return m_revocationReason; }
            set { m_revocationReason = value; Dirty = true; }
        }
    }
}
