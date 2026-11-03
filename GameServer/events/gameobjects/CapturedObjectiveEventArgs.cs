using System;
using DOL.GS;
using DOL.GS.Keeps;
using DOL.GS.Quests;

namespace DOL.Events
{
	/// <summary>
	/// Shared shape of the realm objective capture events consumed by
	/// <see cref="DQRQuestGoal.GoalType.CaptureScoutCamp"/> and <see cref="DQRQuestGoal.GoalType.CaptureKeep"/>
	/// quest goals, so <see cref="CaptureGoalRule"/> can qualify both without knowing the concrete type.
	/// </summary>
	public interface ICapturedObjectiveEventArgs
	{
		string CapturedName { get; }
		ushort CapturedRegionID { get; }
		bool CapturedInFrontier { get; }
		int CapturedLevel { get; }
		eRealm CapturingRealm { get; }
		eRealm PreviousRealm { get; }
	}

	/// <summary>
	/// Fired on every player credited with taking a scouting post for their realm.
	/// </summary>
	public class ScoutCampCapturedEventArgs : EventArgs, ICapturedObjectiveEventArgs
	{
		public ScoutCampCapturedEventArgs(GameScoutingPost post, eRealm previousRealm, eRealm capturingRealm)
		{
			Post = post;
			PreviousRealm = previousRealm;
			CapturingRealm = capturingRealm;
		}

		public GameScoutingPost Post { get; }

		/// <summary>
		/// Exposed so the trigger name predicates that already work on kill and interact events
		/// also work on scout camp captures.
		/// </summary>
		public GameObject Target => Post;

		public string CapturedName => Post?.PostName;
		public ushort CapturedRegionID => Post?.CurrentRegionID ?? 0;
		public bool CapturedInFrontier => NamedKillGoalRule.IsFrontierZone(Post?.CurrentZone);

		/// <summary>
		/// Scouting posts have no level, so a minimum level constraint never rejects them.
		/// </summary>
		public int CapturedLevel => 0;

		public eRealm CapturingRealm { get; }
		public eRealm PreviousRealm { get; }
	}

	/// <summary>
	/// Fired on every player credited with taking a keep or tower for their realm.
	/// </summary>
	public class KeepCapturedEventArgs : EventArgs, ICapturedObjectiveEventArgs
	{
		public KeepCapturedEventArgs(AbstractGameKeep keep, eRealm previousRealm, eRealm capturingRealm)
		{
			Keep = keep;
			PreviousRealm = previousRealm;
			CapturingRealm = capturingRealm;
		}

		public AbstractGameKeep Keep { get; }

		public bool IsTower => Keep is GameKeepTower;

		public string CapturedName => Keep?.Name;
		public ushort CapturedRegionID => Keep?.CurrentRegion?.ID ?? 0;
		public bool CapturedInFrontier => NamedKillGoalRule.IsFrontierZone(Keep?.CurrentZone);
		public int CapturedLevel => Keep?.Level ?? 0;

		public eRealm CapturingRealm { get; }
		public eRealm PreviousRealm { get; }
	}
}
