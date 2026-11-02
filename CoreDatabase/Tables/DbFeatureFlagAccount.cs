using DOL.Database.Attributes;

namespace DOL.Database
{
	/// <summary>
	/// Account-level grant for a feature flag. Uniqueness is enforced on the
	/// <c>(FlagKey, AccountName)</c> pair.
	/// </summary>
	[DataTable(TableName = "FeatureFlagAccount")]
	public class DbFeatureFlagAccount : DataObject
	{
		/// <summary>
		/// Reference to the feature flag's stable key.
		/// </summary>
		[DataElement(AllowDbNull = false, Index = true, Unique = true, UniqueColumns = "AccountName", Varchar = 64)]
		public string FlagKey { get; set; }

		/// <summary>
		/// Reference to <c>DbAccount.Name</c>.
		/// </summary>
		[DataElement(AllowDbNull = false, Index = true, Varchar = 255)]
		public string AccountName { get; set; }
	}
}