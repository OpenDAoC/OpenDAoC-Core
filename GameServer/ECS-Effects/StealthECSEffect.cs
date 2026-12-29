using System.Collections.Generic;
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

            foreach (GamePlayer player in OwnerPlayer.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                if (player != OwnerPlayer && !player.CanDetect(OwnerPlayer))
                    player.Out.SendObjectDelete(OwnerPlayer);
            }

            StealthStateChanged();
        }

        public override void OnStopEffect()
        {
            OwnerPlayer.StopStealthUncoverAction();
            OwnerPlayer.Out.SendMessage(LanguageMgr.GetTranslation(OwnerPlayer.Client.Account.Language, "GamePlayer.Stealth.NoLongerHidden"), eChatType.CT_System, eChatLoc.CL_SystemWindow);
            OwnerPlayer.Out.SendPlayerModelTypeChange(OwnerPlayer, 2);
            List<GamePlayer> playersAlreadyAware = GameLoop.GetListForTick<GamePlayer>();

            foreach (GamePlayer otherPlayer in OwnerPlayer.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                if (otherPlayer == OwnerPlayer)
                    continue;

                if (!otherPlayer.CanDetect(OwnerPlayer, true))
                {
                    otherPlayer.Out.SendPlayerCreate(OwnerPlayer);
                    otherPlayer.Out.SendLivingEquipmentUpdate(OwnerPlayer);
                }
                else
                    playersAlreadyAware.Add(otherPlayer);
            }

            // Update the stealth flag for clients that already know this player without the side effects of SendPlayerCreate / SendLivingEquipmentUpdate.
            if (playersAlreadyAware.Count > 0)
                OwnerPlayer.movementComponent.BroadcastPosition(playersAlreadyAware);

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
