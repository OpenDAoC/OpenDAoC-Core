using DOL.GS.PacketHandler;

namespace DOL.GS
{
    public interface IZoneRestricted
    {
        void HandleZoneChange(Zone oldZone, Zone newZone)
        {
            bool isInRvR = newZone?.IsRvR == true;
            var effect = (ECSGameEffect)this;

            if (effect.IsActive && isInRvR)
            {
                effect.Disable();
                if (effect.OwnerPlayer != null)
                    effect.OwnerPlayer.Out.SendMessage($"Your {effect.Name} fades in this RvR zone.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            else if (effect.IsDisabled && !isInRvR)
            {
                effect.Enable();
                if (effect.OwnerPlayer != null)
                    effect.OwnerPlayer.Out.SendMessage($"Your {effect.Name} returns as you leave the RvR zone.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }
    }

    public class ZoneRestrictedStatBuffECSEffect : StatBuffECSEffect, IZoneRestricted
    {
        public ZoneRestrictedStatBuffECSEffect(in ECSGameEffectInitParams initParams) : base(initParams) { }

        public override void OnStartEffect()
        {
            base.OnStartEffect();
            if (Owner?.CurrentZone?.IsRvR == true)
                Disable();
        }
    }

    public class ZoneRestrictedDamageAddECSEffect : DamageAddECSEffect, IZoneRestricted
    {
        public ZoneRestrictedDamageAddECSEffect(in ECSGameEffectInitParams initParams) : base(initParams) { }

        public override void OnStartEffect()
        {
            base.OnStartEffect();
            if (Owner?.CurrentZone?.IsRvR == true)
                Disable();
        }
    }

    public class ZoneRestrictedDamageShieldECSEffect : DamageShieldECSEffect, IZoneRestricted
    {
        public ZoneRestrictedDamageShieldECSEffect(in ECSGameEffectInitParams initParams) : base(initParams) { }

        public override void OnStartEffect()
        {
            base.OnStartEffect();
            if (Owner?.CurrentZone?.IsRvR == true)
                Disable();
        }
    }

    public class ZoneRestrictedProcECSEffect : ProcECSGameEffect, IZoneRestricted
    {
        public ZoneRestrictedProcECSEffect(in ECSGameEffectInitParams initParams) : base(initParams) { }

        public override void OnStartEffect()
        {
            base.OnStartEffect();
            if (Owner?.CurrentZone?.IsRvR == true)
                Disable();
        }
    }
}
