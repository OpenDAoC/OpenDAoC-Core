using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.Language;
using System;
using System.Collections.Generic;
using System.Linq;

namespace DOL.GS
{
	public class Alchemy : AdvancedCraftingSkill
	{
		public Alchemy()
		{
			Icon = 0x04;
			Name = LanguageMgr.GetTranslation(ServerProperties.Properties.SERV_LANGUAGE, 
                "Crafting.Name.Alchemy");
			eSkill = eCraftingSkill.Alchemy;
		}

        protected override String Profession
        {
            get 
            { 
                return "CraftersProfession.Alchemist"; 
            }
        }

		#region Classic Crafting Overrides
		public override void GainCraftingSkillPoints(GamePlayer player, Recipe recipe)
		{
			if (Util.Chance( CalculateChanceToGainPoint(player, recipe.Level)))
			{
				player.GainCraftingSkill(eCraftingSkill.Alchemy, 1);
				
				// Check for extra craft points spell and grant bonus
				CheckForExtraCraftPointsSpell(player, eCraftingSkill.Alchemy);

				if (player.GetCraftingSkillValue(eCraftingSkill.HerbalCrafting) < subSkillCap)
					player.GainCraftingSkill(eCraftingSkill.HerbalCrafting, 1);

				player.Out.SendUpdateCraftingSkills();
			}
		}

        #endregion

        public override bool IsEnhancement(GamePlayer player, DbInventoryItem item)
        {
            for (int i = 0; i < player.TradeWindow.ItemsCount; i++)
            {
                DbInventoryItem currentItem = (DbInventoryItem)player.TradeWindow.TradeItems[i];

                if (currentItem.Object_Type == (int)eObjectType.AlchemyTincture)
                {
                    return false;
                }
            }
            return true;
        }

        #region Requirement check

        /// <summary>
        /// This function is called when player accept the combine
        /// </summary>
        /// <param name="player"></param>
        /// <param name="item"></param>
        public override bool IsAllowedToCombine(GamePlayer player, DbInventoryItem item)
        {
            if (!base.IsAllowedToCombine(player, item))
                return false;

            DbInventoryItem itemToCombine = player.TradeWindow.TradeItems[0];

            if (itemToCombine.Object_Type != (int)eObjectType.AlchemyTincture)
			{
				player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, 
                    "Alchemy.IsAllowedToCombine.AlchemyTinctures"), PacketHandler.eChatType.CT_System, 
                    PacketHandler.eChatLoc.CL_SystemWindow);
				
                return false;
			}

