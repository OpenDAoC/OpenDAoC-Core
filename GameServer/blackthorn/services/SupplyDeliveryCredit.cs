using DOL.GS.Keeps;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    /// <summary>
    /// Who earns what for moving supplies around.
    ///
    /// | Where the supplies came from                 | Item                 | Delivery credit |
    /// |----------------------------------------------|----------------------|-----------------|
    /// | Supply pile spawned around a siege           | Battlefield Supplies | yes, once       |
    /// | Friendly siege salvage, enemy siege wreckage | Supplies             | no              |
    ///
    /// Credit is 1 contribution per battlefield supply delivered to a keep or camp of your realm,
    /// and counts towards siege participation when that keep (or the camp's linked keep) is under
    /// siege. Depositing consumes the item, so each battlefield supply is credited at most once
    /// no matter how many hands it passed through. Stores cannot be withdrawn from, so nothing
    /// deposited can come back out to be delivered again; the old withdrawal balance is still kept as
    /// a guard should a withdrawal path ever return (<see cref="OnWithdrawn"/>).
    /// </summary>
    public static class SupplyDeliveryCredit
    {
        public static void OnDelivered(GamePlayer player, int amount, bool fresh, AbstractGameKeep keep, GameSupplyCamp camp)
        {
            if (player is not BTPlayer btPlayer || amount <= 0)
                return;

            if (!fresh)
            {
                btPlayer.FrontierParticipant?.SettleKeepSupplyWithdrawal(amount);
                player.Out.SendMessage("These supplies have already been delivered once and earn no contribution.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            int credited = FrontierParticipationService.PlayerSuppliesKeep(btPlayer, amount);

            if (credited < amount)
                player.Out.SendMessage($"{amount - credited} of these supplies offset supplies you withdrew earlier and earn no contribution.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            if (credited <= 0)
                return;

            AbstractGameKeep siegeKeep = keep;

            if (siegeKeep == null && camp != null && camp.LinkedKeepID != 0)
                siegeKeep = GameServer.KeepManager.GetKeepByID(camp.LinkedKeepID);

            SiegeAwardService.RecordSupplyDelivery(player, siegeKeep, credited);
        }

        public static void OnWithdrawn(GamePlayer player, int amount)
        {
            if (player is BTPlayer btPlayer && amount > 0)
                btPlayer.FrontierParticipant?.RecordKeepSupplyWithdrawal(amount);
        }

        /// <summary>Supplies spent on siege, repairs and the like settle what the player owes.</summary>
        public static void OnSpent(GamePlayer player, int amount)
        {
            if (player is BTPlayer btPlayer && amount > 0)
                btPlayer.FrontierParticipant?.SettleKeepSupplyWithdrawal(amount);
        }
    }
}
