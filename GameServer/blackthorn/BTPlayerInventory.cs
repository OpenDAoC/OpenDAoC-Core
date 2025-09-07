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

            // Do poison removal check
            if (owner.CharacterClass.IsAssassin && owner.InCombat)
            {
                if (toSlot == eInventorySlot.RightHandWeapon || toSlot == eInventorySlot.LeftHandWeapon || toSlot == eInventorySlot.TwoHandWeapon)
                {
                    RemovePoisonFromWeapon(itemBeingEquipped);
                }
            }

            return base.SwapItems(fromSlot, toSlot);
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

        private void RemovePoisonFromWeapon(DbInventoryItem weapon)
        {
            if (weapon == null || weapon.PoisonSpellID == 0)
                return;

            weapon.PoisonSpellID = 0;
            weapon.PoisonCharges = 0;
            weapon.PoisonMaxCharges = 0;

            owner.Out.SendMessage($"The poison on your {weapon.Name} has been removed due to weapon swapping in combat.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }
}
