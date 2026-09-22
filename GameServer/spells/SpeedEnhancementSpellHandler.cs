using System;
using System.Collections.Generic;
using DOL.Database;
using DOL.GS.Effects;
using DOL.GS.PacketHandler;

namespace DOL.GS.Spells
{
	/// <summary>
	/// Increases the target's movement speed.
	/// </summary>
	[SpellHandler(eSpellType.SpeedEnhancement)]
	public class SpeedEnhancementSpellHandler : SpellHandler
	{
		public override string ShortDescription => $"The target's speed is increased to {Spell.Value}% of normal{GetFrequencyAndDurationSuffix()}.";

		public SpeedEnhancementSpellHandler(GameLiving caster, Spell spell, SpellLine line) : base(caster, spell, line) { }

		public override void FinishSpellCast(GameLiving target)
		{
			Caster.Mana -= PowerCost(target);
			base.FinishSpellCast(target);
		}

		public override ECSGameSpellEffect CreateECSEffect(in ECSGameEffectInitParams initParams)
		{
			return ECSGameEffectFactory.Create(initParams, static (in i) => new SpeedEnhancementECSEffect(i));
		}

		public override bool HasConflictingEffectWith(ISpellHandler compare)
		{
			if (compare?.Spell == null)
				return false;

			if (base.HasConflictingEffectWith(compare))
				return true;

			// Check if this is a speed-related spell
			bool isSpeedSpell = compare.Spell.SpellType is eSpellType.SpeedEnhancement
				or eSpellType.SpeedGem
				or eSpellType.SpeedOfTheRealm
				or eSpellType.SpellcraftSpeedEnhancement;

			if (!isSpeedSpell)
				return false;

			// Pulse spells conflict with all other speed buffs
			bool thisIsPulse = Spell.Pulse != 0;
			bool compareIsPulse = compare.Spell.Pulse != 0;

			// If either spell is a pulse, there's a conflict
			if (thisIsPulse || compareIsPulse)
				return true;

			// Both are timed buffs, no conflict (they can coexist)
			return false;
		}

		protected override int CalculateEffectDuration(GameLiving target)
		{
			double duration = Spell.Duration;
			duration *= (1.0 + m_caster.GetModified(eProperty.SpellDuration) * 0.01);
			if (Spell.InstrumentRequirement != 0)
			{
				DbInventoryItem instrument = Caster.ActiveWeapon;
				if (instrument != null)
				{
					duration *= 1.0 + Math.Min(1.0, instrument.Level / (double)Caster.Level); // up to 200% duration for songs
					duration *= instrument.Quality * 0.01 * instrument.ConditionPercent * 0.01;
				}
			}
			
			if (duration < 1)
				duration = 1;
			else if (duration > (Spell.Duration * 4))
				duration = (Spell.Duration * 4);
			return (int)duration;
		}

		public override void ApplyEffectOnTarget(GameLiving target)
		{
			// Charge no longer prevents speed enhancement spells

			if (target.EffectList.GetOfType<ArmsLengthEffect>() != null)
				return;

			if (target is GamePlayer && (target as GamePlayer).IsRiding)
				return;

			if (target is Keeps.GameKeepGuard)
				return;

			// Graveen: archery speed shot
			if ((Spell.Pulse != 0 || Spell.CastTime != 0) && target.InCombat)
			{
				MessageToLiving(target, "You've been in combat recently, the spell has no effect on you!", eChatType.CT_SpellResisted);
				return;
			}
			base.ApplyEffectOnTarget(target);
		}

		/// <summary>
		/// Delve Info
		/// </summary>
		public override IList<string> DelveInfo
		{
			get
			{
				/*
				<Begin Info: Motivation Sng>
 
				The movement speed of the target is increased.
 
				Target: Group
				Range: 2000
				Duration: 30 sec
				Frequency: 6 sec
				Casting time:      3.0 sec
				
				This spell's effect will not take hold while the target is in combat.
				<End Info>
				*/
				IList<string> list = base.DelveInfo;

				list.Add(" "); //empty line
				list.Add("This spell's effect will not take hold while the target is in combat.");

				return list;
			}
		}
	}
}
