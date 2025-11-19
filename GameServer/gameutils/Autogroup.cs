using System;
using System.Collections.Generic;
using System.Linq;
using DOL.GS;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    public enum eAutoGroupType
    {
        RvR,
        PvE,
        Thid,
        DragonRaid,
        DarknessFallsRaid
    }
    public class AutoGroup : Group
    {
        public bool WantsStealthers = false;
        public bool WantsLowbies = false;
        public int DesiredGroupSize = 8;
        public bool WantsAutofill = false;
        public eAutoGroupType GroupType = eAutoGroupType.RvR;

        public AutoGroup(GamePlayer leader, eAutoGroupType groupType = eAutoGroupType.RvR) : base(leader)
        {
            GroupType = groupType;
            if(groupType == eAutoGroupType.RvR && leader.Level < 50)
                WantsLowbies = true;
            if(AutoGroupService.StealthClassIDs.Contains(leader.CharacterClass.ID))
                WantsStealthers = true;
            WantsAutofill = true;
        }

        public AutoGroup(GameLiving leader, eAutoGroupType groupType = eAutoGroupType.RvR) : base(leader)
        {
            GroupType = groupType;
            if(groupType == eAutoGroupType.RvR && leader.Level < 50)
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

        public bool NeedsTank()
        {
            return !GetPlayersInTheGroup().Any(member => AutoGroupService.TankClassIDs.Contains(member.CharacterClass.ID));
        }

        public bool IsEligibleForGroup(GamePlayer player)
        {
            if (GroupType == eAutoGroupType.RvR)
            {
                return IsEligibleForRvR(player);
            }
            else if (GroupType == eAutoGroupType.Thid)
            {
                return IsEligibleForThid(player);
            }
            else if (GroupType == eAutoGroupType.DragonRaid)
            {
                return IsEligibleForDragonRaid(player);
            }
            else if (GroupType == eAutoGroupType.DarknessFallsRaid)
            {
                return IsEligibleForDarknessFallsRaid(player);
            }
            else
            {
                return IsEligibleForPvE(player);
            }
        }

        private bool IsEligibleForRvR(GamePlayer player)
        {
            // Check if player is below level 10
            if (player.Level < 10)
                return false;

            // Check if player is level 34 and under + has bolster buff OR level 35
            bool isThidranki = (player.Level <= 34 && HasBolsterBuff(player)) || player.Level == 35;
            bool isHighLevel = player.Level >= 36;

            // For Thidranki groups (leader level 35 or under with bolster)
            if (Leader != null && isThidranki)
            {
                return true;
            }

            // For high-level groups (leader level 36+)
            if (Leader != null && Leader.Level >= 36)
            {
                if (!isHighLevel)
                    return false;

                // Use existing flags for stealther and underlevel matching
                if (!WantsLowbies && player.Level < 50)
                    return false;

                return true;
            }

            return false;
        }

        private bool IsEligibleForPvE(GamePlayer player)
        {
            if (Leader == null)
                return false;

            // Group lower limit is leader's level minus 5
            int minLevel = Math.Max(1, Leader.Level - 5);

            // Check if player is willing to join any level group (intentional downleveling)
            bool playerWantsAnyLevel = player.TempProperties.GetProperty<bool>("pve_autogroup_anylevel", false);

            // Group upper limit is leader's level plus 5 (unless player opted into anylevel, then cap at 50)
            int maxLevel = playerWantsAnyLevel ? 50 : Leader.Level + 5;

            return player.Level >= minLevel && player.Level <= maxLevel;
        }

        private bool IsEligibleForThid(GamePlayer player)
        {
            // Check level range (10-35 inclusive)
            if (player.Level < 10 || player.Level > 35)
                return false;

            // Check realm rank restriction (must not be over 3L5, which is RealmLevel 35)
            if (player.RealmLevel > 35)
                return false;

            return true;
        }

        private bool HasBolsterBuff(GamePlayer player)
        {
            // Check if player has the Thidranki bolster buff
            return EffectListService.GetEffectOnTarget(player, eEffect.BGBolster) != null;
        }

        private bool IsEligibleForDragonRaid(GamePlayer player)
        {
            if (Leader == null)
                return false;

            // Dragon raids typically require level 50 players for optimal performance
            // Allow level 45+ to give some flexibility
            return player.Level >= 40;
        }

        private bool IsEligibleForDarknessFallsRaid(GamePlayer player)
        {
            if (Leader == null)
                return false;

            // Darkness Falls raids require similar level requirements to dragon raids
            // Level 40+ to allow for mid-level DF content
            return player.Level >= 40;
        }
    }
}