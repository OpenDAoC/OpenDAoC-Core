using System;
using System.Collections.Generic;
using DOL.GS;

namespace DOL.AI.Brain
{
    public class PortalGuardBrain : GuardBrain
    {
        private static readonly GameNPC.eFlags[] FlagsArray =
        {
            GameNPC.eFlags.PEACE,
            GameNPC.eFlags.CANTTARGET,
            GameNPC.eFlags.DONTSHOWNAME,
            GameNPC.eFlags.INVISIBLETOPLAYERS
        };

        private static readonly HashSet<int> HibPrimaryZones = new() { 171, 214 };
        private static readonly HashSet<int> HibSecondaryZones = new() { 172, 212 };
        private static readonly HashSet<int> MidPrimaryZones = new() { 115, 167 };
        private static readonly HashSet<int> MidSecondaryZones = new() { 113, 168 };
        private static readonly HashSet<int> AlbPrimaryZones = new() { 15, 178 };
        private static readonly HashSet<int> AlbSecondaryZones = new() { 14, 177 };

        public override void Think()
        {
            if (Body.InCombatInLast(30000)) return; //give them 30 seconds of grace time after combat
            HandleVisibilityChecks();
            base.Think();
        }

        public bool IsActivePortalGuard = true;

        private void HandleVisibilityChecks()
        {
            bool activityCache = IsActivePortalGuard;
            int zoneId = Body.CurrentZone.ID;

            switch (Body.Realm)
            {
                case eRealm.Hibernia:
                    IsActivePortalGuard = (HibPrimaryZones.Contains(zoneId) && FrontierPortalService.HibPrimaryActive) ||
                                          (HibSecondaryZones.Contains(zoneId) && FrontierPortalService.HibSecondaryActive && !FrontierPortalService.HibPrimaryActive);
                    break;
                case eRealm.Midgard:
                    IsActivePortalGuard = (MidPrimaryZones.Contains(zoneId) && FrontierPortalService.MidPrimaryActive) ||
                                          (MidSecondaryZones.Contains(zoneId) && FrontierPortalService.MidSecondaryActive && !FrontierPortalService.MidPrimaryActive);
                    break;
                case eRealm.Albion:
                    IsActivePortalGuard = (AlbPrimaryZones.Contains(zoneId) && FrontierPortalService.AlbPrimaryActive) ||
                                          (AlbSecondaryZones.Contains(zoneId) && FrontierPortalService.AlbSecondaryActive && !FrontierPortalService.AlbPrimaryActive);
                    break;
            }

            if (IsActivePortalGuard != activityCache)
            {
                foreach (var flag in FlagsArray)
                {
                    if (IsActivePortalGuard)
                        Body.Flags &= ~flag;
                    else
                        Body.Flags |= flag;
                }
            }
        }
    }
}