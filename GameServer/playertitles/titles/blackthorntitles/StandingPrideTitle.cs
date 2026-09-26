namespace DOL.GS.PlayerTitles
{
    /// <summary>
    /// The middle title, opened at rank 5. The realm is named rather than evoked, because this is
    /// the rank at which a sworn player is being held up as an example of it.
    /// </summary>
    public class StandingPrideTitle : StandingTitle
    {
        protected override int MinimumRank => 5;

        public override string GetValue(GamePlayer source, GamePlayer player)
        {
            return player?.Realm switch
            {
                eRealm.Albion => "Pride of Albion",
                eRealm.Midgard => "Pride of Midgard",
                eRealm.Hibernia => "Pride of Hibernia",
                _ => "Oathsworn"
            };
        }
    }
}
