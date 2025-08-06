using DOL.GS.PacketHandler;
using DOL.GS.Spells;

namespace DOL.GS.Effects
{
    public class AtlasOF_ShadowRunECSEffect : ECSGameAbilityEffect
    {
        public new SpellHandler SpellHandler;
        private bool _positionalBenefitUsed;
        private bool _ccImmunityUsed;

        public AtlasOF_ShadowRunECSEffect(in ECSGameEffectInitParams initParams)
            : base(initParams)
        {
            EffectType = eEffect.ShadowRun;
            _positionalBenefitUsed = false;
            _ccImmunityUsed = false;
            Start();
        }

        public override void OnStartEffect()
        {
            base.OnStartEffect();
            if (Owner is GamePlayer p)
            {
                p.Out.SendUpdateMaxSpeed();
                p.Out.SendMessage("You slip into the shadows! Your next positional style will ignore requirements and you are protected from one crowd control effect.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        public override void OnStopEffect()
        {
            base.OnStopEffect();
            if (Owner is GamePlayer p)
            {
                p.Out.SendUpdateMaxSpeed();
                p.Out.SendMessage("The shadows fade around you.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }
        }

        /// <summary>
        /// Returns true if this effect can provide positional style immunity (not yet used)
        /// </summary>
        public bool ProvidesPositionalImmunity()
        {
            return !_positionalBenefitUsed;
        }

        /// <summary>
        /// Consumes the positional immunity benefit
        /// </summary>
        public void ConsumePositionalBenefit()
        {
            if (!_positionalBenefitUsed)
            {
                _positionalBenefitUsed = true;
                if (Owner is GamePlayer p)
                {
                    p.Out.SendMessage("The shadows guide your strike, ignoring positioning!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }
            
            CheckFullyConsumed();
        }

        /// <summary>
        /// Returns true if this effect can provide CC immunity (not yet used)
        /// </summary>
        public bool ProvidesCCImmunity()
        {
            return !_ccImmunityUsed;
        }

        /// <summary>
        /// Consumes the CC immunity benefit
        /// </summary>
        public void ConsumeCCImmunity()
        {
            if (!_ccImmunityUsed)
            {
                _ccImmunityUsed = true;
                if (Owner is GamePlayer p)
                {
                    p.Out.SendMessage("The shadows absorb the hostile magic!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                }
            }

            CheckFullyConsumed();
        }

        private void CheckFullyConsumed()
        {
            if (_positionalBenefitUsed && _ccImmunityUsed)
            {
                EffectListService.TryCancelFirstEffectOfTypeOnTarget(Owner, eEffect.ShadowRun);
            }
        }

        public override ushort Icon { get { return 4278; } }
        public override string Name { get { return "Shadow Run"; } }
        public override bool HasPositiveEffect { get { return true; } }
    }
}
