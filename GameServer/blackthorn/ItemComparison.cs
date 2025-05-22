using System;
using System.Collections.Generic;
using System.Text;
using DOL.GS;
using DOL.Database;

namespace DOL.GS
{
    /// <summary>
    /// Handles comparison between items to show stat improvements and losses
    /// </summary>
    public static class ItemComparison
    {
        /// <summary>
        /// Compare an item with the currently equipped item of the same type and show the stats improvement
        /// </summary>
        /// <param name="player">The player to compare for</param>
        /// <param name="item">The item to compare</param>
        /// <param name="delve">The list to add comparison information to</param>
        public static void CompareWithEquippedItem(GamePlayer player, DbInventoryItem item, List<string> delve)
        {
            // Only compare equippable items
            if (item is GameInventoryItem gameItem && !gameItem.CanEquip(player))
                return;
                
            // Find the equipped item slot based on the item type
            eInventorySlot equippedSlot = GetEquippedSlotForItem(item);
            
            // If we couldn't determine the slot, return
            if (equippedSlot == eInventorySlot.Invalid)
                return;
                
            // Get the currently equipped item
            DbInventoryItem equippedItem = player.Inventory.GetItem(equippedSlot);
            
            // If it's the same item, return (no need to compare with itself)
            if (equippedItem != null && equippedItem.Id_nb == item.Id_nb)
                return;
                
            // Compare the items and build the comparison strings
            var (improvements, lostStats) = CompareItemStats(item, equippedItem);
            bool hasImprovement = improvements.Length > 0;
            bool hasLostStats = lostStats.Length > 0;
            
            // Add the comparison to the delve info
            if (hasImprovement || hasLostStats)
            {
                AddComparisonToDelve(delve, equippedItem, improvements, lostStats);
            }
        }

        /// <summary>
        /// Gets the appropriate inventory slot for the given item
        /// </summary>
        private static eInventorySlot GetEquippedSlotForItem(DbInventoryItem item)
        {
            // For weapons
            if (item.Object_Type >= (int)eObjectType.GenericWeapon && item.Object_Type <= (int)eObjectType._LastWeapon)
            {
                // Direct mapping for weapon slots
                if (item.Item_Type == (int)eInventorySlot.RightHandWeapon ||
                    item.Item_Type == (int)eInventorySlot.LeftHandWeapon ||
                    item.Item_Type == (int)eInventorySlot.TwoHandWeapon ||
                    item.Item_Type == (int)eInventorySlot.DistanceWeapon)
                {
                    return (eInventorySlot)item.Item_Type;
                }
            }
            // For armor
            else if (item.Object_Type >= (int)eObjectType.Cloth && item.Object_Type <= (int)eObjectType.Scale)
            {
                // Direct mapping for armor slots
                if (item.Item_Type == (int)eInventorySlot.HeadArmor ||
                    item.Item_Type == (int)eInventorySlot.HandsArmor ||
                    item.Item_Type == (int)eInventorySlot.FeetArmor ||
                    item.Item_Type == (int)eInventorySlot.TorsoArmor ||
                    item.Item_Type == (int)eInventorySlot.LegsArmor ||
                    item.Item_Type == (int)eInventorySlot.ArmsArmor)
                {
                    return (eInventorySlot)item.Item_Type;
                }
            }
            else if (item.Object_Type == (int)eObjectType.Shield)
            {
                return eInventorySlot.LeftHandWeapon;
            }
            // Direct mapping for other slots
            else if (item.Item_Type == (int)eInventorySlot.Cloak ||
                     item.Item_Type == (int)eInventorySlot.Jewelry ||
                     item.Item_Type == (int)eInventorySlot.Neck ||
                     item.Item_Type == (int)eInventorySlot.Waist ||
                     item.Item_Type == (int)eInventorySlot.LeftBracer ||
                     item.Item_Type == (int)eInventorySlot.RightBracer ||
                     item.Item_Type == (int)eInventorySlot.LeftRing ||
                     item.Item_Type == (int)eInventorySlot.RightRing)
            {
                return (eInventorySlot)item.Item_Type;
            }
            
            return eInventorySlot.Invalid;
        }

        /// <summary>
        /// Compares two items and returns the improvements and lost stats
        /// </summary>
        private static (StringBuilder improvements, StringBuilder lostStats) CompareItemStats(
            DbInventoryItem newItem, DbInventoryItem equippedItem)
        {
            StringBuilder improvements = new StringBuilder();
            StringBuilder lostStats = new StringBuilder();
            
            // Compare DPS/Armor factor
            CompareMainItemStat(newItem, equippedItem, improvements, lostStats);
            
            // Compare bonus stats
            if (equippedItem == null)
            {
                // Just show all bonus stats of the new item as improvements
                AddAllBonusStats(newItem, improvements);
            }
            else
            {
                // Compare bonus stats between the two items
                CompareBonusStats(newItem, equippedItem, improvements, lostStats);
            }
            
            return (improvements, lostStats);
        }

