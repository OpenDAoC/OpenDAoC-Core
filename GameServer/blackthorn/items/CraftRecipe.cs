using System;
using System.Collections.Generic;
using System.Reflection;
using DOL.Language;
using DOL.GS.PacketHandler;
using DOL.Database;
using log4net;

namespace DOL.GS
{
    /// <summary>
    /// A craft recipe item that can be used to craft items directly
    /// </summary>
    public class CraftRecipe : GameInventoryItem
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        /// <summary>
        /// The recipe ID that this item represents
        /// </summary>
        public ushort RecipeID { get; set; }

        public CraftRecipe() : base() { }
        public CraftRecipe(DbItemTemplate template) : base(template) 
        {
            // Try to parse RecipeID from the template's Extension field
            if (template.Extension != 0)
            {
                RecipeID = (ushort)template.Extension;
            }
        }
        public CraftRecipe(DbItemUnique template) : base(template) 
        {
            // Try to parse RecipeID from the template's Extension field
            if (template.Extension != 0)
            {
                RecipeID = (ushort)template.Extension;
            }
        }
        public CraftRecipe(DbInventoryItem item) : base(item)
        {
            OwnerID = item.OwnerID;
            ObjectId = item.ObjectId;
            
            // Try to parse RecipeID from the item's Extension field
            if (item.Extension != 0)
            {
                RecipeID = (ushort)item.Extension;
            }
        }

        /// <summary>
        /// Use this recipe to craft the item
        /// </summary>
        /// <param name="player">The player using the recipe</param>
        /// <returns>true if the recipe was used successfully</returns>
        public override bool Use(GamePlayer player)
        {
            if (player == null)
                return false;

            if (RecipeID == 0)
            {
                player.Out.SendMessage("This recipe appears to be corrupted and cannot be used.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            // Check if player is already crafting
            if (player.IsCrafting)
            {
                player.Out.SendMessage("You are already crafting something!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            // Get the recipe from the database
            var recipe = RecipeDB.FindBy(RecipeID);
            if (recipe == null)
            {
                player.Out.SendMessage("This recipe is no longer available.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                log.Warn($"Player {player.Name} tried to use CraftRecipe with invalid RecipeID {RecipeID}");
                return false;
            }

            // Check if the recipe product exists
            if (recipe.Product == null)
            {
                player.Out.SendMessage("The item this recipe creates is no longer available.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                log.Warn($"Player {player.Name} tried to use CraftRecipe {RecipeID} but product is null");
                return false;
            }

            // Store reference to this recipe for destruction after successful craft
            player.TempProperties.SetProperty("CRAFT_RECIPE_ITEM", this);

            // Start the crafting process
            try
            {
                player.CraftItem(RecipeID);
                
                // The recipe will be destroyed in the crafting success callback
                // See the CraftingSuccessCallback method below
                return true;
            }
            catch (Exception ex)
            {
                log.Error($"Error using CraftRecipe {RecipeID} for player {player.Name}: {ex.Message}");
                player.Out.SendMessage("An error occurred while trying to use this recipe.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.TempProperties.RemoveProperty("CRAFT_RECIPE_ITEM");
                return false;
            }
        }

        /// <summary>
        /// Called when crafting is successfully completed to destroy this recipe
        /// This should be called from the crafting system when an item is successfully crafted
        /// </summary>
        /// <param name="player">The player who completed crafting</param>
        public static void OnCraftingSuccess(GamePlayer player)
        {
            var recipeItem = player.TempProperties.GetProperty<CraftRecipe>("CRAFT_RECIPE_ITEM");
            if (recipeItem != null)
            {
                // Remove the recipe from inventory
                player.Inventory.RemoveItem(recipeItem);
                player.Out.SendMessage($"The {recipeItem.Name} crumbles to dust, its knowledge now made manifest.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                
                // Clean up the temp property
                player.TempProperties.RemoveProperty("CRAFT_RECIPE_ITEM");
                
                log.Info($"Destroyed CraftRecipe {recipeItem.RecipeID} for player {player.Name} after successful crafting");
            }
        }

        /// <summary>
        /// Called when crafting fails to clean up temp properties
        /// </summary>
        /// <param name="player">The player whose crafting failed</param>
        public static void OnCraftingFailure(GamePlayer player)
        {
            // Just clean up the temp property, don't destroy the recipe on failure
            player.TempProperties.RemoveProperty("CRAFT_RECIPE_ITEM");
        }

        /// <summary>
        /// Delve this recipe to show what it creates and requires
        /// </summary>
        /// <param name="delve">List to add delve information to</param>
        /// <param name="player">Player requesting the delve</param>
        public override void Delve(List<string> delve, GamePlayer player)
        {
            if (player == null)
                return;

            // Call base delve first for standard item information
            base.Delve(delve, player);

            if (RecipeID == 0)
            {
                delve.Add("This recipe appears to be corrupted.");
                return;
            }

            // Get the recipe from the database
            var recipe = RecipeDB.FindBy(RecipeID);
            if (recipe == null)
            {
                delve.Add("This recipe is no longer available.");
                return;
            }

            if (recipe.Product == null)
            {
                delve.Add("The item this recipe creates is no longer available.");
                return;
            }

            delve.Add(" ");
            delve.Add("--- Recipe Information ---");
            delve.Add($"Creates: {recipe.Product.Name}");
            
            if (recipe.Level > 0)
            {
                delve.Add($"Recipe Level: {recipe.Level}");
            }

            if (recipe.RequiredCraftingSkill != eCraftingSkill.NoCrafting)
            {
                delve.Add($"Required Skill: {recipe.RequiredCraftingSkill}");
            }

            if (recipe.Ingredients != null && recipe.Ingredients.Count > 0)
            {
                delve.Add(" ");
                delve.Add("Required Materials:");
                foreach (var ingredient in recipe.Ingredients)
                {
                    if (ingredient.Material != null)
                    {
                        string countText = ingredient.Count > 1 ? $" (x{ingredient.Count})" : "";
                        delve.Add($"  - {ingredient.Material.Name}{countText}");
                    }
                }
            }

            delve.Add(" ");
            delve.Add("Right-click to use this recipe.");
        }
    }
}
