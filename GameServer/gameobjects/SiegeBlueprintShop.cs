using DOL.GS.ServerProperties;

namespace DOL.GS
{
    public static class SiegeBlueprintShop
    {
        public static string GetMenu()
        {
            string price = Money.GetString(Properties.SIEGE_BLUEPRINT_PRICE);

            return "=== Battering Rams ===\n" +
                MenuLine("Mini Ram Blueprint", price, eObjectType.SiegeRam, 0) +
                MenuLine("Light Ram Blueprint", price, eObjectType.SiegeRam, 1) +
                MenuLine("Medium Ram Blueprint", price, eObjectType.SiegeRam, 2) +
                MenuLine("Heavy Ram Blueprint", price, eObjectType.SiegeRam, 3) + "\n" +
                "=== Ranged Siege ===\n" +
                MenuLine("Ballista Blueprint", price, eObjectType.SiegeBalista, 0) +
                MenuLine("Catapult Blueprint", price, eObjectType.SiegeCatapult, 0) +
                MenuLine("Palintone Blueprint", price, eObjectType.SiegePalintone, 0) +
                MenuLine("Trebuchet Blueprint", price, eObjectType.SiegeTrebuchet, 0) + "\n" +
                "Use a blueprint to place a build site, then right-click the site to add supplies. " +
                "It draws on supplies you carry first, then on your realm's stores at the nearby keep or camp.";
        }

        private static string MenuLine(string name, string price, eObjectType siegeType, byte level)
        {
            return $"[{name}] - {price}, needs {GameSiegeBuildSite.GetResourceCost(siegeType, level)} supplies to build\n";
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

            if (!player.RemoveMoney(EMoneySink.SiegeBlueprint, price, $"You buy a {blueprint.Name} for {Money.GetString(price)}."))
            {
                merchant.SayTo(player, "I could not complete that sale.");
                return;
            }

            player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, blueprint);
            int supplies = GameSiegeBuildSite.GetResourceCost(siegeType, level);
            merchant.SayTo(player, $"Use the blueprint where you want the engine built. The build site needs {supplies} supplies before it is finished.");
        }
    }
}
