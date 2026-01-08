using DOL.GS.PacketHandler;

namespace DOL.GS
{
    /// <summary>
    /// Stat buff effect that automatically disables in RvR zones
    /// </summary>
    public class ZoneRestrictedStatBuffECSEffect : StatBuffECSEffect
    {
        public ZoneRestrictedStatBuffECSEffect(in ECSGameEffectInitParams initParams) : base(initParams) { }
    }

    /// <summary>
    /// Damage add effect that automatically disables in RvR zones
    /// </summary>
    public class ZoneRestrictedDamageAddECSEffect : DamageAddECSEffect
    {
        public ZoneRestrictedDamageAddECSEffect(in ECSGameEffectInitParams initParams) : base(initParams) { }
    }

    /// <summary>
    /// Damage shield effect that automatically disables in RvR zones
    /// </summary>
    public class ZoneRestrictedDamageShieldECSEffect : DamageShieldECSEffect
    {
        public ZoneRestrictedDamageShieldECSEffect(in ECSGameEffectInitParams initParams) : base(initParams) { }
    }

    /// <summary>
    /// Proc effect that automatically disables in RvR zones
    /// </summary>
    public class ZoneRestrictedProcECSEffect : ProcECSGameEffect
    {
        public ZoneRestrictedProcECSEffect(in ECSGameEffectInitParams initParams) : base(initParams) { }
    }
}
