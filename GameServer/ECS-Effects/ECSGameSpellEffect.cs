using DOL.Database;
using DOL.GS.Effects;
using DOL.GS.PacketHandler;
using DOL.GS.PropertyCalc;
using DOL.GS.Spells;

namespace DOL.GS
{
    /// <summary>
    /// Spell-Based Effect
    /// </summary>
    public class ECSGameSpellEffect : ECSGameEffect, IConcentrationEffect, IPooledList<ECSGameSpellEffect>
    {
        public new ISpellHandler SpellHandler;
        string IConcentrationEffect.Name => Name;
        ushort IConcentrationEffect.Icon => Icon;
        byte IConcentrationEffect.Concentration => SpellHandler.Spell.Concentration;
        public override ushort Icon => SpellHandler.Spell.Icon;
        public override ushort TooltipId => (ushort) SpellHandler.Spell.InternalID;
        public override string Name => SpellHandler.Spell.Name;
        public override bool HasPositiveEffect => SpellHandler != null && SpellHandler.HasPositiveEffect;
        public bool IsAllowedToPulse => NextTick > 0 && PulseFreq > 0;

        public ECSGameSpellEffect(in ECSGameEffectInitParams initParams) : base(initParams)
        {
            SpellHandler = initParams.SpellHandler;
            Spell spell = SpellHandler.Spell;
            EffectType = EffectHelper.GetEffectFromSpell(SpellHandler.Spell);
            PulseFreq = spell.Frequency;

            if (spell.IsSnare)
            {
                PulseFreq = 250;
                NextTick = 1 + Duration / 2 + StartTick + PulseFreq;

                // Special case for focus snares (BD) since they share the same spell type as normal snares.
                TriggersImmunity = EffectHelper.GetImmunityEffectFromSpell(spell) is not eEffect.Unknown && !spell.IsFocus;
            }
            else if (spell.IsConcentration)
            {
                PulseFreq = 2500;
                NextTick = StartTick + PulseFreq;
            }
            else if (PulseFreq > 0)
                NextTick = StartTick;
        }

        public override long GetNextTick()
        {
            return NextTick > 0 && (PulseFreq > 0 || IsConcentrationEffect()) ? NextTick : base.GetNextTick();
        }

        public override bool IsConcentrationEffect()
        {
            return SpellHandler.Spell.IsConcentration;
        }

        public override bool ShouldBeAddedToConcentrationList()
        {
            return SpellHandler.Spell.IsConcentration || EffectType == eEffect.Pulse;
        }

        public override bool ShouldBeRemovedFromConcentrationList()
        {
            return SpellHandler.Spell.IsConcentration || EffectType == eEffect.Pulse;
        }

        public override void TryApplyImmunity()
        {
            //BT COMMENTED OUT 30TH NOV DUE TO OD MERGE, NOT SURE IF APPLICABLE;
            //if (!TriggersImmunity || (OwnerPlayer == null && Owner is not NecromancerPet))

            // Only handle players and necromancer pets. NPCs have their own immunity logic.
            if (AppliedImmunityType is not ImmunityType.Player)
                return;

            // Summoned pets don't give stun immunities (maybe tweak their spells instead?)
            if (EffectType is eEffect.Stun && SpellHandler.Caster is GameSummonedPet)
                return;

            if (SpellHandler is UnresistableStunSpellHandler)
                return;

            ECSGameEffectFactory.Create(new(Owner, ImmunityDuration, Effectiveness, SpellHandler), (int) PulseFreq, static (in i, pulseFreq) => new ECSImmunityEffect(i, pulseFreq));
        }

        public override DbPlayerXEffect GetSavedEffect()
        {
            if (SpellHandler?.Spell == null)
                return null;

            DbPlayerXEffect eff = new()
            {
                Var1 = SpellHandler.Spell.ID,
                Var2 = Effectiveness,
                Var3 = (int) SpellHandler.Spell.Value,
                IsHandler = true,
                SpellLine = SpellHandler.SpellLine.KeyName
            };

            if (Duration > 0)
                eff.Duration = (int) (ExpireTick - GameLoop.GameLoopTime);

            return eff;
        }

        protected static IPropertyIndexer GetPropertyIndexer(GameLiving target, eBuffBonusCategory buffBonusCategory)
        {
            return buffBonusCategory switch
            {
                eBuffBonusCategory.BaseBuff => target.BaseBuffBonusCategory,
                eBuffBonusCategory.SpecBuff => target.SpecBuffBonusCategory,
                eBuffBonusCategory.AbilityBuff => target.AbilityBonus,
                eBuffBonusCategory.OtherBuff => target.OtherBonus,
                eBuffBonusCategory.Debuff => target.DebuffCategory,
                eBuffBonusCategory.SpecDebuff => target.SpecDebuffCategory,
                _ => null,
            };
        }

        protected static void ApplyBonus(GameLiving owner, eBuffBonusCategory bonusCategory, eProperty property, double value, double effectiveness, bool isSubtracted)
        {
            if (property is eProperty.Undefined)
                return;

            if (isSubtracted)
                value = -value;

            int effectiveValue = (int) (value * effectiveness);

            if (owner is GamePlayer player && player.UseDetailedCombatLog)
                player.Out.SendMessage($"BonusCategory: {bonusCategory} | Property: {property}\nValue: {value:0.##} | Effectiveness: {effectiveness:0.##} | EffectiveValue: {effectiveValue}", eChatType.CT_ResistsChanged, eChatLoc.CL_SystemWindow);

            GetPropertyIndexer(owner, bonusCategory)[property] += effectiveValue;
        }
    }
}
