using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using DOL.AI;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS.API;
using DOL.GS.PacketHandler;
using DOL.GS.RealmAbilities;
using DOL.Language;
using log4net;

namespace DOL.GS.Effects
{
    public class AtlasOF_SeveringTheTetherECSEffect : ECSGameAbilityEffect
    {

        GameNPC m_pet;
        AI.ABrain newBrain;
        GameLiving m_caster;
        public override string Name { get { return "Severing the Tether"; } }
        public override bool HasPositiveEffect { get { return false; } }
        public AtlasOF_SeveringTheTetherECSEffect(in ECSGameEffectInitParams initParams, GameLiving caster) : base(initParams)
        {
            EffectType = eEffect.SeveringTheTether;
            m_caster = caster;
        }

        public override void OnStartEffect()
        {
            if (Owner is GameNPC pet)
                m_pet = pet;
            else
                return;
            base.OnStartEffect();

            if (m_pet.Brain is IControlledBrain controlledBrain)
            {
                ApplyBrain(controlledBrain);
                m_pet.IsConfused = true;
                if (controlledBrain.Owner is GamePlayer ownerPlayer)
                {
                    ownerPlayer.Out.SendMessage($"Your {m_pet.Name} has been affected by Severing The Tether!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                    if (m_caster != null)
                    {
                        m_pet.AddXPGainer(m_caster, 1);
                        ownerPlayer.AddXPGainer(m_caster, 1);
                    }
                }

            }
        }

        public override void OnStopEffect()
        {
            base.OnStopEffect();

            if (m_pet == null)
                return;

            // Only do cleanup if pet is still alive
            // If pet is dying/dead, let the normal Pet effect cleanup handle everything
            if (m_pet.IsAlive)
            {
                // Remove AttackOwnerBrain to restore normal control
                if (newBrain != null)
                {
                    m_pet.RemoveBrain(newBrain);
                }

                if (EffectListService.GetEffectOnTarget(m_pet, eEffect.Confusion) == null)
                {
                    m_pet.IsConfused = false;
                }

                // Get the owner and send message
                if (m_pet.Brain is IControlledBrain controlledBrain && controlledBrain.Owner is GamePlayer ownerPlayer)
                {
                    ownerPlayer.Out.SendMessage($"Your {m_pet.Name} is no longer affected by Severing The Tether!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }
            }
            // If pet is dead/dying, do nothing - Pet effect will handle cleanup
        }

        public void ApplyBrain(IControlledBrain controlledBrain)
        {
            if (controlledBrain?.Owner != null)
            {
                newBrain = new AttackOwnerBrain(controlledBrain.Owner, m_pet.Brain, m_caster);
                m_pet.AddBrain(newBrain);

                if (newBrain is AttackOwnerBrain attackBrain)
                {
                    attackBrain.ForceAddToAggroList(controlledBrain.Owner, 9999999);
                    attackBrain.AttackMostWanted();
                }
            }
        }
    }

}
