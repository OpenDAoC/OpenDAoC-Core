using System.Linq;
using DOL.Database;

namespace DOL.GS.Bots
{
    /// <summary>Keeps archer bots supplied with arrows, which every bow shot uses up.</summary>
    public static class BotArrows
    {
        private const int TopUpBelow = 20;
        private const int StackSize = 99;

        private static DbItemTemplate _template;
        private static bool _looked;

        /// <summary>Makes sure the bot has arrows in its first quiver slot. False if the server has no arrow item.</summary>
        public static bool EnsureArrows(BotPlayer bot)
        {
            DbInventoryItem quiver = bot.Inventory.GetItem(eInventorySlot.FirstQuiver);
            if (quiver != null && quiver.Object_Type == (int) eObjectType.Arrow && quiver.Count >= TopUpBelow)
            {
                bot.rangeAttackComponent.ActiveQuiverSlot = eActiveQuiverSlot.First;
                return true;
            }

            DbItemTemplate template = FindTemplate();
            if (template == null)
                return quiver != null && quiver.Object_Type == (int) eObjectType.Arrow;

            if (quiver != null)
                bot.Inventory.RemoveItem(quiver);
            bot.Inventory.AddTemplate(GameInventoryItem.Create(template), StackSize, eInventorySlot.FirstQuiver, eInventorySlot.FirstQuiver);
            bot.rangeAttackComponent.ActiveQuiverSlot = eActiveQuiverSlot.First;
            return bot.Inventory.GetItem(eInventorySlot.FirstQuiver) != null;
        }

        private static DbItemTemplate FindTemplate()
        {
            if (_looked)
                return _template;
            _looked = true;

            // Any stackable arrow the server sells; the most common (lowest level) is fine for bots.
            _template = GameServer.Database.SelectObjects<DbItemTemplate>(DB.Column(nameof(DbItemTemplate.Object_Type)).IsEqualTo((int) eObjectType.Arrow))
                .Where(template => template.MaxCount > 1)
                .OrderBy(template => template.Level)
                .FirstOrDefault();
            return _template;
        }
    }
}
