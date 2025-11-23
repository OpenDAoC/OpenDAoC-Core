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
        private string m_processingUniqueItemId;
        private string m_owningPlayerId;
        private string m_processingNpcId;
        private DateTime m_completionTime;
        #endregion

        #region Constructors
        public DbBrokenItemCraft(string parentRecipeId, string itemId, string playerId, String npcId, DateTime completionTime)
        {
            AllowAdd = true;
            AllowDelete = true;

            m_parentRecipeId = parentRecipeId;
            m_processingUniqueItemId = itemId;
            m_owningPlayerId = playerId;
            m_processingNpcId = npcId;
            m_completionTime = completionTime;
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
        public string ProcessingUniqueItemId
        {
            get
            {
                return m_processingUniqueItemId;
            }
            set
            {
                Dirty = true;
                m_processingUniqueItemId = value;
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
        public string ProcessingNpcId
        {
            get
            {
                return m_processingNpcId;
            }
            set
            {
                Dirty = true;
                m_processingNpcId = value;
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
