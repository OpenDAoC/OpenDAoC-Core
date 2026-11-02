using DOL.Database.Attributes;

namespace DOL.Database
{
	/// <summary>
	/// A feature flag configuration. The primary key is the stable string key
	/// mapped from <c>FeatureFlagKey</c>; the master switch, description, and
	/// privilege threshold are all editable through the administrative API.
	/// </summary>
	[DataTable(TableName = "FeatureFlag")]
	public class DbFeatureFlag : DataObject
	{
		/// <summary>
		/// Stable string key mapped from the feature flag enum. Renaming the enum
		/// member must never change this value.
		/// </summary>
		[PrimaryKey]
		public string Key
		{
			get => _key;
			set { _key = value; Dirty = true; }
		}
		private string _key;

		/// <summary>
		/// Master switch. When false the flag is disabled for every account and character.
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public bool IsActive
		{
			get => _isActive;
			set { _isActive = value; Dirty = true; }
		}
		private bool _isActive;

		/// <summary>
		/// Administrative description of the flag.
		/// </summary>
		[DataElement(AllowDbNull = true, Varchar = 255)]
		public string Description
		{
			get => _description;
			set { _description = value; Dirty = true; }
		}
		private string _description;

		/// <summary>
		/// Minimum privilege level. A value of 0 means no privilege rule; when set
		/// the flag applies to the configured level and every level above it.
		/// The column is nullable so legacy rows without a rule read back as 0.
		/// </summary>
		[DataElement(AllowDbNull = true)]
		public int MinPrivLevel
		{
			get => _minPrivLevel;
			set { _minPrivLevel = value; Dirty = true; }
		}
		private int _minPrivLevel;

		/// <summary>
		/// Version used for optimistic concurrency. Every successful configuration
		/// or grant mutation increments this value.
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int Revision
		{
			get => _revision;
			set { _revision = value; Dirty = true; }
		}
		private int _revision;
	}
}