using DOL.GS.Effects;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.Language;
using System;
using System.Collections.Generic;

namespace DOL.GS.Spells
{
	/// <summary>
	/// Reduce range needed to cast the spell
	/// </summary>
	[SpellHandler(eSpellType.Nearsight)]
	public class NearsightSpellHandler : ImmunityEffectSpellHandler
	{
		public override string ShortDescription => $"Reduces the target's attack and spell casting range by {Spell.Value}%{GetFrequencyAndDurationSuffix()}.";

		public NearsightSpellHandler(GameLiving caster, Spell spell, SpellLine spellLine) : base(caster, spell, spellLine) { }

        public override ECSGameSpellEffect CreateECSEffect(in ECSGameEffectInitParams initParams)
        {
            return ECSGameEffectFactory.Create(initParams, static (in i) => new NearsightECSGameEffect(i));
        }

        protected override int CalculateEffectDuration(GameLiving target)
        {
            int baseDur = base.CalculateEffectDuration(target);
			if (target is BTPlayer p && p.BolsterType == EBolsterType.Thidranki)
			{
                baseDur = Math.Min(Properties.THID_MAX_CC_DURATION, baseDur);
            }
			return baseDur;
        }
        public override void ApplyEffectOnTarget(GameLiving target)
        {
			target.StartInterruptTimer(target.SpellInterruptDuration, AttackData.eAttackType.Spell, Caster);
			//Nearsight Immunity check
			if (target.HasAbility(Abilities.NSImmunity))
			{
				MessageToCaster("Your target can't be nearsighted!", eChatType.CT_SpellResisted);
				SendEffectAnimation(target, 0, false, 0);
				return;
			}
			if (EffectListService.GetEffectOnTarget(target, eEffect.Nearsight) != null)
            {
				MessageToCaster("Your target already has this effect!", eChatType.CT_SpellResisted);
				SendEffectAnimation(target, 0, false, 0);
				//target.StartInterruptTimer(target.SpellInterruptDuration, AttackData.eAttackType.Spell, Caster);
				return;
			}
			if (EffectListService.GetEffectOnTarget(target, eEffect.NearsightImmunity) != null)
			{
				MessageToCaster("Your target is immune to this effect!", eChatType.CT_SpellResisted);
				SendEffectAnimation(target, 0, false, 0);
				
				return;
			}
			base.ApplyEffectOnTarget(target);
        }

        /// <summary>
        /// Calculates chance of spell getting resisted
        /// </summary>
        /// <param name="target">the target of the spell</param>
        /// <returns>chance that spell will be resisted for specific target</returns>
        public override double CalculateSpellResistChance(GameLiving target)
        {
            //Bonedancer rr5. NS effect removed in BT
            // if (target.EffectList.GetOfType<AllureofDeathEffect>() != null)
            //{
            //    return AllureofDeathEffect.nschance;
            //}
            return base.CalculateSpellResistChance(target);
        }

		/// <summary>
		/// When an applied effect starts
		/// duration spells only
		/// </summary>
		/// <param name="effect"></param>
		public override void OnEffectStart(GameSpellEffect effect)
		{
			//GameSpellEffect mezz = SpellHandler.FindEffectOnTarget(effect.Owner, "Mesmerize");
 		//	if(mezz != null) mezz.Cancel(false);
			//// percent category
			//effect.Owner.DebuffCategory[eProperty.ArcheryRange] += (int)Spell.Value;
			//effect.Owner.DebuffCategory[eProperty.SpellRange] += (int)Spell.Value;
			//SendEffectAnimation(effect.Owner, 0, false, 1);
			//MessageToLiving(effect.Owner, Spell.Message1, eChatType.CT_Spell);
			//Message.SystemToArea(effect.Owner, Util.MakeSentence(Spell.Message2, effect.Owner.GetName(0, false)), eChatType.CT_Spell, effect.Owner);
		}

		/// <summary>
		/// When an applied effect expires.
		/// Duration spells only.
		/// </summary>
		/// <param name="effect">The expired effect</param>
		/// <param name="noMessages">true, when no messages should be sent to player and surrounding</param>
		/// <returns>immunity duration in milliseconds</returns>
		public override int OnEffectExpires(GameSpellEffect effect, bool noMessages)
		{
			//// percent category
			//effect.Owner.DebuffCategory[eProperty.ArcheryRange] -= (int)Spell.Value;
			//effect.Owner.DebuffCategory[eProperty.SpellRange] -= (int)Spell.Value;
			//if (!noMessages) {
			//	MessageToLiving(effect.Owner, Spell.Message3, eChatType.CT_SpellExpires);
			//	Message.SystemToArea(effect.Owner, Util.MakeSentence(Spell.Message4, effect.Owner.GetName(0, false)), eChatType.CT_SpellExpires, effect.Owner);
			//}
			return 60000;
		}

