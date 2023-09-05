using DOL.GS.Spells;

namespace DOL.GS;

public class GTAoEInterruptImmunityECSEffect : ECSImmunityEffect
{
    public GTAoEInterruptImmunityECSEffect(GameLiving owner, ISpellHandler handler, int duration, int pulseFreq, double effectiveness, ushort icon, bool cancelEffect = false) : base(owner, handler, duration, pulseFreq, effectiveness, icon, cancelEffect)
    {
    }

    protected GTAoEInterruptImmunityECSEffect(ECSGameEffectInitParams initParams) : base(initParams)
    {
    }
}