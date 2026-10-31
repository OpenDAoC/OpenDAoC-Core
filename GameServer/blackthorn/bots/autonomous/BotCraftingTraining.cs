using System.Collections.Generic;

namespace DOL.GS.Bots
{
    public sealed partial class BotEconomy
    {
        private readonly HashSet<(eCraftingSkill Skill, string Id)> _rejectedRecipes = new();
        public eCraftingSkill TrainingSkill { get; private set; }
        public int TrainingTarget { get; private set; }

        // Requirements use the same skill handler and cached templates as the native
        // combine. Preparing this small recipe does not query RecipeDB or ItemTemplate.
        internal bool EnsureRecipeSkills(BotCraftRecipe recipe)
        {
            Recipe native = recipe?.NativeRecipe(_catalogSkill);
            AbstractCraftingSkill handler = CraftingMgr.getSkillbyEnum(_catalogSkill);
            if (native == null || handler == null)
            {
                if (recipe != null) _rejectedRecipes.Add((_catalogSkill, recipe.id_nb));
                _batchRemaining = 0; _step = Step.SelectRecipe;
                return false;
            }
            if (!handler.TryGetMissingSecondarySkill(_bot, native, out eCraftingSkill skill, out int minimum, out _)) return true;
            TrainingSkill = skill;
            TrainingTarget = minimum;
            _batchRemaining = 0; _recipe = null; _step = Step.Recipes;
            Status = "training " + skill + " to " + minimum;
            return false;
        }

        private void FinishTraining()
        {
            TrainingSkill = eCraftingSkill.NoCrafting; TrainingTarget = 0;
            _batchRemaining = 0; _recipe = null; _step = Step.Recipes;
            Status = "secondary ready; returning to " + Profession;
        }
    }
}
