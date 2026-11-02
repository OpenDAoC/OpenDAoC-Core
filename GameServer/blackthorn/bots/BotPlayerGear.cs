using System.Linq;
using DOL.Database;
using DOL.GS.PacketHandler.Client.v168;

namespace DOL.GS.Bots
{
    /// <summary>
    /// Gear from drops: autonomous bots look over what their kills drop and wear what is an upgrade
    /// that suits their class, as players do. Everything else stays on the ground.
    /// </summary>
    public partial class BotPlayer
    {
        /// <summary>
        /// The combat generator gives every usable weapon type, including unsellable
        /// spares. Station specialists keep their equipped weapons but retire obsolete
        /// starter spares so weaker races can carry their first crafting materials.
        /// Applied on creation and restoration, without changing earned equipment.
        /// </summary>
        internal int RetireUnusedCrafterStarterWeapons()
        {
            if (Party?.IsDedicatedCrafter != true) return 0;
            int retired = 0;
            foreach (DbInventoryItem item in Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {
                if (item.IsTradable || item.IsCrafted || item.IsLocked || item.IsIndestructible
                    || QuestItemProtection.IsProtected(item) || item.Price != 1
                    || item.PackageID != "GENERATED_ROG" || !item.Id_nb.StartsWith("Unique_", System.StringComparison.Ordinal)
                    || item.Level > Party.Row.StartLevel || !GlobalConstants.IsWeapon(item.Object_Type)
                    || UpgradeFor(item).Gain > 0) continue;
                if (DestroyItemRequestHandler.DestroyItem(this, item)) retired++;
            }
            if (retired > 0)
            {
                Inventory.UpdateInventoryWeight();
                UpdateEncumbrance(true);
                NeedsFirstSave = true;
            }
            return retired;
        }

        /// <summary>A dropped item may be picked up only while the party hands it to this bot.</summary>
        internal WorldInventoryItem AllowedPickup { get; set; }

        /// <summary>How much better an item must be to bother swapping.</summary>
        private const int UpgradeMargin = 5;

        /// <summary>
        /// A rough worth for comparing two items for the same slot: armour factor or weapon damage,
        /// magic bonuses, and level.
        /// </summary>
        public static int GearScore(DbInventoryItem item)
        {
            if (item == null)
                return 0;

            int core = GlobalConstants.IsWeapon(item.Object_Type) ? item.DPS_AF * 2 : item.DPS_AF;
            int bonuses = item.Bonus1 + item.Bonus2 + item.Bonus3 + item.Bonus4 + item.Bonus5
                + item.Bonus6 + item.Bonus7 + item.Bonus8 + item.Bonus9 + item.Bonus10 + item.ExtraBonus;
            return core * 3 + bonuses + item.Level * 2;
        }

        /// <summary>
        /// Where <paramref name="item"/> would go as an upgrade for this bot, and by how much; Invalid
        /// when it isn't one (wrong armour or weapon for the class, unusable, or no better).
        /// </summary>
        public (eInventorySlot Slot, int Gain) UpgradeFor(DbInventoryItem item)
        {
            // IsItemGoodForPlayer checks the armour type and weapon types the class uses.
            if (item?.Template == null || item.Level > Level + 5 || !BTUtils.IsItemGoodForPlayer(this, item.Template)
                || !HasAbilityToUseItem(item.Template))
                return (eInventorySlot.Invalid, 0);

            // Off-hand weapons only for classes that fight with two; shields are fine for the rest.
            if ((eInventorySlot) item.Item_Type == eInventorySlot.LeftHandWeapon && item.Object_Type != (int) eObjectType.Shield && !CharacterClass.CanUseLefthandedWeapon)
                return (eInventorySlot.Invalid, 0);

            int score = GearScore(item);
            eInventorySlot best = eInventorySlot.Invalid;
            int bestGain = UpgradeMargin;

            eInventorySlot itemSlot = (eInventorySlot) item.Item_Type;
            if (itemSlot is eInventorySlot.LeftRing or eInventorySlot.RightRing)
            {
                ConsiderUpgradeSlot(eInventorySlot.LeftRing, score, ref best, ref bestGain);
                ConsiderUpgradeSlot(eInventorySlot.RightRing, score, ref best, ref bestGain);
            }
            else if (itemSlot is eInventorySlot.LeftBracer or eInventorySlot.RightBracer)
            {
                ConsiderUpgradeSlot(eInventorySlot.LeftBracer, score, ref best, ref bestGain);
                ConsiderUpgradeSlot(eInventorySlot.RightBracer, score, ref best, ref bestGain);
            }
            else
                ConsiderUpgradeSlot(itemSlot, score, ref best, ref bestGain);

            return best == eInventorySlot.Invalid ? (best, 0) : (best, bestGain);
        }

        private void ConsiderUpgradeSlot(eInventorySlot slot, int score, ref eInventorySlot best, ref int bestGain)
        {
            bool wearable = slot is >= eInventorySlot.RightHandWeapon and <= eInventorySlot.DistanceWeapon
                or >= eInventorySlot.HeadArmor and <= eInventorySlot.Mythical;
            if (!wearable)
                return;

            int gain = score - GearScore(Inventory.GetItem(slot));
            if (gain > bestGain)
            {
                bestGain = gain;
                best = slot;
            }
        }

        /// <summary>Wears a backpack item through the normal client move, retaining the old item.</summary>
        internal bool Equip(DbInventoryItem item, eInventorySlot slot)
        {
            if (Health <= 0)
                return false; // The inventory refuses every change while dead.
            return DOL.GS.PacketHandler.Client.v168.PlayerMoveItemRequestHandler.EquipItem(this,
                (eInventorySlot)item.SlotPosition, slot, item.Count);
        }

        internal bool TakeForEconomy(WorldInventoryItem drop)
        {
            if (Inventory.FindFirstEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack) == eInventorySlot.Invalid)
                return false;
            AllowedPickup = drop;
            try { PickupObject(drop, false); }
            finally { AllowedPickup = null; }
            foreach (DbInventoryItem item in Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                if (item == drop.Item) return true;
            return false;
        }

        /// <summary>Picks up a dropped item the party gave this bot and wears it. False if it couldn't.</summary>
        internal bool TakeAndWear(WorldInventoryItem drop, eInventorySlot slot)
        {
            DbInventoryItem item = drop.Item;
            AllowedPickup = drop;
            try
            {
                PickupObject(drop, false);
            }
            finally
            {
                AllowedPickup = null;
            }

            if (Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack).All(carried => carried != item))
                return false;
            return Equip(item, slot);
        }
    }
}
