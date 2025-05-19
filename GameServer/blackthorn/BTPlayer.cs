using System;
using System.Collections.Generic;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.Language;
using System.Reflection;
using JNogueira.Discord.Webhook.Client;
using log4net;
using DOL.GS.Keeps;
using DOL.Database;
using ECS.Debug;
using DOL.GS.API;
using System.Linq;
using DOL.GS.Quests;
using System.Collections;
using System.Numerics;
using log4net.Repository.Hierarchy;
using DOL.GS.Spells;
using static DOL.Database.DbArtifactBonus;
using System.Runtime;
using log4net.Core;
using DOL.GS.PropertyCalc;
using System.Collections.Concurrent;
using DOL.GS.Commands; 
using DOL.GS.Scripts.discord;
using System.Text.RegularExpressions;
using Blackthorn.GS;

namespace DOL.GS
{
    public enum EPlayerAction : int
    {
        [StringValue("None")]
        None = 0,

        [StringValue("SalvageItem")]
        SalvageItem = 1,

        [StringValue("CraftItem")]
        CraftItem = 2,

        [StringValue("EnhanceItem")]
        EnhanceItem = 3,

        [StringValue("KillMob")]
        KillMob = 4,

        [StringValue("InteractWithNPC")]
        InteractWithNPC = 5,


        [StringValue("UseCommand")]
        UseCommand = 6,

        [StringValue("UseAbility")]
        UseAbility = 7,

        [StringValue("ChooseCraftSkill")]
        ChooseCraftSkill = 8,

        [StringValue("ItemAdded")]
        ItemAdded = 9,

        [StringValue("ChangeRegion")]
        ChangeRegion = 10,

        [StringValue("LevelUp")]
        LevelUp = 11,

        [StringValue("UseItem")]
        UseItem = 12
    }
    public enum BTPlayerType : int
    {
        Normal = 0,
        CreatingCharacter = 1
    }
    public class BTPlayer : GamePlayer
    {
        public bool IsTesting
        {
            get;
            set;
        }
        public BTPlayerType BTPlayerType
        {
            get;
            set;
        } = BTPlayerType.Normal;
        public ThidParticipant ThidParticipant
        {
            get;
            set;
        }
        public FrontierParticipant FrontierParticipant
        {
            get;
            set;
        }

        public string FindNPC
        {
            get;
            set;
        }
        public DateTime FindNPCTime
        {
            get;
            set;
        }
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        public BTPlayer(GameClient client, DbCoreCharacter dbChar) : base(client, dbChar)
        {
            WebSocket = new PlayerWebSocket(this);
            ThidParticipant = new ThidParticipant(this); 
            FrontierParticipant = new FrontierParticipant(this);
        }

        public override bool DelveItem<T>(T item, List<string> delveInfo)
        {
            bool result = base.DelveItem(item, delveInfo);
            
            // If the item is an inventory item, compare it with equipped items
            if (item is DbInventoryItem inventoryItem)
            {
                List<string> btInfo = new List<string>();
                CompareWithEquippedItem(inventoryItem, btInfo);
                delveInfo.InsertRange(0, btInfo);
            }
            
            return result;
        }
        
