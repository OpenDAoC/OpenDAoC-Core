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

                // Send visual effect to all nearby players
                foreach (GamePlayer player in m_pet.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                    player.Out.SendSpellEffectAnimation(m_caster, m_pet, 4679, 0, false, 1);

                if (controlledBrain.Owner is GamePlayer ownerPlayer)
                {
                    ownerPlayer.Out.SendMessage($"Your {m_pet.Name} has been affected by Severing The Tether!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    ownerPlayer.Out.SendPetWindow(null, ePetWindowAction.Close, 0, 0);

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
                if (newBrain != null)
                    m_pet.RemoveBrain(newBrain);

                if (EffectListService.GetEffectOnTarget(m_pet, eEffect.Confusion) == null)
                    m_pet.IsConfused = false;

                if (m_pet.Brain is IControlledBrain controlledBrain && controlledBrain.Owner is GamePlayer ownerPlayer)
                {
                    ownerPlayer.Out.SendMessage($"Your {m_pet.Name} is no longer affected by Severing The Tether!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    ownerPlayer.Out.SendPetWindow(m_pet, ePetWindowAction.Open, controlledBrain.AggressionState, controlledBrain.WalkState);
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
                    attackBrain.AddToAggroList(controlledBrain.Owner, 9999999, true);
                    attackBrain.AttackMostWanted();
                }
            }
        }
    }

}
