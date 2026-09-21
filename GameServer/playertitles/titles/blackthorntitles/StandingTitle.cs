namespace DOL.GS.PlayerTitles
{
    /// <summary>
    /// Base for the titles an oath opens. They are freely selectable, so a holder wears one only if
    /// they pick it, and they are held per account and realm exactly as the oath is: a title earned
    /// in one realm says nothing about the others.
    ///
    /// Suitability is the oath plus the rank behind it, but it cannot be relied on alone: the title
    /// list is built during <c>LoadFromDatabase</c>, before <c>RealmStandingService.LoadForPlayer</c>
    /// has run, so every standing title reads as unsuitable at that moment.
    /// <see cref="RealmStandingTitles"/> puts the list right afterwards and is what actually grants
    /// and revokes these.
    /// </summary>
    public abstract class StandingTitle : SimplePlayerTitle
    {
        /// <summary>
        /// The rank in the sworn realm this title opens at. Zero is the oath alone, which is why
        /// swearing itself carries a title rather than only the ranks above it.
        /// </summary>
        protected abstract int MinimumRank { get; }

        public override string GetDescription(GamePlayer player)
        {
            return GetValue(player, player);
        }

        public override bool IsSuitable(GamePlayer player)
        {
            return RealmStandingTitles.IsEligible(player, MinimumRank);
        }
    }
}
