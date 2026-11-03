using DOL.Database;


namespace DOL.GS.RealmAbilities
{
	/// <summary>
	/// Stoicism realm ability
	/// </summary>
	public class AtlasOF_StoicismAbility :RealmAbility
	{
		public AtlasOF_StoicismAbility(DbAbility dba, int level) : base(dba, level) { }

		public override int MaxLevel { get { return 1; } }
		public override int CostForUpgrade(int level) { return 7; }
		public override bool CheckRequirement(GamePlayer player) { return player.Level >= 40; }

	}
}