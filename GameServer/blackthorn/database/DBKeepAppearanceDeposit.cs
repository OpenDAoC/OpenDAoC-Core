using System;
using DOL.Database.Attributes;
using DOL.Events;
using DOL.GS;

namespace DOL.Database
{
    /// <summary>
    /// A skin or glow pattern an Extraction Crafter handed to a keep lord. It belongs to the
    /// account and realm that deposited it at that keep, and is never spent: every reforge there
    /// may draw on it for as long as the account holds the bonus in that realm. The rows outlive
    /// the bonus, so giving up the oath hides a repertoire rather than wiping it.
    ///
    /// The pattern item itself is destroyed on deposit, so everything needed to apply it again is
    /// copied here: the captured appearance and its restrictions for a skin, the stock pattern's
    /// template for a glow.
    /// </summary>
    [DataTable(TableName = "keep_appearance_deposit")]
    public class DBKeepAppearanceDeposit : DataObject
    {
        private string m_accountName;
        private byte m_realm;
        private int m_keepId;
        private int m_kind;
        private string m_name;
        private int m_model;
        private byte m_extension;
        private int m_objectType;
        private int m_itemType;
        private int m_typeDamage;
        private int m_patternRealm;
        private string m_allowedClasses;
        private string m_patternTemplateId;
        private string m_depositedBy;
        private DateTime m_depositedAt;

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

        [DataElement(AllowDbNull = false, Index = true)]
        public int KeepId
        {
            get { return m_keepId; }
            set { m_keepId = value; Dirty = true; }
        }

        /// <summary>An <see cref="EExtractionKind"/>.</summary>
        [DataElement(AllowDbNull = false)]
        public int Kind
        {
            get { return m_kind; }
            set { m_kind = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false)]
        public string Name
        {
            get { return m_name; }
            set { m_name = value; Dirty = true; }
        }

        /// <summary>The captured model of a skin. 0 for a glow.</summary>
        [DataElement(AllowDbNull = false)]
        public int Model
        {
            get { return m_model; }
            set { m_model = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false)]
        public byte Extension
        {
            get { return m_extension; }
            set { m_extension = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false)]
        public int ObjectType
        {
            get { return m_objectType; }
            set { m_objectType = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false)]
        public int ItemType
        {
            get { return m_itemType; }
            set { m_itemType = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false)]
        public int TypeDamage
        {
            get { return m_typeDamage; }
            set { m_typeDamage = value; Dirty = true; }
        }

        /// <summary>The realm lock the skin was cut with, 0 for none.</summary>
        [DataElement(AllowDbNull = false)]
        public int PatternRealm
        {
            get { return m_patternRealm; }
            set { m_patternRealm = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = true)]
        public string AllowedClasses
        {
            get { return m_allowedClasses; }
            set { m_allowedClasses = value; Dirty = true; }
        }

        /// <summary>The stock glow pattern template whose family a glow deposit opens. Empty for a skin.</summary>
        [DataElement(AllowDbNull = true, Varchar = 255)]
        public string PatternTemplateId
        {
            get { return m_patternTemplateId; }
            set { m_patternTemplateId = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = true)]
        public string DepositedBy
        {
            get { return m_depositedBy; }
            set { m_depositedBy = value; Dirty = true; }
        }

        [DataElement(AllowDbNull = false)]
        public DateTime DepositedAt
        {
            get { return m_depositedAt; }
            set { m_depositedAt = value; Dirty = true; }
        }

        [ScriptLoadedEvent]
        public static void OnScriptCompiled(DOLEvent e, object sender, EventArgs args)
        {
            GameServer.Database.RegisterDataObject(typeof(DBKeepAppearanceDeposit));
        }
    }
}
