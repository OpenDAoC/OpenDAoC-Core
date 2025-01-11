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
using DOL.GS.Keeps;

namespace DOL.GS
{
    public class BlackthornPattern : GameInventoryItem
    {
        private static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        public BlackthornPattern()
            : base()
        {
        }

        public BlackthornPattern(DbItemTemplate template)
            : base(template)
        {
        }

        public BlackthornPattern(DbItemUnique template)
            : base(template)
        {
        }

        public BlackthornPattern(DbInventoryItem item)
            : base(item)
        {
            OwnerID = item.OwnerID;
            ObjectId = item.ObjectId;
        }

        public override bool Combine(GamePlayer player, DbInventoryItem targetItem)
        {
            // { } brackets indicate a non-null check
            switch (this.Id_nb)
            {
                case { } id when id.Contains("ethereal"):
                    return CombineEtherealItem(player, targetItem);
                case { } id when id.Contains("pattern"):
                    return ApplyPattern(player, targetItem);
                default:
                    return false;
            }

            return true;
        }

        private bool CombineEtherealItem(GamePlayer player, DbInventoryItem targetItem)
        {
            GameNPC nearbyConjurer = null;
            foreach (GameNPC npc in player.GetNPCsInRadius(500))
            {
                if (npc is EtherealOrbsHandInNPC)
                {
                    nearbyConjurer = npc;
                }
            }

            if (nearbyConjurer == null)
            {
                player.Out.SendMessage($"You need to be near a Orb Conjurer in order to create a new item!", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                return false;
            }


            bool wrongType = false;

            switch (this.Id_nb)
            {
                case "ethereal_orb_jewelry":
                case "rare_ethereal_orb_jewelry":
                    if (targetItem.Object_Type != (int) eObjectType.Magical)
                    {
                        wrongType = true;
                    }

                    break;
                case "ethereal_orb_armor":
                case "rare_ethereal_orb_armor":
                    if (targetItem.Object_Type < (int) eObjectType._FirstArmor || targetItem.Object_Type > (int) eObjectType._LastArmor)
                    {
                        wrongType = true;
                    }

                    break;
                case "ethereal_orb_weaponry":
                case "rare_ethereal_orb_weaponry":

                    if (targetItem.Object_Type < (int) eObjectType._FirstWeapon || targetItem.Object_Type > (int) eObjectType._LastWeapon)
                    {
                        wrongType = true;
                    }

                    break;
                default:
                    player.Out.SendMessage("I don't know what that item is...", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    return false;
            }



            if (wrongType)
            {
                player.Out.SendMessage($"That is the wrong type of item!", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                return false;
            }


            GeneratedUniqueItem rogItem = null;
            rogItem = new GeneratedUniqueItem(player.Realm, (eCharacterClass) player.CharacterClass.ID, player.Level, (eObjectType) targetItem.Object_Type, (eInventorySlot) targetItem.Item_Type, targetItem.Type_Damage);
            rogItem.AllowAdd = true;
            rogItem.IsTradable = true;
            rogItem.Price = 1;
            if (this.Id_nb.StartsWith("rare_"))
            {
                rogItem.Quality = Util.Random(94, 98);
            }
            else
            {
                rogItem.Quality = Util.Random(90, 93);
            }

            GameServer.Database.AddObject(rogItem);
            DbInventoryItem invitem = GameInventoryItem.Create<DbItemUnique>(rogItem);

            player.Inventory.RemoveCountFromStack(this, 1);

            player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, invitem);
            nearbyConjurer.SayTo(player, $"Here's {invitem.Name}");
            return true;
        }

        public bool ApplyPattern(GamePlayer player, DbInventoryItem targetItem)
        {
            if (this is BlackthornPattern_Speed)
            {
                if (targetItem.Object_Type != this.Object_Type)
                {
                    player.Out.SendMessage("This pattern does not apply to this item.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return false;
                }

                return HandleSpeedPattern(player, targetItem);
            }

            if (this is BlackthornPattern_Proc)
            {
                if (targetItem.ProcSpellID == 0)
                {
                    player.Out.SendMessage("There is no proc to upgrade.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return false;
                }
                
                if(targetItem.Object_Type < (int) eObjectType._FirstWeapon || targetItem.Object_Type > (int) eObjectType._LastArmor)
                {
                    player.Out.SendMessage("Procs may only be put on armor and weapons.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return false;
                }

                return HandleProcPattern(player, targetItem);

            }

            if (this is BlackthornPattern_Charge)
            {
                if (targetItem.SpellID == 0)
                {
                    player.Out.SendMessage("There is no charge to upgrade.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return false;
                }

                if(this.SpellID == 0 || this.MaxCharges == 0)             
                {
                    player.Out.SendMessage("This pattern has no valid charges.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return false;
                }

                return HandleChargePattern(player, targetItem);
            }
            
            if(this is BlackthornPattern_Skin)
            {
                return HandleSkinPattern(player, targetItem);
            }
            
            if(this is BlackthornPattern_Glow)
            {
                return HandleGlowPattern(player, targetItem);
            }
            
            if(this is BlackthornPattern_Masterpiece)
            {
                return HandleMasterpiecePattern(player, targetItem);
            }
            
            if(this is BlackthornPattern_Level51)
            {
                return HandleLevel51Pattern(player, targetItem);
            }

            return false;
        }

        private bool HandleSpeedPattern(GamePlayer player, DbInventoryItem targetItem)
        {
            var weapon = targetItem as GameInventoryItem;
            if (weapon == null) return false;

            if (weapon.Object_Type is < (int) eObjectType._FirstWeapon or > (int) eObjectType._LastWeapon)
            {
                player.Out.SendMessage("You can only apply speed patterns to weapons.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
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
                        player.Out.SendMessage("This item already has a -2 pattern applied.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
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
                        player.Out.SendMessage("This item already has a -1 pattern applied.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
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
                        player.Out.SendMessage("This item already has a +1 pattern applied.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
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
                        player.Out.SendMessage("This item already has a +2 pattern applied.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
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
            
            player.Out.SendMessage($"Weapon speed adjusted by {Math.Round(amountToChange * 0.1, 1)}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);

            player.Inventory.RemoveItem(this);
            GameServer.Database.SaveObject(weapon);
            player.Inventory.SaveIntoDatabase(player.InternalID);
            return true;
        }

        private bool HandleProcPattern(GamePlayer player, DbInventoryItem targetItem)
        {
            var weaponOrArmor = targetItem as GameInventoryItem;
            if (weaponOrArmor == null) return false;
            
            Spell existingProc = null;
            if(weaponOrArmor.ProcSpellID != 0) 
                existingProc = SkillBase.GetSpellByID(weaponOrArmor.ProcSpellID);

            if (existingProc == null)
            {
                player.Out.SendMessage("Could not find a valid proc to upgrade.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            bool isRare = false;
            
            var lowUpgradeChance = 15;
            var highUpgradeChance = 1;

            if (Name.Contains("rare", StringComparison.CurrentCultureIgnoreCase))
                isRare = true;
            
            List<int> optionsToUpgrade = new List<int>();
            //1 = proc chance, 2 = damage, 3 = value
            if (weaponOrArmor.ProcChance != 0 && weaponOrArmor.ProcChance < 12) optionsToUpgrade.Add(1);
            if (existingProc.Damage != 0 && existingProc.Damage < BlackthornPatternHelper.GetMaxDamageForSpellType(existingProc.SpellType)) optionsToUpgrade.Add(2);
            //use absolute value check for lifedrain since it uses negative value key
            if (existingProc.Value != 0 && (existingProc.SpellType == eSpellType.Lifedrain ? Math.Abs(existingProc.Value) : existingProc.Value) < BlackthornPatternHelper.GetMaxValueForSpellType(existingProc.SpellType)) optionsToUpgrade.Add(3);

            if (optionsToUpgrade.Count < 1)
            {
                player.Out.SendMessage("This item is already at the maximum upgrade level.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }
            
            var upgradeInterval = existingProc.SpellType is eSpellType.DamageAdd or eSpellType.DamageShield ? 0.1 : 1;
            if(existingProc.SpellType == eSpellType.Lifedrain) upgradeInterval *= -1;
            
            int selectedOption = optionsToUpgrade[Util.Random(0, optionsToUpgrade.Count - 1)];
            Spell newProc = null;
            switch (selectedOption)
            {
                case 1:
                    if (isRare)
                    {
                        lowUpgradeChance = 50;
                        highUpgradeChance = 10;
                    }
                    if (Util.Chance(highUpgradeChance))
                    {
                        weaponOrArmor.ProcChance = 12;
                    }
                    else if (Util.Chance(lowUpgradeChance))
                    {
                        weaponOrArmor.ProcChance = 11;
                    }
                    break;
                case 2:
                    double maxDamage = BlackthornPatternHelper.GetMaxDamageForSpellType(existingProc.SpellType);
                    double newDamage = GenerateWeightedRandom(existingProc.Damage, maxDamage, upgradeInterval, isRare);
                    newProc = SkillBase.GetSpellByAttributes(existingProc.SpellType, existingProc.Damage + upgradeInterval, existingProc.Value);
                    break;
                case 3:
                    double maxValue = BlackthornPatternHelper.GetMaxValueForSpellType(existingProc.SpellType);
                    double newValue = GenerateWeightedRandom(existingProc.Value, maxValue, upgradeInterval, isRare);
                    newProc = SkillBase.GetSpellByAttributes(existingProc.SpellType, existingProc.Damage, existingProc.Value + upgradeInterval);
                    break;
            } 
            
            if(newProc == null)
            {
                player.Out.SendMessage("Could not find a valid proc to upgrade.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }
            
            weaponOrArmor.ProcSpellID = newProc.ID;

            player.Out.SendMessage($"{newProc?.Name} proc applied to {weaponOrArmor?.Name}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            
            player.Inventory.RemoveItem(this);
            GameServer.Database.SaveObject(weaponOrArmor);
            player.Inventory.SaveIntoDatabase(player.InternalID);
            return true;
        }

        private bool HandleChargePattern(GamePlayer player, DbInventoryItem targetItem)
        {
            var playerItem = targetItem as GameInventoryItem;
            if (playerItem == null) return false;

            var spell = SkillBase.GetSpellByID(this.SpellID);
            if(spell == null)
            {
                player.Out.SendMessage("This pattern is not associated with a valid spell.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            if (playerItem.SpellID == this.SpellID)
            {
                if (this.MaxCharges > playerItem.MaxCharges)
                {
                    playerItem.MaxCharges = this.MaxCharges;
                }
            } else
            {
                if (playerItem.SpellID == 0)
                {
                    playerItem.SpellID = this.SpellID;
                    playerItem.MaxCharges = this.MaxCharges;
                    playerItem.Charges = MaxCharges;
                } else
                {
                    player.Out.SendMessage("This item already has a charge applied.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    return false;
                }
            }
            
            player.Out.SendMessage($"{spell?.Name} charge applied to {playerItem?.Name}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
           
            player.Inventory.RemoveItem(this);
            GameServer.Database.SaveObject(playerItem);
            player.Inventory.SaveIntoDatabase(player.InternalID);
            return true;
        }
        
        private bool HandleSkinPattern(GamePlayer player, DbInventoryItem targetItem)
        {
            var playerItem = targetItem as GameInventoryItem;
            if (playerItem == null) return false;

            if (playerItem.Model == this.SpellID)
            {
                player.Out.SendMessage("This item already has that appearance.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }
            
            if(playerItem.Object_Type != this.Object_Type)
            {
                player.Out.SendMessage("This skin does not apply to this type of item.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            playerItem.Model = this.SpellID;
            player.Out.SendMessage($"Item model changed to {playerItem.Model}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            
            player.Inventory.RemoveItem(this);
            GameServer.Database.SaveObject(playerItem);
            player.Inventory.SaveIntoDatabase(player.InternalID);
            return true;
        }
        
        private bool HandleGlowPattern(GamePlayer player, DbInventoryItem targetItem)
        {
            var playerItem = targetItem as GameInventoryItem;
            if (playerItem == null) return false;

            if (playerItem.Effect == this.SpellID)
            {
                player.Out.SendMessage("This item already has that glow.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }
            
            if(playerItem.Object_Type != this.Object_Type)
            {
                player.Out.SendMessage("This glow does not apply to this type of item.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            playerItem.Effect = this.SpellID;
            player.Out.SendMessage($"Item glow changed to {playerItem.Effect}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            
            player.Inventory.RemoveItem(this);
            GameServer.Database.SaveObject(playerItem);
            player.Inventory.SaveIntoDatabase(player.InternalID);
            return true;
        }
        
        private bool HandleMasterpiecePattern(GamePlayer player, DbInventoryItem targetItem)
        {
            var playerItem = targetItem as GameInventoryItem;
            if (playerItem == null) return false;

            if (playerItem.Quality == 100)
            {
                player.Out.SendMessage("This item is already a masterpiece.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            playerItem.Quality = 100;
            player.Out.SendMessage($"Item quality changed to {playerItem.Quality}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            
            player.Inventory.RemoveItem(this);
            GameServer.Database.SaveObject(playerItem);
            player.Inventory.SaveIntoDatabase(player.InternalID);
            return true;
        }
        
        private bool HandleLevel51Pattern(GamePlayer player, DbInventoryItem targetItem)
        {
            var playerItem = targetItem as GameInventoryItem;
            if (playerItem == null) return false;

            if (playerItem.Level == 51)
            {
                player.Out.SendMessage("This item is already level 51.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }
            
            if(playerItem.Level < 50)
            {
                player.Out.SendMessage("This pattern only applies to level 50 items.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            var before = playerItem.DPS_AF;
            playerItem.Level = 51;            
            player.Out.SendMessage($"Item level changed to {playerItem.Level}. DPS/AF changed from {before} to {playerItem.DPS_AF}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            
            player.Inventory.RemoveItem(this);
            GameServer.Database.SaveObject(playerItem);
            player.Inventory.SaveIntoDatabase(player.InternalID);
            return true;
        }
        
        private static double GenerateWeightedRandom(double lowerBound, double upperBound, double upgradeInterval, bool isRare)
        {
            Random rand = new Random();
            int intervals = (int)((upperBound - lowerBound) / upgradeInterval) + 1;
            double[] commonProbabilities = new double[intervals];
            double[] rareProbabilities = new double[intervals];

            // Define the desired distribution percentages
            double[] desiredCommonPercentages = { 0.40, 0.32, 0.19, 0.06, 0.02, 0.01 };
            double[] desiredRarePercentages = { 0.10, 0.23, 0.35, 0.20, 0.08, 0.04 };

            // Scale the desired percentages to fit the number of intervals
            for (int i = 0; i < intervals; i++)
            {
                commonProbabilities[i] = desiredCommonPercentages[i % desiredCommonPercentages.Length];
                rareProbabilities[i] = desiredRarePercentages[i % desiredRarePercentages.Length];
            }

            double[] probabilities = isRare ? rareProbabilities : commonProbabilities;

            double randomValue = rand.NextDouble();
            double cumulativeProbability = 0.0;
            double value = lowerBound;

            //good enough
            for (int i = 0; i < probabilities.Length; i++)
            {
                cumulativeProbability += probabilities[i];
                if (randomValue <= cumulativeProbability)
                {
                    value = lowerBound + i * upgradeInterval;
                    break;
                }
            }

            return value;
        }
    }

    public class BlackthornPattern_Speed : BlackthornPattern
    {


        public BlackthornPattern_Speed() : base()
        {
        }

        public BlackthornPattern_Speed(DbItemTemplate template) : base(template)
        {
        }

        public BlackthornPattern_Speed(DbItemUnique template) : base(template)
        {
        }

        public BlackthornPattern_Speed(DbInventoryItem item) : base(item)
        {
        }
    }

    public class BlackthornPattern_Proc : BlackthornPattern
    {
        public BlackthornPattern_Proc() : base()
        {
        }

        public BlackthornPattern_Proc(DbItemTemplate template) : base(template)
        {
        }

        public BlackthornPattern_Proc(DbItemUnique template) : base(template)
        {
        }

        public BlackthornPattern_Proc(DbInventoryItem item) : base(item)
        {
        }
    }

    public class BlackthornPattern_Charge : BlackthornPattern
    {
        public BlackthornPattern_Charge() : base()
        { 
        }

        public BlackthornPattern_Charge(DbItemTemplate template) : base(template)
        {
        }

        public BlackthornPattern_Charge(DbItemUnique template) : base(template)
        {
        }

        public BlackthornPattern_Charge(DbInventoryItem item) : base(item)
        {
        }
    }
    
    public class BlackthornPattern_Skin : BlackthornPattern
    {
        public BlackthornPattern_Skin() : base()
        {
        }

        public BlackthornPattern_Skin(DbItemTemplate template) : base(template)
        {
        }

        public BlackthornPattern_Skin(DbItemUnique template) : base(template)
        {
        }

        public BlackthornPattern_Skin(DbInventoryItem item) : base(item)
        {
        }
    }
    
    public class BlackthornPattern_Glow : BlackthornPattern
    {
        public BlackthornPattern_Glow() : base()
        {
        }

        public BlackthornPattern_Glow(DbItemTemplate template) : base(template)
        {
        }

        public BlackthornPattern_Glow(DbItemUnique template) : base(template)
        {
        }

        public BlackthornPattern_Glow(DbInventoryItem item) : base(item)
        {
        }
    }
    
    public class BlackthornPattern_Masterpiece : BlackthornPattern
    {
        public BlackthornPattern_Masterpiece() : base()
        {
        }

        public BlackthornPattern_Masterpiece(DbItemTemplate template) : base(template)
        {
        }

        public BlackthornPattern_Masterpiece(DbItemUnique template) : base(template)
        {
        }

        public BlackthornPattern_Masterpiece(DbInventoryItem item) : base(item)
        {
        }
    }
    
    public class BlackthornPattern_Level51 : BlackthornPattern
    {
        public BlackthornPattern_Level51() : base()
        {
        }

        public BlackthornPattern_Level51(DbItemTemplate template) : base(template)
        {
        }

        public BlackthornPattern_Level51(DbItemUnique template) : base(template)
        {
        }

        public BlackthornPattern_Level51(DbInventoryItem item) : base(item)
        {
        }
    }
    
    public class BlackthornPattern_OffensiveProc : BlackthornPattern_Proc
    {
        public BlackthornPattern_OffensiveProc() : base()
        {
        }

        public BlackthornPattern_OffensiveProc(DbItemTemplate template) : base(template)
        {
        }

        public BlackthornPattern_OffensiveProc(DbItemUnique template) : base(template)
        {
        }

        public BlackthornPattern_OffensiveProc(DbInventoryItem item) : base(item)
        {
        }
    }
    
    public class BlackthornPattern_DefensiveProc : BlackthornPattern_Proc
    {
        public BlackthornPattern_DefensiveProc() : base()
        {
        }

        public BlackthornPattern_DefensiveProc(DbItemTemplate template) : base(template)
        {
        }

        public BlackthornPattern_DefensiveProc(DbItemUnique template) : base(template)
        {
        }

        public BlackthornPattern_DefensiveProc(DbInventoryItem item) : base(item)
        {
        }
    }

    public static class BlackthornPatternHelper
    {
        public static double GetMaxDamageForSpellType(eSpellType spellType, bool AoE = false)
        {
            switch (spellType)
            {
                case eSpellType.DirectDamage:
                    if (AoE)
                        return 91;
                    return 101;
                case eSpellType.Lifedrain:
                    return 71;
                case eSpellType.DamageOverTime:
                    return 70;
                case eSpellType.DamageShield:
                    return 8.9;
                case eSpellType.DamageAdd:
                    return 11.9;
                case eSpellType.AblativeArmor:
                    return 50;
                case eSpellType.Heal:
                    return 0;
                case eSpellType.EnduranceHeal:
                    return 0;
                case eSpellType.PowerHeal:
                    return 0;
                case eSpellType.CombatSpeedBuff:
                    return 0;
                case eSpellType.HealthRegenBuff:
                    return 0;
                case eSpellType.DexterityQuicknessDebuff:
                    return 0;
                case eSpellType.StrengthConstitutionDebuff:
                    return 0;
                default:
                    return 0;
            }
        }
        
        public static double GetMaxValueForSpellType(eSpellType spellType)
        {
            switch (spellType)
            {
                case eSpellType.DirectDamage:
                    return 0;
                case eSpellType.Lifedrain:
                    return 100;
                case eSpellType.DamageOverTime:
                    return 0;
                case eSpellType.DamageShield:
                    return 0;
                case eSpellType.DamageAdd:
                    return 0;
                case eSpellType.AblativeArmor:
                    return 115;
                case eSpellType.Heal:
                    return 91;
                case eSpellType.EnduranceHeal:
                    return 80;
                case eSpellType.PowerHeal:
                    return 95;
                case eSpellType.CombatSpeedBuff:
                    return 23;
                case eSpellType.HealthRegenBuff:
                    return 57;
                case eSpellType.DexterityQuicknessDebuff:
                    return 61;
                case eSpellType.StrengthConstitutionDebuff:
                    return 61;
                default:
                    return 0;
            }
        }
    }
}