			if (player.TradeWindow.ItemsCount > 1)
			{
				player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language,
                    "Alchemy.IsAllowedToCombine.OneTincture"), PacketHandler.eChatType.CT_System, 
                    PacketHandler.eChatLoc.CL_SystemWindow);

				return false;
			}

            if (IsItemFullOnProcs(player, item, itemToCombine))
                return false;

            return true;
		}

        /* BT rules:
         * A dropped armor can have 1 charge and 1 proc total. Applying to an existing one will override the previous.
         * A dropped weapon cannot have anything added to it.
         * A crafted item can only have 1 total.
         * For starters, let's make it so that you cannot override the existing proc/charge, so it lines up with how DAOC has worked and how alch tincs have worked.
         */
        private bool IsItemFullOnProcs(GamePlayer player, DbInventoryItem item, DbInventoryItem alchTinc)
        {
            // Crafted items can only have one proc/charge
            if (item.IsCrafted && (item.ProcSpellID != 0 || item.SpellID != 0))
            {
                player.Out.SendMessage("This item cannot have any more charges or procs added to it.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return true;
            }

            // No adding procs/charges to dropped weapons or instruments
            if (!item.IsCrafted && (GlobalConstants.IsWeapon(item.Object_Type) || GlobalConstants.IsInstrument(item.Object_Type)))
            {
                player.Out.SendMessage("You cannot apply alchemy tinctures to dropped weapons, only crafted ones.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return true;
            }

            // Dropped armor can have both a proc and a charge, so if either is empty, we're not full
            if (!item.IsCrafted && GlobalConstants.IsArmor(item.Object_Type))
            {
                if (item.ProcSpellID == 0 || item.SpellID == 0)
                {
                    // At this point we've already checked that we're not trying to add the wrong type of thing to armor
                    if (item.ProcSpellID != 0 && alchTinc.ProcSpellID != 0)
                    {
                        player.Out.SendMessage("This armor already has a reactive proc on it, you cannot add another.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return true;
                    }

                    if (item.SpellID != 0 && alchTinc.SpellID != 0)
                    {
                        player.Out.SendMessage("This armor already has a charge on it, you cannot add another.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        return true;
                    }

                    return false;
                }
                else
                {
                    player.Out.SendMessage("This item cannot have any more charges or procs added to it.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return true;
                }
            }

            // If this is a crafted item that doesn't already have a proc/charge, then it's not full
            if (item.IsCrafted && (GlobalConstants.IsArmor(item.Object_Type) || GlobalConstants.IsWeapon(item.Object_Type) || GlobalConstants.IsInstrument(item.Object_Type))
                               && item.ProcSpellID == 0 && item.SpellID == 0)
            {
                return false;
            }

            // Should never get to this point, all situations should be covered above
            player.Out.SendMessage("This type of combination is not expected and will not be allowed. Please report this.", eChatType.CT_Staff, eChatLoc.CL_SystemWindow);
            return true;
        }

        #endregion

        public static List<DbSpell> EnhancementSpells = new List<DbSpell>();
        public override bool HasItemCraftSkillCheck
        {
            get
            {
                return false;
            }
        }
        #region Apply magical effect

        /// <summary>
        /// Apply all needed magical bonus to the item
        /// </summary>
        /// <param name="player"></param>
        /// <param name="item"></param>
        /// <returns></returns>
		protected override void ApplyMagicalEffect(GamePlayer player, DbInventoryItem item)
		{
			DbInventoryItem tincture = player.TradeWindow.TradeItems[0] as DbInventoryItem;

			// One item each side of the trade window.
			if (item == null || tincture == null)
				return;

            if (tincture.Object_Type != (int)eObjectType.AlchemyTincture)
            {
                player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language,
                    "Alchemy.IsAllowedToCombine.AlchemyTinctures"), eChatType.CT_System,
                    eChatLoc.CL_SystemWindow);

                return;
            }

            if (tincture.LevelRequirement > item.Level)
            {
                player.Out.SendMessage("This tincture is too powerful for that item.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            bool appliesProc = tincture.ProcSpellID != 0 && item.ProcSpellID == 0;
            bool appliesCharge = !appliesProc && tincture.SpellID != 0 && item.SpellID == 0;

            if (!appliesProc && !appliesCharge)
            {
                player.Out.SendMessage("ApplyMagicalEffect: This type of combination is not expected and will not be allowed. Please report this.", eChatType.CT_Staff, eChatLoc.CL_SystemWindow);
                return;
            }

            // If the item isn't unique already, it needs to be to have procs/charges applied to it.
            if (item.Template is not DbItemUnique)
            {
                var itemOwner = player.TradeWindow.Partner ?? player;
                eInventorySlot originalSlot = (eInventorySlot)item.SlotPosition;

                DbItemUnique unique = new DbItemUnique(item.Template);
                BlackthornPatternItemCopyHelper.CopyItemProperties(item, unique);

                if (!itemOwner.Inventory.RemoveItem(item))
                    return;

                GameInventoryItem newItem = GameInventoryItem.Create(unique);
                newItem.IsCrafted = item.IsCrafted;
                newItem.Creator = item.Creator;
                newItem.Color = item.Color;
                newItem.Emblem = item.Emblem;
                newItem.Condition = item.Condition;
                newItem.Durability = item.Durability;
                newItem.SalvageWornPercent = item.SalvageWornPercent;
                newItem.Count = 1;
                newItem.CopyBreadcrumbsFrom(item.GetBreadcrumbs());
                BlackthornPatternItemCopyHelper.CopyProgressionData(item, newItem);

                if (!itemOwner.Inventory.AddItem(originalSlot, newItem)
                    && !itemOwner.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, newItem))
                {
                    itemOwner.CreateItemOnTheGround(newItem);
                    itemOwner.Out.SendMessage("Your inventory is full, the enhanced item has been placed on the ground!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }

                item = newItem;
            }

            // only apply a proc if it doesn't have one already
            if (appliesProc)
			{
				item.ProcSpellID = tincture.ProcSpellID;

				if (tincture.ProcChance != 0)
					item.ProcChance = tincture.ProcChance;
			}
            // only apply a charge if it doesn't have one already
			else
			{
				item.MaxCharges = GetItemMaxCharges(item);
				item.Charges = item.MaxCharges;
				item.SpellID = tincture.SpellID;

				// Send an item update so that the tooltip shows the charge.
				GamePlayer playerToSendUpdate = player.TradeWindow.Partner ?? player;
				playerToSendUpdate.Out.SendInventoryItemsUpdate([item]);
			}

            item.LevelRequirement = tincture.LevelRequirement;

			// The proc/charge/level edits above are written straight onto the item, so the slot has to be
			// flagged by hand for its owner to get a slot update for it.
			MarkCombinedItemChanged(player, item);

			player.Inventory.RemoveCountFromStack(tincture, 1);
			InventoryLogging.LogInventoryAction(player, "(craft)", eInventoryActionType.Craft, tincture.Template);

			if (item.Template is DbItemUnique uniqueTemplate)
			{
				GameInventoryObjectExtensions.SaveItem(item);
				GameServer.Database.SaveObject(uniqueTemplate);
			}
			else
			{
				ChatUtil.SendErrorMessage(player, "Alchemy crafting error: Item was not an ItemUnique, crafting changes not saved to DB!");

				if (log.IsErrorEnabled)
					log.ErrorFormat("Alchemy crafting error: Item {item.Id_nb} was not an ItemUnique for player {player.Name}, crafting changes not saved to DB!");
			}
		}

		#endregion


		/// <summary>
		/// Get the maximum charge the item will have
		/// </summary>
		/// <param name="item"></param>
		/// <returns></returns>
		public int GetItemMaxCharges(DbInventoryItem item)
		{
			if(item.Quality < 94)
			{
				return 2;
			}
			if(item.Quality >= 100)
			{
				return 10;
			}
			return item.Quality - 92;
		}

        public override EnhancementPreviewResponse PreviewEnhancement(BTPlayer player, GameInventoryItem weapon, bool inclBars, bool silent = false, BTPlayer targetPlayer = null, bool allowDarknessFallsSeals = true)
        {
            EnhancementPreviewResponse response = base.PreviewEnhancement(player, weapon, inclBars, silent, targetPlayer, allowDarknessFallsSeals);
            if (!string.IsNullOrEmpty(response.Error) && response.Preview == null) return response;
            if (response.Preview != null)
            {
                if (response.Preview.EffectiveTierDifference < -4)
                {
                    response.Preview.EffectiveTierDifference = -4;
                }

                response.Preview.procValues = new Dictionary<string, int>();
                if (weapon.Object_Type >= (int)eObjectType._FirstArmor && weapon.Object_Type <= (int)eObjectType._LastArmor)
                {
                    response.Preview.procValues.Add("Melee Health Buffer", (int)((double)weapon.Level * 1.5));
                    response.Preview.procValues.Add("Heal", (int)((double)weapon.Level * 1.25));
                    response.Preview.procValues.Add("DoT", (int)((double)weapon.Level * 1.1));
                    response.Preview.procValues.Add("Lifedrain", (int)((double)weapon.Level * 1.1));
                }
                else if ((weapon.Object_Type >= (int)eObjectType._FirstWeapon && weapon.Object_Type <= (int)eObjectType._LastWeapon) || weapon.Object_Type == (int)eObjectType.Shield)
                {

                    response.Preview.procValues.Add("Cold DD", (int)((double)weapon.Level * 1.5));
                    response.Preview.procValues.Add("Heat DD", (int)((double)weapon.Level * 1.5));
                    response.Preview.procValues.Add("Spirit DD", (int)((double)weapon.Level * 1.5));
                    response.Preview.procValues.Add("Energy DD", (int)((double)weapon.Level * 1.5));
                    response.Preview.procValues.Add("DoT", (int)((double)weapon.Level * 1.1));
                    response.Preview.procValues.Add("Lifedrain", (int)((double)weapon.Level * 1.1));
                }
                foreach (var kvp in response.Preview.procValues.ToList())
                {
                    int newValue = (int)((double)kvp.Value * (Math.Pow(0.85d, response.Preview.EffectiveTierDifference)));
                    response.Preview.procValues.Remove(kvp.Key);
                    response.Preview.procValues.Add(kvp.Key, newValue);

                }





            }
            return response;
        }

        public override EnhancementResult EnhanceItem(BTPlayer enhancerPlayer, BTPlayer playerWithItemBeingEnhanced, EnhancementPreview preview, DbItemUnique weapon, GameInventoryItem originalItem)
        {
            string procType = ApplyRandomEnhancementProc(weapon, weapon.Level, preview);
            if (string.IsNullOrEmpty(procType))
            {
                string msg = $"No valid alchemy proc was available for {weapon.Name}";
                log.Error($"EnhancementManager - Alchemy - {msg}");
                playerWithItemBeingEnhanced.Debug(msg);
                return new EnhancementResult
                {
                    Error = "No valid alchemy proc was available for this enhancement"
                };
            }

            return new AlchemyEnhancementResult()
            {
                procType = procType
            };

        }

        public static string ApplyRandomEnhancementProc(DbItemTemplate weapon, int itemLevel, EnhancementPreview preview = null)
        {
            if (weapon == null)
                return string.Empty;

            return ApplyRandomEnhancementProc(
                weapon.Object_Type,
                weapon.Level,
                itemLevel,
                preview,
                (spellId, levelRequirement) =>
                {
                    weapon.ProcSpellID = spellId;
                    weapon.LevelRequirement = levelRequirement;
                });
        }

        public static string ApplyRandomEnhancementProc(DbInventoryItem weapon, int itemLevel, EnhancementPreview preview = null)
        {
            if (weapon == null)
                return string.Empty;

            return ApplyRandomEnhancementProc(
                weapon.Object_Type,
                weapon.Level,
                itemLevel,
                preview,
                (spellId, levelRequirement) =>
                {
                    weapon.ProcSpellID = spellId;
                    weapon.LevelRequirement = levelRequirement;
                });
        }

        private static string ApplyRandomEnhancementProc(int objectType, int level, int itemLevel, EnhancementPreview preview, Action<int, int> applyProc)
        {
            if (EnhancementSpells.Count == 0)
            {
                EnhancementSpells = GameServer.Database.SelectObjects<DbSpell>(DB.Column("PackageID").IsEqualTo("ENHANCEMENT_PROCS")).ToList();
            }

            int procValue = -1;
            string procType = "";
            int rnd = Util.Random(1, 100);
            if (objectType >= (int)eObjectType._FirstArmor && objectType <= (int)eObjectType._LastArmor)
            {
                if (rnd < 45)
                {
                    procType = "Melee Health Buffer";
                }
                else if (rnd < 70)
                {
                    procType = "Heal";
                }
                else if (rnd < 90)
                {
                    procType = "DoT";
                }
                else
                {
                    procType = "Lifedrain";
                }
            }
            else if ((objectType >= (int)eObjectType._FirstWeapon && objectType <= (int)eObjectType._LastWeapon) || objectType == (int)eObjectType.Shield)
            {
                if (rnd <= 15)
                {
                    procType = "Cold DD";
                }
                else if (rnd <= 30)
                {
                    procType = "Heat DD";
                }
                else if (rnd <= 45)
                {
                    procType = "Spirit DD";
                }
                else if (rnd <= 60)
                {
                    procType = "Energy DD";
                }
                else if (rnd <= 80)
                {
                    procType = "DoT";
                }
                else
                {
                    procType = "Lifedrain";
                }
            }

            Dictionary<string, int> procValues = preview?.procValues ?? BuildEnhancementProcValues(objectType, itemLevel);
            if (procValues == null || !procValues.ContainsKey(procType))
            {
                string msg = $"Unable to resolve enhancement proc values for {procType}. itemLevel - {itemLevel}";
                log.Error($"EnhancementManager - Alchemy - {msg}");
                return string.Empty;
            }
            procValue = procValues[procType];
            if (preview != null && preview.EffectiveTierDifference < 0)
            {
                procValue = (int)((double)procValue * (Math.Pow(0.85d, Math.Abs((double)preview.EffectiveTierDifference))));
            }


            DbSpell procSpell = null;
            switch (procType)
            {
                case "Melee Health Buffer":
                    procSpell = EnhancementSpells.Where(A => A.Type == "AblativeArmor" && A.Value == procValue).FirstOrDefault();
                    break;
                case "Heal":
                    procSpell = EnhancementSpells.Where(A => A.Type == "Heal" && A.Value == procValue).FirstOrDefault();
                    break;
                case "DoT":
                    procSpell = EnhancementSpells.Where(A => A.Type == "DamageOverTime" && A.Damage == procValue).FirstOrDefault();
                    break;
                case "Lifedrain":
                    procSpell = EnhancementSpells.Where(A => A.Type == "Lifedrain" && A.Damage == procValue).FirstOrDefault();
                    break;
                case "Cold DD":
                    procSpell = EnhancementSpells.Where(A => A.Type == "DirectDamage" && A.DamageType == (int)eDamageType.Cold && A.Damage == procValue).FirstOrDefault();
                    break;
                case "Heat DD":
                    procSpell = EnhancementSpells.Where(A => A.Type == "DirectDamage" && A.DamageType == (int)eDamageType.Heat && A.Damage == procValue).FirstOrDefault();
                    break;
                case "Spirit DD":
                    procSpell = EnhancementSpells.Where(A => A.Type == "DirectDamage" && A.DamageType == (int)eDamageType.Spirit && A.Damage == procValue).FirstOrDefault();
                    break;
                case "Energy DD":
                    procSpell = EnhancementSpells.Where(A => A.Type == "DirectDamage" && A.DamageType == (int)eDamageType.Energy && A.Damage == procValue).FirstOrDefault();
                    break;
            }
            if (procSpell == null)
            {
                string msg = $"Can't find proc spell for value {procValue} procType {procType} EnhancementSpells {EnhancementSpells.Count}";
                log.Error($"EnhancementManager - Alchemy - {msg}");
                return string.Empty;
            }
            applyProc(procSpell.SpellID, level - 4);

            return procType;
        }

        private static Dictionary<string, int> BuildEnhancementProcValues(int objectType, int itemLevel)
        {
            Dictionary<string, int> procValues = new Dictionary<string, int>();
            if (objectType >= (int)eObjectType._FirstArmor && objectType <= (int)eObjectType._LastArmor)
            {
                procValues.Add("Melee Health Buffer", (int)((double)itemLevel * 1.5));
                procValues.Add("Heal", (int)((double)itemLevel * 1.25));
                procValues.Add("DoT", (int)((double)itemLevel * 1.1));
                procValues.Add("Lifedrain", (int)((double)itemLevel * 1.1));
            }
            else if ((objectType >= (int)eObjectType._FirstWeapon && objectType <= (int)eObjectType._LastWeapon) || objectType == (int)eObjectType.Shield)
            {
                procValues.Add("Cold DD", (int)((double)itemLevel * 1.5));
                procValues.Add("Heat DD", (int)((double)itemLevel * 1.5));
                procValues.Add("Spirit DD", (int)((double)itemLevel * 1.5));
                procValues.Add("Energy DD", (int)((double)itemLevel * 1.5));
                procValues.Add("DoT", (int)((double)itemLevel * 1.1));
                procValues.Add("Lifedrain", (int)((double)itemLevel * 1.1));
            }

            return procValues;
        }
        public override List<string> EnhancementCompletionMessages(GamePlayer player, EnhancementPreview preview, DbItemUnique unique)
        {
            List<string> msgs = new List<string>();

            msgs.Add($"You have successfully added a proc to {unique.Name}!");
            return msgs;
        }
    }
    public class EnhancementResult
    {
        public bool Success
        {
            get;
            set;
        }
        public string Error
        {
            get;
            set;
        }
    }

    public class AlchemyEnhancementResult : EnhancementResult
    {
        public string procType
        {
            get;
            set;
        }
    }
}
