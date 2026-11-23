using System;
using DOL.Events;
using DOL.GS;

namespace GameServerScripts.Titles
{
    /// <summary>
    /// Titles earned through cumulative Against the Odds victories.
    /// </summary>
    public class UnfazedTitle : TranslatedNoGenderGenericEventPlayerTitle
    {
    	public override int MinimumLevel => EndGameMinimumLevel;

        public override DOLEvent Event => GamePlayerEvent.AgainstOddsWinsChanged;

        protected override Tuple<string, string> DescriptionValue =>
            new("Titles.AgainstOdds.Unfazed", "Titles.AgainstOdds.Unfazed");

        protected override Func<GamePlayer, bool> SuitableMethod =>
            player => player.AgainstOddsWins >= 500 && player.AgainstOddsWins < 1000;
    }

    public class UnyieldingTitle : TranslatedNoGenderGenericEventPlayerTitle
    {
    	public override int MinimumLevel => EndGameMinimumLevel;

        public override DOLEvent Event => GamePlayerEvent.AgainstOddsWinsChanged;

        protected override Tuple<string, string> DescriptionValue =>
            new("Titles.AgainstOdds.Unyielding", "Titles.AgainstOdds.Unyielding");

        protected override Func<GamePlayer, bool> SuitableMethod =>
            player => player.AgainstOddsWins >= 1000 && player.AgainstOddsWins < 2000;
    }

    public class UnconqueredTitle : TranslatedNoGenderGenericEventPlayerTitle
    {
    	public override int MinimumLevel => EndGameMinimumLevel;

        public override DOLEvent Event => GamePlayerEvent.AgainstOddsWinsChanged;

        protected override Tuple<string, string> DescriptionValue =>
            new("Titles.AgainstOdds.Unconquered", "Titles.AgainstOdds.Unconquered");

        protected override Func<GamePlayer, bool> SuitableMethod =>
            player => player.AgainstOddsWins >= 2000;
    }
}
