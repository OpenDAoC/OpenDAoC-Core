using DOL.GS.ServerProperties;

namespace DOL.GS
{
    public static class SiegeBlueprintShop
    {
        public static string GetMenu()
        {
            string price = Money.GetString(Properties.SIEGE_BLUEPRINT_PRICE);

            return "=== Battering Rams ===\n" +
                $"[Mini Ram Blueprint] - {price}\n" +
                $"[Light Ram Blueprint] - {price}\n" +
                $"[Medium Ram Blueprint] - {price}\n" +
                $"[Heavy Ram Blueprint] - {price}\n\n" +
                "=== Ranged Siege ===\n" +
                $"[Ballista Blueprint] - {price}\n" +
                $"[Catapult Blueprint] - {price}\n" +
                $"[Palintone Blueprint] - {price}\n" +
                $"[Trebuchet Blueprint] - {price}";
        }

        public static bool TryPurchase(GameNPC merchant, GamePlayer player, string text)
        {
            switch (text.ToLower())
            {
                case "mini ram blueprint":
                    Purchase(merchant, player, eObjectType.SiegeRam, 0);
                    return true;
                case "light ram blueprint":
                    Purchase(merchant, player, eObjectType.SiegeRam, 1);
                    return true;
                case "medium ram blueprint":
                    Purchase(merchant, player, eObjectType.SiegeRam, 2);
                    return true;
                case "heavy ram blueprint":
                    Purchase(merchant, player, eObjectType.SiegeRam, 3);
                    return true;
                case "ballista blueprint":
                    Purchase(merchant, player, eObjectType.SiegeBalista, 0);
                    return true;
                case "catapult blueprint":
                    Purchase(merchant, player, eObjectType.SiegeCatapult, 0);
                    return true;
                case "palintone blueprint":
                    Purchase(merchant, player, eObjectType.SiegePalintone, 0);
                    return true;
                case "trebuchet blueprint":
                    Purchase(merchant, player, eObjectType.SiegeTrebuchet, 0);
                    return true;
                default:
                    return false;
            }
        }

        private static void Purchase(GameNPC merchant, GamePlayer player, eObjectType siegeType, byte level)
        {
            long price = Properties.SIEGE_BLUEPRINT_PRICE;

            if (player.GetCurrentMoney() < price)
            {
                merchant.SayTo(player, $"That blueprint costs {Money.GetString(price)}.");
                return;
            }

            if (player.Inventory.FindFirstEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack) == eInventorySlot.Invalid)
            {
                merchant.SayTo(player, "Your inventory is full!");
                return;
            }

            GameSiegeBlueprint blueprint = GameSiegeBlueprint.Create(siegeType, level);

            if (blueprint == null)
            {
                merchant.SayTo(player, "I could not find those plans.");
                return;
            }

            if (!player.RemoveMoney(price, $"You buy a {blueprint.Name} for {Money.GetString(price)}."))
            {
                merchant.SayTo(player, "I could not complete that sale.");
                return;
            }

            player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, blueprint);
            merchant.SayTo(player, "Use the blueprint where you want the engine built.");
        }
    }
}
