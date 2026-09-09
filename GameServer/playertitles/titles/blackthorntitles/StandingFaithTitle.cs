namespace DOL.GS.PlayerTitles
{
    /// <summary>
    /// The faith title, whose wording each realm has its own of. One class covers all three because
    /// realm standing is held per realm, so the owner's realm already says which wording applies.
    /// </summary>
    public class StandingFaithTitle : StandingTitle
    {
        public override string GetValue(GamePlayer source, GamePlayer player)
        {
            return player?.Realm switch
            {
                eRealm.Albion => "Knight of the Table",
                eRealm.Midgard => "Chosen of the Aesir",
                eRealm.Hibernia => "Blessed of the Dagda",
                _ => "Oathsworn"
            };
        }
    }
}
