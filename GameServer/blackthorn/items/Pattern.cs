using System;
using System.Reflection;
using System.Collections;
using System.Collections.Generic;
using DOL.Language;
using DOL.GS.PacketHandler;
using DOL.Database;
using DOL.GS.Spells;
using log4net;
using System.Linq;
using System.Threading;
using DOL.AI.Brain;
using DOL.Database.UniqueID;
using DOL.GS.Keeps;

namespace DOL.GS
{
    public class BlackthornPattern : GameInventoryItem
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        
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

        public override bool Combine(GamePlayer player, DbInventoryItem targetItem)
        {
            return Id_nb switch
            {
                var id when id.Contains("ethereal") => CombineEtherealItem(player, targetItem),
                var id when id.Contains("recharge_stone") => ApplyPattern(player, targetItem),
                _ => false
            };
        }

        private bool CombineEtherealItem(GamePlayer player, DbInventoryItem targetItem)
        {
            var nearbyConjurer = player.GetNPCsInRadius(500).OfType<EtherealOrbsHandInNPC>().FirstOrDefault();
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
                BlackthornRecharge =>  HandleRecharge(player, targetItem),
                _ => false
            };
        }

        private bool HandleSpeedPattern(GamePlayer player, DbInventoryItem targetItem)
        {
            var weapon = targetItem as GameInventoryItem;
            if (weapon == null) return false;

            if (weapon.Object_Type is < (int) eObjectType._FirstWeapon or > (int) eObjectType._LastWeapon)
            {
                player.Out.SendMessage("You can only apply speed patterns to weapons.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return false;
            }

            //check weapon flags for existing patterns
            bool hasMinusTwoSpeedApplication = (weapon.Flags & (int) eItemFlags.MinusTwoSpeedApplication) == (int) eItemFlags.MinusTwoSpeedApplication;
            bool hasMinusOneSpeedApplication = (weapon.Flags & (int) eItemFlags.MinusOneSpeedApplication) == (int) eItemFlags.MinusOneSpeedApplication;
            bool hasPlusOneSpeedApplication = (weapon.Flags & (int) eItemFlags.PlusOneSpeedApplication) == (int) eItemFlags.PlusOneSpeedApplication;
            bool hasPlusTwoSpeedApplication = (weapon.Flags & (int) eItemFlags.PlusTwoSpeedApplication) == (int) eItemFlags.PlusTwoSpeedApplication;
            int amountToChange = 0;

            switch (this.SPD_ABS)
            {
                case -2:
                    //check for existence of flag
                    if (hasMinusTwoSpeedApplication)
                    {
                        player.Out.SendMessage("This item already has a -2 pattern applied.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                        return false;
                    }

                    //calculate sum change from other applications
                    amountToChange = -2;
                    if (hasMinusOneSpeedApplication)
                        amountToChange = -1;
                    if (hasPlusOneSpeedApplication)
                        amountToChange = -3;
                    if (hasPlusTwoSpeedApplication)
                        amountToChange = -4;

                    //apply change
                    targetItem.SPD_ABS += amountToChange;

                    //add new flag
                    weapon.Flags |= (int) eItemFlags.MinusTwoSpeedApplication;
                    //remove other flags
                    weapon.Flags &= (int) ~eItemFlags.MinusOneSpeedApplication;
                    weapon.Flags &= (int) ~eItemFlags.PlusOneSpeedApplication;
                    weapon.Flags &= (int) ~eItemFlags.PlusTwoSpeedApplication;

                    break;

                case -1:
                    if (hasMinusOneSpeedApplication)
                    {
                        player.Out.SendMessage("This item already has a -1 pattern applied.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                        return false;
                    }

                    amountToChange = -1;
                    if (hasMinusTwoSpeedApplication)
                        amountToChange = 1;
                    if (hasPlusOneSpeedApplication)
                        amountToChange = -2;
                    if (hasPlusTwoSpeedApplication)
                        amountToChange = -3;

                    targetItem.SPD_ABS += amountToChange;

                    weapon.Flags |= (int) eItemFlags.MinusOneSpeedApplication;
                    weapon.Flags &= (int) ~eItemFlags.MinusTwoSpeedApplication;
                    weapon.Flags &= (int) ~eItemFlags.PlusOneSpeedApplication;
                    weapon.Flags &= (int) ~eItemFlags.PlusTwoSpeedApplication;

                    break;
                case 1:
                    if (hasPlusOneSpeedApplication)
                    {
                        player.Out.SendMessage("This item already has a +1 pattern applied.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                        return false;
                    }

                    amountToChange = 1;
                    if (hasMinusTwoSpeedApplication)
                        amountToChange = 3;
                    if (hasMinusOneSpeedApplication)
                        amountToChange = 2;
                    if (hasPlusTwoSpeedApplication)
                        amountToChange = -1;

                    targetItem.SPD_ABS += amountToChange;

                    weapon.Flags |= (int) eItemFlags.PlusOneSpeedApplication;
                    weapon.Flags &= (int) ~eItemFlags.MinusTwoSpeedApplication;
                    weapon.Flags &= (int) ~eItemFlags.MinusOneSpeedApplication;
                    weapon.Flags &= (int) ~eItemFlags.PlusTwoSpeedApplication;

                    break;
                case 2:
                    if (hasPlusTwoSpeedApplication)
                    {
                        player.Out.SendMessage("This item already has a +2 pattern applied.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                        return false;
                    }

                    amountToChange = 2;
                    if (hasMinusTwoSpeedApplication)
                        amountToChange = 4;
                    if (hasMinusOneSpeedApplication)
                        amountToChange = 3;
                    if (hasPlusOneSpeedApplication)
                        amountToChange = 1;

                    targetItem.SPD_ABS += amountToChange;

                    weapon.Flags |= (int) eItemFlags.PlusTwoSpeedApplication;
                    weapon.Flags &= (int) ~eItemFlags.MinusTwoSpeedApplication;
                    weapon.Flags &= (int) ~eItemFlags.MinusOneSpeedApplication;
                    weapon.Flags &= (int) ~eItemFlags.PlusOneSpeedApplication;

                    break;
            }

            DbInventoryItem newInventoryItem = Create(weapon);
            if (weapon.IsCrafted)
                newInventoryItem.IsCrafted = true;
            if (weapon.Creator != string.Empty)
                newInventoryItem.Creator = weapon.Creator;
            newInventoryItem.Count = 1;

            player.Inventory.RemoveItem(weapon);
            player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, newInventoryItem);

            player.Out.SendMessage($"Weapon speed adjusted by {Math.Round(amountToChange * 0.1, 1)}.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

            player.Inventory.RemoveItem(this);
            //GameInventoryObjectExtensions.SaveItem(newInventoryItem);
            player.Inventory.SaveIntoDatabase(player.InternalID);
            return true;
        }

        private bool HandleProcOrChargeUpgrade(GamePlayer player, DbInventoryItem targetItem)
        {
            if (targetItem is not GameInventoryItem weaponOrArmor) return false;

            //0x02 = fail, 0x03 = success, 0x04 = masterpiece
            ushort SoundToPlay = 0x02;

            var patternSpell = SkillBase.GetSpellByID(SpellID);
            var existingSpell = weaponOrArmor.ProcSpellID != 0 ? SkillBase.GetSpellByID(weaponOrArmor.ProcSpellID) : weaponOrArmor.SpellID != 0 ? SkillBase.GetSpellByID(weaponOrArmor.SpellID) : null;
            if (existingSpell == null)
            {
                player.Out.SendMessage("Could not find a valid proc or charge to upgrade.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (existingSpell.SpellType != patternSpell.SpellType)
            {
                player.Out.SendMessage("This pattern does not apply to this item.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return false;
            }

            bool isRare = Name.Contains("rare", StringComparison.CurrentCultureIgnoreCase);
            bool isProc = targetItem.ProcSpellID != 0;
            bool isCharge = targetItem.SpellID != 0;

            List<int> optionsToUpgrade = new List<int>();
            //1 = proc chance/max charge , 2 = damage, 3 = value
            if (isProc && weaponOrArmor.ProcChance < 12) optionsToUpgrade.Add(1);
            if (isCharge && weaponOrArmor.MaxCharges < 20) optionsToUpgrade.Add(1);

            if (existingSpell.Damage != 0 && existingSpell.Damage < BlackthornPatternHelper.GetMaxDamageForSpellType(existingSpell.SpellType)) optionsToUpgrade.Add(2);
            //use absolute value check for lifedrain since it uses negative value key
            if (existingSpell.Value != 0 && (existingSpell.SpellType == eSpellType.Lifedrain ? Math.Abs(existingSpell.Value) : existingSpell.Value) < BlackthornPatternHelper.GetMaxValueForSpellType(existingSpell.SpellType))
                optionsToUpgrade.Add(3);

            if (!optionsToUpgrade.Any())
            {
                player.Out.SendMessage("This item is already at the maximum upgrade level.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return false;
            }

            int selectedOption = optionsToUpgrade[Util.Random(0, optionsToUpgrade.Count - 1)];

            List<string> UpgradeMessageToDisplay = new List<string>();
            
            Spell newSpell = null;
            bool upgraded = false;
            if (isRare)
            {
                player.Out.SendMessage($"The potent energies of this pattern unlock greater possibilities and all aspects of {targetItem.Name} will attempt to be upgraded!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                upgraded |= HandleCountOrChanceUpgrade() 
                            || (existingSpell.Damage != 0 && existingSpell.Damage < BlackthornPatternHelper.GetMaxDamageForSpellType(existingSpell.SpellType) && HandleDamageUpgrade()) 
                            || (existingSpell.Value != 0 && (existingSpell.SpellType == eSpellType.Lifedrain ? Math.Abs(existingSpell.Value) : existingSpell.Value) < BlackthornPatternHelper.GetMaxValueForSpellType(existingSpell.SpellType) && HandleValueUpgrade());
            }
            else
            {
                player.Out.SendMessage($"The runes on the pattern form into the shape of: {(selectedOption == 1 ? (isProc ? "Proc Chance" : "Max Charges") : selectedOption == 2 ? "Damage" : "Value")}.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                upgraded |= (selectedOption == 1 && HandleCountOrChanceUpgrade()) 
                            || (selectedOption == 2 && HandleDamageUpgrade()) 
                            || (selectedOption == 3 && HandleValueUpgrade());
            }

            ConsumePattern(player);
            
            if (!upgraded)
            {
                player.Out.SendMessage($"However fortune was not on your side and no upgrade was applied to {weaponOrArmor.Name}. The energy binding the pattern together dissipates, and it crumbles into dust.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                SavePlayerInventory(player, weaponOrArmor);
                return false;
            }

            DbInventoryItem newInventoryItem = Create(weaponOrArmor);
            if (weaponOrArmor.IsCrafted)
                newInventoryItem.IsCrafted = true;
            if (weaponOrArmor.Creator != string.Empty)
                newInventoryItem.Creator = weaponOrArmor.Creator;
            newInventoryItem.Count = 1;

            if (newSpell != null)
                weaponOrArmor.ProcSpellID = newSpell.ID;

            player.Inventory.RemoveItem(weaponOrArmor);
            player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, newInventoryItem);
            

            player.Out.SendPlaySound(eSoundType.Craft, SoundToPlay);
            player.Out.SendMessage($"The arcane energy of the pattern surges through your {newInventoryItem?.Name}, enchanting it with new powers!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            if (UpgradeMessageToDisplay.Count > 0)
            {
                foreach (var message in UpgradeMessageToDisplay)
                    player.Out.SendMessage(message, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                
            }
                
            SavePlayerInventory(player, newInventoryItem);
            
            
            return true;

            bool HandleCountOrChanceUpgrade()
            {
                int lowUpgradeChance = isRare ? 50 : 15;
                int highUpgradeChance = isRare ? 10 : 1;

                if (isProc)
                {
                    byte newProcChance = (byte) (Util.Chance(highUpgradeChance) ? 12 : Util.Chance(lowUpgradeChance) && weaponOrArmor.ProcChance < 11 ? 11 : 0);

                    if (newProcChance > 0)
                    {
                        weaponOrArmor.ProcChance = newProcChance;
                        if (newProcChance == 12)
                        {
                            SoundToPlay = 0x04;
                            UpgradeMessageToDisplay.Add($"Lucky! Proc chance upgraded to the maximum value of {newProcChance}%.");
                        }
                        else
                        {
                            SoundToPlay = 0x03;
                            UpgradeMessageToDisplay.Add($"Proc chance upgraded to {newProcChance}%.");    
                        }
                        
                    }
                    else
                    {
                        player.Out.SendPlaySound(eSoundType.Craft, 0x02);
                        return false;
                    }
                }

                if (isCharge)
                {
                    int newMaxCharges = Util.Chance(highUpgradeChance) ? 20 : Util.Chance(lowUpgradeChance) && MaxCharges < 15 ? 15 : 0;

                    if (newMaxCharges > 0)
                    {
                        weaponOrArmor.MaxCharges = newMaxCharges;
                        if (newMaxCharges == 20)
                        {
                            SoundToPlay = 0x04;
                            UpgradeMessageToDisplay.Add($"Lucky! Charge count upgraded to the maximum value of {newMaxCharges}%.");
                        }
                        else
                        {
                            SoundToPlay = 0x03;
                            UpgradeMessageToDisplay.Add($"Max charges upgraded to {newMaxCharges}.");    
                        }
                    }
                    else
                    {
                        player.Out.SendPlaySound(eSoundType.Craft, 0x02);
                        return false;
                    }
                }

                return true;
            }

            bool HandleDamageUpgrade()
            {
                var newDamage = BlackthornPatternHelper.GenerateUpgradeForSpellType(existingSpell.SpellType, isRare, existingSpell.Radius > 0);
                if (newDamage <= existingSpell.Damage)
                {
                    player.Out.SendPlaySound(eSoundType.Craft, 0x02);
                    return false;
                }

                newSpell = SkillBase.GetSpellByAttributes(existingSpell.SpellType, newDamage, existingSpell.Value, existingSpell.DamageType);
                if(newSpell == null)
                {
                    log.Error($"Error trying to upgrade spell {existingSpell.ID} querying for damage {newDamage} and value {existingSpell.Value} and DamageType {existingSpell.DamageType} for player {player.Name}.");
                    return false;
                }

                if (Math.Abs(newSpell.Damage - BlackthornPatternHelper.GetMaxDamageForSpellType(newSpell.SpellType)) < .05)
                {
                    SoundToPlay = 0x04;
                    UpgradeMessageToDisplay.Add($"Lucky! Damage upgraded to the maximum value of {newSpell.Damage}.");
                } else
                {
                    SoundToPlay = 0x03;
                    UpgradeMessageToDisplay.Add($"Damage upgraded to {newSpell.Damage}.");
                }
                return true;
            }

            bool HandleValueUpgrade()
            {
                var newValue = BlackthornPatternHelper.GenerateUpgradeForSpellType(existingSpell.SpellType, isRare, existingSpell.Radius > 0);
                if (newValue <= existingSpell.Value)
                { 
                    player.Out.SendPlaySound(eSoundType.Craft, 0x02);
                    return false;
                }

                newSpell = SkillBase.GetSpellByAttributes(existingSpell.SpellType, existingSpell.Damage, newValue, existingSpell.DamageType);
                if(newSpell == null)
                {
                    log.Error($"Error trying to upgrade spell {existingSpell.ID} querying for damage {existingSpell.Damage} and value {newValue} and DamageType {existingSpell.DamageType} for player {player.Name}.");
                    return false;
                }
                
                if (Math.Abs(newSpell.Value - BlackthornPatternHelper.GetMaxValueForSpellType(newSpell.SpellType)) < .05)
                {
                    SoundToPlay = 0x04;
                    UpgradeMessageToDisplay.Add($"Lucky! Value upgraded to the maximum value of {newSpell.Value}.");
                } else
                {
                    SoundToPlay = 0x03;
                    UpgradeMessageToDisplay.Add($"Value upgraded to {newSpell.Value}.");
                }
                return true;
            }
        }

        private void ConsumePattern(GamePlayer player)
        {
            player.Inventory.RemoveItem(this);
        }
        
        private void SavePlayerInventory(GamePlayer player, DbInventoryItem weaponOrArmor)
        {
            //GameInventoryObjectExtensions.SaveItem(weaponOrArmor);
            player.Inventory.SaveIntoDatabase(player.InternalID);
        }

        private bool HandleSkinPattern(GamePlayer player, DbInventoryItem targetItem)
        {
            if (targetItem is not GameInventoryItem playerItem) return false;
            
            var isArmor = playerItem.Object_Type is >= (int)eObjectType._FirstArmor and <= (int)eObjectType._LastArmor;
            var isWeapon = playerItem.Object_Type is >= (int)eObjectType._FirstWeapon and <= (int)eObjectType._LastWeapon;
            var isCloak = playerItem.Object_Type == (int)eObjectType.Magical && playerItem.Item_Type == (int)eInventorySlot.Cloak;
            var isRanged = playerItem.Item_Type == (int)eInventorySlot.DistanceWeapon;
            var isTwoHanded = playerItem.Item_Type == (int)eInventorySlot.TwoHandWeapon && playerItem.Object_Type != (int)eObjectType.Staff;
            var isShield = playerItem.Object_Type == (int)eObjectType.Shield;
            var isStaff = playerItem.Object_Type == (int)eObjectType.Staff;

            bool rejected = (isArmor && this.Object_Type is not (>= (int)eObjectType._FirstArmor and <= (int)eObjectType._LastArmor))
                            || isCloak && this.Object_Type != (int)eObjectType.Magical
                            || isWeapon && !isTwoHanded && !isRanged && !isShield && !isStaff && (this.Item_Type != (int)eInventorySlot.RightHandWeapon || playerItem.Type_Damage != this.Type_Damage)
                            || isTwoHanded && this.Item_Type != (int)eInventorySlot.TwoHandWeapon
                            || isRanged && this.Item_Type != (int)eInventorySlot.DistanceWeapon
                            || isShield && this.Item_Type != 11
                            || isStaff && this.Object_Type != (int)eObjectType.Staff
                            || !isArmor && !isCloak && !isWeapon && !isTwoHanded && !isRanged && !isShield && !isStaff;
            
            if (rejected)
            {
                player.Out.SendMessage("This skin does not apply to this type of item.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return false;
            }

            DbInventoryItem newInventoryItem = Create(playerItem);
            if (playerItem.IsCrafted)
                newInventoryItem.IsCrafted = true;
            if (playerItem.Creator != string.Empty)
                newInventoryItem.Creator = playerItem.Creator;
            newInventoryItem.Count = 1;

            //newInventoryItem.Effect = SpellID;
            SpawnReskinNPC(player);
            player.TempProperties.SetProperty(_activeReskinNPC.PatternToUseForSkins, this);
            player.TargetObject = _activeReskinNPC;
            player.Out.SendChangeTarget(_activeReskinNPC);
            _activeReskinNPC.TurnTo(player);
            _activeReskinNPC.ReceiveItem(player, playerItem);
            //_activeReskinNPC.WhisperReceive(player, "effect");
            /*
            newInventoryItem.Model = SpellID;

            player.Inventory.RemoveItem(playerItem);
            player.Inventory.RemoveItem(this);
            player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, newInventoryItem);

            player.Out.SendMessage($"{newInventoryItem.Name} model changed to {playerItem.Model}.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

*/
           // GameInventoryObjectExtensions.SaveItem(newInventoryItem);
            player.Inventory.SaveIntoDatabase(player.InternalID);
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
                _activeEffectNPC.Delete();
            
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
                _activeReskinNPC.Delete();
            var playerLook = player.GetPointFromHeading(player.Heading, 50);
            _activeReskinNPC = new AchievementReskinVendor
            {
                Name = "Skeleton of Illusions",
                GuildName = "Guardian of Hidden Forms",
                Model = 26, 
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
            _activeReskinNPC.UsePatternOverride = true;
            _activeReskinNPC.SummonedFromPattern = true;
            _activeReskinNPC.AddToWorld();
            _activeReskinNPC.SetOwnBrain(new DespawnerBrain());
        }

        private bool HandleMasterpiecePattern(GamePlayer player, DbInventoryItem targetItem)
        {
            if (targetItem is not GameInventoryItem playerItem) return false;

            if (playerItem.Quality == 100)
            {
                player.Out.SendMessage("This item is already a masterpiece.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                return false;
            }

            var newInventoryItem = Create(targetItem);
            newInventoryItem.IsCrafted = playerItem.IsCrafted;
            newInventoryItem.Creator = playerItem.Creator;
            newInventoryItem.Count = 1;

            newInventoryItem.Quality = 100;

            player.Inventory.RemoveItem(playerItem);
            player.Inventory.RemoveItem(this);
            player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, newInventoryItem);

            player.Out.SendInventoryItemsUpdate([newInventoryItem]);
            player.Out.SendMessage($"{newInventoryItem.Name} quality changed to {newInventoryItem.Quality}.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            
            player.Inventory.SaveIntoDatabase(player.InternalID);
            //GameInventoryObjectExtensions.SaveItem(newInventoryItem);
            
            return true;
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

            var before = playerItem.DPS_AF;
            playerItem.Level = 51;

            var newInventoryItem = Create(playerItem);
            newInventoryItem.IsCrafted = playerItem.IsCrafted;
            newInventoryItem.Creator = playerItem.Creator;
            newInventoryItem.Count = 1;

            player.Inventory.RemoveItem(playerItem);
            player.Inventory.RemoveItem(this);
            player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, newInventoryItem);

            player.Out.SendInventoryItemsUpdate([newInventoryItem]);
            player.Out.SendMessage($"Item level changed to {newInventoryItem.Level}. DPS/AF changed from {before} to {newInventoryItem.DPS_AF}", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

            //GameInventoryObjectExtensions.SaveItem(newInventoryItem);
            player.Inventory.SaveIntoDatabase(player.InternalID);
            return true;
        }

        private bool HandleRecharge(GamePlayer player, DbInventoryItem targetItem)
        {
            var playerItem = targetItem as GameInventoryItem;
            if (playerItem == null) return false;

            if (playerItem.MaxCharges == 0)
            {
                player.Out.SendMessage("This item does not contain charges.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (playerItem.Charges==playerItem.MaxCharges)
            {
                player.Out.SendMessage("This item already has max charges.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (playerItem.Id_nb.Contains("recharge_stone"))
            {
                player.Out.SendMessage("This item cannot be recharged.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            playerItem.Charges = playerItem.MaxCharges;
            player.Out.SendMessage($"Item successfully recharged to {playerItem.Charges} charges.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            this.Charges--;
            if (this.Charges == 0)
                player.Inventory.RemoveItem(this);

           // GameInventoryObjectExtensions.SaveItem(playerItem);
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
    }
    
    public class BlackthornRecharge : BlackthornPattern
    {
        public BlackthornRecharge() { }
        public BlackthornRecharge(DbItemTemplate template) : base(template){}
        public BlackthornRecharge(DbItemUnique template) : base(template){}
        public BlackthornRecharge(DbInventoryItem item) : base(item){ }
    }

    public class BlackthornPattern_Amplification : BlackthornPattern
    {
        public BlackthornPattern_Amplification() { }
        public BlackthornPattern_Amplification(DbItemTemplate template) : base(template) { }
        public BlackthornPattern_Amplification(DbItemUnique template) : base(template) { }
        public BlackthornPattern_Amplification(DbInventoryItem item) : base(item) { }
    }

    public class BlackthornPattern_Skin : BlackthornPattern
    {
        public BlackthornPattern_Skin() { }
        public BlackthornPattern_Skin(DbItemTemplate template) : base(template) { }
        public BlackthornPattern_Skin(DbItemUnique template) : base(template) { }
        public BlackthornPattern_Skin(DbInventoryItem item) : base(item) { }
    }

    public class BlackthornPattern_Glow : BlackthornPattern
    {
        public BlackthornPattern_Glow() { }
        public BlackthornPattern_Glow(DbItemTemplate template) : base(template) { }
        public BlackthornPattern_Glow(DbItemUnique template) : base(template) { }
        public BlackthornPattern_Glow(DbInventoryItem item) : base(item) { }
    }

    public class BlackthornPattern_Masterpiece : BlackthornPattern
    {
        public BlackthornPattern_Masterpiece() { }
        public BlackthornPattern_Masterpiece(DbItemTemplate template) : base(template) { }
        public BlackthornPattern_Masterpiece(DbItemUnique template) : base(template) { }
        public BlackthornPattern_Masterpiece(DbInventoryItem item) : base(item) { }
    }

    public class BlackthornPattern_Level51 : BlackthornPattern
    {
        public BlackthornPattern_Level51() { }
        public BlackthornPattern_Level51(DbItemTemplate template) : base(template) { }
        public BlackthornPattern_Level51(DbItemUnique template) : base(template) { }
        public BlackthornPattern_Level51(DbInventoryItem item) : base(item) { }
    }

    public static class BlackthornPatternHelper
    {
        public static double GetMaxDamageForSpellType(eSpellType spellType, bool AoE = false)
        {
            return spellType switch
            {
                eSpellType.DirectDamage => AoE ? 91 : 101,
                eSpellType.Lifedrain => 71,
                eSpellType.DamageOverTime => 70,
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
            var (lowerbound, upperbound, arrayToUse) = spellType switch
            {
                eSpellType.DirectDamage => AoE ? (86, 91, isRare ? RareUpgradeArray : CommonUpgradeArray) : (96, 101, isRare ? RareUpgradeArray : CommonUpgradeArray),
                eSpellType.Lifedrain => (66, 71, isRare ? RareUpgradeArray : CommonUpgradeArray),
                eSpellType.DamageOverTime => (66, 70, isRare ? RareUpgradeArray : CommonUpgradeArray),
                eSpellType.DamageShield => (8.1, 8.9, isRare ? [0.05, 0.08, 0.10, 0.18, 0.24, 0.15, 0.10, 0.07, 0.03] : [0.27, 0.22, 0.18, 0.15, 0.07, 0.05, 0.03, 0.02, 0.01]),
                eSpellType.DamageAdd => (11.4, 11.9, isRare ? RareUpgradeArray : CommonUpgradeArray),
                eSpellType.AblativeArmor => (101, 115, isRare ? [0.01, 0.03, 0.04, 0.05, 0.06, 0.08, 0.10, 0.12, 0.12, 0.11, 0.10, 0.07, 0.05, 0.04, 0.02] : [0.05, 0.07, 0.09, 0.11, 0.12, 0.11, 0.10, 0.09, 0.08, 0.07, 0.04, 0.03, 0.02, 0.01, 0.01
                ]),
                eSpellType.Heal => (86, 91, isRare ? RareUpgradeArray : CommonUpgradeArray),
                eSpellType.EnduranceHeal => (71, 80, isRare ? [.22, .21, .18, .15, .09, .05, .04, .03, .02, .01] : [.05, .08, .1, .16, .18, .15, .12, .09, .04, .03]),
                eSpellType.PowerHeal => (86, 95, isRare ? [.22, .21, .18, .15, .09, .05, .04, .03, .02, .01] : [.05, .08, .1, .16, .18, .15, .12, .09, .04, .03]),
                eSpellType.CombatSpeedBuff => (21, 23, isRare ? [.1, .75, .15] : [.82, .15, .03]),
                eSpellType.HealthRegenBuff => (52, 57, isRare ? RareUpgradeArray : CommonUpgradeArray),
                eSpellType.DexterityQuicknessDebuff => (57, 61, isRare ? [.05, .17, .5, .2, .08] : [.4, .33, .19, .06, .02]),
                eSpellType.StrengthConstitutionDebuff => (57, 61, isRare ? [.05, .17, .5, .2, .08] : [.4, .33, .19, .06, .02]),
                _ => (0.0, 0.0, isRare ? RareUpgradeArray : CommonUpgradeArray)
            };

            return GenerateWeightedRandom(lowerbound, upperbound, arrayToUse);
        }

        private static readonly double[] CommonUpgradeArray = {0.40, 0.32, 0.19, 0.06, 0.02, 0.01};
        private static readonly double[] RareUpgradeArray = {0.10, 0.23, 0.35, 0.20, 0.08, 0.04};
    }
}