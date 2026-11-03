using System;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.Language;

namespace DOL.GS
{
	/// <summary>
	/// AdvancedCraftingSkill is the skill for alchemy and spellcrafting which add all combine system
	/// </summary>
	public abstract class AdvancedCraftingSkill : AbstractProfession
	{
		#region Classic craft function
		protected override bool CheckForTools(GamePlayer player, Recipe recipe)
		{
			if (player.Client.Account.PrivLevel > 1)
				return true;

			foreach (GameStaticItem item in player.GetItemsInRadius(CRAFT_DISTANCE))
			{
				if (item.Name.Equals("alchemy table", StringComparison.OrdinalIgnoreCase) || item.Model == 820) // Alchemy Table
					return true;
			}

			player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "Crafting.CheckTool.NotHaveTools", recipe.Product.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "Crafting.CheckTool.FindAlchemyTable"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
			return false;
		}

		#endregion

		#region Advanced craft function

		#region First call function
		
		/// <summary>
		/// Called when player accept to combine items
		/// </summary>
		public virtual bool CombineItems(GamePlayer player)
		{
			if(player.TradeWindow.PartnerTradeItems == null || player.TradeWindow.PartnerItemsCount != 1)
			{
				player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "AdvancedCraftingSkill.CombineItems.OnlyCombine"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return false;
			}

			DbInventoryItem itemToCombine = (DbInventoryItem)player.TradeWindow.PartnerTradeItems[0];
			if(!IsAllowedToCombine(player, itemToCombine)) return false;

			ApplyMagicalEffect(player, itemToCombine);

			return true;
		}

		#endregion

		public virtual bool IsEnhancement(GamePlayer player, DbInventoryItem item)
		{
			return true;
        }

        #region Requirement check

        /// <summary>
        /// Check if the player can enchant the item
		/// </summary>
		public virtual bool IsAllowedToCombine(GamePlayer player, DbInventoryItem item)
		{
			if(item == null) return false;
			
			if(player.TradeWindow.ItemsCount <= 0)
			{
				player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "AdvancedCraftingSkill.IsAllowedToCombine.Imbue", item.Name), eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return false;	
			}

			// Stackable items (thrown weapons, arrows, ...) share a template and cannot carry per-item procs/charges.
			if (item.IsStackable)
			{
				player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "AdvancedCraftingSkill.IsAllowedToCombine.NoGoodCombine"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return false;
			}

            DbInventoryItem itemToCombine = player.TradeWindow.TradeItems[0];

			// BT Design:
			// Charges can go on Armor, Weapons, Instruments
			// Reactive procs can go on Armor / Shields
			// Volatile procs can go on Weapons / Shields
            if (itemToCombine.Object_Type == (int)eObjectType.AlchemyTincture)
            {
                // BT: Can put alch tincs on dropped armor, but not weapons
                if (!item.IsCrafted && GlobalConstants.IsWeapon(item.Object_Type))
                {
                    player.Out.SendMessage("You can only add tinctures to crafted weapons, crafted armor, or dropped armor.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return false;
                }

                // this is a charge (has a SpellId), which can go on armor or weapons, so we don't care about Type_Damage.
                if (itemToCombine.SpellID != 0)
                {
                    if (!GlobalConstants.IsWeapon(item.Object_Type) && !GlobalConstants.IsArmor(item.Object_Type) && item.Object_Type != (int)eObjectType.Instrument)
                    {
                        player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "AdvancedCraftingSkill.IsAllowedToCombine.NoGoodCombine"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return false;
                    }

                    return true;
                }
                // this is either a reactive, or a volatile, and will have a ProcSpellId
                else
                {
                    switch (itemToCombine.Type_Damage)
                    {
                        case 0: //Type damage 0 = armors (reactive), or shields
                            if (!GlobalConstants.IsArmor(item.Object_Type))
                            {
                                if (item.Object_Type == (int)eObjectType.Shield)
                                    return true;

                                player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "AdvancedCraftingSkill.IsAllowedToCombine.NoGoodCombine"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                return false;
                            }
                            break;
                        case 1: //Type damage 1 = weapons (volatile), or shields
                            if (!GlobalConstants.IsWeapon(item.Object_Type))
                            {
                                player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "AdvancedCraftingSkill.IsAllowedToCombine.NoGoodCombine"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                                return false;
                            }
                            break;
                        default:
                            player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "AdvancedCraftingSkill.IsAllowedToCombine.ProblemCombine"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            return false;
                    }
                }
            }

            if (!GlobalConstants.IsArmor(item.Object_Type) && !GlobalConstants.IsWeapon(item.Object_Type) && item.Object_Type != (int)eObjectType.Instrument)
			{
				player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "AdvancedCraftingSkill.IsAllowedToCombine.NoEnchanted"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return false;	
			}

			return true;
		}
		
		#endregion
		
		#region Apply magical effect

		/// <summary>
        /// Apply the magical bonus to the item
		/// </summary>
		/// <param name="player"></param>
		/// <param name="item"></param>
		protected abstract void ApplyMagicalEffect(GamePlayer player, DbInventoryItem item);

		/// <summary>
		/// Flags the combined item's slot as changed so its owner gets a slot update for it.
		/// Combining writes to the item's fields directly, which the add/remove/move API never sees.
		/// The item comes from the partner side of the trade window, which is the crafter themselves
		/// when self crafting.
		/// </summary>
		protected static void MarkCombinedItemChanged(GamePlayer player, DbInventoryItem item)
		{
			if (item == null)
				return;

			GamePlayer itemOwner = player.TradeWindow?.Partner ?? player;
			itemOwner.Inventory.MarkSlotChanged(item);
		}
		
		#endregion

		#endregion

	}
}
