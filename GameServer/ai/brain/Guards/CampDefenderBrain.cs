namespace DOL.AI.Brain
{
	/// <summary>
	/// Guard brain with a per-defender aggro radius, used by supply camp guards and siege merchants.
	/// </summary>
	public class CampDefenderBrain : GuardBrain
	{
		private readonly int _aggroRange;

		public CampDefenderBrain(int aggroRange)
		{
			_aggroRange = aggroRange;
		}

		public override int AggroRange => _aggroRange;
	}
}
