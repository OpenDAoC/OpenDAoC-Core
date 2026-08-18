using System;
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

            IsActivePortalGuard = FrontierPortalService.IsPortalGuardActiveZone(zoneId, Body.Realm);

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
