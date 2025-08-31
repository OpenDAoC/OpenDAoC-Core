using DOL.GS.API;
using DOL.GS.PacketHandler;
using DOL.GS.Spells;
using Google.Protobuf.WellKnownTypes;

namespace DOL.GS.Effects
{
    public class AtlasOF_ShadowRunECSEffect : ECSGameAbilityEffect
    {
        public new SpellHandler SpellHandler;
        private bool _positionalBenefitUsed;
        private bool _attackPerformed;
        private GamePlayer _playerOwner;

        public AtlasOF_ShadowRunECSEffect(in ECSGameEffectInitParams initParams)
            : base(initParams)
        {
            EffectType = eEffect.ShadowRun;
            _positionalBenefitUsed = false;
            _attackPerformed = false;
            _playerOwner = Owner as GamePlayer;
        }

        public override void OnStartEffect()
        {
            base.OnStartEffect();
            if (_playerOwner != null)
            {
                _playerOwner.Out.SendUpdateMaxSpeed();
                _playerOwner.Out.SendMessage("A veil of shadows surrounds you, allowing you to remain stealthed when taking damage and bypass positional requirements.", eChatType.CT_Spell, eChatLoc.CL_SystemWindow);
            }
        }

        public override void OnStopEffect()
        {
            base.OnStopEffect();
            if (_playerOwner != null)
            {
                _playerOwner.Out.SendUpdateMaxSpeed();
                
                // Only show timeout message if effect wasn't consumed by attack
                if (!_attackPerformed)
                {
                    _playerOwner.Out.SendMessage("The veil of shadows fades.", eChatType.CT_SpellExpires, eChatLoc.CL_SystemWindow);
                }
            }
        }


        /// <summary>
        /// Consumes the positional immunity benefit (not used anymore, kept for compatibility)
        /// </summary>
        public void ConsumePositionalBenefit()
        {
            // Now handled by OnAttackPerformed
            OnAttackPerformed(true);
        }

        /// <summary>
        /// Called when the player performs any attack
        /// </summary>
        /// <param name="wasPositional">True if the attack was a positional style that used the benefit</param>
        public void OnAttackPerformed(bool wasPositional = false, int attackDuration = 3000)
        {
            if (_attackPerformed)
                return;

            _attackPerformed = true;

            if (_playerOwner != null)
            {
                // Show appropriate message based on whether positional benefit was used
                if (wasPositional && !_positionalBenefitUsed)
                {
                    _playerOwner.Out.SendMessage("The shadows guide your strike, ignoring positioning!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    _positionalBenefitUsed = true;
                }
                
                _playerOwner.Out.SendMessage("Shadows twist around you, granting brief immunity to control effects.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                
                // Apply secondary CC immunity effect for one attack round (approximately 3 seconds)
                int ccImmunityDuration = attackDuration;
                ECSGameEffectFactory.Create(new(_playerOwner, ccImmunityDuration, 1), static (in ECSGameEffectInitParams i) => new AtlasOF_ShadowRunCCImmunityEffect(i));
            }

            // End this effect
            EffectListService.TryCancelFirstEffectOfTypeOnTarget(Owner, eEffect.ShadowRun);
        }

        public override ushort Icon { get { return 4278; } }
        public override string Name { get { return "Shadow Run"; } }
        public override bool HasPositiveEffect { get { return true; } }
    }

    /// <summary>
    /// Secondary effect that provides CC immunity after Shadow Run attack
    /// </summary>
    public class AtlasOF_ShadowRunCCImmunityEffect : ECSGameAbilityEffect
    {
        private ECSGameTimer _animationTimer;
        
        public AtlasOF_ShadowRunCCImmunityEffect(in ECSGameEffectInitParams initParams)
            : base(initParams)
        {
            EffectType = eEffect.ShadowRunCCImmunity;
        }

        public override void OnStartEffect()
        {
            base.OnStartEffect();
            
            // Start timer to play animation after stealth removal completes
            _animationTimer = new ECSGameTimer(Owner, PlayDelayedAnimation);
            _animationTimer.Start(100); // 100ms delay
        }
        
        private int PlayDelayedAnimation(ECSGameTimer timer)
        {
            // Play spell effect animation (spell ID 4751)
            foreach (GamePlayer playerInRadius in Owner.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                playerInRadius.Out.SendSpellEffectAnimation(Owner, Owner, 4751, 0, false, 1);
                if(playerInRadius != Owner) playerInRadius.Out.SendMessage($"Shadows swirl around {Owner.Name}.", eChatType.CT_Spell, eChatLoc.CL_SystemWindow);
            }
            
            _animationTimer = null;
            return 0; // Don't repeat
        }

        public override void OnStopEffect()
        {
            base.OnStopEffect();
            
            // Clean up timer if it hasn't fired yet
            if (_animationTimer != null)
            {
                _animationTimer.Stop();
                _animationTimer = null;
            }
            
            if (Owner is GamePlayer p)
            {
                p.Out.SendMessage("The shadows protecting you fade away.", eChatType.CT_SpellExpires, eChatLoc.CL_SystemWindow);
            }
            
            foreach (GamePlayer playerInRadius in Owner.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                if(playerInRadius != Owner) playerInRadius.Out.SendMessage($"Shadows fade from {Owner.Name}.", eChatType.CT_Spell, eChatLoc.CL_SystemWindow);
            }
        }

        public override ushort Icon { get { return 4278; } } // Different icon for CC immunity
        public override string Name { get { return "Shadow Protection"; } }
        public override bool HasPositiveEffect { get { return true; } }
    }
}