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
    public class EnhancementError_NotMainCraft : EnhancementError
    {
        public EnhancementError_NotMainCraft(eCraftingSkill craftSkill)
        {
            this.m_error = $"Only a crafter whose main craft is {CraftingMgr.GetSkillFriendlyName(craftSkill)} can add this enhancement.";
        }
    }
    public enum eEnhancementError : int
    {
        [StringValue("This item already has a proc, so it can't take an Alchemy enhancement.")]
        AlreadyHasProc = 6,

        [StringValue("This item already has that enhancement. Each item takes one of each kind.")]
        AlreadyEnhanced = 8,

        [StringValue("This item can not be enhanced!")]
        CanNotBeEnhanced = 9,

        [StringValue("This item is too high level to enhance.")]
        ItemTooHighLevel = 10,

        [StringValue("This is unsupported!")]
        Unsupported = 16
    }
}
