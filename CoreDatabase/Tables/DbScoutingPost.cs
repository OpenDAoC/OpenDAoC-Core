using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
	/// <summary>
	/// Database table for scouting posts - capturable objectives that provide directional intel on enemy groups
	/// </summary>
	[DataTable(TableName = "ScoutingPost")]
	public class DbScoutingPost : DataObject
	{
		private int m_postID;
		private string m_name;
		private ushort m_region;
		private int m_x;
		private int m_y;
		private int m_z;
		private ushort m_heading;
		private byte m_realm;
		private byte m_originalRealm;
		private int m_captureRadius;
		private DateTime m_lastCaptureTime;
		private DateTime m_lastRefreshTime;
		private ushort m_model;
		private int m_linkedKeepID;

		public DbScoutingPost()
		{
			m_name = string.Empty;
			m_captureRadius = 500;
			m_model = 1; // Invisible base - only banner objects are visible
		}

		/// <summary>
		/// Primary key - unique post identifier
		/// </summary>
		[PrimaryKey(AutoIncrement = true)]
		public int PostID
		{
			get { return m_postID; }
			set { Dirty = true; m_postID = value; }
		}

		/// <summary>
		/// Display name of the scouting post
		/// </summary>
		[DataElement(AllowDbNull = false, Varchar = 100)]
		public string Name
		{
			get { return m_name; }
			set { Dirty = true; m_name = value; }
		}

		/// <summary>
		/// Region ID where the post is located
		/// </summary>
		[DataElement(AllowDbNull = false, Index = true)]
		public ushort Region
		{
			get { return m_region; }
			set { Dirty = true; m_region = value; }
		}

		/// <summary>
		/// X coordinate in the world
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int X
		{
			get { return m_x; }
			set { Dirty = true; m_x = value; }
		}

		/// <summary>
		/// Y coordinate in the world
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int Y
		{
			get { return m_y; }
			set { Dirty = true; m_y = value; }
		}

		/// <summary>
		/// Z coordinate in the world
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int Z
		{
			get { return m_z; }
			set { Dirty = true; m_z = value; }
		}

		/// <summary>
		/// Heading/rotation of the post
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public ushort Heading
		{
			get { return m_heading; }
			set { Dirty = true; m_heading = value; }
		}

		/// <summary>
		/// Current controlling realm (0=None, 1=Albion, 2=Midgard, 3=Hibernia)
		/// </summary>
		[DataElement(AllowDbNull = false, Index = true)]
		public byte Realm
		{
			get { return m_realm; }
			set { Dirty = true; m_realm = value; }
		}

		/// <summary>
		/// Original/home realm of the post
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public byte OriginalRealm
		{
			get { return m_originalRealm; }
			set { Dirty = true; m_originalRealm = value; }
		}

		/// <summary>
		/// Radius in which players can capture the post
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public int CaptureRadius
		{
			get { return m_captureRadius; }
			set { Dirty = true; m_captureRadius = value; }
		}

		/// <summary>
		/// Timestamp of the last time this post was captured
		/// </summary>
		[DataElement(AllowDbNull = true)]
		public DateTime LastCaptureTime
		{
			get { return m_lastCaptureTime; }
			set { Dirty = true; m_lastCaptureTime = value; }
		}

		/// <summary>
		/// Timestamp of the last time this post was refreshed (proximity-based ownership extension)
		/// </summary>
		[DataElement(AllowDbNull = true)]
		public DateTime LastRefreshTime
		{
			get { return m_lastRefreshTime; }
			set { Dirty = true; m_lastRefreshTime = value; }
		}

		/// <summary>
		/// Visual model ID for the post object
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public ushort Model
		{
			get { return m_model; }
			set { Dirty = true; m_model = value; }
		}

		/// <summary>
		/// KeepID this post is linked to, or 0 when unlinked
		/// </summary>
		[DataElement(AllowDbNull = true, Index = true)]
		public int LinkedKeepID
		{
			get { return m_linkedKeepID; }
			set { Dirty = true; m_linkedKeepID = value; }
		}
	}
}
