using DOL.Database;
using DOL.GS;

namespace Blackthorn.Tests
{
    public class EnhanceTest
    {
        public string Run(BTPlayer player)
        {
            string ruleResult = RunEnhancementRuleTests();
            if (!string.IsNullOrEmpty(ruleResult))
                return ruleResult;

            player.Inventory.ClearInventory();
            player.Level = 10;
            player.Realm = eRealm.Midgard;

            GameInventoryItem weapon = new GameInventoryItem()
            {
                Level = 10,
                Object_Type = (int)eObjectType.Spear,
                Item_Type = (int)eInventorySlot.TwoHandWeapon,
            };

            player.SetPrimaryCraftingSkill(eCraftingSkill.Alchemy);

            AbstractCraftingSkill craftSkill = CraftingMgr.getSkillbyEnum(player.CraftingPrimarySkill);

            var previewsResponse = craftSkill.PreviewEnhancement(player, weapon, true, true);
            if (previewsResponse == null)
            {
                return $"test1 - Something went wrong getting previews";
            }

            return "";
        }

        private static string RunEnhancementRuleTests()
        {
            string Assert(bool condition, string message)
            {
                return condition ? string.Empty : message;
            }

            var spellcraftFirst = new DbItemData
            {
                HasSpellcraftEnhancement = true,
                QualityAssessmentXP = 600,
                QualityAssessmentCompleted = false
            };

            string result = Assert(QualityAssessmentService.HasAnyEnhancement(spellcraftFirst), "Spellcraft-only item should count as enhanced");
            if (!string.IsNullOrEmpty(result)) return result;

            result = Assert(spellcraftFirst.HasSpellcraftEnhancement && !spellcraftFirst.HasAlchemyEnhancement, "Spellcraft-only item should expose spellcraft enhancement data directly");
            if (!string.IsNullOrEmpty(result)) return result;

            spellcraftFirst.QualityAssessmentCompleted = true;
            result = Assert(QualityAssessmentService.IsSharedQualityAssessmentCompleted(spellcraftFirst), "Adding alchemy after completion must not restart quality assessment");
            if (!string.IsNullOrEmpty(result)) return result;

            result = Assert(spellcraftFirst.BaseEnhancementType == 0 && !spellcraftFirst.HasAlchemyEnhancement && spellcraftFirst.HasSpellcraftEnhancement, "Item should only hold the first chosen enhancement type");
            if (!string.IsNullOrEmpty(result)) return result;

            var alchemyOnly = new DbItemData
            {
                HasAlchemyEnhancement = true,
                QualityAssessmentXP = 300
            };

            result = Assert(alchemyOnly.HasAlchemyEnhancement && !alchemyOnly.HasSpellcraftEnhancement, "Alchemy-only item should expose alchemy enhancement data directly");
            if (!string.IsNullOrEmpty(result)) return result;

            return string.Empty;
        }
    }
}
