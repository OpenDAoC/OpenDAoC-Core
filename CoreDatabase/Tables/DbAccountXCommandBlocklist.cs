using DOL.Database.Attributes;

namespace DOL.Database
{
	/// <summary>
	/// Account Command Blocklist - prevents specific accounts from using specific commands
	/// </summary>
	[DataTable(TableName = "AccountXCommandBlocklist")]
	public class DbAccountXCommandBlocklist : DataObject
	{
		private int m_id;
		private string m_accountName;
		private string m_commandName;

		/// <summary>
		/// Auto-incrementing primary key
		/// </summary>
		[PrimaryKey(AutoIncrement = true)]
		public int ID
		{
			get { return m_id; }
			set { Dirty = true; m_id = value; }
		}

		/// <summary>
		/// Account name reference
		/// </summary>
		[DataElement(AllowDbNull = false, Index = true, Varchar = 255)]
		public string AccountName
		{
			get { return m_accountName; }
			set { Dirty = true; m_accountName = value; }
		}

		/// <summary>
		/// Command name to blocklist (without leading / or &)
		/// </summary>
		[DataElement(AllowDbNull = false, Index = true, Varchar = 100)]
		public string CommandName
		{
			get { return m_commandName; }
			set { Dirty = true; m_commandName = value; }
		}

		/// <summary>
		/// Create new instance of <see cref="DbAccountXCommandBlocklist"/> with account and command
		/// </summary>
		/// <param name="accountName">Account Name</param>
		/// <param name="commandName">Command Name (without leading / or &)</param>
		public DbAccountXCommandBlocklist(string accountName, string commandName)
		{
			AccountName = accountName;
			CommandName = commandName;
		}

		/// <summary>
		/// Create new instance of <see cref="DbAccountXCommandBlocklist"/>
		/// </summary>
		public DbAccountXCommandBlocklist()
		{
		}
	}
}
