using System;
using System.Linq;
using DOL.AI;
using DOL.GS.Effects;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.GS.Spells;

namespace DOL.GS
{
    public abstract class AbstractCrowdControlECSEffect : ECSGameSpellEffect
    {
        public AbstractCrowdControlECSEffect(in ECSGameEffectInitParams initParams)
            : base(initParams)
        {
            if (Properties.IMMUNITY_TIMER_USE_ADAPTIVE)
            {
                ImmunityDuration = Math.Min(60000, (int) (Duration * Properties.IMMUNITY_TIMER_ADAPTIVE_LENGTH)); //cap at 60s
            }
            else
            {
                ImmunityDuration = Properties.IMMUNITY_TIMER_FLAT_LENGTH * 1000; // *1000 to convert to gameloop time
            }
        }

        protected bool OnHardCCStart()
        {
            if (Owner.effectListComponent.GetEffects().FirstOrDefault(x => x.GetType() == typeof(SpeedOfSoundECSEffect)) != null) return false;
            Owner.StopCurrentSpellcast();
            Owner.DisableTurning(true);

            if (Owner is GameNPC npc)
                npc.StopMoving();

            UpdatePlayerStatus();
            return true;
        }

        protected void OnHardCCStop()
        {
            Owner.DisableTurning(false);
            UpdatePlayerStatus();

            // Re-schedule the next think so that the NPC can resume its attack immediately for example.
            if (Owner is GameNPC npc && npc.Brain is ABrain brain)
                brain.NextThinkTick = GameLoop.GameLoopTime;

            if (SpellHandler.Caster.Realm == 0 || Owner.Realm == 0)
                Owner.LastAttackedByEnemyTickPvE = GameLoop.GameLoopTime;
            else
                Owner.LastAttackedByEnemyTickPvP = GameLoop.GameLoopTime;
        }

        protected void UpdatePlayerStatus()
        {
            if (OwnerPlayer != null)
            {
                OwnerPlayer.Client.Out.SendUpdateMaxSpeed();
                if (OwnerPlayer.Group != null)
                    OwnerPlayer.Group.UpdateMember(OwnerPlayer, false, false);
            }
        }

        protected void SendMessages()
        {
            ((SpellHandler)SpellHandler).MessageToLiving(Owner, SpellHandler.Spell.Message1, eChatType.CT_Spell);
            ((SpellHandler)SpellHandler).MessageToCaster(Util.MakeSentence(SpellHandler.Spell.Message2, Owner.GetName(0, true)), eChatType.CT_Spell);
            Message.SystemToArea(Owner, Util.MakeSentence(SpellHandler.Spell.Message2, Owner.GetName(0, true)), eChatType.CT_Spell, Owner, SpellHandler.Caster);
        }

        protected void TryTrackGroupFightCrowdControl()
        {
            if (IsBeingReplaced || SpellHandler?.Spell?.SpellType is eSpellType.StyleStun)
                return;

            if (SpellHandler?.Caster is GamePlayer caster && Owner is GamePlayer target && caster.Realm != target.Realm)
                Services.PvPFightTrackingService.OnGroupPvPCrowdControl(caster, target);
        }
    }

    /// <summary>
    /// Stun Effect
    /// </summary>
    public class StunECSGameEffect : AbstractCrowdControlECSEffect
    {
        public StunECSGameEffect(in ECSGameEffectInitParams initParams)
            : base(initParams)
        {
            if (initParams.SpellHandler.Caster is GameSummonedPet)
                TriggersImmunity = false;
            else
                TriggersImmunity = true;
        }

        public override void OnStartEffect()
        {
            bool success = OnHardCCStart();
            if(!success) return;
            Owner.IsStunned = true;
            UpdatePlayerStatus();
            TryTrackGroupFightCrowdControl();

            // if (TriggersImmunity && Owner is GameNPC npc && npc is not NecromancerPet && !npc.effectListComponent.ContainsEffectForEffectType(eEffect.NPCStunImmunity))

            // Immediately start the immunity effect for NPCs. This is used for diminishing returns.
            //[BT] Necromancer pets are excluded from this.
            if (AppliedImmunityType is ImmunityType.Npc && !Owner.effectListComponent.ContainsEffectForEffectType(eEffect.NPCStunImmunity) && Owner is not NecromancerPet)
                ECSGameEffectFactory.Create(new(Owner, ImmunityDuration, Effectiveness, SpellHandler), static (in i) => new NpcStunImmunityEffect(i));

            // "You are stunned!"
            // "{0} is stunned!"
            OnEffectStartsMsg(true, true, true);
        }

        public override void OnStopEffect()
        {
            Owner.IsStunned = Owner.effectListComponent.ContainsEffectForEffectType(eEffect.Stun);
            OnHardCCStop();
            UpdatePlayerStatus();

            // "You recover from the stun.."
            // "{0} recovers from the stun."
            OnEffectExpiresMsg(true, false, true);
        }
    }

    // [BT] Semi-adaptive Stun immunity:
    // Minimum melee stun immunity is 30 seconds. 7, 8, 9 and 10s stun immunities have 6x adaptive scaling. �� 7s stun = 42s immunity, 8s stun = 48s immunity, 9s stun = 54s immunity, 10s stun = 60s immunity
    public class MeleeStunECSGameEffect : StunECSGameEffect
    {
        public MeleeStunECSGameEffect(in ECSGameEffectInitParams initParams) : base(initParams)
        {
            ImmunityDuration = Math.Min(Math.Max(Properties.STYLE_STUN_MINIMUM_IMMUNITY, Properties.STYLE_STUN_IMMUNITY_MULTIPLIER * (int)Duration), 60000); //min duration of 30s, max duration of 60s
        }
    }

    /// <summary>
    /// Mesmerize Effect
    /// </summary>
    public class MezECSGameEffect : AbstractCrowdControlECSEffect
    {
        public MezECSGameEffect(in ECSGameEffectInitParams initParams)
            : base(initParams)
        {
            TriggersImmunity = true;
        }

        public override void OnStartEffect()
        {
            bool success = OnHardCCStart();
            if(!success) return;
            Owner.IsMezzed = true;
            UpdatePlayerStatus();
            TryTrackGroupFightCrowdControl();

            // Immediately start the immunity effect for NPCs. This is used for diminishing returns.
            if (AppliedImmunityType is ImmunityType.Npc && !Owner.effectListComponent.ContainsEffectForEffectType(eEffect.NPCMezImmunity))
                ECSGameEffectFactory.Create(new(Owner, ImmunityDuration, Effectiveness, SpellHandler), static (in i) => new NpcMezImmunityEffect(i));

            // "You are entranced!"
            // "You are mesmerized!"
            OnEffectStartsMsg(true, true, true);
        }

        public override void OnStopEffect()
        {
            Owner.IsMezzed = Owner.effectListComponent.ContainsEffectForEffectType(eEffect.Mez);
            OnHardCCStop();
            UpdatePlayerStatus();

            // "You are no longer entranced."
            // "You recover from the mesmerize."
            OnEffectExpiresMsg(true, false, true);
        }
    }
}
