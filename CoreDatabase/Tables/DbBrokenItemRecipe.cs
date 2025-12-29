using DOL.Database.Attributes;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DOL.Database
{
    [DataTable(TableName ="BrokenItemRecipe", PreCache = true)]
    public class DbBrokenItemRecipe : DataObject
    {
        #region Members
        private string m_brokenItemRecipeId;
        private string m_input_id_nb;
        private string m_output_id_nb;
        private int m_craftTime;
        #endregion

        public DbBrokenItemRecipe(string brokenItemRecipeId, string input_id_nb, string output_id_nb, int craftTime)
        {
            AllowAdd = false;
            AllowDelete = false;

            m_brokenItemRecipeId = brokenItemRecipeId;
            m_input_id_nb = input_id_nb;
            m_output_id_nb = output_id_nb;
            m_craftTime = craftTime;
        }

        public DbBrokenItemRecipe()
        {
            AllowAdd = false;
            AllowDelete = false;
        }

        /// <summary>
        /// Unique identifier for this recipe
        /// </summary>
        [PrimaryKey]
        public string BrokenItemRecipeId
        {
            get
            {
                return m_brokenItemRecipeId;
            }
            set
            {
                Dirty = true;
                m_brokenItemRecipeId = value;
            }
        }

        /// <summary>
        /// Unique identifier of the Item Template this recipe can act on
        /// </summary>
        [DataElement(AllowDbNull = false, Index = true)]
        public string Input_id_nb
        {
            get
            {
                return m_input_id_nb;
            }
            set
            {
                Dirty = true;
                m_input_id_nb = value;
            }
        }

        /// <summary>
        /// Unique identifier of the Item Template this recipe will yield
        /// </summary>
        [DataElement(AllowDbNull = false)]
        public string Output_id_nb
        {
            get
            {
                return m_output_id_nb;
            }
            set
            {
                Dirty = true;
                m_output_id_nb = value;
            }
        }

        /// <summary>
        /// The time this craft will take to complete in hours (0 for instantaneous completion)
        /// </summary>
        [DataElement(AllowDbNull = false)]
        public int CraftTime
        {
            get
            { 
                return m_craftTime;
            }
            set
            {
                Dirty = true;
                m_craftTime = value;
            }
        }
    }
}
