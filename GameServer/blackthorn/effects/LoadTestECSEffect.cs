using System.Collections.Generic;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    public sealed class LoadTestECSEffect : ECSGameAbilityEffect
    {
        private const int DamagePerTick = 5;

        public LoadTestECSEffect(in ECSGameEffectInitParams initParams)
            : base(initParams)
        {
            EffectType = eEffect.LoadTest;
            PulseFreq = 1000;
            NextTick = GameLoop.GameLoopTime + PulseFreq;
        }

        public override ushort Icon => 3075;
        public override string Name => "Load Test Effect";
        public override bool HasPositiveEffect => false;

        public override void OnStartEffect()
        {
            if (OwnerPlayer != null)
            {
                OwnerPlayer.Out.SendMessage(
                    "A load test damage effect starts ticking.",
                    eChatType.CT_Spell,
                    eChatLoc.CL_SystemWindow);
            }
        }

        public override void OnStopEffect()
        {
            if (OwnerPlayer != null)
            {
                OwnerPlayer.Out.SendMessage(
                    "The load test damage effect fades.",
                    eChatType.CT_SpellExpires,
                    eChatLoc.CL_SystemWindow);
            }
        }

        public override void OnEffectPulse()
        {
            if (!Owner.IsAlive || Owner.Health <= 1)
                return;

            Owner.Health = Owner.Health <= DamagePerTick ? 1 : Owner.Health - DamagePerTick;
        }

        public override List<string> DelveInfo()
        {
            return
            [
                "Load test damage effect.",
                "Deals 5 hit points of damage every second.",
                "Will not reduce the target below 1 health."
            ];
        }
    }
}