        /// <summary>
        /// Compare an item with the currently equipped item of the same type and show the stats improvement
        /// </summary>
        /// <param name="item">The item to compare</param>
        /// <param name="delve">The list to add comparison information to</param>
        protected virtual void CompareWithEquippedItem(DbInventoryItem item, List<string> delve)
        {
            // Only compare equippable items
            if (item is GameInventoryItem gameItem && !gameItem.CanEquip(this))
                return;
                
            // Find the equipped item slot based on the item type
            eInventorySlot equippedSlot = eInventorySlot.Invalid;
            
            // Determine which slot to check based on item type
            if (item.Object_Type >= (int)eObjectType.GenericWeapon && item.Object_Type <= (int)eObjectType._LastWeapon)
            {
                // For weapons, check the appropriate weapon slot
                if (item.Item_Type == (int)eInventorySlot.RightHandWeapon)
                    equippedSlot = eInventorySlot.RightHandWeapon;
                else if (item.Item_Type == (int)eInventorySlot.LeftHandWeapon)
                    equippedSlot = eInventorySlot.LeftHandWeapon;
                else if (item.Item_Type == (int)eInventorySlot.TwoHandWeapon)
                    equippedSlot = eInventorySlot.TwoHandWeapon;
                else if (item.Item_Type == (int)eInventorySlot.DistanceWeapon)
                    equippedSlot = eInventorySlot.DistanceWeapon;
            }
            else if (item.Object_Type >= (int)eObjectType.Cloth && item.Object_Type <= (int)eObjectType.Scale)
            {
                // For armor, check the appropriate armor slot
                if (item.Item_Type == (int)eInventorySlot.HeadArmor)
                    equippedSlot = eInventorySlot.HeadArmor;
                else if (item.Item_Type == (int)eInventorySlot.HandsArmor)
                    equippedSlot = eInventorySlot.HandsArmor;
                else if (item.Item_Type == (int)eInventorySlot.FeetArmor)
                    equippedSlot = eInventorySlot.FeetArmor;
                else if (item.Item_Type == (int)eInventorySlot.TorsoArmor)
                    equippedSlot = eInventorySlot.TorsoArmor;
                else if (item.Item_Type == (int)eInventorySlot.LegsArmor)
                    equippedSlot = eInventorySlot.LegsArmor;
                else if (item.Item_Type == (int)eInventorySlot.ArmsArmor)
                    equippedSlot = eInventorySlot.ArmsArmor;
            }
            else if (item.Object_Type == (int)eObjectType.Shield)
            {
                equippedSlot = eInventorySlot.LeftHandWeapon;
            }
            else if (item.Item_Type == (int)eInventorySlot.Cloak)
            {
                equippedSlot = eInventorySlot.Cloak;
            }
            else if (item.Item_Type == (int)eInventorySlot.Jewelry)
            {
                equippedSlot = eInventorySlot.Jewelry;
            }
            else if (item.Item_Type == (int)eInventorySlot.Neck)
            {
                equippedSlot = eInventorySlot.Neck;
            }
            else if (item.Item_Type == (int)eInventorySlot.Waist)
            {
                equippedSlot = eInventorySlot.Waist;
            }
            else if (item.Item_Type == (int)eInventorySlot.LeftBracer)
            {
                equippedSlot = eInventorySlot.LeftBracer;
            }
            else if (item.Item_Type == (int)eInventorySlot.RightBracer)
            {
                equippedSlot = eInventorySlot.RightBracer;
            }
            else if (item.Item_Type == (int)eInventorySlot.LeftRing)
            {
                equippedSlot = eInventorySlot.LeftRing;
            }
            else if (item.Item_Type == (int)eInventorySlot.RightRing)
            {
                equippedSlot = eInventorySlot.RightRing;
            }
            
            // If we couldn't determine the slot, return
            if (equippedSlot == eInventorySlot.Invalid)
                return;
                
            // Get the currently equipped item
            DbInventoryItem equippedItem = Inventory.GetItem(equippedSlot);
            
            // If it's the same item, return (no need to compare with itself)
            if (equippedItem != null && equippedItem.Id_nb == item.Id_nb)
                return;
                
            // Build the comparison string
            System.Text.StringBuilder comparison = new System.Text.StringBuilder();
            bool hasImprovement = false;
            
            // Compare DPS for weapons
            if (item.Object_Type >= (int)eObjectType.GenericWeapon && item.Object_Type <= (int)eObjectType._LastWeapon)
            {
                double currentDPS = equippedItem != null ? equippedItem.DPS_AF : 0;
                double newDPS = item.DPS_AF;
                
                // If no item is equipped, show all stats as new gains
                if (equippedItem == null && newDPS > 0)
                {
                    comparison.AppendLine($"DPS: +{newDPS:F1}");
                    hasImprovement = true;
                }
                // Otherwise, only show improvements
                else if (newDPS > currentDPS)
                {
                    comparison.AppendLine($"DPS: +{(newDPS - currentDPS):F1}");
                    hasImprovement = true;
                }
            }
            
            // Compare armor factor for armor
            if (item.Object_Type >= (int)eObjectType.Cloth && item.Object_Type <= (int)eObjectType.Scale)
            {
                double currentAF = equippedItem != null ? equippedItem.DPS_AF : 0;
                double newAF = item.DPS_AF;
                
                // If no item is equipped, show all stats as new gains
                if (equippedItem == null && newAF > 0)
                {
                    comparison.AppendLine($"Armor: +{newAF:F1}");
                    hasImprovement = true;
                }
                // Otherwise, only show improvements
                else if (newAF > currentAF)
                {
                    comparison.AppendLine($"Armor: +{(newAF - currentAF):F1}");
                    hasImprovement = true;
                }
            }
            
            // Compare bonus stats
            // If no item is equipped, show all bonus stats as new gains
            if (equippedItem == null)
            {
                // Just show all bonus stats of the new item
                for (int i = 0; i < 10; i++)
                {
                    int bonusType = 0;
                    int bonusValue = 0;
                    
                    switch (i)
                    {
                        case 0: bonusType = item.Bonus1Type; bonusValue = item.Bonus1; break;
                        case 1: bonusType = item.Bonus2Type; bonusValue = item.Bonus2; break;
                        case 2: bonusType = item.Bonus3Type; bonusValue = item.Bonus3; break;
                        case 3: bonusType = item.Bonus4Type; bonusValue = item.Bonus4; break;
                        case 4: bonusType = item.Bonus5Type; bonusValue = item.Bonus5; break;
                        case 5: bonusType = item.Bonus6Type; bonusValue = item.Bonus6; break;
                        case 6: bonusType = item.Bonus7Type; bonusValue = item.Bonus7; break;
                        case 7: bonusType = item.Bonus8Type; bonusValue = item.Bonus8; break;
                        case 8: bonusType = item.Bonus9Type; bonusValue = item.Bonus9; break;
                        case 9: bonusType = item.Bonus10Type; bonusValue = item.Bonus10; break;
                    }
                    
                    if (bonusType != 0 && bonusValue > 0)
                    {
                        string bonusName = SkillBase.GetPropertyName((eProperty)bonusType);
                        comparison.AppendLine($"{bonusName}: +{bonusValue}pts");
                        hasImprovement = true;
                    }
                }
            }
            // Otherwise compare with equipped item
            else
            {
                for (int i = 0; i < 10; i++)
                {
                    int currentBonusType = 0;
                    int currentBonusValue = 0;
                    int newBonusType = 0;
                    int newBonusValue = 0;
                    
                    switch (i)
                    {
                        case 0:
                            currentBonusType = equippedItem.Bonus1Type;
                            currentBonusValue = equippedItem.Bonus1;
                            newBonusType = item.Bonus1Type;
                            newBonusValue = item.Bonus1;
                            break;
                        case 1:
                            currentBonusType = equippedItem.Bonus2Type;
                            currentBonusValue = equippedItem.Bonus2;
                            newBonusType = item.Bonus2Type;
                            newBonusValue = item.Bonus2;
                            break;
                        case 2:
                            currentBonusType = equippedItem.Bonus3Type;
                            currentBonusValue = equippedItem.Bonus3;
                            newBonusType = item.Bonus3Type;
                            newBonusValue = item.Bonus3;
                            break;
                        case 3:
                            currentBonusType = equippedItem.Bonus4Type;
                            currentBonusValue = equippedItem.Bonus4;
                            newBonusType = item.Bonus4Type;
                            newBonusValue = item.Bonus4;
                            break;
                        case 4:
                            currentBonusType = equippedItem.Bonus5Type;
                            currentBonusValue = equippedItem.Bonus5;
                            newBonusType = item.Bonus5Type;
                            newBonusValue = item.Bonus5;
                            break;
                        case 5:
                            currentBonusType = equippedItem.Bonus6Type;
                            currentBonusValue = equippedItem.Bonus6;
                            newBonusType = item.Bonus6Type;
                            newBonusValue = item.Bonus6;
                            break;
                        case 6:
                            currentBonusType = equippedItem.Bonus7Type;
                            currentBonusValue = equippedItem.Bonus7;
                            newBonusType = item.Bonus7Type;
                            newBonusValue = item.Bonus7;
                            break;
                        case 7:
                            currentBonusType = equippedItem.Bonus8Type;
                            currentBonusValue = equippedItem.Bonus8;
                            newBonusType = item.Bonus8Type;
                            newBonusValue = item.Bonus8;
                            break;
                        case 8:
                            currentBonusType = equippedItem.Bonus9Type;
                            currentBonusValue = equippedItem.Bonus9;
                            newBonusType = item.Bonus9Type;
                            newBonusValue = item.Bonus9;
                            break;
                        case 9:
                            currentBonusType = equippedItem.Bonus10Type;
                            currentBonusValue = equippedItem.Bonus10;
                            newBonusType = item.Bonus10Type;
                            newBonusValue = item.Bonus10;
                            break;
                    }
                    
                    // Compare same bonus types
                    if (currentBonusType == newBonusType && currentBonusType != 0)
                    {
                        int diff = newBonusValue - currentBonusValue;
                        if (diff > 0)
                        {
                            string bonusName = SkillBase.GetPropertyName((eProperty)newBonusType);
                            comparison.AppendLine($"{bonusName}: +{diff}pts");
                            hasImprovement = true;
                        }
                    }
                    // Check for new bonus types that don't exist on current item
                    else if (newBonusType != 0 && newBonusValue > 0)
                    {
                        // Check if this bonus type exists anywhere on the current item
                        bool existsOnCurrentItem = false;
                        int currentValue = 0;
                        
                        for (int j = 0; j < 10; j++)
                        {
                            int checkType = 0;
                            int checkValue = 0;
                            
                            switch (j)
                            {
                                case 0: checkType = equippedItem.Bonus1Type; checkValue = equippedItem.Bonus1; break;
                                case 1: checkType = equippedItem.Bonus2Type; checkValue = equippedItem.Bonus2; break;
                                case 2: checkType = equippedItem.Bonus3Type; checkValue = equippedItem.Bonus3; break;
                                case 3: checkType = equippedItem.Bonus4Type; checkValue = equippedItem.Bonus4; break;
                                case 4: checkType = equippedItem.Bonus5Type; checkValue = equippedItem.Bonus5; break;
                                case 5: checkType = equippedItem.Bonus6Type; checkValue = equippedItem.Bonus6; break;
                                case 6: checkType = equippedItem.Bonus7Type; checkValue = equippedItem.Bonus7; break;
                                case 7: checkType = equippedItem.Bonus8Type; checkValue = equippedItem.Bonus8; break;
                                case 8: checkType = equippedItem.Bonus9Type; checkValue = equippedItem.Bonus9; break;
                                case 9: checkType = equippedItem.Bonus10Type; checkValue = equippedItem.Bonus10; break;
                            }
                            
                            if (checkType == newBonusType)
                            {
                                existsOnCurrentItem = true;
                                currentValue = checkValue;
                                break;
                            }
                        }
                        
                        if (!existsOnCurrentItem)
                        {
                            string bonusName = SkillBase.GetPropertyName((eProperty)newBonusType);
                        //    comparison.AppendLine($"a{bonusName}: +{newBonusValue}pts (New)");
                            hasImprovement = true;
                        }
                        else
                        {
                            string bonusName = SkillBase.GetPropertyName((eProperty)newBonusType);
                        //    comparison.AppendLine($"b{bonusName}: +{(newBonusValue - currentValue)}pts");
                            hasImprovement = true;
                        }
                    }
                }
            }
            
            // Create a separate StringBuilder for stats that will be lost
            System.Text.StringBuilder lostStats = new System.Text.StringBuilder();
            bool hasLostStats = false;
            
            // Only check for lost stats if there's an equipped item
            if (equippedItem != null)
            {
                // Check for DPS loss
                if (item.Object_Type >= (int)eObjectType.GenericWeapon && item.Object_Type <= (int)eObjectType._LastWeapon)
                {
                    double currentDPS = equippedItem.DPS_AF;
                    double newDPS = item.DPS_AF;
                    
                    if (newDPS < currentDPS)
                    {
                        lostStats.AppendLine($"DPS: -{(currentDPS - newDPS):F1}");
                        hasLostStats = true;
                    }
                }
                
                // Check for armor factor loss
                if (item.Object_Type >= (int)eObjectType.Cloth && item.Object_Type <= (int)eObjectType.Scale)
                {
                    double currentAF = equippedItem.DPS_AF;
                    double newAF = item.DPS_AF;
                    
                    if (newAF < currentAF)
                    {
                        lostStats.AppendLine($"Armor: -{(currentAF - newAF):F1}");
                        hasLostStats = true;
                    }
                }
                
                // Check for lost bonus stats
                for (int i = 0; i < 10; i++)
                {
                    int currentBonusType = 0;
                    int currentBonusValue = 0;
                    
                    switch (i)
                    {
                        case 0: currentBonusType = equippedItem.Bonus1Type; currentBonusValue = equippedItem.Bonus1; break;
                        case 1: currentBonusType = equippedItem.Bonus2Type; currentBonusValue = equippedItem.Bonus2; break;
                        case 2: currentBonusType = equippedItem.Bonus3Type; currentBonusValue = equippedItem.Bonus3; break;
                        case 3: currentBonusType = equippedItem.Bonus4Type; currentBonusValue = equippedItem.Bonus4; break;
                        case 4: currentBonusType = equippedItem.Bonus5Type; currentBonusValue = equippedItem.Bonus5; break;
                        case 5: currentBonusType = equippedItem.Bonus6Type; currentBonusValue = equippedItem.Bonus6; break;
                        case 6: currentBonusType = equippedItem.Bonus7Type; currentBonusValue = equippedItem.Bonus7; break;
                        case 7: currentBonusType = equippedItem.Bonus8Type; currentBonusValue = equippedItem.Bonus8; break;
                        case 8: currentBonusType = equippedItem.Bonus9Type; currentBonusValue = equippedItem.Bonus9; break;
                        case 9: currentBonusType = equippedItem.Bonus10Type; currentBonusValue = equippedItem.Bonus10; break;
                    }
                    
                    if (currentBonusType != 0 && currentBonusValue > 0)
                    {
                        // Check if this bonus exists on the new item
                        bool existsOnNewItem = false;
                        int newValue = 0;
                        
                        for (int j = 0; j < 10; j++)
                        {
                            int checkType = 0;
                            int checkValue = 0;
                            
                            switch (j)
                            {
                                case 0: checkType = item.Bonus1Type; checkValue = item.Bonus1; break;
                                case 1: checkType = item.Bonus2Type; checkValue = item.Bonus2; break;
                                case 2: checkType = item.Bonus3Type; checkValue = item.Bonus3; break;
                                case 3: checkType = item.Bonus4Type; checkValue = item.Bonus4; break;
                                case 4: checkType = item.Bonus5Type; checkValue = item.Bonus5; break;
                                case 5: checkType = item.Bonus6Type; checkValue = item.Bonus6; break;
                                case 6: checkType = item.Bonus7Type; checkValue = item.Bonus7; break;
                                case 7: checkType = item.Bonus8Type; checkValue = item.Bonus8; break;
                                case 8: checkType = item.Bonus9Type; checkValue = item.Bonus9; break;
                                case 9: checkType = item.Bonus10Type; checkValue = item.Bonus10; break;
                            }
                            
                            if (checkType == currentBonusType)
                            {
                                existsOnNewItem = true;
                                newValue = checkValue;
                                break;
                            }
                        }
                        
                        // If the bonus doesn't exist on the new item or has a lower value
                        if (!existsOnNewItem)
                        {
                            string bonusName = SkillBase.GetPropertyName((eProperty)currentBonusType);
                            lostStats.AppendLine($"{bonusName}: -{currentBonusValue}pts");
                            hasLostStats = true;
                        }
                        else if (newValue < currentBonusValue)
                        {
                            string bonusName = SkillBase.GetPropertyName((eProperty)currentBonusType);
                            lostStats.AppendLine($"{bonusName}: -{(currentBonusValue - newValue)}pts");
                            hasLostStats = true;
                        }
                    }
                }
            }
            
            // Add the comparison to the delve info
            if (hasImprovement || hasLostStats)
            {
                delve.Add(" ");
                
                // Single header for the comparison section
                if (equippedItem != null)
                {
                    delve.Add($"--Compared to your equipped {equippedItem.Name}--");
                }
                else
                {
                    delve.Add("--Stats you will gain--");
                }
                
                // Create a combined dictionary for all categories
                Dictionary<string, List<string>> categories = new Dictionary<string, List<string>>();
                categories["Stats"] = new List<string>();
                categories["Resists"] = new List<string>();
                categories["Skills"] = new List<string>();
                categories["Other"] = new List<string>();
                
                // Process improvements
                if (hasImprovement)
                {
                    foreach (string line in comparison.ToString().Split('\n'))
                    {
                        if (string.IsNullOrEmpty(line))
                            continue;
                            
                        string trimmedLine = line.Trim();
                        string category = "Other";
                        
                        // Categorize the stat
                        if (trimmedLine.Contains("Strength") || 
                            trimmedLine.Contains("Dexterity") || 
                            trimmedLine.Contains("Constitution") || 
                            trimmedLine.Contains("Quickness") || 
                            trimmedLine.Contains("Intelligence") || 
                            trimmedLine.Contains("Piety") || 
                            trimmedLine.Contains("Empathy") || 
                            trimmedLine.Contains("Charisma") || 
                            trimmedLine.Contains("Acuity") || 
                            trimmedLine.Contains("Armor") || 
                            trimmedLine.Contains("AF") || 
                            trimmedLine.Contains("DPS") || 
                            trimmedLine.Contains("Power") || 
                            trimmedLine.Contains("Hit Points"))
                        {
                            category = "Stats";
                        }
                        else if (trimmedLine.Contains("Resist") || 
                                trimmedLine.Contains("Crush") || 
                                trimmedLine.Contains("Slash") || 
                                trimmedLine.Contains("Thrust") || 
                                trimmedLine.Contains("Heat") || 
                                trimmedLine.Contains("Cold") || 
                                trimmedLine.Contains("Matter") || 
                                trimmedLine.Contains("Body") || 
                                trimmedLine.Contains("Spirit") || 
                                trimmedLine.Contains("Energy"))
                        {
                            category = "Resists";
                        }
                        else if (trimmedLine.Contains("Skill") || 
                                trimmedLine.Contains("Axe") || 
                                trimmedLine.Contains("Sword") || 
                                trimmedLine.Contains("Hammer") || 
                                trimmedLine.Contains("Spear") || 
                                trimmedLine.Contains("Staff") || 
                                trimmedLine.Contains("Bow") || 
                                trimmedLine.Contains("Stealth") || 
                                trimmedLine.Contains("Shield") || 
                                trimmedLine.Contains("Parry") || 
                                trimmedLine.Contains("Evade"))
                        {
                            category = "Skills";
                        }
                        
                        categories[category].Add(trimmedLine);
                    }
                }
                
                // Process lost stats and add them to the same categories
                if (hasLostStats)
                {
                    foreach (string line in lostStats.ToString().Split('\n'))
                    {
                        if (string.IsNullOrEmpty(line))
                            continue;
                            
                        string trimmedLine = line.Trim();
                        string category = "Other";
                        
                        // Categorize the stat
                        if (trimmedLine.Contains("Strength") || 
                            trimmedLine.Contains("Dexterity") || 
                            trimmedLine.Contains("Constitution") || 
                            trimmedLine.Contains("Quickness") || 
                            trimmedLine.Contains("Intelligence") || 
                            trimmedLine.Contains("Piety") || 
                            trimmedLine.Contains("Empathy") || 
                            trimmedLine.Contains("Charisma") || 
                            trimmedLine.Contains("Acuity") || 
                            trimmedLine.Contains("Armor") || 
                            trimmedLine.Contains("AF") || 
                            trimmedLine.Contains("DPS") || 
                            trimmedLine.Contains("Power") || 
                            trimmedLine.Contains("Hit Points"))
                        {
                            category = "Stats";
                        }
                        else if (trimmedLine.Contains("Resist") || 
                                trimmedLine.Contains("Crush") || 
                                trimmedLine.Contains("Slash") || 
                                trimmedLine.Contains("Thrust") || 
                                trimmedLine.Contains("Heat") || 
                                trimmedLine.Contains("Cold") || 
                                trimmedLine.Contains("Matter") || 
                                trimmedLine.Contains("Body") || 
                                trimmedLine.Contains("Spirit") || 
                                trimmedLine.Contains("Energy"))
                        {
                            category = "Resists";
                        }
                        else if (trimmedLine.Contains("Skill") || 
                                trimmedLine.Contains("Axe") || 
                                trimmedLine.Contains("Sword") || 
                                trimmedLine.Contains("Hammer") || 
                                trimmedLine.Contains("Spear") || 
                                trimmedLine.Contains("Staff") || 
                                trimmedLine.Contains("Bow") || 
                                trimmedLine.Contains("Stealth") || 
                                trimmedLine.Contains("Shield") || 
                                trimmedLine.Contains("Parry") || 
                                trimmedLine.Contains("Evade"))
                        {
                            category = "Skills";
                        }
                        
                        categories[category].Add(trimmedLine);
                    }
                }
                
                // Display each category with both improvements and losses together
                foreach (var category in categories)
                {
                    if (category.Value.Count > 0)
                    {
                        delve.Add(category.Key + ":");
                        foreach (string line in category.Value)
                        {
                            delve.Add(line);
                        }
                        delve.Add(" ");
                    }
                }
            }
        }

