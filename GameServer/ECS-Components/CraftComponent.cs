using System.Collections.Generic;
using System.Threading;

namespace DOL.GS
{
    public class CraftComponent : IServiceObject
    {
        public GamePlayer Owner { get; }
        public CraftAction CraftAction { get; set; }
        public EnhancementCraftAction EnhancementCraftAction { get; set; }
        public bool CraftState { get; set; }
        public ServiceObjectId ServiceObjectId { get; set; } = new(ServiceObjectType.CraftComponent);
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
            EnhancementCraftAction?.Tick();

            if (CraftAction == null && EnhancementCraftAction == null)
                ServiceObjectStore.Remove(this);
        }

        public void StartCraft(Recipe recipe, AbstractCraftingSkill skill, int craftingTime)
        {
            if (CraftAction == null)
            {
                CraftAction = new CraftAction(Owner, craftingTime, recipe, skill);
                ServiceObjectStore.Add(this);
            }
        }

        public void StopCraft()
        {
            CraftAction?.CleanupCraftAction();
        }
    }
}
