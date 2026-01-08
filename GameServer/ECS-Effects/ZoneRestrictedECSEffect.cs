using DOL.GS.PacketHandler;

namespace DOL.GS
{
    /// <summary>
    /// Stat buff effect that automatically disables in RvR zones
    /// </summary>
    public class ZoneRestrictedStatBuffECSEffect : StatBuffECSEffect
    {
        public ZoneRestrictedStatBuffECSEffect(in ECSGameEffectInitParams initParams) : base(initParams)
        {
            // Enable pulsing for zone checks if not already pulsing
            if (PulseFreq == 0)
            {
                PulseFreq = 1000;  // Check zone every second
                NextTick = StartTick + PulseFreq;
            }
        }

        public override void OnEffectPulse()
        {
            bool isInRvRZone = Owner?.CurrentZone?.IsRvR == true;

            if (IsActive && isInRvRZone)
            {
                Disable();
                if (OwnerPlayer != null)
                    OwnerPlayer.Out.SendMessage(
                        $"Your {Name} fades in this RvR zone.",
                        eChatType.CT_System,
                        eChatLoc.CL_SystemWindow);
            }
            else if (IsDisabled && !isInRvRZone)
            {
                Enable();
                if (OwnerPlayer != null)
                    OwnerPlayer.Out.SendMessage(
                        $"Your {Name} returns as you leave the RvR zone.",
                        eChatType.CT_System,
                        eChatLoc.CL_SystemWindow);
            }
        }
    }

    /// <summary>
    /// Damage add effect that automatically disables in RvR zones
    /// </summary>
    public class ZoneRestrictedDamageAddECSEffect : DamageAddECSEffect
    {
        public ZoneRestrictedDamageAddECSEffect(in ECSGameEffectInitParams initParams) : base(initParams)
        {
            if (PulseFreq == 0)
            {
                PulseFreq = 1000;
                NextTick = StartTick + PulseFreq;
            }
        }

        public override void OnEffectPulse()
        {
            bool isInRvRZone = Owner?.CurrentZone?.IsRvR == true;

            if (IsActive && isInRvRZone)
            {
                Disable();
                if (OwnerPlayer != null)
                    OwnerPlayer.Out.SendMessage($"Your {Name} fades in this RvR zone.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            else if (IsDisabled && !isInRvRZone)
            {
                Enable();
                if (OwnerPlayer != null)
                    OwnerPlayer.Out.SendMessage($"Your {Name} returns as you leave the RvR zone.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }
    }

    /// <summary>
    /// Damage shield effect that automatically disables in RvR zones
    /// </summary>
    public class ZoneRestrictedDamageShieldECSEffect : DamageShieldECSEffect
    {
        public ZoneRestrictedDamageShieldECSEffect(in ECSGameEffectInitParams initParams) : base(initParams)
        {
            if (PulseFreq == 0)
            {
                PulseFreq = 1000;
                NextTick = StartTick + PulseFreq;
            }
        }

        public override void OnEffectPulse()
        {
            bool isInRvRZone = Owner?.CurrentZone?.IsRvR == true;

            if (IsActive && isInRvRZone)
            {
                Disable();
                if (OwnerPlayer != null)
                    OwnerPlayer.Out.SendMessage($"Your {Name} fades in this RvR zone.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            else if (IsDisabled && !isInRvRZone)
            {
                Enable();
                if (OwnerPlayer != null)
                    OwnerPlayer.Out.SendMessage($"Your {Name} returns as you leave the RvR zone.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }
    }

    /// <summary>
    /// Proc effect that automatically disables in RvR zones
    /// </summary>
    public class ZoneRestrictedProcECSEffect : ProcECSGameEffect
    {
        public ZoneRestrictedProcECSEffect(in ECSGameEffectInitParams initParams) : base(initParams)
        {
            if (PulseFreq == 0)
            {
                PulseFreq = 1000;
                NextTick = StartTick + PulseFreq;
            }
        }

        public override void OnEffectPulse()
        {
            bool isInRvRZone = Owner?.CurrentZone?.IsRvR == true;

            if (IsActive && isInRvRZone)
            {
                Disable();
                if (OwnerPlayer != null)
                    OwnerPlayer.Out.SendMessage($"Your {Name} fades in this RvR zone.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
            else if (IsDisabled && !isInRvRZone)
            {
                Enable();
                if (OwnerPlayer != null)
                    OwnerPlayer.Out.SendMessage($"Your {Name} returns as you leave the RvR zone.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }
    }
}
