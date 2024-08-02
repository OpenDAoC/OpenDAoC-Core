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
        public override string Name { get { return "Severing the Tether"; } }
        public override bool HasPositiveEffect { get { return false; } }
        public AtlasOF_SeveringTheTetherECSEffect(ECSGameEffectInitParams initParams) : base(initParams)
        {
            EffectType = eEffect.SeveringTheTether;
            EffectService.RequestStartEffect(this);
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
                //ControlledMobBrain atkbrain = m_pet.Brain as ControlledMobBrain;
                ApplyBrain();
                m_pet.IsConfused = true;
                if (controlledBrain.Owner is GamePlayer ownerPlayer)
                {
                    ownerPlayer.Out.SendMessage($"Your {m_pet.Name} has been affected by Severing The Tether!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }

            }
        }

        public override void OnStopEffect()
        {
            base.OnStopEffect();
            if (EffectListService.GetEffectOnTarget(m_pet, eEffect.Confusion) == null)
            {
                m_pet.IsConfused = false;
            }
            m_pet.RemoveBrain(newBrain);
            if (m_pet.Brain is IControlledBrain controlledBrain)
            {
                if (controlledBrain.Owner is GamePlayer ownerPlayer)
                {
                    ownerPlayer.Out.SendMessage($"Your {m_pet.Name} is no longer affected by Severing The Tether!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }
            }
        }

        public void ApplyBrain()
        {
            if (m_pet.Brain is ControlledMobBrain controlledBrain)
            {
				Console.WriteLine("is ControlledMobBrain");
				newBrain = new AttackOwnerBrain(controlledBrain.Owner, m_pet.Brain);
                m_pet.AddBrain(newBrain);
                AttackOwnerBrain atkbrain = newBrain as AttackOwnerBrain;

                atkbrain.ForceAddToAggroList(controlledBrain.Owner, 9999999);
				atkbrain.AttackMostWanted();

			}
        }
    }

}
