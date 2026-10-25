using System;
using System.Reflection;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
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
        public const string LastApiApplyFailureCodeProperty = "BlackthornPattern.LastApiApplyFailureCode";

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
        public bool SendPatternWindowMessage(GamePlayer player)
        {
            player.Out.SendMessage("Use the Patterns window to apply this pattern.", eChatType.CT_Important, eChatLoc.CL_ChatWindow);
            return false;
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
                // An extracted skin carries one appearance rather than a vendor list, so the reskin
                // NPC has nothing to offer for it. It is applied from the pattern window instead.
                BlackthornPattern_ExtractedSkin => SendPatternWindowMessage(player),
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
            if (patternSpell == null)
            {
                player.Out.SendMessage("This amplification pattern is invalid.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return false;
            }

            Spell procSpell = weaponOrArmor.ProcSpellID != 0 ? SkillBase.GetSpellByID(weaponOrArmor.ProcSpellID) : null;
            Spell chargeSpell = weaponOrArmor.SpellID != 0 && weaponOrArmor.MaxCharges > 0 ? SkillBase.GetSpellByID(weaponOrArmor.SpellID) : null;

            if (procSpell == null && chargeSpell == null)
            {
                player.Out.SendMessage("Could not find a valid proc or charge to upgrade.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return false;
            }

            bool procMatches = procSpell != null && procSpell.SpellType == patternSpell.SpellType;
            bool chargeMatches = chargeSpell != null && chargeSpell.SpellType == patternSpell.SpellType;

            if (!procMatches && !chargeMatches)
            {
                player.Out.SendMessage("This pattern does not apply to this item.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return false;
            }

            bool isRare = Name.Contains("rare", StringComparison.CurrentCultureIgnoreCase);
            List<(bool IsProc, BlackthornPatternHelper.AmplificationEffectSlot Slot, Spell Spell)> matchingEffects = new();
            if (procMatches)
                matchingEffects.Add((true, BlackthornPatternHelper.AmplificationEffectSlot.Proc, procSpell));
            if (chargeMatches)
                matchingEffects.Add((false, BlackthornPatternHelper.AmplificationEffectSlot.Charge, chargeSpell));

            bool canUpgradeValue = matchingEffects.Any(effect => BlackthornPatternHelper.CanUpgradeSpellWithAmplification(weaponOrArmor, effect.Slot, effect.Spell, isRare));
            bool canApplyRareProcBonus = isRare && procMatches && !BlackthornPatternHelper.HasRareAmplificationProcChanceBonus(weaponOrArmor);
            bool canApplyRareChargeBonus = isRare && chargeMatches && !BlackthornPatternHelper.HasRareAmplificationChargeBonus(weaponOrArmor);

            if (!canUpgradeValue && !canApplyRareProcBonus && !canApplyRareChargeBonus)
            {
                player.Out.SendMessage("This item is already at the maximum upgrade level.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return false;
            }

            bool markRareProcBonus = false;
            bool markRareChargeBonus = false;
            List<(BlackthornPatternHelper.AmplificationEffectSlot Slot, Spell Spell, BlackthornPatternHelper.AmplificationMechanic Mechanic, double AddedValue)> contributionUpdates = new();

            return SafelyModifyItem(player, targetItem, this, (unique, pattern) =>
            {
                ushort soundToPlay = 0x02;
                List<string> upgradeMessages = new List<string>();
                bool upgraded = false;
                bool hasError = false;

                foreach ((bool isProcEffect, BlackthornPatternHelper.AmplificationEffectSlot slot, Spell spellToUpgrade) in matchingEffects)
                {
                    if (!BlackthornPatternHelper.TryGetNextAmplificationValue(weaponOrArmor, slot, spellToUpgrade, isRare, out double newValue, out double addedValue, out int rolledSteps))
                        continue;

                    Spell upgradedSpell = BlackthornPatternHelper.GetSpellWithAmplifiedValue(spellToUpgrade, newValue);
                    if (upgradedSpell == null)
                    {
                        log.Error($"Error trying to upgrade spell {spellToUpgrade.ID} to amplification value {newValue} for player {player.Name}.");
                        hasError = true;
                        continue;
                    }

                    if (isProcEffect)
                        unique.ProcSpellID = upgradedSpell.ID;
                    else
                        unique.SpellID = upgradedSpell.ID;

                    string effectType = isProcEffect ? "proc" : "charge";
                    string patternRarity = isRare ? "Rare" : "Common";
                    string bonusText = rolledSteps > 1 ? $" Lucky +{rolledSteps} roll!" : string.Empty;
                    BlackthornPatternHelper.AmplificationMechanic mechanic = isRare
                        ? BlackthornPatternHelper.AmplificationMechanic.RarePattern
                        : BlackthornPatternHelper.AmplificationMechanic.CommonPattern;

                    upgradeMessages.Add($"Your {patternRarity} Pattern successfully increased the power of your {effectType} by {BlackthornPatternHelper.FormatAmplificationValue(addedValue)} point{(Math.Abs(addedValue - 1) < 0.0001 ? string.Empty : "s")}.{bonusText}");
                    if (BlackthornPatternHelper.TryGetAmplificationProgress(weaponOrArmor, slot, spellToUpgrade, mechanic, addedValue, out BlackthornPatternHelper.AmplificationProgress progress))
                    {
                        string capText = progress.IsCapped ? " (capped)" : string.Empty;
                        upgradeMessages.Add($"Your {patternRarity} {effectType} power progress is {progress.CurrentPoints}/{progress.MaxPoints} point{(progress.MaxPoints == 1 ? string.Empty : "s")}{capText}.");
                    }

                    soundToPlay = rolledSteps > 1 ? (ushort)0x04 : (ushort)0x03;
                    contributionUpdates.Add((
                        slot,
                        spellToUpgrade,
                        mechanic,
                        addedValue));
                    upgraded = true;
                }

                if (canApplyRareProcBonus)
                {
                    byte oldProcChance = unique.ProcChance > 0 ? unique.ProcChance : (byte)10;
                    unique.ProcChance = BlackthornPatternHelper.GetRareAmplificationProcChance(unique.ProcChance);
                    upgradeMessages.Add($"Your Rare Pattern successfully increased the proc chance from {oldProcChance}% to {unique.ProcChance}%.");
                    upgradeMessages.Add("Your Rare proc chance bonus progress is 1/1 (capped).");
                    markRareProcBonus = true;
                    upgraded = true;
                    if (soundToPlay < 0x03)
                        soundToPlay = 0x03;
                }

                if (canApplyRareChargeBonus)
                {
                    int oldMaxCharges = unique.MaxCharges;
                    unique.MaxCharges = BlackthornPatternHelper.GetRareAmplificationMaxCharges(unique.MaxCharges);
                    upgradeMessages.Add($"Your Rare Pattern successfully increased the max charges from {oldMaxCharges} to {unique.MaxCharges}.");
                    upgradeMessages.Add("Your Rare charge count bonus progress is 1/1 (capped).");
                    markRareChargeBonus = true;
                    upgraded = true;
                    if (soundToPlay < 0x03)
                        soundToPlay = 0x03;
                }

                if (hasError)
                    return UpgradeResult.Error;

                if (!upgraded)
                {
                    player.Out.SendMessage($"No upgrade could be applied to {targetItem.Name}.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    return UpgradeResult.Error;
                }

                player.Out.SendPlaySound(eSoundType.Craft, soundToPlay);
                player.Out.SendMessage($"The arcane energy of the pattern surges through your {unique.Name}, enchanting it with new powers!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                foreach (var message in upgradeMessages)
                    player.Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                return UpgradeResult.Success;
            }, newInventoryItem =>
            {
                foreach ((BlackthornPatternHelper.AmplificationEffectSlot slot, Spell spell, BlackthornPatternHelper.AmplificationMechanic mechanic, double addedValue) in contributionUpdates)
                    BlackthornPatternHelper.MarkAmplificationContribution(newInventoryItem, slot, spell, mechanic, addedValue);

                if (markRareProcBonus || markRareChargeBonus)
                    BlackthornPatternHelper.MarkRareAmplificationBonuses(newInventoryItem, markRareProcBonus, markRareChargeBonus);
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
        private bool SafelyModifyItem(
            GamePlayer player,
            DbInventoryItem originalItem,
            BlackthornPattern pattern,
            Func<DbItemUnique, BlackthornPattern, UpgradeResult> modificationAction,
            Action<DbInventoryItem> postCreateAction = null)
        {
            if (player == null || originalItem == null || pattern == null)
                return false;

            // Validate ownership to prevent exploits
            if (originalItem.OwnerID != player.InternalID)
            {
                log.Error($"{player.Name} tried to modify item with wrong owner ({originalItem.OwnerID})");
                SetApiApplyFailure(player, "ownership_changed", "This item is no longer in your inventory.");
                return false;
            }

            // Check for available inventory space before starting
            eInventorySlot availableSlot = player.Inventory.FindFirstEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (availableSlot == eInventorySlot.Invalid)
            {
                const string message = "You need one empty backpack slot to apply this pattern.";
                player.Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                SetApiApplyFailure(player, "inventory_full", message);
                return false;
            }

            // Step 1: Remove the original item from inventory first (prevents duplication)
            if (!player.Inventory.RemoveItem(originalItem))
            {
                log.Error($"Failed to remove item {originalItem.Name} from {player.Name}'s inventory during pattern application");
                SetApiApplyFailure(player, "target_changed", "The target item changed before the pattern could be applied.");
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
                    SetApiApplyFailure(player, "modification_failed", "The pattern could not modify this item. It was not consumed.");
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
                newInventoryItem.CopyBreadcrumbsFrom(originalItem.GetBreadcrumbs());
                BlackthornPatternItemCopyHelper.CopyProgressionData(originalItem, newInventoryItem);
                postCreateAction?.Invoke(newInventoryItem);

                if (!player.Inventory.AddItem(availableSlot, newInventoryItem))
                {
                    log.Error($"Critical: Failed to add modified item back to {player.Name}'s inventory");
                    player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, originalItem);
                    SetApiApplyFailure(player, "replacement_failed", "The upgraded item could not be returned to your backpack. The pattern was not consumed.");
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
                SetApiApplyFailure(player, "application_error", "The pattern could not be applied because an unexpected error occurred. It was not consumed.");
                return false;
            }
        }

        private static void SetApiApplyFailure(GamePlayer player, string code, string message)
        {
            player?.TempProperties.SetProperty(LastApiApplyFailureCodeProperty, code);
            player?.TempProperties.SetProperty(LastApiApplyMessageProperty, message);
            player?.TempProperties.SetProperty(LastApiApplySuccessProperty, false);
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
        /// Whether this player may use the pattern at all, independently of what they point it at.
        /// Most patterns are usable by anyone holding them; an extracted pattern carries the realm
        /// and class restrictions of the item it was cut from.
        /// </summary>
        public virtual bool CanBeUsedBy(GamePlayer player, out string failureReason)
        {
            failureReason = string.Empty;
            return player != null;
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
            var playerItem = targetItem;
            if (playerItem == null) return false;

            if (!CanApplyToItem(targetItem, out string failureReason))
            {
                player.Out.SendMessage(failureReason, eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            // Check if the item's spell is spelltype "Tinderbox"
            Spell primarySpell = SkillBase.GetSpellByID(playerItem.SpellID);
            Spell secondarySpell = SkillBase.GetSpellByID(playerItem.SpellID1);
            if (primarySpell?.SpellType == eSpellType.Tinderbox || secondarySpell?.SpellType == eSpellType.Tinderbox)
            {
                player.Out.SendMessage("This item cannot be recharged.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            // Recharge both primary and secondary charges
            playerItem.Charges = playerItem.MaxCharges;
            playerItem.Charges1 = playerItem.MaxCharges1;

            player.Out.SendMessage($"Item successfully recharged to {playerItem.Charges} charges.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            eInventorySlot stoneSlot = (eInventorySlot)SlotPosition;
            this.Charges--;
            if (this.Charges == 0)
                ConsumePattern(player);

            GameInventoryObjectExtensions.SaveItem(playerItem);
            player.Inventory.SaveIntoDatabase(player.InternalID);
            player.Out.SendInventorySlotsUpdate([(eInventorySlot)playerItem.SlotPosition, stoneSlot]);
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

            if (Charges <= 0)
            {
                failureReason = "This recharge stone has no charges left.";
                return false;
            }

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

            if (targetItem.Id_nb?.Contains("recharge_stone", StringComparison.OrdinalIgnoreCase) == true)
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

            if (targetItem == null || targetItem.ProcSpellID == 0 && targetItem.SpellID == 0)
            {
                failureReason = "Amplification patterns can only be applied to items with procs or charges.";
                return false;
            }

            Spell procSpell = targetItem.ProcSpellID != 0 ? SkillBase.GetSpellByID(targetItem.ProcSpellID) : null;
            Spell chargeSpell = targetItem.SpellID != 0 && targetItem.MaxCharges > 0 ? SkillBase.GetSpellByID(targetItem.SpellID) : null;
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
                else if (chargeSpell != null)
                    itemEffectTypes = $"{chargeSpell.SpellType} charge";
                else
                    itemEffectTypes = "unknown charge/proc";

                failureReason = $"This {patternSpell.SpellType} amplification pattern does not match the item's {itemEffectTypes}.";
                return false;
            }

            bool isRare = Name.Contains("rare", StringComparison.CurrentCultureIgnoreCase);
            List<(BlackthornPatternHelper.AmplificationEffectSlot Slot, Spell Spell)> matchingSpells = new();
            if (procMatches)
                matchingSpells.Add((BlackthornPatternHelper.AmplificationEffectSlot.Proc, procSpell));
            if (chargeMatches)
                matchingSpells.Add((BlackthornPatternHelper.AmplificationEffectSlot.Charge, chargeSpell));

            bool canUpgradeValue = matchingSpells.Any(effect => BlackthornPatternHelper.CanUpgradeSpellWithAmplification(targetItem, effect.Slot, effect.Spell, isRare));
            bool canApplyRareProcBonus = isRare && procMatches && !BlackthornPatternHelper.HasRareAmplificationProcChanceBonus(targetItem);
            bool canApplyRareChargeBonus = isRare && chargeMatches && !BlackthornPatternHelper.HasRareAmplificationChargeBonus(targetItem);

            if (!canUpgradeValue && !canApplyRareProcBonus && !canApplyRareChargeBonus)
            {
                failureReason = "This item is already at the maximum upgrade level.";
                return false;
            }

            return true;
        }

        public override string GetCompatibilityDescription()
        {
            var patternSpell = SkillBase.GetSpellByID(this.SpellID);
            if (patternSpell != null)
            {
                bool isRare = Name.Contains("rare", StringComparison.CurrentCultureIgnoreCase);
                return isRare
                    ? $"Can be applied to items with {patternSpell.SpellType} procs or charges. Adds at least +1 value with rare bonus rolls, using one rare tier of the item's original value budget."
                    : $"Can be applied to items with {patternSpell.SpellType} procs or charges. Adds +1 value per application, using one common tier of the item's original value budget.";
            }
            return "Can be applied to items with matching proc or charge types.";
        }

        public override int GetSuccessChance(DbInventoryItem targetItem)
        {
            return targetItem != null && CanApplyToItem(targetItem, out _) ? 100 : 0;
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

            // H2H patterns have no damage type and cover either weapon hand.
            // Keep their appearances separate from generic one-handed skins.
            if (Object_Type == (int)eObjectType.HandToHand || targetItem.Object_Type == (int)eObjectType.HandToHand)
            {
                if (Object_Type != (int)eObjectType.HandToHand || targetItem.Object_Type != (int)eObjectType.HandToHand
                    || targetItem.Item_Type is not ((int)eInventorySlot.RightHandWeapon) and not ((int)eInventorySlot.LeftHandWeapon))
                {
                    failureReason = "Hand-to-hand weapon skins can only be applied to hand-to-hand weapons in either hand slot.";
                    return false;
                }

                return true;
            }

            var isArmor = targetItem.Object_Type is >= (int)eObjectType._FirstArmor and <= (int)eObjectType._LastArmor;
            var isWeapon = targetItem.Object_Type is >= (int)eObjectType._FirstWeapon and <= (int)eObjectType._LastWeapon;
            var isCloak = targetItem.Object_Type == (int)eObjectType.Magical && targetItem.Item_Type == (int)eInventorySlot.Cloak;
            var isRanged = targetItem.Item_Type == (int)eInventorySlot.DistanceWeapon;
            var isTwoHanded = targetItem.Item_Type == (int)eInventorySlot.TwoHandWeapon;
            var isShield = targetItem.Object_Type == (int)eObjectType.Shield;

            if (isArmor)
            {
                if (this.Object_Type is < (int)eObjectType._FirstArmor or > (int)eObjectType._LastArmor
                    || this.Object_Type != targetItem.Object_Type)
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
            else if (isWeapon && !isTwoHanded && !isRanged && !isShield)
            {
                if (this.Item_Type != (int)eInventorySlot.RightHandWeapon || targetItem.Type_Damage != this.Type_Damage)
                {
                    failureReason = $"This weapon skin requires a {((eDamageType)this.Type_Damage).ToString()} weapon.";
                    return false;
                }
            }
            else if (isTwoHanded)
            {
                if (this.Item_Type != (int)eInventorySlot.TwoHandWeapon
                    || (this.Object_Type != targetItem.Object_Type
                        && this.Object_Type != (int)eObjectType.TwoHandedWeapon
                        && this.Object_Type != 0))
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
            if (this.Object_Type == (int)eObjectType.HandToHand)
                return "Can be applied only to hand-to-hand weapons in either hand slot.";
            else if (this.Object_Type is >= (int)eObjectType._FirstArmor and <= (int)eObjectType._LastArmor)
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

    /// <summary>
    /// A skin pattern cut from one particular item rather than drawn from the reskin vendor's
    /// catalog. It carries exactly one appearance, the model it was taken from, and it keeps the
    /// realm and class restrictions the source item carried so an extracted skin never travels
    /// somewhere the original item could not go.
    ///
    /// The captured model rides in <see cref="DbItemTemplate.Emblem"/> rather than in
    /// <see cref="DbItemTemplate.Model"/>, because Model is what draws the item in the backpack and
    /// these have to look like the other patterns rather than like their source. Emblem is the
    /// quietest field free on a pattern: it is only ever read for guild emblems on a worn cloak or
    /// shield, and unlike Effect nothing delves it or filters the market on it.
    ///
    /// It is read off the pattern's own unique template, never off the inventory row. The row keeps
    /// its own copy of Emblem, and because a guild emblem must not follow an item to another guild,
    /// a trade between players of different guilds zeroes it (and so does dyeing). The template
    /// belongs to this one pattern and nothing else writes to it, so the appearance survives a trade.
    /// </summary>
    public class BlackthornPattern_ExtractedSkin : BlackthornPattern_Skin
    {
        public BlackthornPattern_ExtractedSkin() { }
        public BlackthornPattern_ExtractedSkin(DbItemTemplate template) : base(template) { }
        public BlackthornPattern_ExtractedSkin(DbItemUnique template) : base(template) { }
        public BlackthornPattern_ExtractedSkin(DbInventoryItem item) : base(item) { }

        /// <summary>What an Essence is called: this, then the name of the item it was cut from.</summary>
        public const string NamePrefix = "Essence of ";

        /// <summary>The item the appearance was cut from, as the pattern's name records it.</summary>
        public string SourceItemName => Name?.StartsWith(NamePrefix, StringComparison.Ordinal) == true
            ? Name.Substring(NamePrefix.Length)
            : Name;

        /// <summary>The single appearance this pattern imparts.</summary>
        public int CapturedModel => Template.Emblem;

        /// <summary>The armor extension the appearance was cut with, read the same way.</summary>
        public byte CapturedExtension => Template.Extension;

        public override bool CanApplyToItem(DbInventoryItem targetItem, out string failureReason)
        {
            if (!base.CanApplyToItem(targetItem, out failureReason))
                return false;

            // A catalog skin is slot filtered by the vendor list it is chosen from. An extracted
            // skin has no list behind it, so it has to refuse a mismatched slot itself: a captured
            // breastplate is not a pair of greaves. Weapons are left to the base class, which
            // already sorts one handed from two handed from ranged from shield.
            bool isArmor = targetItem.Object_Type is >= (int) eObjectType._FirstArmor and <= (int) eObjectType._LastArmor;
            bool isCloak = targetItem.Object_Type == (int) eObjectType.Magical;

            if ((isArmor || isCloak) && targetItem.Item_Type != Item_Type)
            {
                failureReason = $"This appearance was taken from a different slot and cannot be applied to {targetItem.Name}.";
                return false;
            }

            if (targetItem.Model == CapturedModel)
            {
                failureReason = "This item already has that appearance.";
                return false;
            }

            if (GetResultingAllowedClasses(targetItem) is string resulting && resulting.Length == 0)
            {
                failureReason = $"This appearance is restricted to classes that cannot use {targetItem.Name}.";
                return false;
            }

            return true;
        }

        public override bool CanBeUsedBy(GamePlayer player, out string failureReason)
        {
            failureReason = string.Empty;

            if (player == null)
                return false;

            if (Realm != 0 && player.Realm != (eRealm) Realm)
            {
                failureReason = $"This appearance belongs to {(eRealm) Realm} and cannot be used by your realm.";
                return false;
            }

            HashSet<int> allowedClasses = ParseAllowedClasses(AllowedClasses);

            if (allowedClasses.Count == 0 || allowedClasses.Contains(player.CharacterClass.ID))
                return true;

            failureReason = "Your class cannot use this appearance.";
            return false;
        }

        /// <summary>
        /// The class list the reskinned item ends up wearing, or null to leave the target's own
        /// alone. A restricted appearance restricts what wears it: an item with no list takes the
        /// pattern's, and an item with a list of its own keeps only the classes the two share. A
        /// share of nothing is refused up front by <see cref="CanApplyToItem"/> rather than
        /// producing an item no class can equip.
        /// </summary>
        public string GetResultingAllowedClasses(DbInventoryItem targetItem)
        {
            HashSet<int> patternClasses = ParseAllowedClasses(AllowedClasses);

            if (patternClasses.Count == 0)
                return null;

            HashSet<int> targetClasses = ParseAllowedClasses(targetItem?.AllowedClasses);

            if (targetClasses.Count > 0)
                patternClasses.IntersectWith(targetClasses);

            return string.Join(";", patternClasses);
        }

        /// <summary>
        /// The class restriction applying this pattern would put on the item, as class names, or
        /// null when the item would end up no more restricted than it is. This is what the player
        /// is asked to accept before the pattern goes on, whatever class they are themselves: a
        /// Wizard reskinning an unrestricted robe still turns it into a robe only a Wizard can wear.
        /// </summary>
        public List<string> GetAddedClassRestriction(DbInventoryItem targetItem)
        {
            string resulting = GetResultingAllowedClasses(targetItem);

            if (string.IsNullOrEmpty(resulting))
                return null;

            HashSet<int> resultingClasses = ParseAllowedClasses(resulting);
            HashSet<int> currentClasses = ParseAllowedClasses(targetItem?.AllowedClasses);

            if (currentClasses.Count > 0 && currentClasses.SetEquals(resultingClasses))
                return null;

            List<string> names = new(resultingClasses.Count);

            foreach (int classId in resultingClasses)
                names.Add(((eCharacterClass) classId).ToString());

            return names;
        }

        /// <summary>
        /// Class ids from an AllowedClasses list. The item database writes "0" for an item anyone
        /// may use, and an empty list means the same, so neither yields an id.
        /// </summary>
        public static HashSet<int> ParseAllowedClasses(string allowedClasses)
        {
            HashSet<int> classes = new();

            if (string.IsNullOrWhiteSpace(allowedClasses))
                return classes;

            foreach (string allowed in Util.SplitCSV(allowedClasses, true))
            {
                if (int.TryParse(allowed, out int classId) && classId > 0)
                    classes.Add(classId);
            }

            return classes;
        }

        /// <summary>
        /// Empty on purpose. An Essence has one appearance and the effect line already names it, so
        /// a second sentence saying the same thing would only take room from the reason an item is
        /// refused, which is the line a player actually needs to read.
        /// </summary>
        public override string GetCompatibilityDescription()
        {
            return string.Empty;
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
                PrimingXP = originalData.PrimingXP,
                Primed = originalData.Primed,
                PrimedBy = originalData.PrimedBy,
                AccountPrimedBy = originalData.AccountPrimedBy,
                ExtractionCount = originalData.ExtractionCount,
            };

            copiedData.SetMetadata(originalData.GetMetadata());
            copiedData.Dirty = true;
            newInventoryItem.ItemData = copiedData;
        }
    }

    public static class BlackthornPatternHelper
    {
        public enum AmplificationEffectSlot
        {
            Proc,
            Proc1,
            Charge,
            Charge1
        }

        public enum AmplificationMechanic
        {
            CommonPattern,
            RarePattern,
            KeepReforge
        }

        public readonly struct AmplificationProgress
        {
            public AmplificationProgress(int currentPoints, int maxPoints)
            {
                CurrentPoints = currentPoints;
                MaxPoints = maxPoints;
            }

            public int CurrentPoints { get; }
            public int MaxPoints { get; }
            public bool IsCapped => CurrentPoints >= MaxPoints;
        }

        private enum AmplificationValueField
        {
            Damage,
            Value
        }

        private readonly struct AmplificationTierSpec
        {
            public AmplificationTierSpec(AmplificationValueField field, double minValue, double maxDropValue, double maxTotalValue, double tierValue, int decimals = 0)
            {
                Field = field;
                MinValue = minValue;
                MaxDropValue = maxDropValue;
                MaxTotalValue = maxTotalValue;
                TierValue = tierValue;
                Decimals = decimals;
            }

            public AmplificationValueField Field { get; }
            public double MinValue { get; }
            public double MaxDropValue { get; }
            public double MaxTotalValue { get; }
            public double TierValue { get; }
            public int Decimals { get; }
            public double CommonCap => Normalize(Math.Min(MaxDropValue + TierValue, MaxTotalValue));
            public double RareCap => Normalize(Math.Min(MaxDropValue + TierValue * 2, MaxTotalValue));
            public double CookingCap => Normalize(MaxTotalValue);
            public double PatternStep => Normalize(Math.Min(1, TierValue));

            public double GetPatternCap(bool isRare)
            {
                return isRare ? RareCap : CommonCap;
            }

            public double Normalize(double value)
            {
                return Math.Round(value, Decimals, MidpointRounding.AwayFromZero);
            }
        }

        public static double GetMaxDamageForSpellType(eSpellType spellType, bool AoE = false)
        {
            return TryGetAmplificationSpec(spellType, AoE, out AmplificationTierSpec spec) && spec.Field == AmplificationValueField.Damage
                ? spec.CookingCap
                : 0;
        }

        public static double GetMaxValueForSpellType(eSpellType spellType)
        {
            return TryGetAmplificationSpec(spellType, false, out AmplificationTierSpec spec) && spec.Field == AmplificationValueField.Value
                ? spec.CookingCap
                : 0;
        }

        public static double GetCommonAmplificationCap(eSpellType spellType, bool AoE = false)
        {
            return TryGetAmplificationSpec(spellType, AoE, out AmplificationTierSpec spec)
                ? spec.CommonCap
                : 0;
        }

        public static double GetRareAmplificationCap(eSpellType spellType, bool AoE = false)
        {
            return TryGetAmplificationSpec(spellType, AoE, out AmplificationTierSpec spec)
                ? spec.RareCap
                : 0;
        }

        public static double GetCookingAmplificationCap(eSpellType spellType, bool AoE = false)
        {
            return TryGetAmplificationSpec(spellType, AoE, out AmplificationTierSpec spec)
                ? spec.CookingCap
                : 0;
        }

        public static double GetAmplificationValue(Spell spell)
        {
            if (spell == null || !TryGetAmplificationSpec(spell.SpellType, spell.Radius > 0, out AmplificationTierSpec spec))
                return 0;

            double value = spec.Field == AmplificationValueField.Damage ? spell.Damage : spell.Value;
            if (UsesInvertedAmplificationValue(spell, spec, value))
                value = Math.Abs(value);

            return spec.Normalize(value);
        }

        public static bool IsCommonAmplificationMaxed(DbInventoryItem item, AmplificationEffectSlot slot, Spell spell)
        {
            if (!TryGetAmplificationState(item, slot, spell, out AmplificationTierSpec spec, out ItemAmplificationProgress progress, out _))
                return false;

            return progress.CommonContribution >= spec.TierValue - 0.0001;
        }

        public static bool TryGetAmplificationProgress(
            DbInventoryItem item,
            AmplificationEffectSlot slot,
            Spell spell,
            AmplificationMechanic mechanic,
            double pendingAddedValue,
            out AmplificationProgress progressSnapshot)
        {
            progressSnapshot = default;

            if (!TryGetAmplificationState(item, slot, spell, out AmplificationTierSpec spec, out ItemAmplificationProgress progress, out _))
                return false;

            if (spec.PatternStep <= 0)
                return false;

            double currentContribution = mechanic switch
            {
                AmplificationMechanic.CommonPattern => progress.CommonContribution,
                AmplificationMechanic.RarePattern => progress.RareContribution,
                AmplificationMechanic.KeepReforge => progress.ReforgeContribution,
                _ => 0
            };

            double projectedContribution = spec.Normalize(Math.Min(spec.TierValue, currentContribution + Math.Max(0, pendingAddedValue)));
            int currentPoints = (int)Math.Round(projectedContribution / spec.PatternStep, MidpointRounding.AwayFromZero);
            int maxPoints = Math.Max(1, (int)Math.Round(spec.TierValue / spec.PatternStep, MidpointRounding.AwayFromZero));
            progressSnapshot = new AmplificationProgress(Math.Min(currentPoints, maxPoints), maxPoints);
            return true;
        }

        public static bool CanUpgradeSpellWithAmplification(DbInventoryItem item, AmplificationEffectSlot slot, Spell spell, bool isRare)
        {
            return TryGetAmplificationPreviewValues(
                item,
                slot,
                spell,
                isRare,
                out _,
                out _,
                out _,
                out _);
        }

        public static bool TryGetNextAmplificationValue(
            DbInventoryItem item,
            AmplificationEffectSlot slot,
            Spell spell,
            bool isRare,
            out double newValue,
            out double addedValue,
            out int rolledSteps)
        {
            newValue = 0;
            addedValue = 0;
            rolledSteps = 0;

            if (!TryGetAmplificationState(item, slot, spell, out AmplificationTierSpec spec, out ItemAmplificationProgress progress, out double currentValue))
                return false;

            double remainingMechanicBudget = GetRemainingContributionBudget(progress, spec, isRare ? AmplificationMechanic.RarePattern : AmplificationMechanic.CommonPattern);
            double remainingTotalBudget = GetRemainingTotalBudget(progress, spec, currentValue);
            if (remainingMechanicBudget <= 0.0001 || remainingTotalBudget <= 0.0001)
                return false;

            int requestedSteps = isRare
                ? RollRareAmplificationSteps(remainingMechanicBudget, spec.PatternStep)
                : 1;
            double requestedValue = spec.PatternStep * requestedSteps;
            addedValue = spec.Normalize(Math.Min(Math.Min(requestedValue, remainingMechanicBudget), remainingTotalBudget));
            newValue = spec.Normalize(currentValue + addedValue);
            rolledSteps = Math.Max(1, (int)Math.Round(addedValue / spec.PatternStep));

            return addedValue > 0.0001 && newValue > currentValue + 0.0001;
        }

        public static bool TryGetAmplificationPreviewValues(
            DbInventoryItem item,
            AmplificationEffectSlot slot,
            Spell spell,
            bool isRare,
            out double currentValue,
            out double guaranteedValue,
            out double rarePlusTwoValue,
            out double rarePlusThreeValue)
        {
            currentValue = 0;
            guaranteedValue = 0;
            rarePlusTwoValue = 0;
            rarePlusThreeValue = 0;

            if (!TryGetAmplificationState(item, slot, spell, out AmplificationTierSpec spec, out ItemAmplificationProgress progress, out currentValue))
                return false;

            double remainingMechanicBudget = GetRemainingContributionBudget(progress, spec, isRare ? AmplificationMechanic.RarePattern : AmplificationMechanic.CommonPattern);
            double remainingTotalBudget = GetRemainingTotalBudget(progress, spec, currentValue);
            if (remainingMechanicBudget <= 0.0001 || remainingTotalBudget <= 0.0001)
                return false;

            double guaranteedAdd = spec.Normalize(Math.Min(Math.Min(spec.PatternStep, remainingMechanicBudget), remainingTotalBudget));
            guaranteedValue = spec.Normalize(currentValue + guaranteedAdd);

            int availableSteps = (int)Math.Floor(Math.Min(remainingMechanicBudget, remainingTotalBudget) / spec.PatternStep + 0.0001);

            if (isRare && availableSteps >= 2)
                rarePlusTwoValue = spec.Normalize(currentValue + Math.Min(spec.PatternStep * 2, Math.Min(remainingMechanicBudget, remainingTotalBudget)));
            if (isRare && availableSteps >= 3)
                rarePlusThreeValue = spec.Normalize(currentValue + Math.Min(spec.PatternStep * 3, Math.Min(remainingMechanicBudget, remainingTotalBudget)));

            return guaranteedValue > currentValue + 0.0001;
        }

        public static bool TryGetCookingAmplificationValue(DbInventoryItem item, AmplificationEffectSlot slot, Spell spell, out double newValue, out double addedValue)
        {
            newValue = 0;
            addedValue = 0;

            if (!TryGetAmplificationState(item, slot, spell, out AmplificationTierSpec spec, out ItemAmplificationProgress progress, out double currentValue))
                return false;

            double remainingMechanicBudget = GetRemainingContributionBudget(progress, spec, AmplificationMechanic.KeepReforge);
            double remainingTotalBudget = GetRemainingTotalBudget(progress, spec, currentValue);
            if (remainingMechanicBudget <= 0.0001 || remainingTotalBudget <= 0.0001)
                return false;

            addedValue = spec.Normalize(Math.Min(remainingMechanicBudget, remainingTotalBudget));
            newValue = spec.Normalize(currentValue + addedValue);
            return addedValue > 0.0001 && newValue > currentValue + 0.0001;
        }

        public static void MarkAmplificationContribution(
            DbInventoryItem item,
            AmplificationEffectSlot slot,
            Spell spell,
            AmplificationMechanic mechanic,
            double addedValue)
        {
            if (item == null || spell == null || addedValue <= 0)
                return;

            DbItemData itemData = item.ItemData ?? new DbItemData { ObjectId = item.ObjectId };
            ItemMetadata metadata = itemData.GetMetadata() ?? new ItemMetadata();
            metadata.AdditionalData ??= new ItemMetadataAdditionalData();
            ItemAmplificationProgress progress = GetProgress(metadata.AdditionalData, slot);

            InitializeProgressForSpell(progress, spell);
            if (TryGetAmplificationSpec(spell.SpellType, spell.Radius > 0, out AmplificationTierSpec spec))
            {
                addedValue = spec.Normalize(addedValue);
                switch (mechanic)
                {
                    case AmplificationMechanic.CommonPattern:
                        progress.CommonContribution = spec.Normalize(Math.Min(spec.TierValue, progress.CommonContribution + addedValue));
                        break;
                    case AmplificationMechanic.RarePattern:
                        progress.RareContribution = spec.Normalize(Math.Min(spec.TierValue, progress.RareContribution + addedValue));
                        break;
                    case AmplificationMechanic.KeepReforge:
                        progress.ReforgeContribution = spec.Normalize(Math.Min(spec.TierValue, progress.ReforgeContribution + addedValue));
                        break;
                }
            }

            itemData.SetMetadata(metadata);
            itemData.Dirty = true;
            item.ItemData = itemData;
        }

        public static Spell GetSpellWithAmplifiedValue(Spell sourceSpell, double newValue)
        {
            if (sourceSpell == null || !TryGetAmplificationSpec(sourceSpell.SpellType, sourceSpell.Radius > 0, out AmplificationTierSpec spec))
                return null;

            double lookupValue = newValue;
            if (spec.Field == AmplificationValueField.Value && UsesInvertedAmplificationValue(sourceSpell, spec, sourceSpell.Value))
                lookupValue = -Math.Abs(newValue);

            return spec.Field == AmplificationValueField.Damage
                ? SkillBase.GetSpellByAttributes(sourceSpell.SpellType, newValue, sourceSpell.Value, sourceSpell.DamageType, sourceSpell.Duration, sourceSpell.Target, sourceSpell.Radius)
                : SkillBase.GetSpellByAttributes(sourceSpell.SpellType, sourceSpell.Damage, lookupValue, sourceSpell.DamageType, sourceSpell.Duration, sourceSpell.Target, sourceSpell.Radius);
        }

        public static byte GetRareAmplificationProcChance(byte procChance)
        {
            int baseProcChance = procChance > 0 ? procChance : 10;
            return (byte)Math.Min(byte.MaxValue, baseProcChance + 1);
        }

        public static int GetRareAmplificationMaxCharges(int maxCharges)
        {
            return maxCharges > 0 ? maxCharges + 5 : maxCharges;
        }

        public static bool HasRareAmplificationProcChanceBonus(DbInventoryItem item)
        {
            return item?.ItemData?.GetMetadata()?.AdditionalData?.RareAmplificationProcChanceApplied == true;
        }

        public static bool HasRareAmplificationChargeBonus(DbInventoryItem item)
        {
            return item?.ItemData?.GetMetadata()?.AdditionalData?.RareAmplificationChargeBonusApplied == true;
        }

        public static void MarkRareAmplificationBonuses(DbInventoryItem item, bool procChanceApplied, bool chargeBonusApplied)
        {
            if (item == null || (!procChanceApplied && !chargeBonusApplied))
                return;

            DbItemData itemData = item.ItemData ?? new DbItemData { ObjectId = item.ObjectId };
            ItemMetadata metadata = itemData.GetMetadata() ?? new ItemMetadata();
            metadata.AdditionalData ??= new ItemMetadataAdditionalData();

            if (procChanceApplied)
                metadata.AdditionalData.RareAmplificationProcChanceApplied = true;
            if (chargeBonusApplied)
                metadata.AdditionalData.RareAmplificationChargeBonusApplied = true;

            itemData.SetMetadata(metadata);
            itemData.Dirty = true;
            item.ItemData = itemData;

            if (procChanceApplied)
                item.AddBreadcrumb("Rare Amplification Proc Chance");
            if (chargeBonusApplied)
                item.AddBreadcrumb("Rare Amplification Charges");
        }

        public static void AppendAmplificationDelveInfo(
            List<string> output,
            DbInventoryItem item,
            AmplificationEffectSlot slot,
            Spell spell,
            string effectName)
        {
            if (output == null || item == null || spell == null)
                return;

            if (!TryGetAmplificationState(item, slot, spell, out AmplificationTierSpec spec, out ItemAmplificationProgress progress, out double currentValue))
                return;

            double commonRemaining = GetRemainingContributionBudget(progress, spec, AmplificationMechanic.CommonPattern);
            double rareRemaining = GetRemainingContributionBudget(progress, spec, AmplificationMechanic.RarePattern);
            double reforgeRemaining = GetRemainingContributionBudget(progress, spec, AmplificationMechanic.KeepReforge);
            double totalRemaining = GetRemainingTotalBudget(progress, spec, currentValue);
            double patternPotential = spec.Normalize(currentValue + Math.Min(commonRemaining + rareRemaining, totalRemaining));
            double fullPotential = spec.Normalize(currentValue + Math.Min(commonRemaining + rareRemaining + reforgeRemaining, totalRemaining));
            string displayEffectName = FormatAmplificationEffectName(effectName);

            output.Add("Pattern amplification:");
            output.Add($"- Current {displayEffectName.ToLowerInvariant()} power: {FormatAmplificationValue(currentValue)}");
            output.Add($"- Pattern cap: {FormatAmplificationValue(patternPotential)}");
            output.Add($"- Full cap: {FormatAmplificationValue(fullPotential)} with patterns + keep reforge");

            output.Add("Common pattern:");
            AddAmplificationDelveProgressLine(output, item, slot, spell, AmplificationMechanic.CommonPattern, "Power");

            output.Add("Rare pattern:");
            AddAmplificationDelveProgressLine(output, item, slot, spell, AmplificationMechanic.RarePattern, "Power");

            if (slot is AmplificationEffectSlot.Proc or AmplificationEffectSlot.Proc1)
                AddRareProcChanceDelveLine(output, item);

            if (slot is AmplificationEffectSlot.Charge or AmplificationEffectSlot.Charge1)
                AddRareChargeDelveLine(output, item, slot);

            output.Add("Keep reforge:");
            AddAmplificationDelveProgressLine(output, item, slot, spell, AmplificationMechanic.KeepReforge, "Power");

            if (slot is AmplificationEffectSlot.Proc or AmplificationEffectSlot.Proc1)
                AddKeepReforgeProcChanceDelveLine(output, item);

            if (slot is AmplificationEffectSlot.Charge or AmplificationEffectSlot.Charge1)
                AddKeepReforgeChargeDelveLine(output, item, slot);

            output.Add(" ");
        }

        public static string FormatAmplificationValue(double value)
        {
            return Math.Abs(value - Math.Round(value)) < 0.0001
                ? ((int)Math.Round(value)).ToString()
                : value.ToString("0.0");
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

        public static double GenerateUpgradeForSpellType(eSpellType spellType, bool isRare, bool AoE = false)
        {
            return TryGetAmplificationSpec(spellType, AoE, out AmplificationTierSpec spec)
                ? spec.GetPatternCap(isRare)
                : 0;
        }

        public static double GetUpgradeSuccessChanceForSpellType(eSpellType spellType, bool isRare, double currentValue, bool AoE = false)
        {
            if (!TryGetAmplificationSpec(spellType, AoE, out AmplificationTierSpec spec))
                return 0;

            return currentValue < spec.GetPatternCap(isRare) - 0.0001 ? 100 : 0;
        }

        private static bool TryGetAmplificationState(
            DbInventoryItem item,
            AmplificationEffectSlot slot,
            Spell spell,
            out AmplificationTierSpec spec,
            out ItemAmplificationProgress progress,
            out double currentValue)
        {
            spec = default;
            progress = null;
            currentValue = 0;

            if (item == null || spell == null || !TryGetAmplificationSpec(spell.SpellType, spell.Radius > 0, out spec))
                return false;

            currentValue = GetAmplificationValue(spell);
            ItemMetadata metadata = item.ItemData?.GetMetadata() ?? new ItemMetadata();
            metadata.AdditionalData ??= new ItemMetadataAdditionalData();
            progress = GetProgress(metadata.AdditionalData, slot);
            InitializeProgressForSpell(progress, spell);

            if (progress.BaselineValue.HasValue && progress.BaselineValue.Value > currentValue + 0.0001)
            {
                ResetProgress(progress, spell);
            }

            return progress.BaselineValue.HasValue;
        }

        private static ItemAmplificationProgress GetProgress(ItemMetadataAdditionalData additionalData, AmplificationEffectSlot slot)
        {
            return slot switch
            {
                AmplificationEffectSlot.Proc => additionalData.ProcAmplification ??= new ItemAmplificationProgress(),
                AmplificationEffectSlot.Proc1 => additionalData.Proc1Amplification ??= new ItemAmplificationProgress(),
                AmplificationEffectSlot.Charge => additionalData.ChargeAmplification ??= new ItemAmplificationProgress(),
                AmplificationEffectSlot.Charge1 => additionalData.Charge1Amplification ??= new ItemAmplificationProgress(),
                _ => additionalData.ProcAmplification ??= new ItemAmplificationProgress()
            };
        }

        private static void InitializeProgressForSpell(ItemAmplificationProgress progress, Spell spell)
        {
            if (progress == null || spell == null)
                return;

            string spellType = spell.SpellType.ToString();
            bool isAoe = spell.Radius > 0;
            if (!progress.BaselineValue.HasValue ||
                !string.Equals(progress.SpellType, spellType, StringComparison.OrdinalIgnoreCase) ||
                progress.IsAoe != isAoe)
            {
                ResetProgress(progress, spell);
            }
        }

        private static void ResetProgress(ItemAmplificationProgress progress, Spell spell)
        {
            progress.SpellType = spell.SpellType.ToString();
            progress.IsAoe = spell.Radius > 0;
            progress.BaselineValue = GetAmplificationValue(spell);
            progress.CommonContribution = 0;
            progress.RareContribution = 0;
            progress.ReforgeContribution = 0;
        }

        private static double GetRemainingContributionBudget(ItemAmplificationProgress progress, AmplificationTierSpec spec, AmplificationMechanic mechanic)
        {
            double alreadySpent = mechanic switch
            {
                AmplificationMechanic.CommonPattern => progress.CommonContribution,
                AmplificationMechanic.RarePattern => progress.RareContribution,
                AmplificationMechanic.KeepReforge => progress.ReforgeContribution,
                _ => 0
            };

            return spec.Normalize(Math.Max(0, spec.TierValue - alreadySpent));
        }

        private static double GetRemainingTotalBudget(ItemAmplificationProgress progress, AmplificationTierSpec spec, double currentValue)
        {
            double baseline = progress.BaselineValue ?? currentValue;
            double absoluteCap = spec.Normalize(Math.Min(baseline + spec.TierValue * 3, spec.MaxTotalValue));
            return spec.Normalize(Math.Max(0, absoluteCap - currentValue));
        }

        private static void AddAmplificationDelveProgressLine(
            List<string> output,
            DbInventoryItem item,
            AmplificationEffectSlot slot,
            Spell spell,
            AmplificationMechanic mechanic,
            string label)
        {
            if (!TryGetAmplificationProgress(item, slot, spell, mechanic, 0, out AmplificationProgress progress))
                return;

            string capText = progress.IsCapped ? " (capped)" : string.Empty;
            output.Add($"- {label}: {progress.CurrentPoints}/{progress.MaxPoints} point{(progress.MaxPoints == 1 ? string.Empty : "s")}{capText}");
        }

        private static void AddRareProcChanceDelveLine(List<string> output, DbInventoryItem item)
        {
            if (HasRareAmplificationProcChanceBonus(item))
            {
                byte currentProcChance = item.ProcChance > 0 ? item.ProcChance : (byte)10;
                output.Add($"- Proc chance: 1/1 (capped, current {currentProcChance}%)");
                return;
            }

            byte baseProcChance = item.ProcChance > 0 ? item.ProcChance : (byte)10;
            byte upgradedProcChance = GetRareAmplificationProcChance(item.ProcChance);
            output.Add($"- Proc chance: 0/1 ({baseProcChance}% -> {upgradedProcChance}%)");
        }

        private static void AddRareChargeDelveLine(List<string> output, DbInventoryItem item, AmplificationEffectSlot slot)
        {
            int currentMaxCharges = slot == AmplificationEffectSlot.Charge1 ? item.MaxCharges1 : item.MaxCharges;
            if (currentMaxCharges <= 0)
                return;

            if (HasRareAmplificationChargeBonus(item))
            {
                output.Add($"- Charge count: 1/1 (capped, current {currentMaxCharges} max charges)");
                return;
            }

            int upgradedMaxCharges = GetRareAmplificationMaxCharges(currentMaxCharges);
            output.Add($"- Charge count: 0/1 ({currentMaxCharges} -> {upgradedMaxCharges} max charges)");
        }

        private static void AddKeepReforgeProcChanceDelveLine(List<string> output, DbInventoryItem item)
        {
            if (KeepReforgeService.HasReforgeProcUpgradeApplied(item))
            {
                byte currentProcChance = item.ProcChance > 0 ? item.ProcChance : (byte)10;
                output.Add($"- Proc chance: 1/1 (capped, current {currentProcChance}%)");
                return;
            }

            byte baseProcChance = item.ProcChance > 0 ? item.ProcChance : (byte)10;
            if (!HasRareAmplificationProcChanceBonus(item))
                baseProcChance = GetRareAmplificationProcChance(baseProcChance);

            byte upgradedProcChance = KeepReforgeService.GetUpgradedReforgeProcChance(baseProcChance);
            output.Add($"- Proc chance: 0/1 ({baseProcChance}% -> {upgradedProcChance}%)");
        }

        private static void AddKeepReforgeChargeDelveLine(List<string> output, DbInventoryItem item, AmplificationEffectSlot slot)
        {
            int currentMaxCharges = slot == AmplificationEffectSlot.Charge1 ? item.MaxCharges1 : item.MaxCharges;
            if (currentMaxCharges <= 0)
                return;

            if (KeepReforgeService.HasReforgeProcUpgradeApplied(item))
            {
                output.Add($"- Charge count: 1/1 (capped, current {currentMaxCharges} max charges)");
                return;
            }

            int baseMaxCharges = HasRareAmplificationChargeBonus(item)
                ? currentMaxCharges
                : GetRareAmplificationMaxCharges(currentMaxCharges);
            int upgradedMaxCharges = KeepReforgeService.GetUpgradedReforgeMaxCharges(baseMaxCharges);
            output.Add($"- Charge count: 0/1 ({baseMaxCharges} -> {upgradedMaxCharges} max charges)");
        }

        private static string FormatAmplificationEffectName(string effectName)
        {
            if (string.IsNullOrWhiteSpace(effectName))
                return "Effect";

            return char.ToUpperInvariant(effectName[0]) + effectName[1..].ToLowerInvariant();
        }

        private static int RollRareAmplificationSteps(double remainingBudget, double patternStep)
        {
            int availableSteps = (int)Math.Floor(remainingBudget / patternStep + 0.0001);

            int roll = Util.Random(1, 100);
            if (availableSteps >= 3)
            {
                if (roll <= 10)
                    return 3;
                if (roll <= 35)
                    return 2;
            }
            else if (availableSteps >= 2 && roll <= 25)
            {
                return 2;
            }

            return 1;
        }

        private static bool TryGetAmplificationSpec(eSpellType spellType, bool AoE, out AmplificationTierSpec spec)
        {
            spec = spellType switch
            {
                eSpellType.DirectDamage => AoE
                    ? new AmplificationTierSpec(AmplificationValueField.Damage, 85, 93, 99, 2)
                    : new AmplificationTierSpec(AmplificationValueField.Damage, 95, 103, 109, 2),
                eSpellType.Lifedrain => new AmplificationTierSpec(AmplificationValueField.Damage, 65, 73, 79, 2),
                eSpellType.DamageOverTime => new AmplificationTierSpec(AmplificationValueField.Damage, 64, 68, 71, 1),
                eSpellType.DamageAdd => new AmplificationTierSpec(AmplificationValueField.Damage, 11.3, 11.7, 12.0, 0.1, 1),
                eSpellType.DamageShield => new AmplificationTierSpec(AmplificationValueField.Damage, 8.1, 8.9, 9.3, 0.2, 1),
                eSpellType.AblativeArmor => new AmplificationTierSpec(AmplificationValueField.Value, 100, 112, 121, 3),
                eSpellType.Heal => new AmplificationTierSpec(AmplificationValueField.Value, 85, 93, 99, 2),
                eSpellType.EnduranceHeal => new AmplificationTierSpec(AmplificationValueField.Value, 70, 82, 91, 3),
                eSpellType.PowerHeal => new AmplificationTierSpec(AmplificationValueField.Value, 90, 102, 111, 3),
                eSpellType.CombatSpeedBuff => new AmplificationTierSpec(AmplificationValueField.Value, 20, 24, 27, 1),
                eSpellType.HealthRegenBuff => new AmplificationTierSpec(AmplificationValueField.Value, 51, 59, 65, 2),
                eSpellType.DexterityQuicknessDebuff => new AmplificationTierSpec(AmplificationValueField.Value, 56, 60, 63, 1),
                eSpellType.StrengthConstitutionDebuff => new AmplificationTierSpec(AmplificationValueField.Value, 56, 60, 63, 1),
                _ => default
            };

            return spec.TierValue > 0;
        }

        private static bool UsesInvertedAmplificationValue(Spell spell, AmplificationTierSpec spec, double rawValue)
        {
            return spec.Field == AmplificationValueField.Value
                && spell.SpellType == eSpellType.PowerHeal
                && rawValue < 0;
        }
    }
}
