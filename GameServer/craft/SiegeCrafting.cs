using DOL.GS.PacketHandler;
using DOL.Language;

namespace DOL.GS
{
    public class SiegeCrafting : AbstractProfession
    {
        public SiegeCrafting() : base()
        {
            Icon = 0x03;
            Name = LanguageMgr.GetTranslation(ServerProperties.Properties.SERV_LANGUAGE, "Crafting.Name.Siegecraft");
            eSkill = eCraftingSkill.SiegeCrafting;
        }

        protected override string Profession => "CraftersProfession.Siegecrafter";

        public override void GainCraftingSkillPoints(GamePlayer player, Recipe recipe)
        {
            if (Util.Chance(CalculateChanceToGainPoint(player, recipe.Level)))
            {
                player.GainCraftingSkill(eCraftingSkill.SiegeCrafting, 1);
                
                // Check for extra craft points spell and grant bonus
                CheckForExtraCraftPointsSpell(player, eCraftingSkill.SiegeCrafting);
                
                player.Out.SendUpdateCraftingSkills();
            }
        }

        public override void BuildCraftedItem(GamePlayer player, Recipe recipe)
        {
            var product = recipe.Product;
            var objectType = (eObjectType)product.Object_Type;

			if (objectType is not (eObjectType.SiegeBalista
				or eObjectType.SiegeCatapult
				or eObjectType.SiegeCauldron
				or eObjectType.SiegeRam
				or eObjectType.SiegeTrebuchet
				or eObjectType.SiegePalintone))
            {
                base.BuildCraftedItem(player, recipe);
                return;
            }

            var blueprintItem = GameSiegeBlueprint.Create(objectType);

            if (!player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, blueprintItem))
            {
                player.Out.SendMessage("Your inventory is full!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            player.Out.SendMessage($"You crafted a {blueprintItem.Name}. Use it to place a build site.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }
}
