using System;
using System.Reflection;
using System.Collections;
using System.Collections.Generic;
using DOL.Language;
using DOL.GS.PacketHandler;
using DOL.Database;
using DOL.GS.Spells;
using log4net;
using System.Threading;
using DOL.AI.Brain;
using DOL.Database.UniqueID;
using DOL.GS.Keeps;

namespace DOL.GS
{
    public enum UpgradeResult
    {
        Error,
        Failed,
        Success
    }

    public class BlackthornPattern : GameInventoryItem
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        public const string LastApiApplySuccessProperty = "BlackthornPattern.LastApiApplySuccess";
        public const string LastApiApplyMessageProperty = "BlackthornPattern.LastApiApplyMessage";
        
        private EffectNPC _activeEffectNPC;
        private AchievementReskinVendor _activeReskinNPC;

        public BlackthornPattern() : base() { }
        public BlackthornPattern(DbItemTemplate template) : base(template) { }
        public BlackthornPattern(DbItemUnique template) : base(template) { }
        public BlackthornPattern(DbInventoryItem item) : base(item)
        {
            OwnerID = item.OwnerID;
            ObjectId = item.ObjectId;
        }

        /// <summary>
        /// Patterns cannot be equipped, they can only be used through the Combine method
        /// </summary>
        /// <param name="player"></param>
        /// <returns>Always false since patterns are not equippable</returns>
        public override bool CanEquip(GamePlayer player)
        {
            return false;
        }

