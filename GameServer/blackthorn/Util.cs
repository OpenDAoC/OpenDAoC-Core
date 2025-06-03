using DOL.GS;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using DOL.Database;

namespace DOL.GS
{
    public static class BTUtils
    {
        /// <summary>
        /// Will get the string value for a given enums value, this will
        /// only work if you assign the StringValue attribute to
        /// the items in your enum.
        /// </summary>
        /// <param name="value"></param>
        /// <returns></returns>
        public static string GetStringValue(this Enum value)
        {
            // Get the type
            Type type = value.GetType();

            // Get fieldinfo for this type
            FieldInfo fieldInfo = type.GetField(value.ToString());

            // Get the stringvalue attributes
            StringValueAttribute[] attribs = fieldInfo.GetCustomAttributes(
                typeof(StringValueAttribute), false) as StringValueAttribute[];

            // Return the first if there was a match.
            return attribs.Length > 0 ? attribs[0].StringValue : null;
        }


        public static EPlayerAction PlayerActionFromString(string actionStr)
        {
            foreach (var val in Enum.GetValues(typeof(EPlayerAction)))
            {
                EPlayerAction valAction = (EPlayerAction)val;
                if (valAction.GetStringValue() == actionStr)
                {
                    return valAction;
                }
            }
            return EPlayerAction.None;
        }
        public static ETriggerResult TriggerResultFromString(string actionStr)
        {
            foreach (var val in Enum.GetValues(typeof(ETriggerResult)))
            {
                ETriggerResult valAction = (ETriggerResult)val;
                if (valAction.GetStringValue() == actionStr)
                {
                    return valAction;
                }
            }
            return ETriggerResult.None;
        }

        public static ETriggerOwnerType TriggerOwnerTypeFromString(string str)
        {
            foreach (var val in Enum.GetValues(typeof(ETriggerOwnerType)))
            {
                ETriggerOwnerType valAction = (ETriggerOwnerType)val;
                if (valAction.GetStringValue() == str)
                {
                    return valAction;
                }
            }
            return ETriggerOwnerType.None;
        }

        /// <summary>
        /// Converts a region ID to its corresponding realm ID
        /// </summary>
        /// <param name="regionId">The region ID to convert</param>
        /// <returns>The realm ID (1=Albion, 2=Midgard, 3=Hibernia) or -1 if not found</returns>
        public static eRealm GetRealmFromRegionId(int regionId)
        {
            // Specific region mappings
            switch (regionId)
            {
                case 239:
                    return eRealm.Albion; // Albion
                case 240:
                    return eRealm.Midgard; // Midgard
                case 241:
                    return eRealm.Hibernia; // Hibernia
            }

            // Region ranges
            if (regionId >= 0 && regionId <= 29)
            {
                return eRealm.Albion; // Albion
            }

            if (regionId >= 100 && regionId <= 129)
            {
                return eRealm.Midgard; // Midgard
            }

            if (regionId >= 200 && regionId <= 225) // Fixed range from original JS which had a duplicate condition
            {
                return eRealm.Hibernia; // Hibernia
            }

            return eRealm.None; // Unknown realm
        }
        
        /// <summary>
        /// Creates a quest item with the specified model and name, and adds it to the database.
        /// The item is stackable and suitable for use in quests.
        /// </summary>
        /// <param name="model">The model ID for the item</param>
        /// <param name="name">The name of the item</param>
        /// <returns>The created item template</returns>
        public static DbItemTemplate CreateQuestItem(int model, string name)
        {
            // Generate a unique ID for the item based on name (lowercase, spaces replaced with underscores)
            string itemId = "quest_" + name.ToLower().Replace(" ", "_");
            
            // Check if item already exists in database
            DbItemTemplate existingItem = GameServer.Database.FindObjectByKey<DbItemTemplate>(itemId);
            if (existingItem != null)
            {
                return existingItem;
            }
            
            // Create a new item template
            DbItemTemplate item = new DbItemTemplate();
            item.AllowUpdate = true;
            
            // Set basic properties
            item.Id_nb = itemId;
            item.Name = name;
            item.Level = 1;
            
            // Set model
            item.Model = model;
            
            // Make it stackable (quest items are typically stackable)
            item.MaxCount = 100;
            
            // Set item type to generic item
            item.Object_Type = (int)eObjectType.GenericItem;
            item.Item_Type = (int)eInventorySlot.FirstBackpack;
            
            // Set other properties for a typical quest item
            item.Weight = 1;      // Light weight
            item.Quality = 100;    // Good quality
            item.Price = 0;        // No value (quest item)
            
            // Make it tradable, droppable, and pickable
            item.IsDropable = true;
            item.IsPickable = true;
            item.IsTradable = true;
            
            // Save to database
            GameServer.Database.AddObject(item);
            
            return item;
        }
    }
}
