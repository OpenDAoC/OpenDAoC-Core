using DOL.GS.Spells;

namespace DOL.GS;

public class GTAoEInterruptImmunityECSEffect : ECSImmunityEffect
{
    public GTAoEInterruptImmunityECSEffect(in ECSGameEffectInitParams initParams, int pulseFreq) : base(initParams, pulseFreq)
    {
    }
}