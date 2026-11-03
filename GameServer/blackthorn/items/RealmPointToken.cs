using DOL.Database;

namespace DOL.GS
{
    /// <summary>
    /// A consumable token that grants its user five realm points.
    /// </summary>
    public sealed class RealmPointToken : GameInventoryItem
    {
        public const long RewardRealmPoints = 5;

        public RealmPointToken()
        {
        }

        public RealmPointToken(DbItemTemplate template)
            : base(template)
        {
        }

        public RealmPointToken(DbItemUnique template)
            : base(template)
        {
        }

        public RealmPointToken(DbInventoryItem item)
            : base(item)
        {
        }

        public override bool CanEquip(GamePlayer player) => false;

        public override bool Use(GamePlayer player)
        {
            if (player is null || !player.Inventory.RemoveCountFromStack(this, 1))
                return false;

            player.GainRealmPoints(RewardRealmPoints, false);
            return true;
        }
    }
}
