using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
	/// <summary>
	/// Database table for LFG posting roles defining what classes are needed for each role
	/// </summary>
	[DataTable(TableName = "lfg_posting_role")]
	public class DbLfgPostingRole : DataObject
	{ 
		private string m_postingId;
		private string m_role;
		private int m_countNeeded = 1; 

		/// <summary>
		/// The LFG posting this role belongs to
		/// </summary>
		[DataElement(AllowDbNull = false, Index = true)]
		public string PostingId
		{
			get { return m_postingId; }
			set { Dirty = true; m_postingId = value; }
		} 
		[DataElement(AllowDbNull = false, Varchar = 255)]
		public string Role
		{
			get { return m_role; }
			set { Dirty = true; m_role = value; }
		}

        [DataElement(AllowDbNull = false)]
        public int CountNeeded
        {
            get { return m_countNeeded; }
            set { Dirty = true; m_countNeeded = value; }
        }
	}
}

