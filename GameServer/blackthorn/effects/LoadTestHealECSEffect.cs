using System.Collections.Generic;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    public sealed class LoadTestHealECSEffect : ECSGameAbilityEffect
    {
        private const int HealPerTick = 5;

        public LoadTestHealECSEffect(in ECSGameEffectInitParams initParams)
            : base(initParams)
        {
            EffectType = eEffect.LoadTestHeal;
            PulseFreq = 1000;
            NextTick = GameLoop.GameLoopTime + PulseFreq;
        }

        public override ushort Icon => 4274;
        public override string Name => "Load Test Heal Effect";
        public override bool HasPositiveEffect => true;

        public override void OnStartEffect()
        {
            if (OwnerPlayer != null)
            {
                OwnerPlayer.Out.SendMessage(
                    "A load test healing effect starts ticking.",
                    eChatType.CT_Spell,
                    eChatLoc.CL_SystemWindow);
            }
        }

        public override void OnStopEffect()
        {
            if (OwnerPlayer != null)
            {
                OwnerPlayer.Out.SendMessage(
                    "The load test healing effect fades.",
                    eChatType.CT_SpellExpires,
                    eChatLoc.CL_SystemWindow);
            }
        }

        public override void OnEffectPulse()
        {
            if (!Owner.IsAlive || Owner.Health >= Owner.MaxHealth)
                return;

            Owner.Health = Owner.Health + HealPerTick;
        }

        public override List<string> DelveInfo()
        {
            return
            [
                "Load test healing effect.",
                "Restores 5 hit points every second.",
                "Only heals while the target is below full health."
            ];
        }
    }
}
