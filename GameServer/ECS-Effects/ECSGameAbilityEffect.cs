using System.Collections.Generic;
namespace DOL.GS
{
    /// <summary>
    /// Ability-Based Effect
    /// </summary>
    public class ECSGameAbilityEffect : ECSGameEffect, ITickPooledList<ECSGameAbilityEffect>
    {
        public override string Name => "Default Ability Name";

        public ECSGameAbilityEffect(in ECSGameEffectInitParams initParams) : base(initParams) { }

        public override long GetNextTick()
        {
            return NextTick > 0 ? NextTick : base.GetNextTick();
        }
    }
}
