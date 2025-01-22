using System;
using System.Collections.Generic;
using System.Linq;
using DOL.GS;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    public class AutoGroup : Group
    {
        public bool WantsStealthers = false;
        public bool WantsLowbies = false;
        public int DesiredGroupSize = 8;
        public bool WantsAutofill = false;

        public AutoGroup(GamePlayer leader) : base(leader)
        {
            if(leader.Level < 50)
                WantsLowbies = true;
            if(AutoGroupService.StealthClassIDs.Contains(leader.CharacterClass.ID))
                WantsStealthers = true;
            WantsAutofill = true;
        }

        public AutoGroup(GameLiving leader) : base(leader)
        {
            if(leader.Level < 50)
                WantsLowbies = true;
            if(leader is GamePlayer p && AutoGroupService.StealthClassIDs.Contains(p.CharacterClass.ID))
                WantsStealthers = true;
            WantsAutofill = true;
        }

        public bool NeedsSupport()
        {
            var supportCount = GetPlayersInTheGroup().Count(member => AutoGroupService.SupportClassIDs.Contains(member.CharacterClass.ID));
            int desiredCount = DesiredGroupSize <= 4 ? 1 : 2;
            return supportCount < desiredCount;
        }

        public bool NeedsSpeed()
        {
            return !GetPlayersInTheGroup().Any(member => AutoGroupService.PrimarySpeedClassIDs.Contains(member.CharacterClass.ID));
        }
        
        public bool NeedsStealth()
        {
            return WantsStealthers && GetPlayersInTheGroup().Count(member => AutoGroupService.StealthClassIDs.Contains(member.CharacterClass.ID)) < 2;
        }
    }
}