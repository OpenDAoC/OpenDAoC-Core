using DOL.Database.Attributes;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DOL.Database
{
    [DataTable(TableName ="BrokenItemCraft")]
    public class DbBrokenItemCraft : DataObject
    {
        #region Members
        private string m_parentRecipeId;
        private string m_owningPlayerId;
        private string m_keepName;
        private DateTime m_completionTime;
        #endregion

        #region Constructors
        public DbBrokenItemCraft(string parentRecipeId, string owningPlayerId, String keepName, DateTime completionTime)
        {
            AllowAdd = true;
            AllowDelete = true;

            m_parentRecipeId = parentRecipeId;
            m_owningPlayerId = owningPlayerId;
            m_keepName = keepName;
            m_completionTime = completionTime;
        }

        public DbBrokenItemCraft()
        {
            AllowAdd = true;
            AllowDelete = true;
        }
        #endregion

        #region Data Fields
        [DataElement(AllowDbNull = false)]
        public string ParentRecipeId
        {
            get
            {
                return m_parentRecipeId;
            }
            set
            {
                Dirty = true;
                m_parentRecipeId = value;
            }
        }

        [DataElement(AllowDbNull = false)]
        public string OwningPlayerId
        {
            get
            { 
                return m_owningPlayerId; 
            }
            set
            {
                Dirty = true;
                m_owningPlayerId = value;
            }
        }

        [DataElement(AllowDbNull = false)]
        public string KeepName
        {
            get
            {
                return m_keepName;
            }
            set
            {
                Dirty = true;
                m_keepName = value;
            }
        }

        [DataElement(AllowDbNull = false)]
        public DateTime CompletionTime
        {
            get
            {
                return m_completionTime; 
            }
            set
            {
                Dirty = true;
                m_completionTime = value;
            }
        }
        #endregion
    }
}