        /// <summary>
        /// Compares the main stat (DPS for weapons, Armor for armor) between two items
        /// </summary>
        private static void CompareMainItemStat(DbInventoryItem newItem, DbInventoryItem equippedItem, 
            StringBuilder improvements, StringBuilder lostStats)
        {
            // Compare DPS for weapons
            if (newItem.Object_Type >= (int)eObjectType.GenericWeapon && newItem.Object_Type <= (int)eObjectType._LastWeapon)
            {
                double currentDPS = equippedItem != null ? equippedItem.DPS_AF : 0;
                double newDPS = newItem.DPS_AF;
                
                if (equippedItem == null && newDPS > 0)
                {
                    improvements.AppendLine($"DPS: +{newDPS:F1}");
                }
                else if (newDPS > currentDPS)
                {
                    improvements.AppendLine($"DPS: +{(newDPS - currentDPS):F1}");
                }
                else if (equippedItem != null && newDPS < currentDPS)
                {
                    lostStats.AppendLine($"DPS: -{(currentDPS - newDPS):F1}");
                }
            }
            
            // Compare armor factor for armor
            if (newItem.Object_Type >= (int)eObjectType.Cloth && newItem.Object_Type <= (int)eObjectType.Scale)
            {
                double currentAF = equippedItem != null ? equippedItem.DPS_AF : 0;
                double newAF = newItem.DPS_AF;
                
                if (equippedItem == null && newAF > 0)
                {
                    improvements.AppendLine($"Armor: +{newAF:F1}");
                }
                else if (newAF > currentAF)
                {
                    improvements.AppendLine($"Armor: +{(newAF - currentAF):F1}");
                }
                else if (equippedItem != null && newAF < currentAF)
                {
                    lostStats.AppendLine($"Armor: -{(currentAF - newAF):F1}");
                }
            }
        }

        /// <summary>
        /// Adds all bonus stats from an item to the improvements StringBuilder
        /// </summary>
        private static void AddAllBonusStats(DbInventoryItem item, StringBuilder improvements)
        {
            for (int i = 1; i <= 10; i++)
            {
                int bonusType = GetBonusType(item, i);
                int bonusValue = GetBonusValue(item, i);
                
                if (bonusType != 0 && bonusValue > 0)
                {
                    string bonusName = SkillBase.GetPropertyName((eProperty)bonusType);
                    improvements.AppendLine($"{bonusName}: +{bonusValue}pts");
                }
            }
        }

        /// <summary>
        /// Compares bonus stats between two items
        /// </summary>
        private static void CompareBonusStats(DbInventoryItem newItem, DbInventoryItem equippedItem,
            StringBuilder improvements, StringBuilder lostStats)
        {
            // Create dictionaries to store all bonus types and values for both items
            var newItemBonuses = GetAllBonuses(newItem);
            var equippedItemBonuses = GetAllBonuses(equippedItem);
            
            // Find improvements
            foreach (var bonus in newItemBonuses)
            {
                int bonusType = bonus.Key;
                int newValue = bonus.Value;
                
                if (equippedItemBonuses.TryGetValue(bonusType, out int currentValue))
                {
                    // Bonus exists on both items, check if it's better
                    if (newValue > currentValue)
                    {
                        string bonusName = SkillBase.GetPropertyName((eProperty)bonusType);
                        improvements.AppendLine($"{bonusName}: +{(newValue - currentValue)}pts");
                    }
                }
                else
                {
                    // Bonus only exists on new item
                    string bonusName = SkillBase.GetPropertyName((eProperty)bonusType);
                    improvements.AppendLine($"{bonusName}: +{newValue}pts");
                }
            }
            
            // Find lost stats
            foreach (var bonus in equippedItemBonuses)
            {
                int bonusType = bonus.Key;
                int currentValue = bonus.Value;
                
                if (newItemBonuses.TryGetValue(bonusType, out int newValue))
                {
                    // Bonus exists on both items, check if it's worse
                    if (newValue < currentValue)
                    {
                        string bonusName = SkillBase.GetPropertyName((eProperty)bonusType);
                        lostStats.AppendLine($"{bonusName}: -{(currentValue - newValue)}pts");
                    }
                }
                else
                {
                    // Bonus only exists on equipped item
                    string bonusName = SkillBase.GetPropertyName((eProperty)bonusType);
                    lostStats.AppendLine($"{bonusName}: -{currentValue}pts");
                }
            }
        }

