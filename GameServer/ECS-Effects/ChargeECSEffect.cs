using DOL.AI.Brain;
using DOL.GS.PacketHandler;
using DOL.Language;

namespace DOL.GS
{
    public class ChargeECSGameEffect : ECSGameAbilityEffect
    {
        public ChargeECSGameEffect(in ECSGameEffectInitParams initParams)
            : base(initParams)
        {
            EffectType = eEffect.Charge;
        }

        protected ushort m_startModel = 0;

        // Reference to the speed boost effect so we can cancel it when the player attacks
        public ECSGameEffect SpeedEffect { get; set; }

        public override ushort Icon => Owner is GameNPC ? (ushort)411 : (ushort)3034;
        public override string Name => "Charge";
        public override bool HasPositiveEffect => true;

        public override void OnStartEffect()
        {
            //Send messages
            if (OwnerPlayer != null)
            {
                // "You begin to charge wildly!"
                OwnerPlayer.Out.SendMessage($"You are now charging {OwnerPlayer.TargetObject?.Name}!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                // "{0} begins charging wildly!"
                Message.SystemToArea(OwnerPlayer, LanguageMgr.GetTranslation(OwnerPlayer.Client, "Effects.ChargeEffect.AreaStartCharge",OwnerPlayer.GetName(0, true)), eChatType.CT_System, OwnerPlayer);
            }
            else if (Owner is GameNPC)
            {
                IControlledBrain icb = ((GameNPC)Owner).Brain as IControlledBrain;
                if (icb != null && icb.Body != null)
                {
                    GamePlayer playerowner = icb.GetPlayerOwner();

                    if (playerowner != null)
                    {
                        playerowner.Out.SendMessage("The " + icb.Body.Name + " charges its prey!", eChatType.CT_Say, eChatLoc.CL_SystemWindow);
                    }
                }
            }
            else
                return;

            //m_startTick = living.CurrentRegion.Time;
            foreach (GamePlayer playerInRange in Owner.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                playerInRange.Out.SendSpellEffectAnimation(Owner, Owner, 7035, 0, false, 1);
            }
        }
        
        public override void OnStopEffect()
        {
            Cancel(false);
        }

        public void Cancel(bool playerCancel)
        {
            //Send messages
            if (OwnerPlayer != null)
            {
                // "You no longer seem so crazy!"
                OwnerPlayer.Out.SendMessage(LanguageMgr.GetTranslation(OwnerPlayer.Client, "Effects.ChargeEffect.EndCharge"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
                // "{0} ceases their charge!"
                Message.SystemToArea(OwnerPlayer, LanguageMgr.GetTranslation(OwnerPlayer.Client, "Effects.ChargeEffect.AreaEndCharge", OwnerPlayer.GetName(0, true)), eChatType.CT_System, OwnerPlayer);
            }
            else if (Owner is GameNPC)
            {
                IControlledBrain icb = ((GameNPC)Owner).Brain as IControlledBrain;
                if (icb != null && icb.Body != null)
                {
                    GamePlayer playerowner = icb.GetPlayerOwner();

                    if (playerowner != null)
                    {
                        playerowner.Out.SendMessage("The " + icb.Body.Name + " ceases its charge!", eChatType.CT_Say, eChatLoc.CL_SystemWindow);
                    }
                }
            }
        }
    }
}
