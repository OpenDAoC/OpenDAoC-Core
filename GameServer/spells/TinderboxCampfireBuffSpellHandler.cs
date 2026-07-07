using System;
using System.Collections.Generic;
using DOL.AI.Brain;
using DOL.Events;
using DOL.GS.Keeps;

namespace DOL.GS.Spells
{
    [SpellHandler(eSpellType.TinderboxCampfireBuff)]
    public class TinderboxCampfireBuffSpellHandler : DamageAddSpellHandler
    {
        public CampfireWorldObject SourceCampfire { get; set; }

        public TinderboxCampfireBuffSpellHandler(GameLiving caster, Spell spell, SpellLine spellLine)
            : base(caster, spell, spellLine)
        {
        }

        public override bool HasPositiveEffect => true;
        public override string ShortDescription => "Warmth from the campfire empowers allies of the same realm.";

        public override ECSGameSpellEffect CreateECSEffect(in ECSGameEffectInitParams initParams)
        {
            return ECSGameEffectFactory.Create(initParams, static (in i) => new TinderboxCampfireEffect(i));
        }

        public override void Handle(AttackData attackData, double effectiveness)
        {
            if (attackData.Attacker is not GamePlayer player)
                return;

            if (!IsValidPveDamageAddTarget(attackData.Target))
                return;

            double groupScaling = TinderboxCampfireEffect.GetGroupScaledDamageAddMultiplier(player);
            if (groupScaling <= 0)
                return;

            base.Handle(attackData, effectiveness * groupScaling);
        }

        private static bool IsValidPveDamageAddTarget(GameLiving target)
        {
            if (target is not GameNPC npcTarget)
                return false;

            if (npcTarget is GameSummonedPet or GameKeepGuard)
                return false;

            return npcTarget.Brain is not IControlledBrain;
        }
    }

    public class TinderboxCampfireEffect : ECSGameSpellEffect
    {
        private const int FullGroupMemberCount = 8;
        private const double GroupMemberDamageAddStep = 0.125;
        public const long CoverageUnlockMilliseconds = 15_000;
        public const long CoveredRefreshMilliseconds = CoverageUnlockMilliseconds;
        private const long CoveredRefreshThresholdMilliseconds = 5_000;
        public const long NormalLeaveDurationMilliseconds = 5 * 60_000;
        public const long LoyalLeaveDurationMilliseconds = 10 * 60_000;

        private bool _regenBonusActive;
        private bool _isCovered;
        private long _nextCoverageRefreshTick;
        private long _leaveDurationMilliseconds;
        private CampfireWorldObject _sourceCampfire;

        public override ushort Icon => SpellHandler?.Spell?.Icon ?? 0;
        public override bool HasPositiveEffect => true;

        public TinderboxCampfireEffect(in ECSGameEffectInitParams initParams) : base(initParams)
        {
            PulseFreq = 2000;
            NextTick = GameLoop.GameLoopTime + PulseFreq;
        }

        public override void OnStartEffect()
        {
            if (Owner is GamePlayer player)
            {
                GameEventMgr.AddHandler(player, GameLivingEvent.AttackedByEnemy, new DOLEventHandler(OnOwnerStateChanged));
                GameEventMgr.AddHandler(player, GameLivingEvent.AttackFinished, new DOLEventHandler(OnOwnerStateChanged));
            }

            if (SpellHandler is TinderboxCampfireBuffSpellHandler handler && handler.SourceCampfire != null)
                RefreshFromCampfire(handler.SourceCampfire);
        }

        public override void OnStopEffect()
        {
            if (Owner is GamePlayer player)
            {
                GameEventMgr.RemoveHandler(player, GameLivingEvent.AttackedByEnemy, new DOLEventHandler(OnOwnerStateChanged));
                GameEventMgr.RemoveHandler(player, GameLivingEvent.AttackFinished, new DOLEventHandler(OnOwnerStateChanged));
            }

            SetConditionalBonuses(false);
            _sourceCampfire = null;
        }

        public override void OnEffectPulse()
        {
            if (Owner is GamePlayer player)
                RefreshConditionalBonuses(player);
        }

        public void RefreshFromCampfire(CampfireWorldObject campfire)
        {
            if (campfire == null || Owner is not GamePlayer player || SpellHandler is not TinderboxCampfireBuffSpellHandler handler)
                return;

            long now = GameLoop.GameLoopTime;
            _leaveDurationMilliseconds = campfire.GetLeaveDurationMilliseconds();
            _sourceCampfire = campfire;

            if (!_isCovered)
            {
                _nextCoverageRefreshTick = now + CoverageUnlockMilliseconds;
            }

            _isCovered = true;
            handler.SourceCampfire = campfire;

            if (now >= _nextCoverageRefreshTick)
            {
                SetRemainingDuration(_leaveDurationMilliseconds);
                _nextCoverageRefreshTick = now + CoverageUnlockMilliseconds;
            }
            else if (GetRemainingTimeForClient() <= CoveredRefreshThresholdMilliseconds)
            {
                SetRemainingDuration(CoveredRefreshMilliseconds);
            }

            RefreshConditionalBonuses(player);
        }

