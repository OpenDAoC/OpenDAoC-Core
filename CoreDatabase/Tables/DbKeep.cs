using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
	/// <summary>
	/// DB Keep is database of keep
	/// </summary>
	[DataTable(TableName = "Keep")]
	public class DbKeep : DataObject
	{
		private string m_name;
		private ushort m_region;
		private int m_x;
		private int m_y;
		private int m_z;
		private ushort m_heading;
		private byte m_realm;
		private byte m_level;
		private byte m_targetLevel;
		private int m_keepID;
		private int m_KeepTemplateID;

        private string m_guildName;
		private int m_albionDifficultyLevel;
		private int m_midgardDifficultyLevel;
		private int m_hiberniaDifficultyLevel;
		private int m_originalRealm;
		private int m_type;
		private byte m_baseLevel;
		private string m_createInfo;
		private byte m_skinType;
		private DateTime m_capturedTime;
		private DateTime? m_levelChangeDueAt;


		public DbKeep()
		{
			m_name = string.Empty;
			m_albionDifficultyLevel = 1;
			m_midgardDifficultyLevel = 1;
			m_hiberniaDifficultyLevel = 1;
			m_type = 0; // Default = Any
			m_createInfo = string.Empty;
		}

		/// <summary>
		/// Create a keep row
		/// </summary>
		public DbKeep(string createInfo)
		{
			m_name = string.Empty;
			m_albionDifficultyLevel = 1;
			m_midgardDifficultyLevel = 1;
			m_hiberniaDifficultyLevel = 1;
			m_type = 0; // Default = Any
			m_createInfo = createInfo;
		}

		/// <summary>
		/// Index of keep
		/// </summary>
		[PrimaryKey]
		public int KeepID
		{
			get
			{
				return m_keepID;
			}
			set
			{
				Dirty = true;
				m_keepID = value;
			}
		}

		/// <summary>
		/// Name of keep
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public string Name
		{
			get
			{
				return m_name;
			}
			set
			{
				Dirty = true;
				m_name = value;
			}
		}

		/// <summary>
		/// Region of keep
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public ushort Region
		{
			get
			{
				return m_region;
			}
			set
			{
				Dirty = true;
				m_region = value;
			}
		}

		/// <summary>
		/// X position of keep
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int X
		{
			get
			{
				return m_x;
			}
			set
			{
				Dirty = true;
				m_x = value;
			}
		}

		/// <summary>
		/// Y position of keep
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int Y
		{
			get
			{
				return m_y;
			}
			set
			{
				Dirty = true;
				m_y = value;
			}
		}

		/// <summary>
		/// Z position of keep
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int Z
		{
			get
			{
				return m_z;
			}
			set
			{
				Dirty = true;
				m_z = value;
			}
		}

		/// <summary>
		/// heading of keep
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public ushort Heading
		{
			get
			{
				return m_heading;
			}
			set
			{
				Dirty = true;
				m_heading = value;
			}
		}

		/// <summary>
		/// Realm of keep
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public byte Realm
		{
			get
			{
				return m_realm;
			}
			set
			{
				Dirty = true;
				m_realm = value;
			}
		}

		/// <summary>
		/// Level of keep
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public byte Level
		{
			get
			{
				return m_level;
			}
			set
			{
				Dirty = true;
				m_level = value;
			}
		}

		/// <summary>
		/// The level selected by the guild for this keep
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public byte TargetLevel
		{
			get
			{
				return m_targetLevel;
			}
			set
			{
				Dirty = true;
				m_targetLevel = value;
			}
		}

		/// <summary>
		/// The UTC deadline for the current single-level change
		/// </summary>
		[DataElement(AllowDbNull = true)]
		public DateTime? LevelChangeDueAt
		{
			get
			{
				return m_levelChangeDueAt;
			}
			set
			{
				Dirty = true;
				m_levelChangeDueAt = value;
			}
		}

		/// <summary>
		/// The guild chich claim this keep
		/// </summary>
		[DataElement(AllowDbNull = true)]
		public string ClaimedGuildName
		{
			get
			{
				return m_guildName;
			}
			set
			{
				Dirty = true;
				m_guildName = value;
			}
		}

		/// <summary>
		/// Albion difficulty level
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int AlbionDifficultyLevel
		{
			get
			{
				return m_albionDifficultyLevel;
			}
			set
			{
				Dirty = true;
				m_albionDifficultyLevel = value;
			}
		}

		/// <summary>
		/// Midgard difficulty level
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int MidgardDifficultyLevel
		{
			get
			{
				return m_midgardDifficultyLevel;
			}
			set
			{
				Dirty = true;
				m_midgardDifficultyLevel = value;
			}
		}

		/// <summary>
		/// Hibernia difficulty level
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int HiberniaDifficultyLevel
		{
			get
			{
				return m_hiberniaDifficultyLevel;
			}
			set
			{
				Dirty = true;
				m_hiberniaDifficultyLevel = value;
			}
		}

		/// <summary>
		/// Realm at start
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int OriginalRealm
		{
			get
			{
				return m_originalRealm;
			}
			set
			{
				Dirty = true;
				m_originalRealm = value;
			}
		}

		/// <summary>
		/// Keep type
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int KeepType
		{
			get
			{
				return m_type;
			}
			set
			{
				Dirty = true;
				m_type = value;
			}
		}

		/// <summary>
		/// The base keep level
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public byte BaseLevel
		{
			get
			{
				return m_baseLevel;
			}
			set
			{
				Dirty = true; m_baseLevel = value;
			}
		}

		/// <summary>
		/// Use old or new skins for this keep.  0 = any, 1 = old, 2 = new
		/// Access via KeepSkinType
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public byte SkinType
		{
			get
			{
				return m_skinType;
			}
			set
			{
				Dirty = true; m_skinType = value;
			}
		}

		/// <summary>
		/// What skin type does this keep use?
		/// </summary>
		public EKeepSkinType KeepSkinType
		{
			get
			{
				return (EKeepSkinType)SkinType;
			}
			set
			{
				SkinType = (byte)value;
			}
		}

		[DataElement(AllowDbNull = false, Varchar = 255)]
		public string CreateInfo
		{
			get
			{
				return m_createInfo;
			}
			set
			{
				Dirty = true; m_createInfo = value;
			}
		}


        [DataElement(AllowDbNull = false)]
        public int KeepTemplateID
        {
            get
            {
                return m_KeepTemplateID;
            }
            set
            {
                Dirty = true;
                m_KeepTemplateID = value;
            }
        }

        /// <summary>
        /// The time when this keep was last captured
        /// </summary>
        [DataElement(AllowDbNull = true)]
        public DateTime CapturedTime
        {
            get
            {
                return m_capturedTime;
            }
            set
            {
                Dirty = true;
                m_capturedTime = value;
            }
        }

    }
}