        /// <summary>
        /// Gets all bonuses from an item as a dictionary of bonus type to bonus value
        /// </summary>
        private static Dictionary<int, int> GetAllBonuses(DbInventoryItem item)
        {
            var bonuses = new Dictionary<int, int>();
            
            for (int i = 1; i <= 10; i++)
            {
                int bonusType = GetBonusType(item, i);
                int bonusValue = GetBonusValue(item, i);
                
                if (bonusType != 0 && bonusValue > 0)
                {
                    bonuses[bonusType] = bonusValue;
                }
            }
            
            return bonuses;
        }

        /// <summary>
        /// Gets the bonus type for the given bonus index
        /// </summary>
        private static int GetBonusType(DbInventoryItem item, int index)
        {
            return index switch
            {
                1 => item.Bonus1Type,
                2 => item.Bonus2Type,
                3 => item.Bonus3Type,
                4 => item.Bonus4Type,
                5 => item.Bonus5Type,
                6 => item.Bonus6Type,
                7 => item.Bonus7Type,
                8 => item.Bonus8Type,
                9 => item.Bonus9Type,
                10 => item.Bonus10Type,
                _ => 0
            };
        }

        /// <summary>
        /// Gets the bonus value for the given bonus index
        /// </summary>
        private static int GetBonusValue(DbInventoryItem item, int index)
        {
            return index switch
            {
                1 => item.Bonus1,
                2 => item.Bonus2,
                3 => item.Bonus3,
                4 => item.Bonus4,
                5 => item.Bonus5,
                6 => item.Bonus6,
                7 => item.Bonus7,
                8 => item.Bonus8,
                9 => item.Bonus9,
                10 => item.Bonus10,
                _ => 0
            };
        }

        /// <summary>
        /// Adds the comparison information to the delve list
        /// </summary>
        private static void AddComparisonToDelve(List<string> delve, DbInventoryItem equippedItem, 
            StringBuilder improvements, StringBuilder lostStats)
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
            Dictionary<string, List<string>> categories = new Dictionary<string, List<string>>
            {
                ["Stats"] = new List<string>(),
                ["Resists"] = new List<string>(),
                ["Skills"] = new List<string>(),
                ["Other"] = new List<string>()
            };
            
            // Process improvements
            CategorizeStats(improvements.ToString(), categories);
            
            // Process lost stats
            CategorizeStats(lostStats.ToString(), categories);
            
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

        /// <summary>
        /// Categorizes stats into the appropriate categories
        /// </summary>
        private static void CategorizeStats(string statsText, Dictionary<string, List<string>> categories)
        {
            foreach (string line in statsText.Split('\n'))
            {
                if (string.IsNullOrEmpty(line))
                    continue;
                    
                string trimmedLine = line.Trim();
                string category = DetermineCategory(trimmedLine);
                
                categories[category].Add(trimmedLine);
            }
        }

        /// <summary>
        /// Determines the category for a stat line
        /// </summary>
        private static string DetermineCategory(string statLine)
        {
            if (statLine.Contains("Strength") || 
                statLine.Contains("Dexterity") || 
                statLine.Contains("Constitution") || 
                statLine.Contains("Quickness") || 
                statLine.Contains("Intelligence") || 
                statLine.Contains("Piety") || 
                statLine.Contains("Empathy") || 
                statLine.Contains("Charisma") || 
                statLine.Contains("Acuity") || 
                statLine.Contains("Armor") || 
                statLine.Contains("AF") || 
                statLine.Contains("DPS") || 
                statLine.Contains("Power") || 
                statLine.Contains("Hit Points"))
            {
                return "Stats";
            }
            else if (statLine.Contains("Resist") || 
                    statLine.Contains("Crush") || 
                    statLine.Contains("Slash") || 
                    statLine.Contains("Thrust") || 
                    statLine.Contains("Heat") || 
                    statLine.Contains("Cold") || 
                    statLine.Contains("Matter") || 
                    statLine.Contains("Body") || 
                    statLine.Contains("Spirit") || 
                    statLine.Contains("Energy"))
            {
                return "Resists";
            }
            else if (statLine.Contains("Skill") || 
                    statLine.Contains("Axe") || 
                    statLine.Contains("Sword") || 
                    statLine.Contains("Hammer") || 
                    statLine.Contains("Spear") || 
                    statLine.Contains("Staff") || 
                    statLine.Contains("Bow") || 
                    statLine.Contains("Stealth") || 
                    statLine.Contains("Shield") || 
                    statLine.Contains("Parry") || 
                    statLine.Contains("Evade"))
            {
                return "Skills";
            }
            
            return "Other";
        }
    }
}
