using System.Collections.Generic;
using System.Threading;

namespace DOL.GS
{
    public class CraftComponent : IServiceObject
    {
        public GamePlayer Owner { get; }
        public CraftAction CraftAction { get; set; }
        public object CustomCraftAction { get; set; } // For custom craft actions like CraftingStationAction

        public bool CraftState { get; set; }
        public ServiceObjectId ServiceObjectId { get; } = new(ServiceObjectType.CraftComponent);
        public List<Recipe> Recipes { get; } = new();
        private readonly Lock _recipesLock = new();

        public CraftComponent(GamePlayer owner)
        {
            Owner = owner;
        }

        public void AddRecipe(Recipe recipe)
        {
            lock (_recipesLock)
            {
                if (recipe == null)
                    return;

                if (Recipes.Contains(recipe))
                    return;

                Recipes.Add(recipe);
            }
        }

        public void RemoveRecipe(Recipe recipe)
        {
            lock (_recipesLock)
            {
                if (Recipes.Contains(recipe))
                    Recipes.Remove(recipe);
            }
        }

        public void Tick()
        {
            CraftAction?.Tick();
            
            // Handle custom craft actions
            if (CustomCraftAction is CraftingStationAction stationAction)
            {
                stationAction.Tick();
            }

            if (CraftAction == null && CustomCraftAction == null)
                ServiceObjectStore.Remove(this);
        }

        public void StartCraft(Recipe recipe, AbstractCraftingSkill skill, int craftingTime, int craftingTimeForExperience)
        {
            if (CraftAction == null)
            {
                CraftAction = new CraftAction(Owner, craftingTime, craftingTimeForExperience, recipe, skill);
                ServiceObjectStore.Add(this);
            }
        }

        public void StopCraft()
        {
            CraftAction?.CleanupCraftAction();
        }
    }
}
