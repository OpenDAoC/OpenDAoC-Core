namespace DOL.GS
{
	/// <summary>
	/// Events fired by supply camp system
	/// </summary>
	public enum SupplyCampEvent
	{
		/// <summary>Camp captured by realm</summary>
		Captured,

		/// <summary>Camp upgraded to new tier</summary>
		Upgraded,

		/// <summary>Guard killed at camp</summary>
		GuardKilled,

		/// <summary>Supplies withdrawn from camp</summary>
		SupplyWithdrawn,

		/// <summary>Supplies contributed toward upgrade</summary>
		SupplyContributed
	}
}