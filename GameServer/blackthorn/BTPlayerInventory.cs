using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    public class BTPlayerInventory(GamePlayer owner) : GamePlayerInventory(owner)
    {
        /// <summary>
        /// Exchange one item position with another one
        /// </summary>
        /// <param name="fromSlot">First SlotPosition</param>
        /// <param name="toSlot">Second SlotPosition</param>
        /// <returns>true if items exchanged successfully</returns>
        protected override bool SwapItems(eInventorySlot fromSlot, eInventorySlot toSlot)
        {
            m_items.TryGetValue(fromSlot, out DbInventoryItem itemBeingEquipped);
            m_items.TryGetValue(toSlot, out DbInventoryItem itemBeingReplaced);

            // After we know the swap will work, we can do things in preparation to that swap
            if (!CanSwapItems(itemBeingEquipped, itemBeingReplaced))
                return false;

            // If they are swapping to a shield from a non-shield, apply the endurance cost if in combat
            if (toSlot == eInventorySlot.LeftHandWeapon && itemBeingEquipped?.Object_Type == (int)eObjectType.Shield && owner.InCombat && IsSwappingToShield(itemBeingReplaced, itemBeingEquipped))
            {
                ShieldEquipEnduranceCost();
            }

            if (!base.SwapItems(fromSlot, toSlot))
                return false;

            if (IsWeaponSlot(toSlot))
                ClearPoison(itemBeingEquipped);
            if (IsWeaponSlot(fromSlot))
                ClearPoison(itemBeingReplaced);

            return true;
        }

        private static bool IsWeaponSlot(eInventorySlot slot)
        {
            return slot >= eInventorySlot.RightHandWeapon && slot <= eInventorySlot.DistanceWeapon;
        }

        private static void ClearPoison(DbInventoryItem item)
        {
            if (item == null) return;
            item.PoisonSpellID = 0;
            item.PoisonCharges = 0;
            item.PoisonMaxCharges = 0;
        }

        private bool IsSwappingToShield(DbInventoryItem currentLeftHand, DbInventoryItem targetLeftHand)
        {
            // Check if we're swapping TO a shield from a non-shield
            if (targetLeftHand == null)
                return false;

            // Check if the target is a shield
            if (targetLeftHand.Object_Type != (int)eObjectType.Shield)
                return false;

            // Check if current left hand is NOT a shield (or empty)
            if (currentLeftHand == null)
                return true; // Empty to shield = cost endurance

            return currentLeftHand.Object_Type != (int)eObjectType.Shield;
        }

        private void ShieldEquipEnduranceCost()
        {
            owner.Endurance -= Properties.SHIELD_SWAP_ENDURANCE_COST;
            owner.Out.SendMessage($"Equipping a shield costs up to {Properties.SHIELD_SWAP_ENDURANCE_COST} endurance.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

    }
}
