using System;
using DOL.GS;
using DOL.GS.PlayerTitles;

namespace DOL.GS.PlayerTitles
{
    /// <summary>
    /// Predator Combat Rank Title - dynamically shows player's current realm-specific rank
    /// Unlocked for any player who has participated in the Predator system
    /// </summary>
    public class PredatorTitle : SimplePlayerTitle
    {
        public override string GetDescription(GamePlayer player)
        {
            var reputation = PredatorReputation.GetOrCreateReputation(player);
            var rankTitle = reputation.GetRankTitle();
            return $"{rankTitle} (Predator Rank {(int)reputation.GetCurrentRank()})";
        }

        public override string GetValue(GamePlayer source, GamePlayer player)
        {
            var reputation = PredatorReputation.GetOrCreateReputation(player);
            return reputation.GetRankTitle();
        }

        public override bool IsSuitable(GamePlayer player)
        {
            // Title is unlocked once player has participated in Predator (has any kills or deaths)
            var reputation = PredatorReputation.GetOrCreateReputation(player);
            return reputation.TotalKills > 0 || reputation.TotalDeaths > 0;
        }
    }
}