        public void UpdateSpellHandler(TinderboxCampfireBuffSpellHandler spellHandler, CampfireWorldObject campfire)
        {
            if (spellHandler == null || campfire == null || OwnerPlayer == null)
                return;

            bool reapplyRegenBonuses = _regenBonusActive;

            if (reapplyRegenBonuses)
                SetConditionalBonuses(false);

            SpellHandler = spellHandler;
            spellHandler.SourceCampfire = campfire;
            _sourceCampfire = campfire;
            NeedsClientUpdate = true;
            Owner.effectListComponent.RequestPlayerUpdate(EffectHelper.PlayerUpdate.Icons);

            if (reapplyRegenBonuses)
                SetConditionalBonuses(true);
        }

        public void HandleCoverageLost()
        {
            if (!_isCovered || Owner is not GamePlayer player)
                return;

            _isCovered = false;
            _nextCoverageRefreshTick = 0;
            RefreshConditionalBonuses(player);
        }

        public override List<string> DelveInfo()
        {
            if (_sourceCampfire == null || OwnerPlayer == null)
                return null;

            CampfireWorldObject campfire = _sourceCampfire;
            long leaveDurationMinutes = campfire.GetLeaveDurationMilliseconds() / 60_000;
            int healthRegen = campfire.GetHealthRegen(OwnerPlayer);
            int powerRegen = campfire.GetPowerRegen(OwnerPlayer);
            int enduranceRegen = campfire.GetEnduranceRegen(OwnerPlayer);

            return
            [
                SpellHandler.Spell.Name,
                "",
                $"The tinderbox grants you a damage add that scales with group size. Solo grants 12.5% of the full value, and each additional group member adds another 12.5%, up to 100% at 8 group members. Full value: {campfire.GetDamageAddDelveText(OwnerPlayer)}.",
                $"The tinderbox grants you +{healthRegen} health regeneration, +{powerRegen} power regeneration, and +{enduranceRegen} endurance regeneration while you are sitting and out of combat.",
                $"The buff is gained immediately in range. After staying near the campfire for 15 seconds, its duration becomes {leaveDurationMinutes} minutes. Leaving the campfire stops the refresh and the remaining time counts down normally.",
            ];
        }

        public static double GetGroupScaledDamageAddMultiplier(GamePlayer player)
        {
            int memberCount = player?.Group?.MemberCount ?? 1;
            memberCount = Math.Clamp(memberCount, 1, FullGroupMemberCount);
            return memberCount * GroupMemberDamageAddStep;
        }

        private void RefreshConditionalBonuses(GamePlayer player)
        {
            bool shouldEnable = player.ObjectState == GameObject.eObjectState.Active &&
                                player.IsAlive &&
                                player.IsSitting &&
                                !player.InCombat;

            PulseFreq = shouldEnable ? 1000 : 2000;
            SetConditionalBonuses(shouldEnable);
        }

        private void SetConditionalBonuses(bool shouldEnable)
        {
            if (_sourceCampfire == null || OwnerPlayer == null)
                return;

            if (_regenBonusActive == shouldEnable)
                return;

            CampfireWorldObject campfire = _sourceCampfire;
            int healthRegen = campfire.GetHealthRegen(OwnerPlayer);
            int powerRegen = campfire.GetPowerRegen(OwnerPlayer);
            int enduranceRegen = campfire.GetEnduranceRegen(OwnerPlayer);
            _regenBonusActive = shouldEnable;

            ApplyBonus(Owner, eBuffBonusCategory.BaseBuff, eProperty.HealthRegenerationAmount, healthRegen, 1.0, !shouldEnable);
            ApplyBonus(Owner, eBuffBonusCategory.BaseBuff, eProperty.PowerRegenerationAmount, powerRegen, 1.0, !shouldEnable);
            ApplyBonus(Owner, eBuffBonusCategory.BaseBuff, eProperty.EnduranceRegenerationAmount, enduranceRegen, 1.0, !shouldEnable);

            Owner.StartHealthRegeneration();
            Owner.StartPowerRegeneration();
            Owner.StartEnduranceRegeneration();
        }

        private void SetRemainingDuration(long durationMilliseconds)
        {
            if (durationMilliseconds <= 0)
                durationMilliseconds = 1;

            Duration = durationMilliseconds;
            ExpireTick = GameLoop.GameLoopTime + durationMilliseconds;
            NeedsClientUpdate = true;
            Owner.effectListComponent.RequestPlayerUpdate(EffectHelper.PlayerUpdate.Icons);
        }

        private void OnOwnerStateChanged(DOLEvent e, object sender, EventArgs args)
        {
            if (Owner is GamePlayer player)
                RefreshConditionalBonuses(player);
        }
    }
}
