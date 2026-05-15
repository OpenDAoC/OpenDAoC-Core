using System.Collections.Concurrent;

namespace DOL.GS
{
    public static class LootChanceSmoother
    {
        private const string DecksProperty = "LOOT_CHANCE_SMOOTHER_DECKS";

        public static bool Chance(GamePlayer player, string lootListId, string rollName, double chancePercent)
        {
            if (chancePercent <= 0)
                return false;

            if (chancePercent >= 100)
                return true;

            if (player == null)
                return Util.Chance(chancePercent);

            ConcurrentDictionary<string, RandomDeck> decks = player.TempProperties.GetProperty<ConcurrentDictionary<string, RandomDeck>>(DecksProperty);

            if (decks == null)
            {
                decks = new ConcurrentDictionary<string, RandomDeck>();
                player.TempProperties.SetProperty(DecksProperty, decks);
            }

            RandomDeck deck = decks.GetOrAdd(BuildLootKey(lootListId, rollName), _ => new RandomDeck());
            return deck.Draw() + Util.RandomDouble() < chancePercent;
        }

        private static string BuildLootKey(string lootListId, string rollName)
        {
            string listId = string.IsNullOrEmpty(lootListId) ? "unknown-loot-list" : lootListId.ToLowerInvariant();
            return $"{rollName}:{listId}";
        }
    }
}