        public override bool Combine(GamePlayer player, DbInventoryItem targetItem)
        {
            // First check if this pattern can be applied to the target item
            if (!CanApplyToItem(targetItem, out string failureReason))
            {
                player.Out.SendMessage(failureReason, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return false;
            }
            return Id_nb switch
            {
                var id when id.Contains("ethereal") => CombineEtherealItem(player, targetItem),
                var id when id.Contains("recharge_stone") => ApplyPattern(player, targetItem),
                _ => SendErrorMessage(player)
            };
        }
        public bool SendErrorMessage(GamePlayer player)
        {
            player.Out.SendMessage($"Use the Craft window to use this pattern", eChatType.CT_Important, eChatLoc.CL_ChatWindow);
            return false;
        }

        private bool CombineEtherealItem(GamePlayer player, DbInventoryItem targetItem)
        {
            EtherealOrbsHandInNPC nearbyConjurer = null;
            foreach (GameNPC npc in player.GetNPCsInRadius(500))
            {
                if (npc is EtherealOrbsHandInNPC conjurer)
                {
                    nearbyConjurer = conjurer;
                    break;
                }
            }

            if (nearbyConjurer == null)
            {
                player.Out.SendMessage("You need to be near a Orb Conjurer in order to create a new item!", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                return false;
            }

            bool wrongType = Id_nb switch
            {
                "ethereal_orb_jewelry" or "rare_ethereal_orb_jewelry" when targetItem.Object_Type != (int)eObjectType.Magical => true,
                "ethereal_orb_armor" or "rare_ethereal_orb_armor" when targetItem.Object_Type is < (int)eObjectType._FirstArmor or > (int)eObjectType._LastArmor => true,
                "ethereal_orb_weaponry" or "rare_ethereal_orb_weaponry" when targetItem.Object_Type is < (int)eObjectType._FirstWeapon or > (int)eObjectType._LastWeapon => true,
                _ => false
            };


            if (wrongType)
            {
                player.Out.SendMessage($"That is the wrong type of item!", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                return false;
            }

            var rogItem = new GeneratedUniqueItem(player.Realm, (eCharacterClass)player.CharacterClass.ID, player.Level, (eObjectType)targetItem.Object_Type, (eInventorySlot)targetItem.Item_Type, targetItem.Type_Damage)
            {
                AllowAdd = true,
                IsTradable = true,
                Price = 1,
                Quality = this.Id_nb.StartsWith("rare_") ? Util.Random(94, 98) : Util.Random(90, 93)
            };

            GameServer.Database.AddObject(rogItem);
            DbInventoryItem invitem = Create(rogItem);

            player.Inventory.RemoveCountFromStack(this, 1);

            player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, invitem);
            nearbyConjurer.SayTo(player, $"Here's {invitem.Name}");
            return true;
        }

        public bool ApplyPattern(GamePlayer player, DbInventoryItem targetItem)
        {
            return this switch
            {
                BlackthornPattern_Speed => HandleSpeedPattern(player, targetItem),
                BlackthornPattern_Amplification => HandleProcOrChargeUpgrade(player, targetItem),
                BlackthornPattern_Skin => HandleSkinPattern(player, targetItem),
                BlackthornPattern_Glow => HandleGlowPattern(player, targetItem),
                BlackthornPattern_Masterpiece => HandleMasterpiecePattern(player, targetItem),
                BlackthornPattern_Level51 => HandleLevel51Pattern(player, targetItem),
                BlackthornPattern_Level50 => HandleLevel50Pattern(player, targetItem),
                BlackthornRecharge =>  HandleRecharge(player, targetItem),
                _ => false
            };
        }

        private bool HandleSpeedPattern(GamePlayer player, DbInventoryItem targetItem)
        {
            var weapon = targetItem as GameInventoryItem;
            if (weapon == null) return false;

            bool isWeapon = weapon.Object_Type is >= (int)eObjectType._FirstWeapon and <= (int)eObjectType._LastWeapon;
            bool isShield = weapon.Object_Type == (int)eObjectType.Shield;

            if (!isWeapon && !isShield)
            {
                player.Out.SendMessage("You can only apply speed patterns to weapons and shields.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return false;
            }

            // Use safe modification pattern
            return SafelyModifyItem(player, weapon, this, (unique, pattern) =>
            {
                bool hasMinusTwoSpeedApplication = (unique.Flags & (int) eItemFlags.MinusTwoSpeedApplication) == (int) eItemFlags.MinusTwoSpeedApplication;
                bool hasMinusOneSpeedApplication = (unique.Flags & (int) eItemFlags.MinusOneSpeedApplication) == (int) eItemFlags.MinusOneSpeedApplication;
                bool hasPlusOneSpeedApplication = (unique.Flags & (int) eItemFlags.PlusOneSpeedApplication) == (int) eItemFlags.PlusOneSpeedApplication;
                bool hasPlusTwoSpeedApplication = (unique.Flags & (int) eItemFlags.PlusTwoSpeedApplication) == (int) eItemFlags.PlusTwoSpeedApplication;
                int amountToChange = 0;

                switch (pattern.SPD_ABS)
                {
                    case -2:
                        if (hasMinusTwoSpeedApplication)
                        {
                            player.Out.SendMessage("This item already has a -2 pattern applied.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                            return UpgradeResult.Error;
                        }

                        amountToChange = -2;
                        if (hasMinusOneSpeedApplication)
                            amountToChange = -1;
                        if (hasPlusOneSpeedApplication)
                            amountToChange = -3;
                        if (hasPlusTwoSpeedApplication)
                            amountToChange = -4;

                        unique.SPD_ABS += amountToChange;
                        unique.Flags |= (int) eItemFlags.MinusTwoSpeedApplication;
                        unique.Flags &= (int) ~eItemFlags.MinusOneSpeedApplication;
                        unique.Flags &= (int) ~eItemFlags.PlusOneSpeedApplication;
                        unique.Flags &= (int) ~eItemFlags.PlusTwoSpeedApplication;
                        break;

                    case -1:
                        if (hasMinusOneSpeedApplication)
                        {
                            player.Out.SendMessage("This item already has a -1 pattern applied.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                            return UpgradeResult.Error;
                        }

                        amountToChange = -1;
                        if (hasMinusTwoSpeedApplication)
                            amountToChange = 1;
                        if (hasPlusOneSpeedApplication)
                            amountToChange = -2;
                        if (hasPlusTwoSpeedApplication)
                            amountToChange = -3;

                        unique.SPD_ABS += amountToChange;
                        unique.Flags |= (int) eItemFlags.MinusOneSpeedApplication;
                        unique.Flags &= (int) ~eItemFlags.MinusTwoSpeedApplication;
                        unique.Flags &= (int) ~eItemFlags.PlusOneSpeedApplication;
                        unique.Flags &= (int) ~eItemFlags.PlusTwoSpeedApplication;
                        break;

                    case 1:
                        if (hasPlusOneSpeedApplication)
                        {
                            player.Out.SendMessage("This item already has a +1 pattern applied.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                            return UpgradeResult.Error;
                        }

                        amountToChange = 1;
                        if (hasMinusTwoSpeedApplication)
                            amountToChange = 3;
                        if (hasMinusOneSpeedApplication)
                            amountToChange = 2;
                        if (hasPlusTwoSpeedApplication)
                            amountToChange = -1;

                        unique.SPD_ABS += amountToChange;
                        unique.Flags |= (int) eItemFlags.PlusOneSpeedApplication;
                        unique.Flags &= (int) ~eItemFlags.MinusTwoSpeedApplication;
                        unique.Flags &= (int) ~eItemFlags.MinusOneSpeedApplication;
                        unique.Flags &= (int) ~eItemFlags.PlusTwoSpeedApplication;
                        break;

                    case 2:
                        if (hasPlusTwoSpeedApplication)
                        {
                            player.Out.SendMessage("This item already has a +2 pattern applied.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                            return UpgradeResult.Error;
                        }

                        amountToChange = 2;
                        if (hasMinusTwoSpeedApplication)
                            amountToChange = 4;
                        if (hasMinusOneSpeedApplication)
                            amountToChange = 3;
                        if (hasPlusOneSpeedApplication)
                            amountToChange = 1;

                        unique.SPD_ABS += amountToChange;
                        unique.Flags |= (int) eItemFlags.PlusTwoSpeedApplication;
                        unique.Flags &= (int) ~eItemFlags.MinusTwoSpeedApplication;
                        unique.Flags &= (int) ~eItemFlags.MinusOneSpeedApplication;
                        unique.Flags &= (int) ~eItemFlags.PlusOneSpeedApplication;
                        break;
                }

                player.Out.SendMessage($"Weapon speed adjusted by {Math.Round(amountToChange * 0.1, 1)}.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return UpgradeResult.Success;
            });
        }

        private bool HandleProcOrChargeUpgrade(GamePlayer player, DbInventoryItem targetItem)
        {
            if (targetItem is not GameInventoryItem weaponOrArmor) return false;

            var patternSpell = SkillBase.GetSpellByID(SpellID);

            // Check both proc and charge spells separately
            // Procs require ProcSpellID to be set
            // Charges require both SpellID AND MaxCharges > 0 to be valid
            Spell procSpell = weaponOrArmor.ProcSpellID != 0 ? SkillBase.GetSpellByID(weaponOrArmor.ProcSpellID) : null;
            Spell chargeSpell = weaponOrArmor.SpellID != 0 && weaponOrArmor.MaxCharges > 0 ? SkillBase.GetSpellByID(weaponOrArmor.SpellID) : null;

            if (procSpell == null && chargeSpell == null)
            {
                player.Out.SendMessage("Could not find a valid proc or charge to upgrade.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return false;
            }

            // Determine which effects match the pattern spell type
            bool procMatches = procSpell != null && procSpell.SpellType == patternSpell.SpellType;
            bool chargeMatches = chargeSpell != null && chargeSpell.SpellType == patternSpell.SpellType;

            if (!procMatches && !chargeMatches)
            {
                player.Out.SendMessage("This pattern does not apply to this item.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return false;
            }

            bool isRare = Name.Contains("rare", StringComparison.CurrentCultureIgnoreCase);
            // Only upgrade the effects that match the pattern
            bool isProc = procMatches;
            bool isCharge = chargeMatches;

            List<int> optionsToUpgrade = new List<int>();
            //1 = proc chance/max charge , 2 = damage, 3 = value
            if (isProc && weaponOrArmor.ProcChance < 12) optionsToUpgrade.Add(1);
            if (isCharge && weaponOrArmor.MaxCharges > 0 && weaponOrArmor.MaxCharges < 20) optionsToUpgrade.Add(1);

            // Check damage upgrade possibilities for both spells if they exist
            bool canUpgradeProcDamage = isProc && procSpell.Damage != 0 && procSpell.Damage < BlackthornPatternHelper.GetMaxDamageForSpellType(procSpell.SpellType, procSpell.Radius > 0);
            bool canUpgradeChargeDamage = isCharge && chargeSpell.Damage != 0 && chargeSpell.Damage < BlackthornPatternHelper.GetMaxDamageForSpellType(chargeSpell.SpellType, chargeSpell.Radius > 0);
            if (canUpgradeProcDamage || canUpgradeChargeDamage) optionsToUpgrade.Add(2);

            // Check value upgrade possibilities for both spells if they exist
            bool canUpgradeProcValue = isProc && procSpell.Value != 0 && (procSpell.SpellType == eSpellType.Lifedrain ? Math.Abs(procSpell.Value) : procSpell.Value) < BlackthornPatternHelper.GetMaxValueForSpellType(procSpell.SpellType);
            bool canUpgradeChargeValue = isCharge && chargeSpell.Value != 0 && (chargeSpell.SpellType == eSpellType.Lifedrain ? Math.Abs(chargeSpell.Value) : chargeSpell.Value) < BlackthornPatternHelper.GetMaxValueForSpellType(chargeSpell.SpellType);
            if (canUpgradeProcValue || canUpgradeChargeValue) optionsToUpgrade.Add(3);

            if (optionsToUpgrade.Count == 0)
            {
                player.Out.SendMessage("This item is already at the maximum upgrade level.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return false;
            }

            int selectedOption = optionsToUpgrade[Util.Random(0, optionsToUpgrade.Count - 1)];

            return SafelyModifyItem(player, targetItem, this, (unique, pattern) =>
            {
                ushort soundToPlay = 0x02;
                List<string> upgradeMessages = new List<string>();
                Spell newProcSpell = null;
                Spell newChargeSpell = null;
                bool upgraded = false;
                bool hasError = false;

                if (isRare)
                {
                    player.Out.SendMessage($"The potent energies of this pattern unlock greater possibilities and all aspects of {targetItem.Name} will attempt to be upgraded!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                    bool anyUpgraded = false;

                    if (HandleCountOrChanceUpgrade())
                        anyUpgraded = true;

                    if (canUpgradeProcDamage && HandleDamageUpgrade(true))
                        anyUpgraded = true;

                    if (canUpgradeChargeDamage && HandleDamageUpgrade(false))
                        anyUpgraded = true;

                    if (canUpgradeProcValue && HandleValueUpgrade(true))
                        anyUpgraded = true;

                    if (canUpgradeChargeValue && HandleValueUpgrade(false))
                        anyUpgraded = true;

                    upgraded = anyUpgraded;
                }
                else
                {
                    string upgradeType = selectedOption switch
                    {
                        1 => isProc && isCharge ? "Proc Chance and Max Charges" : isProc ? "Proc Chance" : "Max Charges",
                        2 => "Damage",
                        3 => "Value",
                        _ => "Unknown"
                    };
                    player.Out.SendMessage($"The runes on the pattern form into the shape of: {upgradeType}.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                    if (selectedOption == 1)
                    {
                        upgraded = HandleCountOrChanceUpgrade();
                    }
                    else if (selectedOption == 2)
                    {
                        bool procUpgraded = canUpgradeProcDamage && HandleDamageUpgrade(true);
                        bool chargeUpgraded = canUpgradeChargeDamage && HandleDamageUpgrade(false);
                        upgraded = procUpgraded || chargeUpgraded;
                    }
                    else if (selectedOption == 3)
                    {
                        bool procUpgraded = canUpgradeProcValue && HandleValueUpgrade(true);
                        bool chargeUpgraded = canUpgradeChargeValue && HandleValueUpgrade(false);
                        upgraded = procUpgraded || chargeUpgraded;
                    }
                }

                if (hasError)
                    return UpgradeResult.Error;

                if (!upgraded)
                {
                    player.Out.SendMessage($"However fortune was not on your side and no upgrade was applied to {targetItem.Name}. The energy binding the pattern together dissipates, and it crumbles into dust.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    return UpgradeResult.Failed;
                }

                if (newProcSpell != null)
                    unique.ProcSpellID = newProcSpell.ID;
                if (newChargeSpell != null)
                    unique.SpellID = newChargeSpell.ID;

                player.Out.SendPlaySound(eSoundType.Craft, soundToPlay);
                player.Out.SendMessage($"The arcane energy of the pattern surges through your {unique.Name}, enchanting it with new powers!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                if (upgradeMessages.Count > 0)
                {
                    foreach (var message in upgradeMessages)
                        player.Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }

                return UpgradeResult.Success;

                bool HandleCountOrChanceUpgrade()
                {
                    bool procUpgraded = false;
                    bool chargeUpgraded = false;
                    int lowUpgradeChance = isRare ? 50 : 15;
                    int highUpgradeChance = isRare ? 10 : 1;

                    if (isProc)
                    {
                        byte newProcChance = (byte) (Util.Chance(highUpgradeChance) ? 12 : Util.Chance(lowUpgradeChance) && unique.ProcChance < 11 ? 11 : 0);

                        if (newProcChance > 0)
                        {
                            unique.ProcChance = newProcChance;
                            if (newProcChance == 12)
                            {
                                soundToPlay = 0x04;
                                upgradeMessages.Add($"Lucky! Proc chance upgraded to the maximum value of {newProcChance}%.");
                            }
                            else
                            {
                                soundToPlay = 0x03;
                                upgradeMessages.Add($"Proc chance upgraded to {newProcChance}%.");
                            }
                            procUpgraded = true;
                        }
                    }

                    if (isCharge)
                    {
                        int newMaxCharges = Util.Chance(highUpgradeChance) ? 20 : Util.Chance(lowUpgradeChance) && unique.MaxCharges < 15 ? 15 : 0;

                        if (newMaxCharges > 0)
                        {
                            unique.MaxCharges = newMaxCharges;
                            if (newMaxCharges == 20)
                            {
                                soundToPlay = 0x04;
                                upgradeMessages.Add($"Lucky! Max charges upgraded to the maximum value of {newMaxCharges}.");
                            }
                            else
                            {
                                soundToPlay = 0x03;
                                upgradeMessages.Add($"Max charges upgraded to {newMaxCharges}.");
                            }
                            chargeUpgraded = true;
                        }
                    }

                    if (!procUpgraded && !chargeUpgraded)
                    {
                        player.Out.SendPlaySound(eSoundType.Craft, 0x02);
                        return false;
                    }

                    return true;
                }

                bool HandleDamageUpgrade(bool isUpgradingProc)
                {
                    Spell spellToUpgrade = isUpgradingProc ? procSpell : chargeSpell;
                    if (spellToUpgrade == null) return false;

                    var newDamage = BlackthornPatternHelper.GenerateUpgradeForSpellType(spellToUpgrade.SpellType, isRare, spellToUpgrade.Radius > 0);
                    if (newDamage <= spellToUpgrade.Damage)
                    {
                        player.Out.SendPlaySound(eSoundType.Craft, 0x02);
                        return false;
                    }

                    Spell upgradedSpell = SkillBase.GetSpellByAttributes(spellToUpgrade.SpellType, newDamage, spellToUpgrade.Value, spellToUpgrade.DamageType, spellToUpgrade.Target);
                    if(upgradedSpell == null)
                    {
                        log.Error($"Error trying to upgrade spell {spellToUpgrade.ID} querying for damage {newDamage} and value {spellToUpgrade.Value} and DamageType {spellToUpgrade.DamageType} and Target {spellToUpgrade.Target} for player {player.Name}.");
                        hasError = true;
                        return false;
                    }

                    if (isUpgradingProc)
                        newProcSpell = upgradedSpell;
                    else
                        newChargeSpell = upgradedSpell;

                    string effectType = isUpgradingProc ? "Proc" : "Charge";
                    if (Math.Abs(upgradedSpell.Damage - BlackthornPatternHelper.GetMaxDamageForSpellType(upgradedSpell.SpellType, upgradedSpell.Radius > 0)) < .05)
                    {
                        soundToPlay = 0x04;
                        upgradeMessages.Add($"Lucky! {effectType} damage upgraded to the maximum value of {upgradedSpell.Damage}.");
                    } else
                    {
                        soundToPlay = 0x03;
                        upgradeMessages.Add($"{effectType} damage upgraded to {upgradedSpell.Damage}.");
                    }
                    return true;
                }

                bool HandleValueUpgrade(bool isUpgradingProc)
                {
                    Spell spellToUpgrade = isUpgradingProc ? procSpell : chargeSpell;
                    if (spellToUpgrade == null) return false;

                    var newValue = BlackthornPatternHelper.GenerateUpgradeForSpellType(spellToUpgrade.SpellType, isRare, spellToUpgrade.Radius > 0);
                    if (newValue <= spellToUpgrade.Value)
                    {
                        player.Out.SendPlaySound(eSoundType.Craft, 0x02);
                        return false;
                    }

                    Spell upgradedSpell = SkillBase.GetSpellByAttributes(spellToUpgrade.SpellType, spellToUpgrade.Damage, newValue, spellToUpgrade.DamageType, spellToUpgrade.Duration, spellToUpgrade.Target);
                    if(upgradedSpell == null)
                    {
                        log.Error($"Error trying to upgrade spell {spellToUpgrade.ID} querying for damage {spellToUpgrade.Damage} and value {newValue} and DamageType {spellToUpgrade.DamageType} and Target {spellToUpgrade.Target} for player {player.Name}.");
                        hasError = true;
                        return false;
                    }

                    if (isUpgradingProc)
                        newProcSpell = upgradedSpell;
                    else
                        newChargeSpell = upgradedSpell;

                    string effectType = isUpgradingProc ? "Proc" : "Charge";
                    if (Math.Abs(upgradedSpell.Value - BlackthornPatternHelper.GetMaxValueForSpellType(upgradedSpell.SpellType)) < .05)
                    {
                        soundToPlay = 0x04;
                        upgradeMessages.Add($"Lucky! {effectType} value upgraded to the maximum value of {upgradedSpell.Value}.");
                    } else
                    {
                        soundToPlay = 0x03;
                        upgradeMessages.Add($"{effectType} value upgraded to {upgradedSpell.Value}.");
                    }
                    return true;
                }
            });
        }

        private void ConsumePattern(GamePlayer player)
        {
            player.Inventory.RemoveItem(this);
        }
        

        /// <summary>
        /// Safely modifies an item by removing it, creating a unique copy, applying modifications, and adding it back.
        /// </summary>
        /// <param name="player">The player whose item is being modified</param>
        /// <param name="originalItem">The item to modify</param>
        /// <param name="pattern">The pattern being consumed</param>
        /// <param name="modificationAction">Function that applies modifications to the unique item. Returns UpgradeResult.</param>
        /// <returns>True if the operation completed without error</returns>
        private bool SafelyModifyItem(GamePlayer player, DbInventoryItem originalItem, BlackthornPattern pattern, Func<DbItemUnique, BlackthornPattern, UpgradeResult> modificationAction)
        {
            if (player == null || originalItem == null || pattern == null)
                return false;

            // Validate ownership to prevent exploits
            if (originalItem.OwnerID != player.InternalID)
            {
                log.Error($"{player.Name} tried to modify item with wrong owner ({originalItem.OwnerID})");
                return false;
            }

            // Check for available inventory space before starting
            eInventorySlot availableSlot = player.Inventory.FindFirstEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (availableSlot == eInventorySlot.Invalid)
            {
                player.Out.SendMessage("You don't have enough inventory space.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return false;
            }

            // Step 1: Remove the original item from inventory first (prevents duplication)
            if (!player.Inventory.RemoveItem(originalItem))
            {
                log.Error($"Failed to remove item {originalItem.Name} from {player.Name}'s inventory during pattern application");
                return false;
            }

            try
            {
                DbItemUnique unique = new DbItemUnique(originalItem.Template);
                BlackthornPatternItemCopyHelper.CopyItemProperties(originalItem, unique);

                UpgradeResult result = modificationAction(unique, pattern);

                if (result == UpgradeResult.Error)
                {
                    player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, originalItem);
                    return false;
                }

                if (result == UpgradeResult.Failed)
                {
                    player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, originalItem);
                    ConsumePattern(player);
                    player.TempProperties.SetProperty(LastApiApplySuccessProperty, false);
                    player.TempProperties.SetProperty(
                        LastApiApplyMessageProperty,
                        $"However fortune was not on your side and no upgrade was applied to {originalItem.Name}. The energy binding the pattern together dissipates, and it crumbles into dust.");
                    return true;
                }

                unique.Id_nb = Database.UniqueID.IdGenerator.GenerateID();
                unique.ObjectId = "Unique" + System.Guid.NewGuid().ToString();
                DbInventoryItem newInventoryItem = GameInventoryItem.Create((DbItemTemplate)unique);

                if (originalItem.IsCrafted)
                    newInventoryItem.IsCrafted = true;
                if (!string.IsNullOrEmpty(originalItem.Creator))
                    newInventoryItem.Creator = originalItem.Creator;
                newInventoryItem.Count = 1;
                BlackthornPatternItemCopyHelper.CopyProgressionData(originalItem, newInventoryItem);

                if (!player.Inventory.AddItem(availableSlot, newInventoryItem))
                {
                    log.Error($"Critical: Failed to add modified item back to {player.Name}'s inventory");
                    player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, originalItem);
                    return false;
                }

                ConsumePattern(player);
                player.Out.SendInventoryItemsUpdate([newInventoryItem]);
                GameInventoryObjectExtensions.SaveItem(newInventoryItem);
                player.Inventory.SaveIntoDatabase(player.InternalID);
                player.TempProperties.SetProperty(LastApiApplySuccessProperty, true);

                return true;
            }
            catch (Exception ex)
            {
                log.Error($"Exception during pattern application for {player.Name}: {ex.Message}");
                player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, originalItem);
                return false;
            }
        }

        private bool HandleSkinPattern(GamePlayer player, DbInventoryItem targetItem)
        {
            if (targetItem is not GameInventoryItem playerItem) return false;
            
            // Validation is already done in Combine method via CanApplyToItem
            // Spawn the NPC to handle the skin selection UI
            SpawnReskinNPC(player);
            player.TempProperties.SetProperty(_activeReskinNPC.PatternToUseForSkins, this);
            player.TargetObject = _activeReskinNPC;
            player.Out.SendChangeTarget(_activeReskinNPC);
            _activeReskinNPC.TurnTo(player);
            _activeReskinNPC.ReceiveItem(player, playerItem);
            
            // The NPC will handle the actual item modification using safe patterns
            return true;
        }

        private bool HandleGlowPattern(GamePlayer player, DbInventoryItem targetItem)
        {
            var playerItem = targetItem as GameInventoryItem;
            if (playerItem == null) return false;

            if (playerItem.Effect == this.SpellID)
            {
                player.Out.SendMessage("This item already has that glow.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return false;
            }

            //newInventoryItem.Effect = SpellID;
            SpawnEffectNPC(player);
            player.TempProperties.SetProperty(_activeEffectNPC.PatternToUseForGlows, this);
            player.TargetObject = _activeEffectNPC;
            player.Out.SendChangeTarget(_activeEffectNPC);
            _activeEffectNPC.TurnTo(player);
            _activeEffectNPC.ReceiveItem(player, playerItem);
            _activeEffectNPC.WhisperReceive(player, "effect");

            player.Inventory.SaveIntoDatabase(player.InternalID);
            return true;
        }
        
        private void SpawnEffectNPC(GamePlayer player)
        {
            if(_activeEffectNPC != null)
            {
                _activeEffectNPC.Delete();
                _activeEffectNPC = null;
            }
            
            var playerLook = player.GetPointFromHeading(player.Heading, 50);
            _activeEffectNPC = new EffectNPC
            {
                Name = "Fairy of Glowing Dreams",
                //GuildName = "Guardian of Spooky Treasures",
                Model = 631, 
                X = playerLook.X,
                Y = playerLook.Y,
                Z = player.Z,
                CurrentRegion = player.CurrentRegion,
                Heading = player.Heading,
                Realm = player.Realm, 
                Level = 1,
                MaxSpeedBase = 0,
                Flags = GameNPC.eFlags.PEACE | GameNPC.eFlags.TORCH,
                
            };
            _activeEffectNPC.UsePatternOverride = true;
            _activeEffectNPC.AddToWorld();
            _activeEffectNPC.SetOwnBrain(new DespawnerBrain());
        }

        private void SpawnReskinNPC(GamePlayer player)
        {
            if(_activeReskinNPC != null)
            {
                _activeReskinNPC.Delete();
                _activeReskinNPC = null;
            }
            
            // Position skeleton in front and to the left (100 units)
            // First get point in front
            var frontPoint = player.GetPointFromHeading(player.Heading, 100);
            // Then offset to the left by rotating heading 90 degrees left
            ushort leftHeading = (ushort)((player.Heading + 1024) % 4096);
            var leftOffset = player.GetPointFromHeading(leftHeading, 100);
            
            // Calculate final position
            int finalX = frontPoint.X + (leftOffset.X - player.X);
            int finalY = frontPoint.Y + (leftOffset.Y - player.Y);
            
            _activeReskinNPC = new AchievementReskinVendor
            {
                Name = "Skeleton of Illusions",
                GuildName = "Guardian of Hidden Forms",
                Model = 26, 
                X = finalX,
                Y = finalY,
                Z = player.Z,
                CurrentRegion = player.CurrentRegion,
                Heading = 0, // Will be set to face player after AddToWorld
                Realm = player.Realm,
                Level = 1,
                MaxSpeedBase = 0,
                Flags = GameNPC.eFlags.PEACE | GameNPC.eFlags.TORCH,
                
            };
            _activeReskinNPC.UsePatternOverride = true;
            _activeReskinNPC.SummonedFromPattern = true;
            _activeReskinNPC.SetOwnerPlayer(player);
            _activeReskinNPC.AddToWorld();
            _activeReskinNPC.SetOwnBrain(new DespawnerBrain());
            // Make skeleton face the player
            _activeReskinNPC.TurnTo(player);
        }

        private bool HandleMasterpiecePattern(GamePlayer player, DbInventoryItem targetItem)
        {
            if (targetItem is not GameInventoryItem playerItem) return false;

            if (playerItem.Quality == 100)
            {
                player.Out.SendMessage("This item is already a masterpiece.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return false;
            }

            if(playerItem.Quality < 99)
            {
                player.Out.SendMessage("An item must be 99% quality to be enhanced to a masterpiece with this pattern.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return false;
            }

            // Use safe modification pattern
            return SafelyModifyItem(player, playerItem, this, (unique, pattern) =>
            {
                unique.Quality = 100;
                player.Out.SendMessage($"{unique.Name} quality changed to {unique.Quality}.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return UpgradeResult.Success;
            });
        }

        /// <summary>
        /// Checks if this pattern can be applied to the given item
        /// </summary>
        /// <param name="targetItem">The item to check compatibility with</param>
        /// <param name="failureReason">Output parameter containing specific reason if incompatible</param>
        /// <returns>True if pattern can be applied, false otherwise</returns>
        public virtual bool CanApplyToItem(DbInventoryItem targetItem, out string failureReason)
        {
            failureReason = string.Empty;

            if (targetItem == null)
            {
                failureReason = "This pattern can only be applied to equippable items.";
                return false;
            }

            if (targetItem is BlackthornPattern || string.Equals(targetItem.PackageID, "BTPatterns", StringComparison.OrdinalIgnoreCase))
            {
                failureReason = "Patterns cannot be applied to other patterns.";
                return false;
            }

            if (targetItem.CanBeRefundedForPoints)
            {
                failureReason = "This pattern cannot be applied to items that can be refunded for points.";
                return false;
            }

            // Check if the item is equippable by verifying its slot is in the equippable range
            if (targetItem.Item_Type < (int)eInventorySlot.MinEquipable || targetItem.Item_Type > (int)eInventorySlot.MaxEquipable)
            {
                failureReason = "This pattern can only be applied to equippable items.";
                return false;
            }

            // Default implementation for most patterns - they can apply to anything equippable
            // Specific pattern types override this for their own validation
            return true;
        }
        
        /// <summary>
        /// Gets a description of what items this pattern can be applied to
        /// </summary>
        /// <returns>A user-friendly description of compatible items</returns>
        public virtual string GetCompatibilityDescription()
        {
            return "Can be applied to equippable items.";
        }

        public virtual int GetSuccessChance(DbInventoryItem targetItem)
        {
            return 100;
        }
        
        private bool HandleLevel51Pattern(GamePlayer player, DbInventoryItem targetItem)
        {
            if (targetItem is not GameInventoryItem playerItem) return false;

            if (playerItem.Level == 51)
            {
                player.Out.SendMessage("This item is already level 51.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (playerItem.Level < 50)
            {
                player.Out.SendMessage("This pattern only applies to level 50 items.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return false;
            }

            // Capture the DPS_AF before modification for message
            var before = playerItem.DPS_AF;

            // Use safe modification pattern
            return SafelyModifyItem(player, playerItem, this, (unique, pattern) =>
            {
                unique.Level = 51;
                var newItem = GameInventoryItem.Create((DbItemTemplate)unique);
                player.Out.SendMessage($"Item level changed to {unique.Level}. DPS/AF changed from {before} to {newItem.DPS_AF}", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return UpgradeResult.Success;
            });
        }

        private bool HandleLevel50Pattern(GamePlayer player, DbInventoryItem targetItem)
        {
            if (targetItem is not GameInventoryItem playerItem) return false;

            if (playerItem.Level >= 50)
            {
                player.Out.SendMessage("This item is already level 50 or higher.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (playerItem.Level < 49)
            {
                player.Out.SendMessage("This pattern only applies to level 49 items.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return false;
            }

            // Capture the DPS_AF before modification for message
            var before = playerItem.DPS_AF;

            // Use safe modification pattern
            return SafelyModifyItem(player, playerItem, this, (unique, pattern) =>
            {
                unique.Level = 50;
                var newItem = GameInventoryItem.Create((DbItemTemplate)unique);
                player.Out.SendMessage($"Item level changed to {unique.Level}. DPS/AF changed from {before} to {newItem.DPS_AF}", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return UpgradeResult.Success;
            });
        }

        private bool HandleRecharge(GamePlayer player, DbInventoryItem targetItem)
        {
            var playerItem = targetItem as GameInventoryItem;
            if (playerItem == null) return false;

            if (playerItem.MaxCharges == 0 && playerItem.MaxCharges1 == 0)
            {
                player.Out.SendMessage("This item does not contain charges.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (playerItem.Charges == playerItem.MaxCharges && playerItem.Charges1 == playerItem.MaxCharges1)
            {
                player.Out.SendMessage("This item already has max charges.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (playerItem.Id_nb.Contains("recharge_stone"))
            {
                player.Out.SendMessage("This item cannot be recharged.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            // Recharge both primary and secondary charges
            playerItem.Charges = playerItem.MaxCharges;
            playerItem.Charges1 = playerItem.MaxCharges1;

            player.Out.SendMessage($"Item successfully recharged to {playerItem.Charges} charges.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            this.Charges--;
            if (this.Charges == 0)
                ConsumePattern(player);

            GameInventoryObjectExtensions.SaveItem(playerItem);
            player.Inventory.SaveIntoDatabase(player.InternalID);
            return true;
        }
    }

    public class BlackthornPattern_Speed : BlackthornPattern
    {
        public BlackthornPattern_Speed() { }
        public BlackthornPattern_Speed(DbItemTemplate template) : base(template) { }
        public BlackthornPattern_Speed(DbItemUnique template) : base(template) { }
        public BlackthornPattern_Speed(DbInventoryItem item) : base(item) { }

        private static string FormatEnumName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return "unknown";

            var words = new List<string>();
            int start = 0;
            for (int i = 1; i < name.Length; i++)
            {
                if (char.IsUpper(name[i]) && !char.IsUpper(name[i - 1]))
                {
                    words.Add(name.Substring(start, i - start));
                    start = i;
                }
            }

            words.Add(name.Substring(start));
            return string.Join(" ", words).ToLowerInvariant();
        }

        private static string FormatObjectType(int objectType)
        {
            return (eObjectType)objectType switch
            {
                eObjectType.CelticSpear => "celtic spears",
                eObjectType.LargeWeapons => "large weapons",
                eObjectType.TwoHandedWeapon => "two-handed weapons",
                eObjectType.PolearmWeapon => "polearms",
                eObjectType.ThrustWeapon => "thrust weapons",
                eObjectType.SlashingWeapon => "slashing weapons",
                eObjectType.CrushingWeapon => "crushing weapons",
                eObjectType.LeftAxe => "left axes",
                eObjectType.HandToHand => "hand-to-hand weapons",
                eObjectType.Shield => "shields",
                _ => $"{FormatEnumName(((eObjectType)objectType).ToString())}s"
            };
        }

        private static string FormatInventorySlot(int itemType)
        {
            return (eInventorySlot)itemType switch
            {
                eInventorySlot.RightHandWeapon => "right hand",
                eInventorySlot.LeftHandWeapon => "left hand",
                eInventorySlot.TwoHandWeapon => "two-handed",
                eInventorySlot.DistanceWeapon => "ranged",
                _ => FormatEnumName(((eInventorySlot)itemType).ToString())
            };
        }

        private bool IsHandToHandEitherHandSlot(DbInventoryItem targetItem)
        {
            return Object_Type == (int)eObjectType.HandToHand
                && targetItem.Object_Type == (int)eObjectType.HandToHand
                && targetItem.Item_Type is (int)eInventorySlot.RightHandWeapon or (int)eInventorySlot.LeftHandWeapon;
        }
        
        public override bool CanApplyToItem(DbInventoryItem targetItem, out string failureReason)
        {
            failureReason = string.Empty;

            bool isWeapon = targetItem.Object_Type is >= (int)eObjectType._FirstWeapon and <= (int)eObjectType._LastWeapon;
            bool isShield = targetItem.Object_Type == (int)eObjectType.Shield;

            if (!isWeapon && !isShield)
            {
                failureReason = "Speed patterns can only be applied to weapons and shields.";
                return false;
            }

            // Right Hand Blade != Left Hand Blade
            if (targetItem.Item_Type != Item_Type && !IsHandToHandEitherHandSlot(targetItem))
            {
                failureReason = $"This speed pattern is only for {FormatInventorySlot(Item_Type)} items.";
                return false;
            }

            // Celtic Spear != Large Weapon
            // Special case: Left Axe (17) is compatible with Axe (13) for left hand slot
            if (targetItem.Object_Type != Object_Type)
            {
                bool isLeftAxeCompatible = Item_Type == (int)eInventorySlot.LeftHandWeapon
                    && Object_Type == (int)eObjectType.Axe
                    && targetItem.Object_Type == (int)eObjectType.LeftAxe;

                if (!isLeftAxeCompatible)
                {
                    failureReason = $"This speed pattern is only for {FormatObjectType(Object_Type)}.";
                    return false;
                }
            }

            return true;
        }
        
        public override string GetCompatibilityDescription()
        {
            if (Object_Type == (int)eObjectType.HandToHand)
                return "Can be applied only to hand-to-hand weapons in either hand slot.";

            return $"Can be applied only to {FormatObjectType(Object_Type)} in the {FormatInventorySlot(Item_Type)} slot.";
        }
    }
    
    public class BlackthornRecharge : BlackthornPattern
    {
        public BlackthornRecharge() { }
        public BlackthornRecharge(DbItemTemplate template) : base(template){}
        public BlackthornRecharge(DbItemUnique template) : base(template){}
        public BlackthornRecharge(DbInventoryItem item) : base(item){ }
        
        public override bool CanApplyToItem(DbInventoryItem targetItem, out string failureReason)
        {
            failureReason = string.Empty;

            // Potions cannot be recharged
            if (targetItem.Object_Type == (int)eObjectType.Magical && targetItem.Item_Type == (int)eInventorySlot.FirstBackpack)
            {
                failureReason = "Potions cannot be recharged.";
                return false;
            }

            if (targetItem.MaxCharges == 0 && targetItem.MaxCharges1 == 0)
            {
                failureReason = "This item does not have charges to recharge.";
                return false;
            }

            if (targetItem.Charges == targetItem.MaxCharges && targetItem.Charges1 == targetItem.MaxCharges1)
            {
                failureReason = "This item already has maximum charges.";
                return false;
            }

            if (targetItem.Id_nb.Contains("recharge_stone"))
            {
                failureReason = "Recharge stones cannot be recharged.";
                return false;
            }

            return true;
        }
        
        public override string GetCompatibilityDescription()
        {
            return $"Can be applied to items with charges to restore them. Has {this.Charges} uses remaining.";
        }
    }

    public class BlackthornPattern_Amplification : BlackthornPattern
    {
        public BlackthornPattern_Amplification() { }
        public BlackthornPattern_Amplification(DbItemTemplate template) : base(template) { }
        public BlackthornPattern_Amplification(DbItemUnique template) : base(template) { }
        public BlackthornPattern_Amplification(DbInventoryItem item) : base(item) { }
        
        public override bool CanApplyToItem(DbInventoryItem targetItem, out string failureReason)
        {
            failureReason = string.Empty;

            if (targetItem.ProcSpellID == 0 && targetItem.SpellID == 0)
            {
                failureReason = "Amplification patterns can only be applied to items with procs or charges.";
                return false;
            }

            Spell procSpell = targetItem.ProcSpellID != 0 ? SkillBase.GetSpellByID(targetItem.ProcSpellID) : null;
            Spell chargeSpell = targetItem.SpellID != 0 ? SkillBase.GetSpellByID(targetItem.SpellID) : null;
            var patternSpell = SkillBase.GetSpellByID(this.SpellID);

            if (patternSpell == null)
            {
                failureReason = "This amplification pattern is invalid.";
                return false;
            }

            // Check if at least one effect matches the pattern spell type
            bool procMatches = procSpell != null && procSpell.SpellType == patternSpell.SpellType;
            bool chargeMatches = chargeSpell != null && chargeSpell.SpellType == patternSpell.SpellType;

            if (!procMatches && !chargeMatches)
            {
                string itemEffectTypes = "";
                if (procSpell != null && chargeSpell != null)
                    itemEffectTypes = $"{procSpell.SpellType} proc and {chargeSpell.SpellType} charge";
                else if (procSpell != null)
                    itemEffectTypes = $"{procSpell.SpellType} proc";
                else
                    itemEffectTypes = $"{chargeSpell.SpellType} charge";

                failureReason = $"This {patternSpell.SpellType} amplification pattern does not match the item's {itemEffectTypes}.";
                return false;
            }

            return true;
        }
        
        public override string GetCompatibilityDescription()
        {
            var patternSpell = SkillBase.GetSpellByID(this.SpellID);
            if (patternSpell != null)
                return $"Can be applied to items with {patternSpell.SpellType} procs or charges to upgrade them.";
            return "Can be applied to items with matching proc or charge types.";
        }

        public override int GetSuccessChance(DbInventoryItem targetItem)
        {
            if (targetItem == null || !CanApplyToItem(targetItem, out _))
                return 0;

            var patternSpell = SkillBase.GetSpellByID(SpellID);
            Spell procSpell = targetItem.ProcSpellID != 0 ? SkillBase.GetSpellByID(targetItem.ProcSpellID) : null;
            Spell chargeSpell = targetItem.SpellID != 0 && targetItem.MaxCharges > 0 ? SkillBase.GetSpellByID(targetItem.SpellID) : null;

            if (patternSpell == null)
                return 0;

            bool isRare = Name.Contains("rare", StringComparison.CurrentCultureIgnoreCase);
            bool isProc = procSpell != null && procSpell.SpellType == patternSpell.SpellType;
            bool isCharge = chargeSpell != null && chargeSpell.SpellType == patternSpell.SpellType;

            var optionChances = new List<double>();

            double countOrChanceChance = CombineIndependentChances(
                isProc && targetItem.ProcChance < 12 ? GetCountOrChanceUpgradeChance(isRare, targetItem.ProcChance, 11) : 0,
                isCharge && targetItem.MaxCharges > 0 && targetItem.MaxCharges < 20 ? GetCountOrChanceUpgradeChance(isRare, targetItem.MaxCharges, 15) : 0);

            if (countOrChanceChance > 0)
                optionChances.Add(countOrChanceChance);

            double damageChance = CombineIndependentChances(
                GetSpellDamageUpgradeChance(procSpell, isProc, isRare),
                GetSpellDamageUpgradeChance(chargeSpell, isCharge, isRare));

            if (damageChance > 0)
                optionChances.Add(damageChance);

            double valueChance = CombineIndependentChances(
                GetSpellValueUpgradeChance(procSpell, isProc, isRare),
                GetSpellValueUpgradeChance(chargeSpell, isCharge, isRare));

            if (valueChance > 0)
                optionChances.Add(valueChance);

            if (optionChances.Count == 0)
                return 0;

            double successChance = isRare
                ? CombineIndependentChances(optionChances)
                : Average(optionChances);

            return (int)Math.Round(successChance);
        }

        private static double GetCountOrChanceUpgradeChance(bool isRare, int currentValue, int lowUpgradeThreshold)
        {
            double lowUpgradeChance = isRare ? 50 : 15;
            double highUpgradeChance = isRare ? 10 : 1;

            if (currentValue < lowUpgradeThreshold)
                return highUpgradeChance + (100 - highUpgradeChance) * lowUpgradeChance / 100;

            return highUpgradeChance;
        }

        private static double GetSpellDamageUpgradeChance(Spell spell, bool applies, bool isRare)
        {
            if (!applies || spell == null || spell.Damage == 0)
                return 0;

            double maxDamage = BlackthornPatternHelper.GetMaxDamageForSpellType(spell.SpellType, spell.Radius > 0);
            if (spell.Damage >= maxDamage)
                return 0;

            return BlackthornPatternHelper.GetUpgradeSuccessChanceForSpellType(
                spell.SpellType,
                isRare,
                spell.Damage,
                spell.Radius > 0);
        }

        private static double GetSpellValueUpgradeChance(Spell spell, bool applies, bool isRare)
        {
            if (!applies || spell == null || spell.Value == 0)
                return 0;

            double currentValue = spell.SpellType == eSpellType.Lifedrain ? Math.Abs(spell.Value) : spell.Value;
            double maxValue = BlackthornPatternHelper.GetMaxValueForSpellType(spell.SpellType);
            if (currentValue >= maxValue)
                return 0;

            return BlackthornPatternHelper.GetUpgradeSuccessChanceForSpellType(
                spell.SpellType,
                isRare,
                currentValue,
                spell.Radius > 0);
        }

        private static double CombineIndependentChances(params double[] chances)
        {
            double failureChance = 1;

            foreach (double chance in chances)
            {
                if (chance > 0)
                {
                    failureChance *= 1 - chance / 100;
                }
            }

            return (1 - failureChance) * 100;
        }

        private static double CombineIndependentChances(IReadOnlyList<double> chances)
        {
            double failureChance = 1;

            foreach (double chance in chances)
            {
                if (chance > 0)
                {
                    failureChance *= 1 - chance / 100;
                }
            }

            return (1 - failureChance) * 100;
        }

        private static double Average(IReadOnlyList<double> values)
        {
            if (values == null || values.Count == 0)
            {
                return 0;
            }

            double total = 0;
            foreach (double value in values)
            {
                total += value;
            }

            return total / values.Count;
        }
    }

    public class BlackthornPattern_Skin : BlackthornPattern
    {
        public BlackthornPattern_Skin() { }
        public BlackthornPattern_Skin(DbItemTemplate template) : base(template) { }
        public BlackthornPattern_Skin(DbItemUnique template) : base(template) { }
        public BlackthornPattern_Skin(DbInventoryItem item) : base(item) { }
        
        public override bool CanApplyToItem(DbInventoryItem targetItem, out string failureReason)
        {
            failureReason = string.Empty;
            
            var isArmor = targetItem.Object_Type is >= (int)eObjectType._FirstArmor and <= (int)eObjectType._LastArmor;
            var isWeapon = targetItem.Object_Type is >= (int)eObjectType._FirstWeapon and <= (int)eObjectType._LastWeapon;
            var isCloak = targetItem.Object_Type == (int)eObjectType.Magical && targetItem.Item_Type == (int)eInventorySlot.Cloak;
            var isRanged = targetItem.Item_Type == (int)eInventorySlot.DistanceWeapon;
            var isTwoHanded = targetItem.Item_Type == (int)eInventorySlot.TwoHandWeapon && targetItem.Object_Type != (int)eObjectType.Staff;
            var isShield = targetItem.Object_Type == (int)eObjectType.Shield;
            var isStaff = targetItem.Object_Type == (int)eObjectType.Staff;
            
            if (isArmor)
            {
                if (this.Object_Type is < (int)eObjectType._FirstArmor or > (int)eObjectType._LastArmor)
                {
                    failureReason = $"This skin pattern is for {((eObjectType)this.Object_Type).ToString()} and cannot be applied to {((eObjectType)targetItem.Object_Type).ToString()}.";
                    return false;
                }
            }
            else if (isCloak)
            {
                if (this.Object_Type != (int)eObjectType.Magical)
                {
                    failureReason = "This skin pattern cannot be applied to cloaks.";
                    return false;
                }
            }
            else if (isWeapon && !isTwoHanded && !isRanged && !isShield && !isStaff)
            {
                if (this.Item_Type != (int)eInventorySlot.RightHandWeapon || targetItem.Type_Damage != this.Type_Damage)
                {
                    failureReason = $"This weapon skin requires a {((eDamageType)this.Type_Damage).ToString()} weapon.";
                    return false;
                }
            }
            else if (isTwoHanded)
            {
                if (this.Item_Type != (int)eInventorySlot.TwoHandWeapon)
                {
                    failureReason = "This skin pattern cannot be applied to two-handed weapons.";
                    return false;
                }
            }
            else if (isRanged)
            {
                if (this.Item_Type != (int)eInventorySlot.DistanceWeapon)
                {
                    failureReason = "This skin pattern cannot be applied to ranged weapons.";
                    return false;
                }
            }
            else if (isShield)
            {
                if (this.Item_Type != 11 || targetItem.Type_Damage != this.Type_Damage)
                {
                    failureReason = "This skin pattern cannot be applied to shields.";
                    return false;
                }
            }
            else if (isStaff)
            {
                if (this.Object_Type != (int)eObjectType.Staff)
                {
                    failureReason = "This skin pattern cannot be applied to staves.";
                    return false;
                }
            }
            else
            {
                failureReason = "This item type cannot have skin patterns applied.";
                return false;
            }
            
            return true;
        }
        
        public override string GetCompatibilityDescription()
        {
            // Generate description based on pattern properties
            if (this.Object_Type is >= (int)eObjectType._FirstArmor and <= (int)eObjectType._LastArmor)
                return $"Can be applied to {((eObjectType)this.Object_Type).ToString()} armor pieces.";
            else if (this.Object_Type == (int)eObjectType.Magical)
                return "Can be applied to cloaks.";
            else if (this.Item_Type == (int)eInventorySlot.RightHandWeapon)
                return $"Can be applied to one-handed {((eDamageType)this.Type_Damage).ToString()} weapons.";
            else if (this.Item_Type == (int)eInventorySlot.TwoHandWeapon)
                return "Can be applied to two-handed weapons.";
            else if (this.Item_Type == (int)eInventorySlot.DistanceWeapon)
                return "Can be applied to ranged weapons.";
            else if (this.Item_Type == 11)
                return "Can be applied to shields.";
            else if (this.Object_Type == (int)eObjectType.Staff)
                return "Can be applied to staves.";
            else
                return "Skin pattern for specific item types.";
        }
    }

    public class BlackthornPattern_Glow : BlackthornPattern
    {
        public BlackthornPattern_Glow() { }
        public BlackthornPattern_Glow(DbItemTemplate template) : base(template) { }
        public BlackthornPattern_Glow(DbItemUnique template) : base(template) { }
        public BlackthornPattern_Glow(DbInventoryItem item) : base(item) { }
        
        public override bool CanApplyToItem(DbInventoryItem targetItem, out string failureReason)
        {
            failureReason = string.Empty;
            
            // Glow patterns can be applied to weapons and some equipment
            var isWeapon = targetItem.Object_Type is >= (int)eObjectType._FirstWeapon and <= (int)eObjectType._LastWeapon;
            var isShield = targetItem.Object_Type == (int)eObjectType.Shield;
            
            if (!isWeapon && !isShield)
            {
                failureReason = "Glow effects can only be applied to weapons and shields.";
                return false;
            }
            
            if (targetItem.Effect == this.SpellID)
            {
                failureReason = "This item already has this glow effect.";
                return false;
            }
            
            return true;
        }
        
        public override string GetCompatibilityDescription()
        {
            return "Can be applied to weapons and shields to add a visual glow effect.";
        }
    }

    public class BlackthornPattern_Masterpiece : BlackthornPattern
    {
        public BlackthornPattern_Masterpiece() { }
        public BlackthornPattern_Masterpiece(DbItemTemplate template) : base(template) { }
        public BlackthornPattern_Masterpiece(DbItemUnique template) : base(template) { }
        public BlackthornPattern_Masterpiece(DbInventoryItem item) : base(item) { }
        
        public override bool CanApplyToItem(DbInventoryItem targetItem, out string failureReason)
        {
            failureReason = string.Empty;

            if (!base.CanApplyToItem(targetItem, out failureReason))
                return false;
            
            if (targetItem.Quality == 100)
            {
                failureReason = "This item is already a masterpiece (100% quality).";
                return false;
            }
            
            return true;
        }
        
        public override string GetCompatibilityDescription()
        {
            return "Can be applied to any item below 100% quality to make it a masterpiece.";
        }
    }

    public class BlackthornPattern_Level51 : BlackthornPattern
    {
        public BlackthornPattern_Level51() { }
        public BlackthornPattern_Level51(DbItemTemplate template) : base(template) { }
        public BlackthornPattern_Level51(DbItemUnique template) : base(template) { }
        public BlackthornPattern_Level51(DbInventoryItem item) : base(item) { }
        
        public override bool CanApplyToItem(DbInventoryItem targetItem, out string failureReason)
        {
            failureReason = string.Empty;

            if (!base.CanApplyToItem(targetItem, out failureReason))
                return false;
            
            if (targetItem.Level == 51)
            {
                failureReason = "This item is already level 51.";
                return false;
            }
            
            if (targetItem.Level < 50)
            {
                failureReason = "Level 51 patterns can only be applied to level 50 items.";
                return false;
            }
            
            return true;
        }
    }

    public class BlackthornPattern_Level50 : BlackthornPattern
    {
        public BlackthornPattern_Level50() { }
        public BlackthornPattern_Level50(DbItemTemplate template) : base(template) { }
        public BlackthornPattern_Level50(DbItemUnique template) : base(template) { }
        public BlackthornPattern_Level50(DbInventoryItem item) : base(item) { }

        public override bool CanApplyToItem(DbInventoryItem targetItem, out string failureReason)
        {
            failureReason = string.Empty;

            if (!base.CanApplyToItem(targetItem, out failureReason))
                return false;

            if (targetItem.Level >= 50)
            {
                failureReason = "This item is already level 50 or higher.";
                return false;
            }

            if (targetItem.Level < 49)
            {
                failureReason = "Level 50 patterns can only be applied to level 49 items.";
                return false;
            }

            return true;
        }

        public override string GetCompatibilityDescription()
        {
            return "Can be applied to level 49 items to upgrade them to level 50.";
        }
    }

    public static class BlackthornPatternItemCopyHelper
    {
        /// <summary>
        /// Copies player-owned mutable item state onto a newly-created unique template.
        /// </summary>
        public static void CopyItemProperties(DbInventoryItem originalItem, DbItemUnique unique)
        {
            if (originalItem == null || unique == null)
                return;

            unique.Color = originalItem.Color;
            unique.Effect = originalItem.Effect;
            unique.Charges = originalItem.Charges;
            unique.MaxCharges = originalItem.MaxCharges;
            unique.Charges1 = originalItem.Charges1;
            unique.MaxCharges1 = originalItem.MaxCharges1;
            unique.SpellID = originalItem.SpellID;
            unique.SpellID1 = originalItem.SpellID1;
            unique.ProcSpellID = originalItem.ProcSpellID;
            unique.ProcSpellID1 = originalItem.ProcSpellID1;
            unique.ProcChance = originalItem.ProcChance;
            unique.Quality = originalItem.Quality;
            unique.Level = originalItem.Level;
            unique.SPD_ABS = originalItem.SPD_ABS;
            unique.Flags = originalItem.Flags;
            unique.Extension = originalItem.Extension;
            unique.Model = originalItem.Model;
            unique.DPS_AF = originalItem.DPS_AF;
            unique.Condition = originalItem.Condition;
            unique.Durability = originalItem.Durability;
            unique.Bonus = originalItem.Bonus;
            unique.ExtraBonus = originalItem.ExtraBonus;
            unique.ExtraBonusType = originalItem.ExtraBonusType;
            unique.Bonus1 = originalItem.Bonus1;
            unique.Bonus2 = originalItem.Bonus2;
            unique.Bonus3 = originalItem.Bonus3;
            unique.Bonus4 = originalItem.Bonus4;
            unique.Bonus5 = originalItem.Bonus5;
            unique.Bonus6 = originalItem.Bonus6;
            unique.Bonus7 = originalItem.Bonus7;
            unique.Bonus8 = originalItem.Bonus8;
            unique.Bonus9 = originalItem.Bonus9;
            unique.Bonus10 = originalItem.Bonus10;
            unique.Bonus1Type = originalItem.Bonus1Type;
            unique.Bonus2Type = originalItem.Bonus2Type;
            unique.Bonus3Type = originalItem.Bonus3Type;
            unique.Bonus4Type = originalItem.Bonus4Type;
            unique.Bonus5Type = originalItem.Bonus5Type;
            unique.Bonus6Type = originalItem.Bonus6Type;
            unique.Bonus7Type = originalItem.Bonus7Type;
            unique.Bonus8Type = originalItem.Bonus8Type;
            unique.Bonus9Type = originalItem.Bonus9Type;
            unique.Bonus10Type = originalItem.Bonus10Type;
        }

        /// <summary>
        /// Copies enhancement and progression state that lives on the inventory record, not the unique template.
        /// </summary>
        public static void CopyProgressionData(DbInventoryItem originalItem, DbInventoryItem newInventoryItem)
        {
            if (originalItem?.ItemData == null || newInventoryItem == null)
                return;

            DbItemData originalData = originalItem.ItemData;
            DbItemData copiedData = new()
            {
                ObjectId = newInventoryItem.ObjectId,
                IsCrafted = originalData.IsCrafted,
                CraftedBy = originalData.CraftedBy,
                EnhancedBy = originalData.EnhancedBy,
                BaseEnhancementType = originalData.BaseEnhancementType,
                HasAlchemyEnhancement = originalData.HasAlchemyEnhancement,
                HasSpellcraftEnhancement = originalData.HasSpellcraftEnhancement,
                AlchemyEnhancedBy = originalData.AlchemyEnhancedBy,
                SpellcraftEnhancedBy = originalData.SpellcraftEnhancedBy,
                QualityAssessmentXP = originalData.QualityAssessmentXP,
                QualityAssessmentCompleted = originalData.QualityAssessmentCompleted,
                BoughtInTown = originalData.BoughtInTown,
                CraftedInTown = originalData.CraftedInTown,
                Deleted = originalData.Deleted,
                ItemLevelPreEnhancement = originalData.ItemLevelPreEnhancement,
                AccountEnhancedBy = originalData.AccountEnhancedBy,
                AccountAlchemyEnhancedBy = originalData.AccountAlchemyEnhancedBy,
                AccountSpellcraftEnhancedBy = originalData.AccountSpellcraftEnhancedBy,
                AccountCraftedBy = originalData.AccountCraftedBy,
            };

            copiedData.SetMetadata(originalData.GetMetadata());
            copiedData.Dirty = true;
            newInventoryItem.ItemData = copiedData;
        }
    }

    public static class BlackthornPatternHelper
    {
        public static double GetMaxDamageForSpellType(eSpellType spellType, bool AoE = false)
        {
            return spellType switch
            {
                eSpellType.DirectDamage => AoE ? 91 : 101,
                eSpellType.Lifedrain => 71,
                eSpellType.DamageOverTime => 71,
                eSpellType.DamageShield => 8.9,
                eSpellType.DamageAdd => 11.9,
                eSpellType.AblativeArmor => 0,
                _ => 0
            };
        }

        public static double GetMaxValueForSpellType(eSpellType spellType)
        {
            return spellType switch
            {
                eSpellType.Lifedrain => 100,
                eSpellType.AblativeArmor => 115,
                eSpellType.Heal => 91,
                eSpellType.EnduranceHeal => 80,
                eSpellType.PowerHeal => 95,
                eSpellType.CombatSpeedBuff => 23,
                eSpellType.HealthRegenBuff => 57,
                eSpellType.DexterityQuicknessDebuff => 61,
                eSpellType.StrengthConstitutionDebuff => 61,
                _ => 0
            };
        }

        public static double GenerateWeightedRandom(double lowerBound, double upperBound, double[] probabilities)
        {
            Random rand = new Random();
            double randomValue = rand.NextDouble();
            double cumulativeProbability = 0.0;

            bool isIntegerRange = (lowerBound == Math.Floor(lowerBound)) && (upperBound == Math.Floor(upperBound));

            if (isIntegerRange)
            {
                int lowerInt = (int)lowerBound;
                int upperInt = (int)upperBound;
                int rangeSize = upperInt - lowerInt + 1;

                for (int i = 0; i < probabilities.Length; i++)
                {
                    cumulativeProbability += probabilities[i];
                    if (randomValue <= cumulativeProbability)
                    {
                        int intValue = lowerInt + (i * rangeSize) / probabilities.Length;
                        return intValue;
                    }
                }
                return upperInt;
            }
            else
            {
                double value = lowerBound;
                double interval = (upperBound - lowerBound) / (probabilities.Length - 1);

                for (int i = 0; i < probabilities.Length; i++)
                {
                    cumulativeProbability += probabilities[i];
                    if (randomValue <= cumulativeProbability)
                    {
                        value = lowerBound + i * interval;
                        break;
                    }
                }

                return value;
            }
        }

        public static double GenerateUpgradeForSpellType(eSpellType spellType, bool isRare, bool AoE = false)
        {
            var (lowerbound, upperbound, arrayToUse) = GetUpgradeRollDistribution(spellType, isRare, AoE);

            return GenerateWeightedRandom(lowerbound, upperbound, arrayToUse);
        }

        public static double GetUpgradeSuccessChanceForSpellType(eSpellType spellType, bool isRare, double currentValue, bool AoE = false)
        {
            var (lowerBound, upperBound, probabilities) = GetUpgradeRollDistribution(spellType, isRare, AoE);
            bool isIntegerRange = lowerBound == Math.Floor(lowerBound) && upperBound == Math.Floor(upperBound);
            double successChance = 0;

            for (int i = 0; i < probabilities.Length; i++)
            {
                double roll = isIntegerRange
                    ? (int)lowerBound + i * ((int)upperBound - (int)lowerBound + 1) / probabilities.Length
                    : lowerBound + i * (upperBound - lowerBound) / (probabilities.Length - 1);

                if (roll > currentValue)
                    successChance += probabilities[i] * 100;
            }

            return successChance;
        }

        private static (double lowerBound, double upperBound, double[] probabilities) GetUpgradeRollDistribution(eSpellType spellType, bool isRare, bool AoE)
        {
            return spellType switch
            {
                eSpellType.DirectDamage => AoE ? (86, 91, isRare ? RareUpgradeArray : CommonUpgradeArray) : (96, 101, isRare ? RareUpgradeArray : CommonUpgradeArray),
                eSpellType.Lifedrain => (66, 71, isRare ? RareUpgradeArray : CommonUpgradeArray),
                eSpellType.DamageOverTime => (66, 71, isRare ? RareUpgradeArray : CommonUpgradeArray),
                eSpellType.DamageShield => (8.1, 8.9, isRare ? [0.05, 0.08, 0.10, 0.18, 0.24, 0.15, 0.10, 0.07, 0.03] : [0.27, 0.22, 0.18, 0.15, 0.07, 0.05, 0.03, 0.02, 0.01]),
                eSpellType.DamageAdd => (11.4, 11.9, isRare ? RareUpgradeArray : CommonUpgradeArray),
                eSpellType.AblativeArmor => (101, 115, isRare ? [0.01, 0.03, 0.04, 0.05, 0.06, 0.08, 0.10, 0.12, 0.12, 0.11, 0.10, 0.07, 0.05, 0.04, 0.02] : [0.05, 0.07, 0.09, 0.11, 0.12, 0.11, 0.10, 0.09, 0.08, 0.07, 0.04, 0.03, 0.02, 0.01, 0.01]),
                eSpellType.Heal => (86, 91, isRare ? RareUpgradeArray : CommonUpgradeArray),
                eSpellType.EnduranceHeal => (71, 80, isRare ? [.22, .21, .18, .15, .09, .05, .04, .03, .02, .01] : [.05, .08, .1, .16, .18, .15, .12, .09, .04, .03]),
                eSpellType.PowerHeal => (86, 95, isRare ? [.22, .21, .18, .15, .09, .05, .04, .03, .02, .01] : [.05, .08, .1, .16, .18, .15, .12, .09, .04, .03]),
                eSpellType.CombatSpeedBuff => (21, 23, isRare ? [.1, .75, .15] : [.82, .15, .03]),
                eSpellType.HealthRegenBuff => (52, 57, isRare ? RareUpgradeArray : CommonUpgradeArray),
                eSpellType.DexterityQuicknessDebuff => (57, 61, isRare ? [.05, .17, .5, .2, .08] : [.4, .33, .19, .06, .02]),
                eSpellType.StrengthConstitutionDebuff => (57, 61, isRare ? [.05, .17, .5, .2, .08] : [.4, .33, .19, .06, .02]),
                _ => (0.0, 0.0, isRare ? RareUpgradeArray : CommonUpgradeArray)
            };
        }

        private static readonly double[] CommonUpgradeArray = {0.40, 0.32, 0.19, 0.06, 0.02, 0.01};
        private static readonly double[] RareUpgradeArray = {0.10, 0.23, 0.35, 0.20, 0.08, 0.04};
    }
}
