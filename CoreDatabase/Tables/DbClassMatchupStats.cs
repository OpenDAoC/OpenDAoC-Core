using System;
using DOL.Database.Attributes;

namespace DOL.Database
{
	/// <summary>
	/// Database storage for class vs class matchup statistics
	/// Tracks historical win rates to adjust ELO K-factors for class balance
	/// ClassAId is ALWAYS the lower ID, ClassBId is ALWAYS the higher ID (normalized)
	/// </summary>
	[DataTable(TableName = "ClassMatchupStats")]
	public class DbClassMatchupStats : DataObject
	{
		private int m_matchupStatsID;
		private int m_classAId;
		private int m_classBId;
		private double m_classAScore;
		private double m_classBScore;
		private double m_totalMatches;
		private DateTime m_lastUpdated;

		[PrimaryKey(AutoIncrement = true)]
		public int MatchupStatsID
		{
			get { return m_matchupStatsID; }
			set
			{
				Dirty = true;
				m_matchupStatsID = value;
			}
		}

		/// <summary>
		/// Lower of the two class IDs (normalized)
		/// </summary>
		[DataElement(AllowDbNull = false, Index = true)]
		public int ClassAId
		{
			get { return m_classAId; }
			set
			{
				Dirty = true;
				m_classAId = value;
			}
		}

		/// <summary>
		/// Higher of the two class IDs (normalized)
		/// </summary>
		[DataElement(AllowDbNull = false, Index = true)]
		public int ClassBId
		{
			get { return m_classBId; }
			set
			{
				Dirty = true;
				m_classBId = value;
			}
		}

		/// <summary>
		/// Weighted score for ClassA in this matchup (fair fights contribute full weight)
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public double ClassAScore
		{
			get { return m_classAScore; }
			set
			{
				Dirty = true;
				m_classAScore = value;
			}
		}

		/// <summary>
		/// Weighted score for ClassB in this matchup (fair fights contribute full weight)
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public double ClassBScore
		{
			get { return m_classBScore; }
			set
			{
				Dirty = true;
				m_classBScore = value;
			}
		}

		/// <summary>
		/// Total number of matches between these two classes (weighted by fight fairness)
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public double TotalMatches
		{
			get { return m_totalMatches; }
			set
			{
				Dirty = true;
				m_totalMatches = value;
			}
		}

		/// <summary>
		/// Last time this matchup was updated
		/// </summary>
		[DataElement(AllowDbNull = false)]
		public DateTime LastUpdated
		{
			get { return m_lastUpdated; }
			set
			{
				Dirty = true;
				m_lastUpdated = value;
			}
		}

		public DbClassMatchupStats()
		{
			m_classAScore = 0.0;
			m_classBScore = 0.0;
			m_totalMatches = 0.0;
			m_lastUpdated = DateTime.UtcNow;
		}
	}
}