		/// <summary>
		/// Delve Info
		/// </summary>
		public override IList<string> DelveInfo
		{
			get
			{
				// value should be in percents
				/*
				 * <Begin Info: Encrust Eyes>
				 * Function: nearsight
				 * Target's effective range of all their ranged attacks (archery and magic) reduced.
				 *  
				 * Value: 25%
				 * Target: Targetted
				 * Range: 2300
				 * Duration: 2:0 min
				 * Power cost: 5
				 * Casting time:      2.0 sec
				 * Damage: Matter
				 *  
				 * <End Info>
				 */

				var list = new List<string>();

                list.Add(LanguageMgr.GetTranslation((Caster as GamePlayer).Client, "NearsightSpellHandler.DelveInfo.Function", (Spell.SpellType.ToString() == string.Empty ? "(not implemented)" : Spell.SpellType.ToString())));
				list.Add(" "); //empty line
				list.Add(ShortDescription);
				list.Add(" "); //empty line
                if (Spell.Damage != 0)
                    list.Add(LanguageMgr.GetTranslation((Caster as GamePlayer).Client, "DelveInfo.Damage", Spell.Damage.ToString("0.###;0.###'%'")));
                if (Spell.Value != 0)
                    list.Add(string.Format(LanguageMgr.GetTranslation((Caster as GamePlayer).Client, "DelveInfo.Value", (int)Spell.Value)) + "%");
                list.Add(LanguageMgr.GetTranslation((Caster as GamePlayer).Client, "DelveInfo.Target", Spell.Target));
                if (Spell.Range != 0)
                    list.Add(LanguageMgr.GetTranslation((Caster as GamePlayer).Client, "DelveInfo.Range", Spell.Range));
                if (Spell.Duration >= ushort.MaxValue * 1000)
                    list.Add(LanguageMgr.GetTranslation((Caster as GamePlayer).Client, "DelveInfo.Duration" + " Permanent."));
				else if(Spell.Duration > 60000)
                    list.Add(string.Format(LanguageMgr.GetTranslation((Caster as GamePlayer).Client, "DelveInfo.Duration") + Spell.Duration/60000 + ":" + (Spell.Duration%60000/1000).ToString("00") + " min"));
                else if (Spell.Duration != 0)
                    list.Add(LanguageMgr.GetTranslation((Caster as GamePlayer).Client, "DelveInfo.Duration") + (Spell.Duration / 1000).ToString("0' sec';'Permanent.';'Permanent.'"));
                if (Spell.Frequency != 0)
                    list.Add(LanguageMgr.GetTranslation((Caster as GamePlayer).Client, "DelveInfo.Frequency", (Spell.Frequency * 0.001).ToString("0.0")));
                if (Spell.Power != 0)
                    list.Add(LanguageMgr.GetTranslation((Caster as GamePlayer).Client, "DelveInfo.PowerCost", Spell.Power.ToString("0;0'%'")));
                list.Add(LanguageMgr.GetTranslation((Caster as GamePlayer).Client, "DelveInfo.CastingTime", (Spell.CastTime * 0.001).ToString("0.0## sec;-0.0## sec;'instant'")));
                if (Spell.RecastDelay > 60000)
                    list.Add(LanguageMgr.GetTranslation((Caster as GamePlayer).Client, "DelveInfo.RecastTime") + (Spell.RecastDelay / 60000).ToString() + ":" + (Spell.RecastDelay % 60000 / 1000).ToString("00") + " min");
                else if (Spell.RecastDelay > 0)
                    list.Add(LanguageMgr.GetTranslation((Caster as GamePlayer).Client, "DelveInfo.RecastTime") + (Spell.RecastDelay / 1000).ToString() + " sec");
                if (Spell.Concentration != 0)
                    list.Add(LanguageMgr.GetTranslation((Caster as GamePlayer).Client, "DelveInfo.ConcentrationCost", Spell.Concentration));
                if (Spell.Radius != 0)
                    list.Add(LanguageMgr.GetTranslation((Caster as GamePlayer).Client, "DelveInfo.Radius", Spell.Radius));
                if (Spell.DamageType != eDamageType.Natural)
                    list.Add(LanguageMgr.GetTranslation((Caster as GamePlayer).Client, "DelveInfo.Damage", GlobalConstants.DamageTypeToName(Spell.DamageType)));

				return list;
			}
		}
	}

	/// <summary>
	/// Reduce efficacity of nearsight effect
	/// </summary>
	[SpellHandler(eSpellType.NearsightReduction)]
	public class NearsightReductionSpellHandler : SpellHandler
	{
		public override string ShortDescription => $"Nearsight spells cast upon the caster's group are reduced in effectiveness by {Spell.Value}%, or outright resisted{GetFrequencyAndDurationSuffix()}.";

		public NearsightReductionSpellHandler(GameLiving caster, Spell spell, SpellLine spellLine) : base(caster, spell, spellLine) { }

		/// <summary>
		/// called after normal spell cast is completed and effect has to be started
		/// </summary>
		public override void FinishSpellCast(GameLiving target)
		{
			m_caster.Mana -= PowerCost(target);
			base.FinishSpellCast(target);
		}
	}
}
