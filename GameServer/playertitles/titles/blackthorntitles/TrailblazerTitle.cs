namespace DOL.GS.PlayerTitles
{
    /// <summary>
    /// Account-wide title awarded to players with the Trailblazer entitlement.
    /// </summary>
    public class TrailblazerTitle : SimplePlayerTitle
    {
        public const string TitleValue = "Trailblazer";

        public override string GetDescription(GamePlayer player)
        {
            return TitleValue;
        }

        public override string GetValue(GamePlayer source, GamePlayer player)
        {
            return TitleValue;
        }

        public override bool IsSuitable(GamePlayer player)
        {
            return CharacterModeRules.HasAccountCustomParam(
                player?.Client?.Account?.CustomParams,
                CharacterModeRules.I50TrailblazerParamKey);
        }
    }
}
