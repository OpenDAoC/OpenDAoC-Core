namespace DOL.GS.PlayerTitles
{
    /// <summary>
    /// Forced title shown to everyone while the player is in Race to 50 mode.
    /// </summary>
    public class RacerTitle : SimplePlayerTitle
    {
        public const string TitleValue = "Racing";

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
            return CharacterModeRules.IsRaceTo50(player);
        }

        /// <summary>
        /// The title remains forced until the player finishes Race to 50.
        /// </summary>
        public override bool IsForced(GamePlayer player)
        {
            return CharacterModeRules.IsRaceTo50(player);
        }
    }
}
