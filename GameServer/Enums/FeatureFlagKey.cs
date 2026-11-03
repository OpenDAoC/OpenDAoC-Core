namespace DOL.GS
{
	/// <summary>
	/// Identifies a supported feature flag. Adding a supported flag is a code
	/// change: a new enum member plus its stable key mapping in
	/// <c>FeatureFlagService</c>. Renaming a member must never change the
	/// persisted key.
	/// </summary>
	public enum FeatureFlagKey
	{
		NewCraftingUi = 1,
		ImprovedQuestTracker = 2,
		BypassStaffLogin = 3
	}
}
