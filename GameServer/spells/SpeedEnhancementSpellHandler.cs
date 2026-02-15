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
		public override string ShortDescription => $"The target's speed is increased to {Spell.Value}% of normal.";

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

		/// <summary>
		/// All checks before any casting begins
		/// </summary>
		public override bool CheckBeginCast(GameLiving selectedTarget)
		{
			// Minstrels cannot cast Speed Enhancement songs while they have their own Charm running
			// Check ActivePulseSpells directly to catch edge cases where the effect is being removed/added
			if (Caster is GamePlayer casterPlayer && casterPlayer.CharacterClass.ID == (int)eCharacterClass.Minstrel && Spell.Pulse != 0)
			{
				if (Caster.ActivePulseSpells.ContainsKey(eSpellType.Charm))
				{
					MessageToCaster("You cannot cast Speed Enhancement songs while a Charm spell is active!", eChatType.CT_SpellResisted);
					return false;
				}

				// Check if Charm ended within the last 10 seconds
				long charmEndTime = casterPlayer.TempProperties.GetProperty<long>("Minstrel_Charm_EndTime", 0);
				if (charmEndTime > 0)
				{
					long timeSinceStopped = GameLoop.GameLoopTime - charmEndTime;
					if (timeSinceStopped < 10000) // 10 seconds in milliseconds
					{
						long timeRemaining = 10000 - timeSinceStopped;
						MessageToCaster($"You must wait {timeRemaining / 1000} more seconds before casting Speed Enhancement!", eChatType.CT_SpellResisted);
						return false;
					}
					else
					{
						// Cleanup old property
						casterPlayer.TempProperties.RemoveProperty("Minstrel_Charm_EndTime");
					}
				}
			}

			return base.CheckBeginCast(selectedTarget);
		}

		/// <summary>
		/// Performs checks after casting finishes and before power is deducted
		/// </summary>
		public override bool CheckEndCast(GameLiving selectedTarget)
		{
			return base.CheckEndCast(selectedTarget);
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

			if (target.effectListComponent.ContainsEffectForEffectType(eEffect.SpeedOfSound))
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
