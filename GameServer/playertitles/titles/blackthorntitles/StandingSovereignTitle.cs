namespace DOL.GS.PlayerTitles
{
    /// <summary>
    /// The title at the top of the ladder, opened at rank 8. Each realm names it in its own tongue,
    /// so the wording is the reward as much as the rank is.
    /// </summary>
    public class StandingSovereignTitle : StandingTitle
    {
        protected override int MinimumRank => 8;

        public override string GetValue(GamePlayer source, GamePlayer player)
        {
            return player?.Realm switch
            {
                eRealm.Albion => "Princeps Regni",
                eRealm.Midgard => "Fyrirmadr",
                eRealm.Hibernia => "Ardam na Riochta",
                _ => "Oathsworn"
            };
        }
    }
}
