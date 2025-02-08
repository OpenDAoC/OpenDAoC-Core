using System;
using System.Linq;
using DOL.Database;
using DOL.GS;
using DOL.GS.PlayerTitles;

namespace DOL.GS.PlayerTitles
{
    public class AlphaReward : SimplePlayerTitle
    {

        public override string GetDescription(GamePlayer player)
        {
            return "Dawnbringer (Alpha Tester)";
        }
        
        public override string GetValue(GamePlayer source, GamePlayer player)
        {
            return "Dawnbringer";
        }
        
        public override bool IsSuitable(GamePlayer player)
        {
            var hasParam = GameServer.Database.SelectObject<DbAccountXCustomParam>(DB.Column("KeyName").IsEqualTo("AlphaTester").And(DB.Column("Name").IsEqualTo(player.Client.Account.Name)));
            //DateTime accountCreationDateThreshold = new DateTime(2024, 1, 1); // Replace with the desired date
            //return player.Client.Account.CreationDate < accountCreationDateThreshold ||
             //      player.Client.Account.Characters.Any(character => character.RealmPoints > 553500 || character.Level is > 20 and < 49);
             return hasParam != null;
        }
    
    }
}