        private MaxStatsIndexer m_MaxStatsIndexer = new MaxStatsIndexer();
        public override IPropertyIndexer ItemBonus
        {
            get
            {
                if ((BlackthornUtils.IsTest && this.Level == 50) || this is FakePlayer)
                {
                    return m_MaxStatsIndexer;
                }
                return base.ItemBonus;
            }
        }

        public void Advise(string msg)
        {
            Out.SendMessage(msg, eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
        }

        public override bool IsWithinRadius(GameObject obj, int radius)
        {
            if (this.TempProperties.GetProperty<bool>("IGNORE_IS_WITHIN_RADIUS"))
            {
                return true;
            }
            return base.IsWithinRadius(obj, radius);
        }
        /*
                public override long GetCurrentMoney()
                {
                    if (BlackthornUtils.IsTest && this.Level == 50)
                    {
                        return 100000000;
                    }
                    return base.GetCurrentMoney();
                }*/
        public override void Debug(string msg)
        {
            if (!IsTesting && Client.Account.Name != "gesh") return;
            base.Debug(msg);
        }

        //Info sent to the launcher
        public object GetBTPlayerInfo()
        {
            return new
            {
                level = Level,
                realm = (int)Realm,
                craftSkillType = (int)CraftingPrimarySkill,
                craftSkill = CraftingMgr.GetSkillFriendlyName(CraftingPrimarySkill),
                craftSkillValue = GetCraftingSkillValue(CraftingPrimarySkill),
                metalworking = GetCraftingSkillValue(eCraftingSkill.MetalWorking),
                clothworking = GetCraftingSkillValue(eCraftingSkill.ClothWorking),
                woodworking = GetCraftingSkillValue(eCraftingSkill.WoodWorking),
                craftSkills = CraftingSkills,
                zoneId = CurrentZone?.ID,
            };
        }

        static List<BTUIMapMarker> STATIC_MARKERS = new()
        {
            new BTUIMapMarker()
            {
                id = $"town_cotswold",
                name = $"Cotswold Village",
                type = EMapMarkerType.Town.GetStringValue(),
                x =10588,
                y = 28560,
                z = 2280,
                zoneId = 0,
                metadata = new
                {
                    townInfluence = 300
                }
            }
        };
        public List<BTUIMapMarker> GetMapMarkers()
        {
            List<BTUIMapMarker> markers = new List<BTUIMapMarker>();
            markers.AddRange(STATIC_MARKERS);

            // Data driven reward quests 
            lock (_dataQuestsLock)
            {
                //available quests, currently broken

                var questsWhichCanBeAccepted = GameObject.DQRewardCache.Where(A => A.EndTime.Year == 1 || DateTime.UtcNow < A.EndTime).ToList();
                Console.WriteLine($"GameObject.AllRewardQuests {GameObject.AllRewardQuests.Count}");
                foreach (DQRewardQ quest in GameObject.AllRewardQuests)
                {
                    /*
                    if (quest.CheckQuestQualification(this))
                    {
                        if (quest.StartObject == null)
                        {
                            quest.StartObject = WorldMgr.GetNPCByInternalID(quest.DBDataQuest.StartObjectID);
                        }
                        if (quest.StartObject == null)
                        {
                            log.Info($"quest.startObject still null? {quest.DBDataQuest.ID}, objId: {quest.DBDataQuest.StartObjectID}");
                            continue;
                        }
                        markers.Add(new BTUIMapMarker()
                        {
                            id = $"quest_{quest.ID}",
                            name = $"{quest.Name}",
                            type = EMapMarkerType.QuestAccept.GetStringValue(),
                            x = quest.StartObject.X - (quest.StartObject.CurrentZone.XOffset),
                            y = quest.StartObject.Y - (quest.StartObject.CurrentZone.YOffset),
                            z = quest.StartObject.Z,
                            zoneId = quest.StartObject.CurrentZone.ID
                        });
                        Console.WriteLine($"Quest to accept!");
                    }*/
                }
                //current quests
                foreach (var quest in QuestList.Keys.Where(a => a is DQRewardQ).Select(a =>  a as  DQRewardQ))
                {
                    Console.WriteLine($"woop quest");
                    if (quest.CurrentGoal == null)
                    {
                        log.Info($"Quest {quest.DBDataQuest.ID} has no currentgoal for player {Name}");
                        continue;
                    }

                    foreach (var step in quest.Goals)
                    {
                        foreach (var trigger in step.Triggers)
                        {

                        }
                    }
                    Console.WriteLine($"Quesat has {quest.CurrentGoal.Triggers.Count} triggers");
                    /*
                    foreach (Trigger trigger in quest.CurrentGoal.Triggers)
                    {
                        if (trigger.DBTrigger.Type == EPlayerAction.KillMob.GetStringValue())
                        {
                            string cacheKey = $"mapmarkers_{trigger.DBTrigger.Target}"; 
                            Console.WriteLine($"Cachekey {cacheKey}");
                            List<BTUIMapMarker> cachedMarkers = BTCache.Get<List<BTUIMapMarker>>(cacheKey);
                            if (cachedMarkers == null)
                            { 
                                var npcs = WorldMgr.GetNPCsByName(trigger.DBTrigger.Target);
                                List<BTUIMapMarker> npcMarkers = npcs.Select(npc => new BTUIMapMarker()
                                {
                                    id = $"quest_step_goal_{quest.CurrentGoal.DBStepID}",
                                    name = $"{quest.CurrentGoal.Description}",
                                    type = EMapMarkerType.QuestStepGoal.GetStringValue(),
                                    x = npc.X - (npc.CurrentZone.XOffset),
                                    y = npc.Y - (npc.CurrentZone.YOffset),
                                    z = npc.Z,
                                    zoneId = npc.CurrentZone.ID,
                                }).ToList();
                                BTCache.Set(cacheKey, () => npcMarkers, 600);
                                cachedMarkers = npcMarkers;

                            }
                            Console.WriteLine($"npcMarkers {cachedMarkers.Count} for {trigger.DBTrigger.Target}");
                            if (trigger.DBTrigger.Target == "rock imp")
                            {
                                foreach (var market in cachedMarkers)
                                {
                                    Console.WriteLine($"Markr {market.zoneId} - {market.x}, {market.y} id: {market.id}");
                                }
                            }
                            Console.WriteLine($"cachedMarkers {cachedMarkers.Count} for {quest.Name}");
                            markers.AddRange(cachedMarkers);
                        }

                    } */
                }
            }
            Console.WriteLine($"Got {markers.Count} markers");
            List<GameNPC> trash = new List<GameNPC>();
            foreach (GameNPC npc in GetNPCsInRadius(60000))
            {
                if (npc.Name.Contains("Glasan")) //npc.IsNamed || (markers.Count < 10 && !trash.Exists(b => b.GetDistanceTo(npc) < 5000)))
                {
                    Console.WriteLine($"MArker {npc.Name}");
                    if (markers.Count == 0)
                    {
                        Console.WriteLine($"test: {npc.CurrentZone.XOffset * npc.CurrentZone.Width}, npc.CurrentZone.XOffset: {npc.CurrentZone.XOffset}, width: {npc.CurrentZone.Width}");

                    } 
                    trash.Add(npc);

                    markers.Add(new BTUIMapMarker()
                    {
                        id = $"boss_{npc.InternalID}",
                        name = npc.Name,
                        type = EMapMarkerType.Boss.GetStringValue(),
                        x = npc.X - (npc.CurrentZone.XOffset),
                        y = npc.Y - (npc.CurrentZone.YOffset),
                        z = npc.Z,
                        zoneId = npc.CurrentZone.ID
                    });
                }
            }
         //   Console.WriteLine($"Marker at {markers[markers.Count - 1].x}, {markers[markers.Count - 1].y}, {markers[markers.Count - 1].z}");
            return markers;
        }

        public override bool MoveTo(ushort regionID, int x, int y, int z, ushort heading)
        {
            if (base.MoveTo(regionID, x, y, z, heading))
            {
                OnDoAction(EPlayerAction.ChangeRegion, new MoveToEventArgs(regionID, x, y, z, heading));
                return true;
            }
            return false;
        }

        // this is for the BT Launcher Map, this is updated every 2-3s by the launcher, then we check below if it has been updated in the last 5s, if so we send the players position to the launcher!
        public long LastTrackPositionChangeTime = 0;
        public void HandlePlayerPositionChange()
        {
            //Console.WriteLine($"HandlePlayerPositionChange {GameLoop.GameLoopTime}");
            if (GameLoop.GameLoopTime >= LastTrackPositionChangeTime - 5000)
            {
                List<BTUIMapMarker> markers = new List<BTUIMapMarker>();
                markers.Add(new BTUIMapMarker()
                {
                    id = $"main_player",
                    name = this.Name,
                    type = EMapMarkerType.MainPlayer.GetStringValue(),
                    x = X - (CurrentZone.XOffset),
                    y = Y - (CurrentZone.YOffset),
                    z = Z,
                    zoneId = CurrentZone.ID
                });

                WebSocket.SendUpdateMapObjects(markers);
                //Console.WriteLine($"Sending {markers.Count} dynamic markers");

            }
        }

        //public event EventHandler<CraftItemEventArgs> OnItemCrafted;
        public event EventHandler<SalvageEventArgs> OnItemSalvaged;
        public event EventHandler<ExecuteCommandEventArgs> OnUseCommand;
        public event EventHandler<EnhanceEventArgs> OnEnhanceItem;
        public event EventHandler<UseAbilityEventArgs> OnUseAbility;
        public event EventHandler<UseAbilityEventArgs> OnChooseCraftSkill;
        public event EventHandler<ItemAddedArgs> OnItemAdded;
        public event EventHandler<MoveToEventArgs> OnChangedRegion;
        public event EventHandler<InteractWithEventArgs> OnInteractWithNPC;
        public event EventHandler<EnemyKilledEventArgs> OnEnemyKilled;
        public event EventHandler<LevelUpEventArgs> OnLevelUpEvent;

        public void OnDoAction(EPlayerAction action, EventArgs eventArgs)
        {
            if (TriggerManager.Triggers == null) return;
           // Console.WriteLine($"Do action {action}");

            List<int> questIds = QuestList.Keys.Where(a => a is DQRewardQ).Select(a => (a as DQRewardQ).ID).ToList();

            // Using HashSet for better performance when adding items later
            HashSet<Trigger> triggers = new HashSet<Trigger>(TriggerManager.Triggers.Where(a => a.DBTrigger.Type == action.GetStringValue() &&
            (a.DBTrigger.OwnerType == "all_players")));
            //maybe dont recreate these lists every time..  
            foreach (var trigger in TriggerManager.Triggers.Where(a => a.DBTrigger.OwnerType == "quest_step" && a.DBTrigger.Type == action.GetStringValue()))
            {
               // Console.WriteLine($"Trigger {trigger.DBTrigger.OwnerID}");
                int triggerOwnerId = 0;
                if (int.TryParse(trigger.DBTrigger.OwnerID, out triggerOwnerId))
                {
                    triggers.Add(trigger);
                }
            }
            //Console.WriteLine($"{action.GetStringValue()} has {triggers.Count} triggers to doo");
            foreach (Trigger trigger in triggers)
            {
              //  if (trigger.DBTrigger.ObjectId != "455ba920-efa7-40e9-94ab-db7fc8eb9577") continue;
               trigger.TryTrigger(this, eventArgs); 
            }
            switch (action)
            {
                case EPlayerAction.SalvageItem:
                    OnItemSalvaged?.Invoke(this, eventArgs as SalvageEventArgs);
                    break;
                case EPlayerAction.UseCommand:
                    OnUseCommand?.Invoke(this, eventArgs as ExecuteCommandEventArgs);
                    break;
                case EPlayerAction.UseAbility:
                    OnUseAbility?.Invoke(this, eventArgs as UseAbilityEventArgs);
                    break;
                case EPlayerAction.ChooseCraftSkill:
                    OnChooseCraftSkill?.Invoke(this, eventArgs as UseAbilityEventArgs);
                    break;
                case EPlayerAction.ItemAdded:
                    OnItemAdded?.Invoke(this, eventArgs as ItemAddedArgs);
                    break;
                case EPlayerAction.ChangeRegion:
                    OnChangedRegion?.Invoke(this, eventArgs as MoveToEventArgs);
                    break;
                case EPlayerAction.EnhanceItem:
                    OnEnhanceItem?.Invoke(this, eventArgs as EnhanceEventArgs);
                    break;
                case EPlayerAction.InteractWithNPC:
                    OnInteractWithNPC?.Invoke(this, eventArgs as InteractWithEventArgs);
                    break;
                case EPlayerAction.KillMob:
                    OnEnemyKilled?.Invoke(this, eventArgs as EnemyKilledEventArgs);
                    break;
                case EPlayerAction.LevelUp:
                    OnLevelUpEvent?.Invoke(this, eventArgs as LevelUpEventArgs);
                    break;
            }
        }

        public override void UseSlot(int slot, int type)
        {
            base.UseSlot(slot, type);

            lock (Inventory.Lock)
            {
                DbInventoryItem useItem = Inventory.GetItem((eInventorySlot)slot);

                if (useItem != null)
                {
                    OnDoAction(EPlayerAction.UseItem, new UseItemEventArgs(useItem));
                }
            }
        }
        public override void Notify(DOLEvent e, object sender, EventArgs args)
        {
            base.Notify(e, sender, args);

            List<int> questIdsToGive = new();
            if (e.Name == PlayerInventoryEvent.ItemAdded.Name)
            {

                var rArgs = (ItemAddedArgs)args;
                if (rArgs.Item.PackageID == "trashloot")
                {
                   // questIdsToGive.Add(2);
                }
            }
            if (e.Name == GamePlayerEvent.SalvageItem.Name)
            {
                Console.WriteLine($"salvaged an item");

                //var rArgs = (sa)args;
                //todo: only add this quest (to enhance) if they have enough mats + primary craft
                //questIdsToGive.Add(3);
                
            }
            if (questIdsToGive.Count > 0)
            {
                var doneOrInProgressDbQuestIds = this.GetFinishedQuests().Where(a => a is DQRewardQ).Select(a => a as DQRewardQ).Select(a => a.DBDataQuest.ID).ToList();
                foreach (var quest in this.QuestList.Keys)
                {
                    if (quest is DQRewardQ rquest)
                    {
                        doneOrInProgressDbQuestIds.Add(rquest.DBDataQuest.ID);
                    }
                }
                foreach (var questId in questIdsToGive)
                {
                    if (doneOrInProgressDbQuestIds.Contains(questId))
                    {
                        Console.WriteLine($"Player already doing {questId}");

                    }
                    else
                    {
                        GiveQuest(questId);
                    }
                }
            }
        }

        public override void EnemyKilled(GameLiving enemy)
        {
            /*
            if (Group != null)
            {
                foreach (BTPlayer player in Group.GetPlayersInTheGroup())
                {
                    if (player == this)
                        continue;

                    
                    if (IsWithinRadius(player, WorldMgr.MAX_EXPFORKILL_DISTANCE) && enemy is GameNPC)
                    {
                        player.OnDoAction(EPlayerAction.KillMob, new EnemyKilledEventArgs(enemy));
                    }
                }
            } else if (enemy is GameNPC)
            {
                this.OnDoAction(EPlayerAction.KillMob, new EnemyKilledEventArgs(enemy));

            }*/

            if (enemy is GameNPC)
            {
                this.OnDoAction(EPlayerAction.KillMob, new EnemyKilledEventArgs(enemy));
            }
            base.EnemyKilled(enemy);
        }
        public void GiveQuest(int questId, bool isSilent = false)
        {
            DBRewardQuest dbQuest = GameObject.DQRewardCache.Where(a => a.ID == questId).FirstOrDefault();
            if (dbQuest == null)
            {
                log.Error($"Dynamic quests can't find questId: {questId}");
                return;
            }
            CharacterXRewardQuest charQuest = DQRewardQ.GetCharacterQuest(this, questId, true);
            List<DBRewardQuestStep> steps = GameObject.DQRewardStepsCache.Where(a => a.QuestID == questId).ToList();
            Console.WriteLine($"Accepted quest, has {steps.Count} steps for quest ID {questId}");
            DQRewardQ dq = new DQRewardQ(this, steps, null, dbQuest, charQuest);
            dq.Step = 1;
            this.AddQuest(dq);
            if (!isSilent)
            {
                this.Out.SendSoundEffect(7, 0, 0, 0, 0, 0);
                this.Out.SendMessage("You have acquired the quest: " + dq.Name, eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
            }
            

            this.WebSocket.SendRefetchQuests();
        }
        public override void Die(GameObject killer)
        {
            base.Die(killer);

            bool killedByPlayer = killer is GamePlayer || killer is GameSummonedPet;
            if (killedByPlayer || true)
            {
                foreach (DbInventoryItem item in this.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
                {
                    if (item.Id_nb.Contains("ethereal_orb_")) //lazy but screw it 
                    {
                        this.Out.SendMessage($"Your {item.Name} has fallen out of your inventory!", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);

                        this.Inventory.RemoveItem(item);


                        WorldInventoryItem loot = new WorldInventoryItem(item);
                        loot.X = X;
                        loot.Y = Y;
                        loot.Z = Z;
                        loot.Heading = Heading;
                        loot.CurrentRegion = CurrentRegion;
                        loot.Name = $"ethereal orbs";
                        (loot as WorldInventoryItem).Item.IsCrafted = false;
                        (loot as WorldInventoryItem).Item.Creator = Name;
                        if (((WorldInventoryItem)loot).Item.PackSize > 1 && ((WorldInventoryItem)loot).Item.MaxCount >= ((WorldInventoryItem)loot).Item.PackSize)
                        {
                            ((WorldInventoryItem)loot).Item.Count = ((WorldInventoryItem)loot).Item.PackSize;
                        }
                        loot.AddToWorld();

                    }
                }
            }
        }

        /// <summary>
        /// Reset the serialized spec to the default skill levels
        /// </summary>
        /// <param name="serializedSpec">The serializedSpec to set to default</param>
        /// <returns></returns>
        private string ResetSerializedSpec(string serializedSpec)
        {
            // Regex pattern to match the skill levels
            // Pattern machted sample: Light|<number>;Mana|<number>;Void|<number>
            string pattern = @"(?<=[|])\d+";

            // Replace all skill levels with 1
            return Regex.Replace(serializedSpec, pattern, "1");
        }

        protected override bool RespecAllLines()
        {
            bool ok = base.RespecAllLines();

            foreach (DBSpec spec in Specs)
            {
                spec.SerializedSpecs = DBCharacter.SerializedSpecs;
                spec.Dirty = true;
            }

            return ok;
        }

        public override void OnSkillTrained(Specialization skill)
        {
            base.OnSkillTrained(skill);

            if (Bolstered)
            {
                RefreshBolsterEffect(false);
            }
        }
        public void RefreshBolsterEffect(bool refreshNpcs = true)
        {
            switch (BolsterType)
            {
                case EBolsterType.Thidranki:
                    {
                        ECSGameEffect bolsterEffect = EffectListService.GetEffectOnTarget(this, eEffect.BGBolster);
                        if (bolsterEffect != null)
                            bolsterEffect.Stop();

                        IAbilityActionHandler handler = SkillBase.GetAbilityActionHandler("Blackthorn_Bolster");
                        if (handler != null)
                        {
                            handler.Execute(null, this);
                        }
                        if (refreshNpcs)
                        {
                            ClearUpdateCaches();
                        }
                    }
                    break;
                case EBolsterType.DownLevel:
                    {
                        StartDownLevelEffect();
                    }
                    break;
            }
        }

        public void StartDownLevelEffect()
        {
            ECSGameEffect bolsterEffect = EffectListService.GetEffectOnTarget(this, eEffect.DownLevel);
            if (bolsterEffect != null)
                bolsterEffect.Stop();

            IAbilityActionHandler handler = SkillBase.GetAbilityActionHandler(Abilities.Blackthorn_DownLevel);
            if (handler != null)
            {
                handler.Execute(null, this);
            }
            ClearUpdateCaches();
        }


        public override byte GetDisplayLevel(GamePlayer viewer)
        {
            if (viewer.Bolstered)
            {
                //Player lvltouse = 35, this level = 33
                //diff is 2
                /*
                int diff = (int)viewer.LevelToUse - (int)this.Level;
                int ret = (int)viewer.Level - diff;
                Console.WriteLine($"GamePlayer GetDisplayLevel {viewer.Name} - {Name} Diff is {diff}  lvl: {this.Level}  lvl:{viewer.LevelToUse} ret:{ret}");
                */

                if (viewer.Name == this.Name) base.GetDisplayLevel(viewer);
                return Math.Min((byte)50, viewer.Level);

                /*
                return base.GetDisplayLevel(viewer);
                return (byte)ret;*/
            }
            return base.GetDisplayLevel(viewer);
        }

        private ECSGameTimer m_LootObjectTimer;

        /// <summary>
        /// Get and set the LootObjectTimer
        /// </summary>
        public ECSGameTimer LootObjectTimer
        {
            get { return m_LootObjectTimer; }
            set { m_LootObjectTimer = value; }
        }
        public override void StartInterruptTimer(int duration, AttackData.eAttackType attackType, GameLiving attacker)
        {
            base.StartInterruptTimer(duration, attackType, attacker);
            if (LootObjectTimer != null)
            {
                LootObjectTimer.Stop();
                LootObjectTimer = null;
            }
        }

        public bool HasCompletedDQuest(DQRewardQ quest)
        {
            foreach (AbstractQuest q in this.GetFinishedQuests())
            {
                if (q is DQRewardQ && (q as DQRewardQ).ID == quest.ID)
                {
                    if (q.IsDoingQuest() || (q as DQRewardQ).Count >= quest.MaxQuestCount)
                    {
                        return false; // player has done this quest the max number of times
                    }
                }
            }
            return true;
        }
        public override ushort CurrentRegionID 
        { 
            get
            {
                return base.CurrentRegionID;
            }
            set 
            {
                if (value != base.CurrentRegionID)
                {
                    OnChangeRegion(value);
                }
                base.CurrentRegionID = value;
            }
        }

        public override int Health 
        { 
            get
            {
                if (IsSimulatedPlayer)
                {
                    return MaxHealth;
                }
                
                return base.Health;

            }
            set => base.Health = value; }

        public override int Mana 
        { 
            get
            {
                if (IsSimulatedPlayer)
                {
                    return 1000000;
                }
                return base.Mana;
            }
            set => base.Mana = value; 
        }
        public override Region CurrentRegion { 
            set {
                
                if (value != null && value.ID != base.CurrentRegionID)
                {
                    OnChangeRegion(value.ID );
                }
                base.CurrentRegion = value;
            }
        }

        DBPlayerSettings m_settings;
        public DBPlayerSettings Settings
        {
            get
            {
                if (m_settings == null)
                {
                    m_settings = GameServer.Database.FindObjectByKey<DBPlayerSettings>(this.DBCharacter.ObjectId);
                }
                return m_settings;
            }
            set
            {
                m_settings = value;
            }
        }

        DBAccountSettings m_accountSettings;
        public DBAccountSettings AccountSettings
        {
            get
            {
                if (m_accountSettings == null && Client != null && Client.Account != null)
                {
                    m_accountSettings = GameServer.Database.FindObjectByKey<DBAccountSettings>(Client.Account.Name);
                    
                    // Create account settings if they don't exist
                    if (m_accountSettings == null)
                    {
                        m_accountSettings = new DBAccountSettings
                        {
                            AccountName = Client.Account.Name,
                            CreatedAt = DateTime.Now
                        };
                        GameServer.Database.AddObject(m_accountSettings);
                    }
                }
                return m_accountSettings;
            }
            set
            {
                m_accountSettings = value;
            }
        }

        private IList<DBSpec> _specs;
        public IList<DBSpec> Specs {
            get
            {
                if (_specs == null)
                {
                    _specs = GameServer.Database.SelectObjects<DBSpec>(DB.Column("DOLCharacters_ID").IsEqualTo(this.DBCharacter.ObjectId)).ToList() ?? [];

                    // Check if it's still null, then it's null in database.
                    // Then we have to create 2 initial specs
                    if (_specs.Count == 0)
                    {
                        // One with the current spec
                        var spec1 = new DBSpec
                        {
                            DOLCharacters_ID = this.DBCharacter.ObjectId,
                            SerializedSpecs = this.DBCharacter.SerializedSpecs,
                            Active = true,
                            SpecId = 1,
                        };

                        // And one without any points spent
                        string resetSerializedSpec = this.ResetSerializedSpec(this.DBCharacter.SerializedSpecs);
                        var spec2 = new DBSpec
                        {
                            DOLCharacters_ID = this.DBCharacter.ObjectId,
                            SerializedSpecs = resetSerializedSpec,
                            Active = false,
                            SpecId = 2,
                        };

                        _specs.Add(spec1);
                        _specs.Add(spec2);
                        GameServer.Database.AddObject(_specs);
                    }
                }

                return _specs;
            }
            set { _specs = value; }
        }

        public void GainRealmHonorPoints(int pts)
        {
            //Out.SendMessage($"You have gained {pts} realm honor points!", eChatType.CT_SpellExpires, eChatLoc.CL_ChatWindow);
            Settings.RealmHonorPoints += pts;
        }
        public void PurchaseSkill(RealmHonorSkill skill)
        {
            Console.WriteLine($"PurchaseSkill {skill.ToString()}");
            var existing = RealmHonorSkills.Where(a => a.Type == (int)skill.Type ).FirstOrDefault();
            if (existing == null)
            {
                existing = new DBCharacterXRealmHonorSkill()
                {
                    Character_ID = this.DBCharacter.ObjectId,
                    Type = (int)skill.Type,
                    Tier = 1
                };
                RealmHonorSkills.Add(existing);
                GameServer.Database.AddObject(existing);
            } else
            {
                existing.Tier += 1;
                GameServer.Database.SaveObject(existing);
            }
        }

        public override void SaveIntoDatabase()
        {
            base.SaveIntoDatabase();
            GameServer.Database.SaveObject(this.Settings);

            // Make sure spec stays in sync with current spec
            DBSpec currentSpec = this.Specs.Where(s => s.Active).FirstOrDefault();
            
            if (currentSpec != null)
            {
                currentSpec.SerializedSpecs = this.DBCharacter.SerializedSpecs;
                currentSpec.Dirty = true;
                GameServer.Database.SaveObject(this.Specs);
            }
        }

        //yesss lets write some lazy code
        bool receivedEntryMessage = false;
        public override bool AddToWorld()
        {
            if (base.AddToWorld())
            {
                var doneOrInProgressDbQuestIds = this.GetFinishedQuests().Where(a => a is DQRewardQ).Select(a => a as DQRewardQ).Select(a => a.DBDataQuest.ID).ToList();
                foreach (var quest in this.QuestList.Keys)
                {
                    if (quest is DQRewardQ rquest)
                    {
                        doneOrInProgressDbQuestIds.Add(rquest.DBDataQuest.ID);
                    }
                } 
                foreach (var questId in GetQuests.INTRODUCTION_QUEST_IDs)
                {
                    if (!doneOrInProgressDbQuestIds.Contains(questId))
                    {
                       // GiveQuest(questId);
                    }
                }

                if (Client.Account.PrivLevel >= (uint)ePrivLevel.GM || Client.Account.Name == "geshi")
                {

                    //this.TempProperties.SetProperty(GamePlayer.DEBUG_MODE_PROPERTY, true); //remove this to fix the GM bars getting wiped
                    this.IsAllowedToFly = true;
                    this.Out.SendDebugMode(true);
                }
                DBPlayerSettings settings = this.Settings;
                if (settings == null)
                {
                    GameServer.Database.AddObject(new DBPlayerSettings()
                    {
                        WorldCMMoney = 0,
                        PlayerID = this.DBCharacter.ObjectId,
                        Dirty = true
                    });
                }
                
                var participant = FrontierCashoutService.GetParticipant(this.Name);
                if (participant != null)
                {
                    this.FrontierParticipant = participant;
                }

                if (!receivedEntryMessage)
                {
                    receivedEntryMessage = true;
                    Out.SendMessage($"Welcome to the final Blackthorn Alpha Phase!!", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    Out.SendMessage($"Players who earn Realm Rank 5L1 during this test will be awarded a unique title on their account.", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    Out.SendMessage($"How to start?", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    Out.SendMessage($"The Master Trainers in Costwold, Mularn & Mag Mell will boost your character to level 50 and RR5L0.\nYou will gain free RoG armor with procs, along with 10.000 BPs and 10 platinum.\nFree Barrels can be found on the Bounty Point Merchants.", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);

                    Out.SendMessage($"What to test?\n1. Class mechanics and Realm Abilities\n2. Dynamic Styles and Castsequencing\n3. Active Frontiers System\n4. RvR Participation System\n5. Auto Grouping System\n6. Patterns, Procs, Charges, Buff Barrels & Crafting\n7. Frontiers Milegate and Terrain changes (Pennine & Jamtland)\n8. Keeps & Relics", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);

                    Out.SendMessage($"For more details , please visit https://www.blackthorn-daoc.com/wiki", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    Out.SendMessage($"We hope you enjoy your time on Blackthorn!", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    Out.SendMessage($"Patch: 1st March 2025:", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    Out.SendMessage($"Fixed issue with loot dropping from other realms", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    Out.SendMessage($"Fixed many different issues with quests, please read more in Discord.", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    string accountVersion = Launcher.GetAccountVersion(Client.Account.Name);

                    string latestLauncher = Launcher.GetLatestLauncherVersion().Result; 
                  //  Out.SendMessage($"Latest launcher version: {latestLauncher}", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);

                    if (latestLauncher != accountVersion)
                    {
                        Out.SendMessage($"You are using an old version of the Blackthorn Launcher, please head to https://blackthorn-daoc.com/launcher to download the latest version ({latestLauncher}). You are currently using ({accountVersion})", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                        Out.SendMessage($"You are using an old version of the Blackthorn Launcher, please head to https://blackthorn-daoc.com/launcher to download the latest version ({latestLauncher}). You are currently using ({accountVersion})", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                        Out.SendMessage($"You are using an old version of the Blackthorn Launcher, please head to https://blackthorn-daoc.com/launcher to download the latest version ({latestLauncher}). You are currently using ({accountVersion})", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                    }
                    //Out.SendMessage($"Launcher Version: {accountVersion}", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
                }
                return true;
            }
            return false;
        }

        public override void GainExperience(GainedExperienceEventArgs arguments, bool notify = true)
        {
            base.GainExperience(arguments, notify);

            switch (arguments.XPSource)
            {
                case eXPSource.Enhancing:
                    Settings.EnhanceExpThisLevel += arguments.ExpTotal;
                    break;
                case eXPSource.Crafting:
                    Settings.CraftExpThisLevel += arguments.ExpTotal;
                    break;
                case eXPSource.Exploration:
                    Settings.ExplorationExpThisLevel += arguments.ExpTotal;
                    break;
            }
        } 
        public override void OnRevive(DOLEvent e, object sender, EventArgs args)
        {
            base.OnRevive(e, sender, args);
            if (Bolstered)
            {
                IAbilityActionHandler handler = SkillBase.GetAbilityActionHandler("Blackthorn_Bolster");
                if (handler != null)
                {
                    handler.Execute(null, this);
                }
                ClearUpdateCaches();
            }
        }
        public override void OnLevelUp(int previouslevel)
        {
            base.OnLevelUp(previouslevel);

            OnDoAction(EPlayerAction.LevelUp, new LevelUpEventArgs(Level));

            if (Bolstered)
            {
                RefreshBolsterEffect();
                ClearUpdateCaches();
            }
            DBPlayerSettings settings = this.Settings;
            if (settings != null)
            {
                settings.EnhanceExpThisLevel = 0;
                settings.CraftExpThisLevel = 0;
                settings.ExplorationExpThisLevel = 0;
            } else
            {
                Console.WriteLine($"This shouldn't be hpapening");
                //Out.SendMessage($"Something went wrong regarding leveling up", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
            }

            foreach (GameNPC npc in GetNPCsInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                Out.SendNPCsQuestEffect(npc, npc.GetQuestIndicator(this));
            }

        }
        public override void Release(eReleaseType releaseCommand, bool forced)
        {
            base.Release(releaseCommand, forced);
            if (Bolstered)
            {
                IAbilityActionHandler handler = SkillBase.GetAbilityActionHandler("Blackthorn_Bolster");
                if (handler != null)
                {
                    handler.Execute(null, this);
                }
            }
        }

        public List<DBMacro> Macros = new List<DBMacro>();
        public List<Spell> SpellMacros = new List<Spell>();
        public MacroSpecialization MacroSpecialization = null;
        public List<DBCharacterXRealmHonorSkill> RealmHonorSkills = new List<DBCharacterXRealmHonorSkill>();
        public override void LoadFromDatabase(DataObject obj)
        {
            base.LoadFromDatabase(obj);

            Macros = GameServer.Database.SelectObjects<DBMacro>(DB.Column("PlayerID").IsEqualTo(ObjectId)).ToList();
            Console.WriteLine($"Loaded {Macros.Count} macros for {ObjectId}");
            LoadMacroData();

            RealmHonorSkills = GameServer.Database.SelectObjects<DBCharacterXRealmHonorSkill>(DB.Column("Character_ID").IsEqualTo(ObjectID)).ToList();

            ExploreList = GameServer.Database.SelectObjects<DBPlayerExplored>(DB.Column("PlayerID").IsEqualTo(this.DBCharacter.ObjectId)).Select(a => a.EntityID).ToList();

        }
        public int GetRealmHonorSkillTier(ERealmHonorSkills skill)
        {
            var realmHonorSkill = RealmHonorSkills.Where(a => a.Type == (int)skill).FirstOrDefault();
            if (realmHonorSkill == null) return 0;
            return realmHonorSkill.Tier;
        }
        public void LoadMacroData()
        {
            SpellMacros = new List<Spell>();
            foreach (var macro in Macros.OrderBy(a => a.CreationDate))
            {
                int tooltipId = Client.LastMacroToolTipID++;
                Console.WriteLine($"Adding macro id {macro.ObjectId} at {tooltipId}");
                Console.WriteLine($"Command is {macro.Command}");
                //MacroSpell spell = new MacroSpell(macro.Name, 100000 + tooltipId, (ushort)macro.Icon, 1 + SpellMacros.Count, tooltipId, eSpellType.Macro);
                MacroSpell spell = new MacroSpell(macro.Name, 100000 + SpellMacros.Count, (ushort)macro.Icon, 1 + SpellMacros.Count, tooltipId, eSpellType.Macro);
                spell.Macro = macro;
                SpellMacros.Add(spell);
            } 
            if (Macros.Count > 0)
            {
                MacroSpecialization = new MacroSpecialization("Macros", "Macros", 1);
            }

            Console.WriteLine($"Player loaded, has {Macros.Count} macros {SpellMacros.Count} SpellMacros");
        }
        public void AddMacroTemplate(DBMacroTemplate template)
        {

            DBMacro macro = new DBMacro()
            {
                ObjectId = System.Guid.NewGuid().ToString(),
                Name = template.Name,
                PlayerID = this.ObjectId,
                Command = template.Command,
                Icon = template.Icon,
                IconType = template.IconType,
                CreationDate = DateTime.UtcNow
            };
            GameServer.Database.AddObject(macro);

            macro.Dirty = true;
            this.Macros.Add(macro);

            this.LoadMacroData();
            this.Out.SendUpdatePlayerSkills(true);
        }
        public override IList<Specialization> GetSpecList()
        {
            var basebase = base.GetSpecList();
            if (MacroSpecialization != null)
            {
                //basebase.Add(MacroSpecialization);
            }
            return basebase;

        }
        public virtual void OnChangeRegion(ushort newRegionId)
        {
            if (newRegionId == 238)
            {/*
                IAbilityActionHandler handler = SkillBase.GetAbilityActionHandler("Blackthorn_Bolster");
                if (handler != null)
                {
                    handler.Execute(null, this);
                }
                RefreshWorld();*/


               
                foreach (ECSGameEffect effect in this.effectListComponent.GetAllEffects())
                {
                    if (effect is Blackthorn_BGBolsterECSEffect) continue;
                    effect.Stop();
                }
            }
            else
            {
                //Porting out of thid, remove all buffs
                if (CurrentRegionID == 238 && newRegionId != 238)
                {
                    foreach (ECSGameEffect effect in this.effectListComponent.GetAllEffects())
                    {
                        if (effect is Blackthorn_BGBolsterECSEffect) continue;
                        effect.Stop();
                    }

                    ECSGameEffect bolsterEffect = EffectListService.GetEffectOnTarget(this, eEffect.BGBolster);
                    if (bolsterEffect != null)
                        bolsterEffect.Stop();
                }
            }
        }

        public override List<Tuple<Skill, Skill>> GetAllUsableSkills(bool update = false)
        {
            var baseSkills = base.GetAllUsableSkills(update);
            return baseSkills;
        }

        public PlayerWebSocket WebSocket
        {
            get;
            set;
        }
        public List<string> ExploreList { get;   set; }
        public List<string> TeleportUnlockList { get;   set; }
        public List<string> TeleportUnlockListID { get;   set; }

        public override void OnProgressQuestStep(DQRewardQ quest, DQRQuestGoal step)
        {
            base.OnProgressQuestStep(quest, step);
            if (WebSocket != null)
            {
                Console.WriteLine($"Sending quest websocket update");
                WebSocket.SendUpdateQuestProgress(quest);
            }
        }
    }
    public sealed class MaxStatsIndexer : IPropertyIndexer
    {
        private readonly Dictionary<eProperty, int> m_propDict = new Dictionary<eProperty, int>()
        {
            { eProperty.Strength, 101 },
            { eProperty.Constitution, 101 },
            { eProperty.Dexterity, 101 },
            { eProperty.Quickness, 101 },
            { eProperty.Charisma, 101 },
            { eProperty.Intelligence, 101 },
            { eProperty.Empathy, 101 },
            { eProperty.Piety, 101 },


            { eProperty.MaxHealth, 500 },
            { eProperty.MaxMana, 500 },
            { eProperty.AllFocusLevels, 500 },
            { eProperty.AllSkills, 500 },

            { eProperty.Resist_Thrust, 50 },
            { eProperty.Resist_Crush, 50 },
            { eProperty.Resist_Slash, 50 },
            { eProperty.Resist_Heat, 50 },
            { eProperty.Resist_Cold, 50 },
            { eProperty.Resist_Matter, 50 },
            { eProperty.Resist_Energy, 50 },
            { eProperty.Resist_Spirit, 50 },
            { eProperty.Resist_Body, 50 },
        };

        public int this[int index]
        {
            get => m_propDict.TryGetValue((eProperty)index, out int val) ? val : 0;
            set
            {

            }
        }

        public int this[eProperty index]
        {
            get => this[(int)index];
            set
            {

            }
        }

        public void Clear() { }
    }
}
