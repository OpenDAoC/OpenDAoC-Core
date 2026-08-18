using DOL.Database.Attributes;

namespace DOL.Database
{
	/// <summary>
	/// Database Storage of Tasks
	/// </summary>
	[DataTable(TableName="TimeXLevel")]
	public class DbTimeXLevel : DataObject
	{
		protected int       m_TimeXLevel_ID;
		protected string	m_characterid = string.Empty;
		protected string	m_characterName = string.Empty;
		protected int       m_realm;
		protected string	m_characterClass = string.Empty;
		protected int 		m_level;
		protected int		m_hardcore;
		protected string	m_timetolevel = string.Empty;
		protected long 	    m_secondstolevel;
		protected long 	    m_hourstolevel;
		protected string	m_experienceSourceData = "{}";
		protected long      m_downlevelExperience;
		protected string    m_accountName = string.Empty;
		protected int       m_characterModes;
		protected System.DateTime m_recordedAt = System.DateTime.MinValue;

		public DbTimeXLevel() { }

		[PrimaryKey(AutoIncrement=true)]
		public int TimeXLevel_ID {
			get { return m_TimeXLevel_ID; }
			set { m_TimeXLevel_ID = value; }
		}

		[DataElement(AllowDbNull=false,Unique=false)]
		public string Character_ID
		{
			get {return m_characterid;}
			set
			{
				Dirty = true;
				m_characterid = value;
			}
		}

		[DataElement(AllowDbNull=false,Unique=false)]
		public string Character_Name
		{
			get {return m_characterName;}
			set
			{
				Dirty = true;
				m_characterName = value;
			}
		}

		[DataElement(AllowDbNull=false,Unique=false)]
		public int Character_Realm
		{
			get {return m_realm;}
			set
			{
				Dirty = true;
				m_realm = value;
			}
		}

		[DataElement(AllowDbNull=false,Unique=false)]
		public string Character_Class
		{
			get {return m_characterClass;}
			set
			{
				Dirty = true;
				m_characterClass = value;
			}
		}

		[DataElement(AllowDbNull=false,Unique=false,IndexColumns=nameof(Character_ID))]
		public int Character_Level
		{
			get {return m_level;}
			set
			{
				Dirty = true;
				m_level = value;
			}
		}

		[DataElement(AllowDbNull= false, Unique=false)]
		public int Hardcore
		{
			get {return m_hardcore;}
			set
			{
				Dirty = true;
				m_hardcore = value;
			}
		}

		[DataElement(AllowDbNull= false, Unique=false)]
		public string TimeToLevel
		{
			get {return m_timetolevel;}
			set
			{
				Dirty = true;
				m_timetolevel = value;
			}
		}

		[DataElement(AllowDbNull= false, Unique=false)]
		public long SecondsToLevel
		{
			get {return m_secondstolevel;}
			set
			{
				Dirty = true;
				m_secondstolevel = value;
			}
		}

		[DataElement(AllowDbNull= false, Unique=false)]
		public long HoursToLevel
		{
			get {return m_hourstolevel;}
			set
			{
				Dirty = true;
				m_hourstolevel = value;
			}
		}

		[DataElement(AllowDbNull= false, Unique=false)]
		public string ExperienceSourceData
		{
			get {return m_experienceSourceData;}
			set
			{
				Dirty = true;
				m_experienceSourceData = string.IsNullOrWhiteSpace(value) ? "{}" : value;
			}
		}

		[DataElement(AllowDbNull=false,Unique=false)]
		public long DownlevelExperience
		{
			get {return m_downlevelExperience;}
			set
			{
				Dirty = true;
				m_downlevelExperience = value;
			}
		}

		[DataElement(AllowDbNull=false, Unique=false)]
		public string AccountName
		{
			get { return m_accountName; }
			set { Dirty = true; m_accountName = value ?? string.Empty; }
		}

		[DataElement(AllowDbNull=false, Unique=false, Index=true)]
		public int CharacterModes
		{
			get { return m_characterModes; }
			set { Dirty = true; m_characterModes = value; }
		}

		[DataElement(AllowDbNull=true, Unique=false)]
		public System.DateTime RecordedAt
		{
			get { return m_recordedAt; }
			set { Dirty = true; m_recordedAt = value; }
		}
	}
}
