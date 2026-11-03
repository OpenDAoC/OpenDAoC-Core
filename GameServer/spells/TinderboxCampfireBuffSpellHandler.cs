using System;
using System.Collections.Generic;
using DOL.AI.Brain;
using DOL.Events;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;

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
        public override string ShortDescription => Spell.Description;

        public override ECSGameSpellEffect CreateECSEffect(in ECSGameEffectInitParams initParams)
        {
            return ECSGameEffectFactory.Create(initParams, static (in i) => new TinderboxCampfireEffect(i));
        }

        public override double GetSortDamage(GameLiving attacker)
        {
            return attacker is GamePlayer player ? Spell.Damage * TinderboxCampfireEffect.GetGroupScaledDamageAddMultiplier(player) : 0;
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
        private const double GroupMemberDamageAddStep = 0.0625;
        private const double SoloDamageAddMultiplier = 0.5625;
        public const long CoverageUnlockMilliseconds = 15_000;
        public const long CoveredRefreshMilliseconds = CoverageUnlockMilliseconds;
        private const long CoveredRefreshThresholdMilliseconds = 5_000;
        public const long NormalLeaveDurationMilliseconds = 5 * 60_000;

        private bool _regenBonusActive;
        private bool _isCovered;
        private long _nextCoverageRefreshTick;
        private long _leaveDurationMilliseconds;
        private CampfireWorldObject _sourceCampfire;

        public override ushort Icon => SpellHandler?.Spell?.Icon ?? 0;
        public override ushort TooltipId => SpellHandler != null ? (ushort) SpellHandler.Spell.InternalID : base.TooltipId;
        public override string Name => SpellHandler?.Spell?.Name ?? base.Name;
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
            _leaveDurationMilliseconds = campfire.GetLeaveDurationMilliseconds(player);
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

        public void ReplaceWithSpell(CampfireWorldObject campfire, Spell replacementSpell, SpellLine spellLine)
        {
            if (campfire == null || replacementSpell == null || spellLine == null || OwnerPlayer == null)
                return;

            long remainingMilliseconds = Math.Max(GetRemainingTimeForClient(), 1);
            bool wasCovered = _isCovered;
            long nextCoverageRefreshTick = _nextCoverageRefreshTick;
            long leaveDurationMilliseconds = _leaveDurationMilliseconds;

            if (_regenBonusActive)
                SetConditionalBonuses(false);

            End(false);

            ISpellHandler replacementHandler = ScriptMgr.CreateSpellHandler(OwnerPlayer, replacementSpell, spellLine);
            if (replacementHandler is not TinderboxCampfireBuffSpellHandler campfireHandler)
                return;

            campfireHandler.SourceCampfire = campfire;
            replacementHandler.StartSpell(OwnerPlayer);

            if (EffectListService.GetEffectOnTarget(OwnerPlayer, eEffect.DamageAdd, eSpellType.TinderboxCampfireBuff) is TinderboxCampfireEffect replacementEffect &&
                replacementEffect != this)
            {
                replacementEffect.AdoptReplacementState(campfire, wasCovered, nextCoverageRefreshTick, leaveDurationMilliseconds, remainingMilliseconds);
            }
        }

        public void HandleCoverageLost()
        {
            if (!_isCovered || Owner is not GamePlayer player)
                return;

            _isCovered = false;
            _nextCoverageRefreshTick = 0;
            RefreshConditionalBonuses(player);
        }

        public static bool TryGetActiveRestRegenAmount(GamePlayer player, eProperty property, out int amount)
        {
            amount = 0;

            if (player == null ||
                EffectListService.GetEffectOnTarget(player, eEffect.DamageAdd, eSpellType.TinderboxCampfireBuff) is not TinderboxCampfireEffect effect ||
                !effect._regenBonusActive ||
                effect._sourceCampfire == null)
            {
                return false;
            }

            amount = property switch
            {
                eProperty.HealthRegenerationAmount => effect._sourceCampfire.GetHealthRegen(player),
                eProperty.PowerRegenerationAmount => effect._sourceCampfire.GetPowerRegen(player),
                eProperty.EnduranceRegenerationAmount => effect._sourceCampfire.GetEnduranceRegen(player),
                _ => 0,
            };

            return amount > 0;
        }

        public static void SendRestRegenMessage(GamePlayer player, eProperty property, int campfireAmount, int totalRestored)
        {
            if (player == null || totalRestored <= 0)
                return;

            string resourceName = property switch
            {
                eProperty.HealthRegenerationAmount => "health",
                eProperty.PowerRegenerationAmount => "power",
                eProperty.EnduranceRegenerationAmount => "endurance",
                _ => null,
            };

            if (resourceName == null)
                return;

            player.Out.SendMessage(
                $"The campfire adds {Math.Min(campfireAmount, totalRestored)} to your {resourceName} regeneration. Total: {totalRestored}",
                eChatType.CT_Spell,
                eChatLoc.CL_SystemWindow);
        }

        public override List<string> DelveInfo()
        {
            return SpellHandler?.DelveInfo == null ? null : new List<string>(SpellHandler.DelveInfo);
        }

        public static double GetGroupScaledDamageAddMultiplier(GamePlayer player)
        {
            int memberCount = player?.Group?.MemberCount ?? 1;
            memberCount = Math.Clamp(memberCount, 1, FullGroupMemberCount);
            return SoloDamageAddMultiplier + ((memberCount - 1) * GroupMemberDamageAddStep);
        }

        public static string GetScaledDamageAddDpsText(GamePlayer player)
        {
            if (player == null ||
                EffectListService.GetEffectOnTarget(player, eEffect.DamageAdd, eSpellType.TinderboxCampfireBuff) is not TinderboxCampfireEffect effect ||
                effect._sourceCampfire == null)
            {
                return "0 damage per second";
            }

            double scaledDps = effect._sourceCampfire.GetDamageAddDps(player) * GetGroupScaledDamageAddMultiplier(player);
            return $"{scaledDps:0.###} damage per second";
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

        private void AdoptReplacementState(CampfireWorldObject campfire, bool wasCovered, long nextCoverageRefreshTick, long leaveDurationMilliseconds, long remainingMilliseconds)
        {
            _sourceCampfire = campfire;
            _leaveDurationMilliseconds = leaveDurationMilliseconds;
            _isCovered = wasCovered;
            _nextCoverageRefreshTick = wasCovered ? nextCoverageRefreshTick : 0;

            if (SpellHandler is TinderboxCampfireBuffSpellHandler handler)
                handler.SourceCampfire = campfire;

            SetRemainingDuration(remainingMilliseconds);
            RefreshConditionalBonuses(OwnerPlayer);
        }

    }
}
