using DOL.Database;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DOL.GS
{
    public class BlackthornUtils
    {
        public static bool IsTest
        {
            get
            {
                return false;
            }
        }

        public static bool Debug { get; internal set; }

        /// <summary>
        /// Gets items that exist in the original merchant list but not in the dynamic list
        /// </summary>
        /// <param name="merchantNpc">The merchant NPC database object</param>
        /// <returns>List of missing item templates</returns>
        public static List<DbItemTemplate> GetMissingItemsFromMerchant(GameNPC merchantNpc)
        {
            var missingItems = new List<DbItemTemplate>();
            /*
            try
            {
                if (merchantNpc == null || string.IsNullOrEmpty(merchantNpc.ItemsListTemplateID) || string.IsNullOrEmpty(merchantNpc.ObjectId))
                    return missingItems;

                string originalListID = merchantNpc.ItemsListTemplateID;
                string dynamicListID = merchantNpc.InternalID + "_dynamic";

                // Get all items from original merchant list via database
                var originalMerchantItems = GameServer.Database.SelectObjects<DbMerchantItem>(
                    DB.Column("ItemListID").IsEqualTo(originalListID));

                // Get all items from dynamic merchant list via database
                var dynamicMerchantItems = GameServer.Database.SelectObjects<DbMerchantItem>(
                    DB.Column("ItemListID").IsEqualTo(dynamicListID));

                // Create a set of dynamic item template IDs for quick lookup
                var dynamicItemIds = new HashSet<string>();
                foreach (var dynamicItem in dynamicMerchantItems)
                {
                    if (!string.IsNullOrEmpty(dynamicItem.ItemTemplateID))
                        dynamicItemIds.Add(dynamicItem.ItemTemplateID);
                }

                // Find items in original that are not in dynamic
                foreach (var originalItem in originalMerchantItems)
                {
                    if (!string.IsNullOrEmpty(originalItem.ItemTemplateID) && 
                        !dynamicItemIds.Contains(originalItem.ItemTemplateID))
                    {
                        // Get the item template from database
                        var itemTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>(originalItem.ItemTemplateID);
                        if (itemTemplate != null)
                        {
                            missingItems.Add(itemTemplate);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error getting missing items for merchant {merchantNpc?.Name}: {ex.Message}");
            }*/

            return missingItems;
        }
    }
}
