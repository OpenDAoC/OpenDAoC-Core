using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DOL.GS
{
    public class EnhancementError
    {
        public string m_error;
        public EnhancementError()
        {
        }
        public EnhancementError(eEnhancementError type)
        {
            this.m_error = type.GetStringValue();
        }
        public string Error
        {
            get
            {
                return m_error;
            }
        }
    }
    public class EnhancementError_SkillTooLow : EnhancementError
    {
        public EnhancementError_SkillTooLow(int requiredCraft, eCraftingSkill craftSkill)
        {
            this.m_error = $"You need {requiredCraft} {CraftingMgr.GetSkillFriendlyName(craftSkill)} to enhance this item!";
        }
    }
    public class EnhancementError_ItemLevelTooHigh : EnhancementError
    {
        public EnhancementError_ItemLevelTooHigh(int requiredLevel)
        {
            this.m_error = $"You need to be level {requiredLevel} to enhance this item!";
        }
    }
    public enum eEnhancementError : int
    {
        [StringValue("None")]
        None = 0,


        [StringValue("This item is no longer yours!")]
        NoLongerYours = 1,

        [StringValue("This item is 10 levels too high for you to enhance!")]
        TooPowerful = 2,

        /*[StringValue("You are not trained to enhance this item!")]
        NotTrained  = 3,*/


        [StringValue("Something went wrong getting the salvage material!")]
        SalvageMaterialIssue = 4,

        [StringValue("You don't have the required materials!")]
        DoesNotHaveMaterials = 5,

        [StringValue("You can't do that. This item already has a proc!")]
        AlreadyHasProc = 6,

        [StringValue("Internal server error getting the proc spell")]
        ProcSpellMissing = 7,

        [StringValue("This item has already been enhanced to the maximum potential!")]
        AlreadyEnhanced = 8,

        [StringValue("This item can not be enhanced!")]
        CanNotBeEnhanced = 9,

        [StringValue("Items over Level 48 can not be enhanced!")]
        ItemTooHighLevel = 10,

        [StringValue("You need to be near the appropriate crafting station!")]
        NoCraftingStation = 11,

        [StringValue("You need {craftskillvalue} {craftskill} to enhance this item!")]
        SkillTooLow = 12,

        [StringValue("This item has already been enhanced!")]
        OneEnhancementPerItem = 13,
         

        [StringValue("This item has already received secondary enhancement!")]
        SecondaryAlreadyComplete = 15,
        [StringValue("This is unsupported!")]
        Unsupported = 16

    }
}
