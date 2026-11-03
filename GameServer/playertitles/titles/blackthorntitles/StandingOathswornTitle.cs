namespace DOL.GS.PlayerTitles
{
    /// <summary>
    /// The title every sworn player may wear, whatever rank they hold. One wording for all three
    /// realms: the point of it is the oath itself, which is the same promise everywhere.
    /// </summary>
    public class StandingOathswornTitle : StandingTitle
    {
        protected override int MinimumRank => 0;

        public override string GetValue(GamePlayer source, GamePlayer player)
        {
            return "Oathsworn";
        }
    }
}
