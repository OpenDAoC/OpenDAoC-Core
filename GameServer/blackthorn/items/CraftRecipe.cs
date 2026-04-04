using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DOL.Language;
using DOL.GS.PacketHandler;
using DOL.Database;
using DOL.GS.SalvageCalc;
using log4net;
using System.Threading;

namespace DOL.GS
{
    /// <summary>
    /// A craft recipe item that can be used to craft items directly
    /// </summary>
    public class CraftRecipe : GameInventoryItem
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private const string RecipeTempProperty = "CRAFT_RECIPE_ITEM";
        private const int NormalDropChancePercent = 2;
        private const int NamedDropChancePercent = 5;
        private const int RecipeModel = 1317;
        private static readonly Lock CraftedItemsCacheLock = new();
        private static List<DbItemTemplate> AllRecipeMaterialisedItemsCache;
        private static readonly Lock DynamicRecipeCacheLock = new();
        private static readonly Dictionary<string, Recipe> DynamicRecipeCache = new(StringComparer.OrdinalIgnoreCase);

        public CraftRecipe() : base() { }
        public CraftRecipe(DbItemTemplate template) : base(template) { }
        public CraftRecipe(DbItemUnique template) : base(template) { }
        public CraftRecipe(DbInventoryItem item) : base(item)
        {
            OwnerID = item.OwnerID;
            ObjectId = item.ObjectId;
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

            // Check if player is already crafting
            if (player.IsCrafting)
            {
                player.Out.SendMessage("You are already crafting something!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            Recipe recipe = ResolveRecipeFromItem();
            if (recipe == null)
            {
                player.Out.SendMessage("This recipe is no longer available.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                log.Warn($"Player {player.Name} tried to use CraftRecipe with unresolved item id {Id_nb}");
                return false;
            }

            // Check if the recipe product exists
            if (recipe.Product == null)
            {
                player.Out.SendMessage("The item this recipe creates is no longer available.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                log.Warn($"Player {player.Name} tried to use CraftRecipe {Id_nb} but product is null");
                return false;
            }

            AbstractCraftingSkill skill = CraftingMgr.getSkillbyEnum(recipe.RequiredCraftingSkill);
            if (skill == null)
            {
                player.Out.SendMessage($"You do not have the ability to materialize this recipe... {recipe.RequiredCraftingSkill}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return false;
            }

            // Recipe materialization should always be a single craft and must not inherit /craft queue state.
            ClearCraftQueueState(player);

            // Store reference to this recipe for destruction after successful craft
            player.TempProperties.SetProperty(RecipeTempProperty, this);

            // Start the crafting process
            try
            {
                skill.CraftItem(player, recipe);

                if (!player.IsCrafting && IsMaterializationContext(player))
                {
                    // Craft was rejected by validations before a timer started.
                    player.TempProperties.RemoveProperty(RecipeTempProperty);
                    return false;
                }
                
                // The recipe will be destroyed in the crafting success callback
                // See the CraftingSuccessCallback method below
                return true;
            }
            catch (Exception ex)
            {
                log.Error($"Error using CraftRecipe {Id_nb} for player {player.Name}: {ex.Message}");
                player.Out.SendMessage("An error occurred while trying to use this recipe.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.TempProperties.RemoveProperty(RecipeTempProperty);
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
            var recipeItem = player.TempProperties.GetProperty<CraftRecipe>(RecipeTempProperty);
            if (recipeItem != null)
            {
                // Remove the recipe from inventory
                player.Inventory.RemoveItem(recipeItem);
                player.Out.SendMessage($"The {recipeItem.Name} crumbles to dust, its knowledge now made manifest.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                
                // Clean up the temp property
                player.TempProperties.RemoveProperty(RecipeTempProperty);
                
                log.Info($"Destroyed CraftRecipe {recipeItem.Id_nb} for player {player.Name} after successful crafting");
            }
        }

        /// <summary>
        /// Called when crafting fails to clean up temp properties
        /// </summary>
        /// <param name="player">The player whose crafting failed</param>
        public static void OnCraftingFailure(GamePlayer player)
        {
            // Just clean up the temp property, don't destroy the recipe on failure
            player.TempProperties.RemoveProperty(RecipeTempProperty);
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

            Recipe recipe = ResolveRecipeFromItem();
            if (recipe == null)
            {
                delve.Add("This recipe appears to be corrupted.");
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

        public static bool IsMaterializationContext(GamePlayer player)
        {
            return player?.TempProperties.GetProperty<CraftRecipe>(RecipeTempProperty) != null;
        }

        public static bool TryGetMaterializedProduct(DbInventoryItem item, out DbInventoryItem materializedItem)
        {
            materializedItem = null;
            if (item == null)
                return false;

            bool isRecipeItem = item is CraftRecipe
                || string.Equals(item.ClassType, typeof(CraftRecipe).FullName, StringComparison.Ordinal);

            if (!isRecipeItem)
                return false;

            string productId = GetProductIdFromRecipeItemId(item.Id_nb);
            if (string.IsNullOrEmpty(productId))
                return false;

            DbItemTemplate product = GameServer.Database.FindObjectByKey<DbItemTemplate>(productId);
            if (product == null)
                return false;

            materializedItem = new DbInventoryItem(product)
            {
                Count = item.Count,
                OwnerID = item.OwnerID,
                Realm = item.Realm,
                SlotPosition = item.SlotPosition
            };

            return true;
        }

        private static void ClearCraftQueueState(GamePlayer player)
        {
            if (player == null)
                return;

            player.TempProperties.RemoveProperty(CraftAction.CRAFT_QUEUE);
            player.TempProperties.RemoveProperty(CraftAction.CRAFT_QUEUE_LENGTH_PROPERTY);
            player.TempProperties.RemoveProperty(CraftAction.CRAFT_QUEUE_REMAINING_PROPERTY);
            player.TempProperties.RemoveProperty(CraftAction.CRAFT_QUEUE_AUTO_RETRY);
            player.TempProperties.RemoveProperty(CraftAction.CRAFT_QUEUE_DB_ITEMS);
        }

        public static bool CanPlayerMaterialize(GamePlayer player, Recipe recipe, out string failReason)
        {
            failReason = string.Empty;
            if (player == null || recipe == null)
            {
                failReason = "Invalid crafting state.";
                return false;
            }

            int skillValue = player.GetCraftingSkillValue(recipe.RequiredCraftingSkill);
            bool isPrimaryCrafter = player.CraftingPrimarySkill == recipe.RequiredCraftingSkill;
            bool isLegendary = skillValue >= 1000;

            if (!isPrimaryCrafter && !isLegendary)
            {
                failReason = $"You must be join the order of {CraftingMgr.GetSkillFriendlyName(recipe.RequiredCraftingSkill)}s or be legendary in that skill to materialize this recipe.";
                return false;
            }

            // Items up to level 15 (300 craft equivalent) are exempt from minimum materialization skill.
            if (recipe.Level > 300)
            {
                int minimumSkill = (int)Math.Ceiling(recipe.Level * 0.75);
                if (skillValue < minimumSkill)
                {
                    failReason = $"Your {CraftingMgr.GetSkillFriendlyName(recipe.RequiredCraftingSkill)} skill is too low. Required: {minimumSkill}.";
                    return false;
                }
            }

            return true;
        }

        public static bool IsRecipeTooLowForSkillGain(GamePlayer player, Recipe recipe)
        {
            if (player == null || recipe == null)
                return true;

            int playerSkill = player.GetCraftingSkillValue(recipe.RequiredCraftingSkill);
            if (playerSkill <= 0)
                return true;

            int noGainThreshold = (int)Math.Floor(playerSkill * 0.75);
            return recipe.Level <= noGainThreshold;
        }

        public static int GetMaterializationSkillPointsReward(GamePlayer player, Recipe recipe)
        {
            const int minimumReward = 1;

            if (player == null || recipe == null)
                return minimumReward;

            int playerSkill = player.GetCraftingSkillValue(recipe.RequiredCraftingSkill);
            if (playerSkill <= 0)
                return minimumReward;

            int maximumReward = playerSkill > 500 ? 10 : 25;

            double difficultyRatio = Math.Min(1d, recipe.Level / (double)playerSkill);
            if (difficultyRatio <= 0.75d)
                return minimumReward;

            double progress = (difficultyRatio - 0.75d) / 0.25d;
            int scaledReward = minimumReward + (int)Math.Round((maximumReward - minimumReward) * progress * progress);
            return Math.Clamp(scaledReward, minimumReward, maximumReward);
        }

        public static void TryGenerateForKill(GameNPC killedNpc, GameObject killer)
        {
            BTPlayer player = ResolvePlayer(killer) as BTPlayer;
            if (player == null || killedNpc == null)
                return;

            int chance = killedNpc.IsNamed ? NamedDropChancePercent : NormalDropChancePercent;
            if (!Util.Chance(chance))
                return;

            Recipe selection = SelectRecipeForPlayer(player, killedNpc.Level);
            if (selection == null || selection.Product == null)
                return;

            GiveRecipeToPlayer(player, selection);
        }

        private static GamePlayer ResolvePlayer(GameObject killer)
        {
            if (killer is GamePlayer direct)
                return direct;

            if (killer is GameNPC npcKiller && npcKiller.Brain is DOL.AI.Brain.IControlledBrain controlledBrain)
                return controlledBrain.GetPlayerOwner();

            return null;
        }

        private enum RecipeArchetype
        {
            Melee,
            Hybrid,
            Caster
        }

        private static RecipeArchetype GetArchetype(GamePlayer player)
        {
            bool hasStyles = player.styleComponent?.HasStyles() == true;
            bool hasMagic = player.GetAllUsableListSpells().Any(entry => entry.Item2 != null && entry.Item2.Count > 0);

            if (hasStyles && !hasMagic)
                return RecipeArchetype.Melee;
            if (hasStyles && hasMagic)
                return RecipeArchetype.Hybrid;
            if (!hasStyles && hasMagic)
                return RecipeArchetype.Caster;

            // Fallback for edge cases.
            return RecipeArchetype.Hybrid;
        }

        public static Recipe SelectRecipeForPlayer(BTPlayer player, int mobLevel)
        {
            RecipeArchetype archetype = GetArchetype(player);

            var recipeMaterialisedItems = GetAllRecipeMaterialisedItemsCache();
            log.Info($"recipeMaterialisedItems {recipeMaterialisedItems.Count}");
            if (recipeMaterialisedItems.Count == 0)
                return null;

            List<(Recipe recipe, int score)> scored = new();
            foreach (DbItemTemplate materializedItem in recipeMaterialisedItems)
            {
                if (materializedItem.Level >= 49) continue;

                Recipe recipe = GetOrBuildRecipeForProduct(materializedItem.Id_nb);
                if (recipe?.Product == null)
                    continue;

                if (!BTUtils.IsItemGoodForPlayer(player, materializedItem))
                    continue;

                if (recipe.Product.Realm != 0 && recipe.Product.Realm != (int)player.Realm)
                    continue;

                if (!IsMaterializedItemUsableForPlayer(materializedItem, player, archetype))
                    continue;

                int score = ScoreRecipe(recipe, player, mobLevel, archetype);
                scored.Add((recipe, score));
            }

            if (scored.Count == 0)
                return null;

            // Keep some randomness while strongly preferring best matches.
            var top = scored.OrderBy(x => x.score).Take(10).ToList();
            return top[Util.Random(top.Count - 1)].recipe;
        }
        public static void SetCache(List<DbItemTemplate> cachedItems)
        {
            AllRecipeMaterialisedItemsCache = cachedItems;
        }

        private static List<DbItemTemplate> GetAllRecipeMaterialisedItemsCache()
        {
            return AllRecipeMaterialisedItemsCache;

        }
        private static bool IsMaterializedItemUsableForPlayer(DbItemTemplate item, GamePlayer player, RecipeArchetype archetype)
        {
            // Keep recipes close to player level so resulting items are usable.
            if (item.Level > player.Level + 5)
                return false;
            if (item.Level < player.Level - 1)
                return false;

            if (IsPotionRecipe(item))
                return IsPotionAllowedForArchetype(item, player, archetype);

            return true;
        }

        private static bool IsPotionRecipe(DbItemTemplate item)
        {
            return  (item.Object_Type == (int)eObjectType.Magical && item.Item_Type == (int)eInventorySlot.FirstBackpack);
        }

        private static bool IsPotionAllowedForArchetype(DbItemTemplate potion, GamePlayer player, RecipeArchetype archetype)
        {
            string spellType = string.Empty;
            int spellId = potion.SpellID;
            if (spellId > 0)
            {
                SpellLine line = SkillBase.GetSpellLine(GlobalSpellsLines.Potions_Effects);
                Spell spell = SkillBase.FindSpell(spellId, line);
                spellType = spell?.SpellType.ToString().ToLowerInvariant() ?? string.Empty;

                if (player.SubsistenceSpellIds.Contains(spellId))
                    spellType = "subsistence";
            }

            string name = (potion.Name ?? string.Empty).ToLowerInvariant();
            string descriptor = $"{spellType} {name}";

            // Shared allowed pools.
            bool isHealth = descriptor.Contains("heal") || descriptor.Contains("health");
            bool isPower = descriptor.Contains("power");
            bool isHealthRegen = descriptor.Contains("healthregen") || (descriptor.Contains("health") && descriptor.Contains("regen"));
            bool isPowerRegen = descriptor.Contains("powerregen") || (descriptor.Contains("power") && descriptor.Contains("regen"));
            bool isEnduRegen = descriptor.Contains("endurance") || descriptor.Contains("endu");
            bool isSpecAf = descriptor.Contains("armorfactor") || descriptor.Contains("af");
            bool isStrCon = descriptor.Contains("strengthconstitution") || descriptor.Contains("str/con");
            bool isDexQui = descriptor.Contains("dexterityquickness") || descriptor.Contains("dex/qui");
            bool isAcuity = descriptor.Contains("acuity");
            bool isSubsistence = descriptor.Contains("subsistence");

            if (archetype == RecipeArchetype.Melee)
                return isHealth || isHealthRegen || isEnduRegen || isSpecAf || isStrCon || isDexQui || isSubsistence;

            if (archetype == RecipeArchetype.Hybrid)
                return isHealth || isPower || isHealthRegen || isPowerRegen || isEnduRegen || isSpecAf || isSubsistence;

            // Caster
            return isHealth || isPower || isPowerRegen || isEnduRegen || isSpecAf || isDexQui || isAcuity || isSubsistence;
        }

        private static int ScoreRecipe(Recipe recipe, GamePlayer player, int mobLevel, RecipeArchetype archetype)
        {
            int score = 0;

            // Keep recipe product level close to target mob level and player level.
            score += Math.Abs(recipe.Product.Level - mobLevel) * 12;
            score += Math.Abs(recipe.Product.Level - player.Level) * 8;

            bool allYellowOrBetter = true;
            bool weakSlotMatch = false;
            bool isJewelry = IsJewelrySlot(recipe.Product.Item_Type);
            bool isWeapon = IsWeaponObjectType(recipe.Product.Object_Type);
            bool isArmor = IsArmorObjectType(recipe.Product.Object_Type);

            foreach (int slot in GetRelevantEquipSlots())
            {
                DbInventoryItem equipped = player.Inventory.GetItem((eInventorySlot)slot);
                if (equipped == null)
                {
                    allYellowOrBetter = false;
                    if (slot == recipe.Product.Item_Type)
                        weakSlotMatch = true;
                    continue;
                }

                ConColor con = ItemConColorGrid.GetItemConColor(player.LevelToUse, equipped.Level);
                if (con <= ConColor.BLUE || equipped.ConditionPercent < 70)
                {
                    allYellowOrBetter = false;
                    if (slot == recipe.Product.Item_Type)
                        weakSlotMatch = true;
                }
            }

            if (weakSlotMatch)
                score -= 180;

            // Gear over jewelry unless jewelry is explicitly weak/missing.
            if (isJewelry && !weakSlotMatch)
                score += 90;

            if (allYellowOrBetter)
            {
                if (archetype == RecipeArchetype.Melee)
                {
                    if (isWeapon) score -= 110;
                    if (isArmor) score += 20;
                }
                else if (archetype == RecipeArchetype.Caster)
                {
                    if (isArmor) score -= 110;
                    if (isWeapon) score += 25;
                }
            }

            // Favor broader category match.
            if (isWeapon || isArmor)
                score -= 30;

            return score;
        }

        private static IEnumerable<int> GetRelevantEquipSlots()
        {
            yield return (int)eInventorySlot.RightHandWeapon;
            yield return (int)eInventorySlot.LeftHandWeapon;
            yield return (int)eInventorySlot.TwoHandWeapon;
            yield return (int)eInventorySlot.DistanceWeapon;
            yield return (int)eInventorySlot.HeadArmor;
            yield return (int)eInventorySlot.HandsArmor;
            yield return (int)eInventorySlot.FeetArmor;
            yield return (int)eInventorySlot.TorsoArmor;
            yield return (int)eInventorySlot.LegsArmor;
            yield return (int)eInventorySlot.ArmsArmor;
            yield return (int)eInventorySlot.Cloak;
            yield return (int)eInventorySlot.Waist;
            yield return (int)eInventorySlot.Neck;
            yield return (int)eInventorySlot.LeftBracer;
            yield return (int)eInventorySlot.RightBracer;
            yield return (int)eInventorySlot.LeftRing;
            yield return (int)eInventorySlot.RightRing;
            yield return (int)eInventorySlot.Jewelry;
        }

        private static bool IsJewelrySlot(int itemType)
        {
            return itemType is (int)eInventorySlot.Jewelry
                or (int)eInventorySlot.Neck
                or (int)eInventorySlot.LeftBracer
                or (int)eInventorySlot.RightBracer
                or (int)eInventorySlot.LeftRing
                or (int)eInventorySlot.RightRing;
        }

        private static bool IsArmorObjectType(int objectType)
        {
            return objectType is (int)eObjectType.Cloth
                or (int)eObjectType.Leather
                or (int)eObjectType.Studded
                or (int)eObjectType.Reinforced
                or (int)eObjectType.Chain
                or (int)eObjectType.Scale
                or (int)eObjectType.Plate;
        }

        private static bool IsWeaponObjectType(int objectType)
        {
            return objectType is (int)eObjectType.Axe
                or (int)eObjectType.Blades
                or (int)eObjectType.Blunt
                or (int)eObjectType.CelticSpear
                or (int)eObjectType.CrushingWeapon
                or (int)eObjectType.Flexible
                or (int)eObjectType.Hammer
                or (int)eObjectType.HandToHand
                or (int)eObjectType.LargeWeapons
                or (int)eObjectType.LeftAxe
                or (int)eObjectType.Piercing
                or (int)eObjectType.PolearmWeapon
                or (int)eObjectType.Scythe
                or (int)eObjectType.Shield
                or (int)eObjectType.SlashingWeapon
                or (int)eObjectType.Spear
                or (int)eObjectType.Sword
                or (int)eObjectType.ThrustWeapon
                or (int)eObjectType.TwoHandedWeapon
                or (int)eObjectType.CompositeBow
                or (int)eObjectType.Crossbow
                or (int)eObjectType.Fired
                or (int)eObjectType.Instrument
                or (int)eObjectType.Longbow
                or (int)eObjectType.RecurveBow
                or (int)eObjectType.Staff;
        }

        public static void GiveRecipeToPlayer(GamePlayer player, Recipe recipe)
        {
            eInventorySlot slot = player.Inventory.FindFirstEmptySlot(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack);
            if (slot == eInventorySlot.Invalid)
            {
                player.Out.SendMessage("Your backpack is full, so the recipe could not be awarded.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            DbItemUnique template = new DbItemUnique
            {
                Id_nb = $"{recipe.Product.Id_nb}_recipe{DbItemUnique.UNIQUE_SEPARATOR}{Guid.NewGuid():N}",
                Name = $"Recipe: {recipe.Product.Name}",
                Description = $"A crafting recipe for {recipe.Product.Name}. Right-click to materialize it.",
                Level = Math.Max(1, recipe.Product.Level),
                Object_Type = (int)eObjectType.Magical,
                Item_Type = 0,
                Model = RecipeModel,
                Quality = 100,
                MaxCount = 1,
                PackSize = 1,
                IsDropable = true,
                IsPickable = true,
                IsTradable = true,
                ClassType = typeof(CraftRecipe).FullName,
                Realm = (int)player.Realm,
                Weight = 1,
                Price = 0,
                PackageID = "craft_recipes"
            };

            GameInventoryItem item = GameInventoryItem.Create(template);
            item.Count = 1;

            if (player.Inventory.AddItem(slot, item))
            {
                player.Out.SendMessage($"You found {item.Name}!", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                InventoryLogging.LogInventoryAction("(recipe drop)", player, eInventoryActionType.Other, item.Template, 1);
            }
        }

        private Recipe ResolveRecipeFromItem()
        {
            string productId = GetProductIdFromRecipeItemId(Id_nb);
            if (string.IsNullOrEmpty(productId))
                return null;

            return GetOrBuildRecipeForProduct(productId);
        }

        private static string GetProductIdFromRecipeItemId(string recipeItemId)
        {
            if (string.IsNullOrEmpty(recipeItemId))
                return string.Empty;

            string normalized = recipeItemId;
            int uniqueSeparatorIdx = normalized.IndexOf(DbItemUnique.UNIQUE_SEPARATOR, StringComparison.Ordinal);
            if (uniqueSeparatorIdx > 0)
                normalized = normalized.Substring(0, uniqueSeparatorIdx);

            if (!normalized.EndsWith("_recipe", StringComparison.OrdinalIgnoreCase))
                return string.Empty;

            return normalized.Substring(0, normalized.Length - "_recipe".Length);
        }

        private static Recipe GetOrBuildRecipeForProduct(string productId)
        {
            if (string.IsNullOrEmpty(productId))
                return null;

           // if (DynamicRecipeCache.TryGetValue(productId, out Recipe cached))
            //    return cached;

            lock (DynamicRecipeCacheLock)
            {
              //  if (DynamicRecipeCache.TryGetValue(productId, out cached))
                 //   return cached;


                DbItemTemplate product = GameServer.Database.FindObjectByKey<DbItemTemplate>(productId);
                if (product == null)
                    return null; 

                List<Ingredient> ingredients = new();

                Recipe recipe = new(product, ingredients, (eCraftingSkill)CraftingMgr.GetCraftingSkill(product.Object_Type), 1, true);
                DynamicRecipeCache[productId] = recipe;
                return recipe;
            }
        }
    }
}
