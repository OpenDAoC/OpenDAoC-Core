namespace DOL.GS
{
    public class SpeedEnhancementECSEffect : ECSGameSpellEffect
    {
        private const int SpeedBuffFixedKey = 0;

        public SpeedEnhancementECSEffect(in ECSGameEffectInitParams initParams) : base(initParams) { }

        public override bool Enable()
        {
            return !Owner.IsStealthed && base.Enable();
        }

        public override void OnStartEffect()
        {
            base.OnStartEffect();
            Owner.BuffBonusMultCategory1.SetWithFixedKey((int) eProperty.MaxSpeed, SpeedBuffFixedKey, SpellHandler.Spell.Value / 100.0);
            Owner.OnMaxSpeedChange();
            OnEffectStartsMsg(true, true, true);
        }

        public override void OnStopEffect()
        {
            base.OnStopEffect();
            Owner.BuffBonusMultCategory1.RemoveWithFixedKey((int) eProperty.MaxSpeed, SpeedBuffFixedKey);
            Owner.OnMaxSpeedChange();
        }

        public override bool FinalizeState(EffectListComponent.AddEffectResult result)
        {
            // Movement speed buffs are always disabled when applied to a stealthed target.
            if (EffectType is eEffect.MovementSpeedBuff && result is EffectListComponent.AddEffectResult.Added && Owner.IsStealthed)
                return base.FinalizeState(EffectListComponent.AddEffectResult.Disabled);
            else
                return base.FinalizeState(result);
        }
    }
}
