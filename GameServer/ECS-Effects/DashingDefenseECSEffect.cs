using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using DOL.GS.PacketHandler;
using DOL.Language;

namespace DOL.GS
{
    public class DashingDefenseECSEffect : ECSGameAbilityEffect
    {
        public DashingDefenseECSEffect(ECSGameEffectInitParams initParams, GameLiving source)
            : base(initParams)
        {
            Source = source;
            EffectType = eEffect.DashingDefense;
            PulseFreq = 1000;
            NextTick = GameLoop.GameLoopTime;
            EffectService.RequestStartEffect(this);
        }
        
        public GameLiving Source { get; }
        
        public override ushort Icon => 7033;
        public override string Name => "Dashing Defense";
        public override bool HasPositiveEffect => true;

        public override void OnEffectPulse()
        {
            if (IsDisabled && Owner.GetDistanceTo(Source) < 1000)
            {
                EffectService.RequestEnableEffect(this);
                OwnerPlayer.Out.SendMessage($"You are now within range of {Source.Name}'s defense.", eChatType.CT_Skill, eChatLoc.CL_SystemWindow);
            }
            else if (!IsDisabled && Owner.GetDistanceTo(Source) > 1000)
            {
                EffectService.RequestDisableEffect(this);
                OwnerPlayer.Out.SendMessage($"{Source.Name} is too far away and is unable to protect you.", eChatType.CT_Skill, eChatLoc.CL_SystemWindow);
            }
        }
    }
}