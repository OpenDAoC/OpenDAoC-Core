using System;
using DOL.Database.Attributes;
using DOL.Events;
using DOL.GS;

namespace DOL.Database
{
    /// <summary>
    /// The bonus a player picked for one rank of one realm. Automatic rank bonuses are not stored,
    /// they come from the static catalog and are implied by the rank itself.
    /// </summary>
    [DataTable(TableName = "realm_standing_choice")]
    public class DBRealmStandingChoice : DataObject
    {
        private string m_accountName;
        private byte m_realm;
        private int m_rank;
        private int m_bonusId;
        private DateTime m_chosenAt;

        [PrimaryKey(AutoIncrement = true)]
        public int Id { get; set; }

        [DataElement(AllowDbNull = false, Index = true, Varchar = 100)]
        public string AccountName
        {
            get { return m_accountName; }
            set { m_accountName = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false)]
        public byte Realm
        {
            get { return m_realm; }
            set { m_realm = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false)]
        public int Rank
        {
            get { return m_rank; }
            set { m_rank = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false)]
        public int BonusId
        {
            get { return m_bonusId; }
            set { m_bonusId = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false)]
        public DateTime ChosenAt
        {
            get { return m_chosenAt; }
            set { m_chosenAt = value; Dirty = true; }
        }

        [ScriptLoadedEvent]
        public static void OnScriptCompiled(DOLEvent e, object sender, EventArgs args)
        {
            GameServer.Database.RegisterDataObject(typeof(DBRealmStandingChoice));
        }
    }
}
