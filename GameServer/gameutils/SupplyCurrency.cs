using DOL.GS.ServerProperties;

namespace DOL.GS
{
    public static class SupplyCurrency
    {
        private const string SUPPLIES_PROPERTY = "Supplies";

        // Returns player's supply capacity from server properties
        public static int GetPlayerCapacity(GamePlayer player)
        {
            return Properties.SUPPLY_PLAYER_CAPACITY_BASE;
        }

        // Returns current supplies from temp properties
        public static int GetPlayerSupplies(GamePlayer player)
        {
            return player.TempProperties.GetProperty<int>(SUPPLIES_PROPERTY);
        }

        // Sets supplies, clamped to valid range [0, capacity]
        public static void SetPlayerSupplies(GamePlayer player, int amount)
        {
            int capacity = GetPlayerCapacity(player);
            int clampedAmount = System.Math.Clamp(amount, 0, capacity);
            player.TempProperties.SetProperty(SUPPLIES_PROPERTY, clampedAmount);
        }

        // Adds supplies up to capacity, returns true if all added
        public static bool AddSupplies(GamePlayer player, int amount)
        {
            if (amount <= 0) return true;

            int current = GetPlayerSupplies(player);
            int capacity = GetPlayerCapacity(player);
            int newAmount = System.Math.Min(current + amount, capacity);

            SetPlayerSupplies(player, newAmount);

            return newAmount == current + amount;
        }

        // Removes supplies if available, returns true if successful
        public static bool RemoveSupplies(GamePlayer player, int amount)
        {
            if (amount <= 0) return true;

            int current = GetPlayerSupplies(player);
            if (current < amount)
                return false;

            SetPlayerSupplies(player, current - amount);
            return true;
        }

        // Checks if player has enough supplies
        public static bool HasEnoughSupplies(GamePlayer player, int amount)
        {
            return GetPlayerSupplies(player) >= amount;
        }
    }
}