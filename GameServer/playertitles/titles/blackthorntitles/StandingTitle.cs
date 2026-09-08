namespace DOL.GS.PlayerTitles
{
    /// <summary>
    /// Base for the titles the <see cref="EStandingBonus.Title"/> realm standing bonus hands over.
    /// They are freely selectable, so a holder wears one only if they pick it, and they are held per
    /// account and realm exactly as the bonus is.
    ///
    /// Suitability is the bonus and nothing else, but it cannot be relied on alone: the title list is
    /// built during <c>LoadFromDatabase</c>, before <c>RealmStandingService.LoadForPlayer</c> has run,
    /// so every standing title reads as unsuitable at that moment. <see cref="RealmStandingTitles"/>
    /// puts the list right afterwards and is what actually grants and revokes these.
    /// </summary>
    public abstract class StandingTitle : SimplePlayerTitle
    {
        public override string GetDescription(GamePlayer player)
        {
            return GetValue(player, player);
        }

        public override bool IsSuitable(GamePlayer player)
        {
            return RealmStandingTitles.IsEligible(player);
        }
    }
}
