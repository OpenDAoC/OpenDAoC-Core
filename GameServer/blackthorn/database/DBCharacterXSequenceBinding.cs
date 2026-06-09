using System;
using DOL.Database.Attributes;
using DOL.GS;

namespace DOL.Database
{
    [DataTable(TableName = "DOLCharactersXSequenceBinding")]
    public class DBCharacterXSequenceBinding : DataObject
    {
        private int m_DOLCharactersXSequenceBinding_ID;
        private int m_playerSpecId; // 1 or 2, not the dol_characters_specs_ID
        private int m_bindingSlot;
        private int m_bind1Skill;
        private string m_bind1Line;
        private string m_bind1SkillType;
        private int m_bind2Skill;
        private string m_bind2Line;
        private string m_bind2SkillType;
        private int m_bind3Skill;
        private string m_bind3Line;
        private string m_bind3SkillType;
        private string m_dOLCharactersObjectId;
        private DateTime m_lastModifiedTime;

        public DBCharacterXSequenceBinding()
        {
            m_lastModifiedTime = DateTime.Now;
        }

        [DataElement(AllowDbNull = false, Index = true, Varchar = 255)]
        public string DOLCharactersObjectId
        {
            get { return m_dOLCharactersObjectId; }
            set
            {
                Dirty = true;
                m_dOLCharactersObjectId = value;
            }
        }

        [DataElement(AllowDbNull = false, Index = false, Varchar = 0)]
        public int BindingSlot
        {
            get { return m_bindingSlot; }
            set
            {
                if (value == 0)
                    throw new ArgumentException("BindingSlot cannot be zero.");

                Dirty = true;
                m_bindingSlot = value;
            }
        }

        [DataElement(AllowDbNull = false, Index = false, Varchar = 0)]
        public int SpecId
        {
            get { return m_playerSpecId; }
            set
            {
                if (value <= 0) // backwards compatibility for old data that doesn't have a specId yet.
                    value = 1;

                Dirty = true;
                m_playerSpecId = value;
            }
        }

        [PrimaryKey(AutoIncrement = true)]
        public int DOLCharactersXSequenceBinding_ID
        {
            get { return m_DOLCharactersXSequenceBinding_ID; }
            set
            {
                Dirty = true;
                m_DOLCharactersXSequenceBinding_ID = value;
            }
        }

        [DataElement(AllowDbNull = false)]
        public DateTime LastModifiedTime
        {
            get { return m_lastModifiedTime; }
            set
            {
                Dirty = true;
                m_lastModifiedTime = value;
            }
        }

        [DataElement(AllowDbNull = true, Index = false, Varchar = 0)]
        public int Bind1Skill
        {
            get { return m_bind1Skill; }
            set
            {
                Dirty = true;
                m_bind1Skill = value;
            }
        }
        
        [DataElement(AllowDbNull = false)]
        public int Bind1SkillType { get; set; }

        [DataElement(AllowDbNull = true, Index = false, Varchar = 0)]
        public string Bind1Line
        {
            get { return m_bind1Line; }
            set
            {
                Dirty = true;
                m_bind1Line = value;
            }
        }

        [DataElement(AllowDbNull = true, Index = false, Varchar = 0)]
        public int Bind2Skill
        {
            get { return m_bind2Skill; }
            set
            {
                Dirty = true;
                m_bind2Skill = value;
            }
        }
        
        [DataElement(AllowDbNull = false)]
        public int Bind2SkillType { get; set; }

        [DataElement(AllowDbNull = true, Index = false, Varchar = 0)]
        public string Bind2Line
        {
            get { return m_bind2Line; }
            set
            {
                Dirty = true;
                m_bind2Line = value;
            }
        }

        [DataElement(AllowDbNull = true, Index = false, Varchar = 0)]
        public int Bind3Skill
        {
            get { return m_bind3Skill; }
            set
            {
                Dirty = true;
                m_bind3Skill = value;
            }
        }
        
        [DataElement(AllowDbNull = true)]
        public int Bind3SkillType { get; set; }

        [DataElement(AllowDbNull = true, Index = false, Varchar = 0)]
        public string Bind3Line
        {
            get { return m_bind3Line; }
            set
            {
                Dirty = true;
                m_bind3Line = value;
            }
        }
    }
}