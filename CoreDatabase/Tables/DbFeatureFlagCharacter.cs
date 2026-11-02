using DOL.Database.Attributes;

namespace DOL.Database
{
	/// <summary>
	/// Character-level grant for a feature flag. Uniqueness is enforced on the
	/// <c>(FlagKey, CharacterId)</c> pair.
	/// </summary>
	[DataTable(TableName = "FeatureFlagCharacter")]
	public class DbFeatureFlagCharacter : DataObject
	{
		/// <summary>
		/// Reference to the feature flag's stable key.
		/// </summary>
		[DataElement(AllowDbNull = false, Index = true, Unique = true, UniqueColumns = "CharacterId", Varchar = 64)]
		public string FlagKey { get; set; }

		/// <summary>
		/// Existing character database ID (<c>DbCoreCharacter.ObjectId</c>).
		/// </summary>
		[DataElement(AllowDbNull = false, Index = true, Varchar = 64)]
		public string CharacterId { get; set; }
	}
}