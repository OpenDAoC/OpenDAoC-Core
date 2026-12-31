using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.Language;

namespace DOL.GS
{
    public class StealthECSGameEffect : ECSGameAbilityEffect
    {
        public StealthECSGameEffect(in ECSGameEffectInitParams initParams) : base(initParams)
        {
            EffectType = eEffect.Stealth;
        }

        public override ushort Icon => 0x193;
        public override string Name => LanguageMgr.GetTranslation(OwnerPlayer.Client, "Effects.StealthEffect.Name");
        public override bool HasPositiveEffect => true;

        public override void OnStartEffect()
        {
            OwnerPlayer.StartStealthUncoverAction();
            OwnerPlayer.Out.SendMessage(LanguageMgr.GetTranslation(OwnerPlayer.Client.Account.Language, "GamePlayer.Stealth.NowHidden"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
            OwnerPlayer.Out.SendPlayerModelTypeChange(OwnerPlayer, 3);

            foreach (ECSGameEffect speedBuff in OwnerPlayer.effectListComponent.GetSpellEffects(eEffect.MovementSpeedBuff))
                speedBuff.Disable();

            // Cancel pulse effects.
            foreach (ECSPulseEffect pulseEffect in OwnerPlayer.effectListComponent.GetSpellEffects(eEffect.Pulse))
                pulseEffect.End();

            OwnerPlayer.Sprint(false);
            OwnerPlayer.movementComponent.BroadcastPosition();
            StealthStateChanged();
        }

        public override void OnStopEffect()
        {
            OwnerPlayer.StopStealthUncoverAction();
            OwnerPlayer.Out.SendMessage(LanguageMgr.GetTranslation(OwnerPlayer.Client.Account.Language, "GamePlayer.Stealth.NoLongerHidden"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
            OwnerPlayer.Out.SendPlayerModelTypeChange(OwnerPlayer, 2);
            OwnerPlayer.movementComponent.BroadcastPosition();
            OwnerPlayer.effectListComponent.GetBestDisabledSpellEffect(eEffect.MovementSpeedBuff)?.Enable();
            EffectListService.GetEffectOnTarget(OwnerPlayer, eEffect.Vanish)?.End();
            EffectListService.GetEffectOnTarget(OwnerPlayer, eEffect.Camouflage)?.End();
            StealthStateChanged();
        }

        private void StealthStateChanged()
        {
            OwnerPlayer.Notify(GamePlayerEvent.StealthStateChanged, OwnerPlayer, null);
            OwnerPlayer.OnMaxSpeedChange();
        }
    }
}
