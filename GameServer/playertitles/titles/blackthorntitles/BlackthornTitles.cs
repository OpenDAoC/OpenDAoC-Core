using System;
using System.Linq;
using DOL.GS;
using DOL.GS.PlayerTitles;

namespace GameServer.playertitles.titles.BlackthornTitles
{
    public class AlphaReward : SimplePlayerTitle
    {

        public override string GetDescription(GamePlayer player)
        {
            return "Alpha Tester Reward";
        }
        
        public override string GetValue(GamePlayer source, GamePlayer player)
        {
            return "Dawnbringer";
        }
        
        public override bool IsSuitable(GamePlayer player)
        {
            DateTime accountCreationDateThreshold = new DateTime(2024, 1, 1); // Replace with the desired date
            return player.Client.Account.CreationDate < accountCreationDateThreshold ||
                   player.Client.Account.Characters.Any(character => character.BountyPoints > 25000 || character.Level is > 20 and < 50);
        }
    
    }
}
