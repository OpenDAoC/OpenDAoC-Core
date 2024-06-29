using DOL.GS;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Blackthorn.Tests
{
    public class EnhanceTest
    {
        public string Run(BTPlayer player)
        {
            player.Inventory.ClearInventory();
            player.Level = 10;
            player.Realm = eRealm.Midgard;



            GameInventoryItem weapon = new GameInventoryItem()
            {
                Level = 10,
                Object_Type = (int)eObjectType.Spear,
                Item_Type = (int)eInventorySlot.TwoHandWeapon,
            };

            player.CraftingPrimarySkill = eCraftingSkill.Alchemy;

            AbstractCraftingSkill craftSkill = CraftingMgr.getSkillbyEnum(player.CraftingPrimarySkill);

            var previewsResponse = craftSkill.PreviewEnhancement(player, weapon, true, true);
            if (previewsResponse == null)
            {
                return $"test1 - Something went wrong getting previews";
            }
            if (previewsResponse.Previews.Count <= 1)
            {
                return $"test1 - not enough previews generated";
            }
            AlchemyEnhancementResult response = craftSkill.HandleEnhancement(player, weapon, EnhancementManager.GetSecondaries(player.CraftingPrimarySkill), "arcanite_metal_bars") as AlchemyEnhancementResult;
            if (response == null)
            {
                return $"test1 - Something went wrong enhancing item";
            }
            if (string.IsNullOrEmpty(response.procType))
            {
                return $"AlchemyTest failed - no procType";
            }
          
            return "";
        }
    }
}
