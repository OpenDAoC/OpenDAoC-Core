using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Text;
using DOL.Database;

namespace DOL.GS
{
	public class Spell : Skill, ICustomParamsValuable
	{
		private static FrozenDictionary<eDamageType, string> _damageTypeToStringMap =
			new Dictionary<eDamageType, string>()
			{
				{ eDamageType.Natural, "essence" },
				{ eDamageType.Crush, "crush" },
				{ eDamageType.Slash , "slash" },
				{ eDamageType.Thrust , "thrust" },
				{ eDamageType.Body , "body" },
				{ eDamageType.Cold , "cold" },
				{ eDamageType.Energy , "energy" },
				{ eDamageType.Heat , "heat" },
				{ eDamageType.Matter , "matter" },
				{ eDamageType.Spirit , "spirit" }
			}.ToFrozenDictionary();

		protected readonly string m_description = string.Empty;
		protected readonly eSpellTarget m_target = eSpellTarget.NONE;
		protected readonly eSpellType m_spelltype;
		protected readonly int m_range = 0;
		protected readonly int m_radius = 0;
		protected double m_value = 0;
		protected double m_damage = 0;
		protected readonly eDamageType m_damageType = eDamageType.Natural;
		protected byte m_concentration = 0;
		protected int m_duration = 0;
		protected readonly int m_frequency = 0;
		protected readonly int m_pulse = 0;
		protected readonly int m_pulse_power = 0;
		protected int m_power = 0;
		protected int m_casttime = 0;
		protected readonly int m_recastdelay = 0;
		protected readonly int m_reshealth = 0;
		protected readonly int m_resmana = 0;
		protected readonly int m_lifedrain_return = 0;
		protected readonly int m_amnesia_chance = 0;
		protected readonly string m_message1 = string.Empty;
		protected readonly string m_message2 = string.Empty;
		protected readonly string m_message3 = string.Empty;
		protected readonly string m_message4 = string.Empty;
		protected readonly ushort m_effectID = 0;
		protected readonly int m_instrumentRequirement = 0;
		protected readonly int m_spellGroup = 0;
		protected readonly int m_effectGroup = 0;
		protected readonly int m_subSpellID = 0;
        protected readonly int m_sharedtimergroup = 0; 
		protected readonly bool m_moveCast = false;
		protected readonly bool m_uninterruptible = false;
		protected readonly bool m_isfocus = false;
        protected readonly bool m_minotaurspell = false;
        // warlocks
        protected readonly bool m_isprimary = false;
		protected readonly bool m_issecondary = false;
		protected bool m_inchamber = false;
		protected bool m_costpower = true;
		protected readonly bool m_allowbolt = false;
		protected int m_overriderange = 0;
		protected bool m_isShearable = false;
		// tooltip
		protected ushort m_tooltipId = 0;

		// params
		public Dictionary<string, object> CustomParamsDictionary { get; set; }

		/// <summary>Optional snare immunity duration in milliseconds.</summary>
		public int? SnareImmunityDuration { get; }

		#region member access properties
		#region warlocks
		public bool IsPrimary
		{
			get { return m_isprimary; }
		}

		public bool IsSecondary
		{
			get { return m_issecondary; }
		}

		public bool InChamber
		{
			get { return m_inchamber; }
			set { m_inchamber = value; }
		}

		public bool CostPower
		{
			get { return m_costpower; }
			set { m_costpower = value; }
		}

		public bool AllowBolt
		{
			get { return m_allowbolt; }
		}

		public int OverrideRange
		{
			get { return m_overriderange; }
			set { m_overriderange = value; }
		}
		#endregion
		public ushort ClientEffect
		{
			get { return m_effectID; }
		}

		public string Description
		{
			get { return m_description; }
		}

        public int SharedTimerGroup
        {
            get { return m_sharedtimergroup; }
        }

		public virtual eSpellTarget Target
		{
			get { return m_target; }
		}

		public virtual int Range
		{
			get
			{
				if (m_overriderange != 0 && m_range != 0)
					return m_overriderange;
				else
					return m_range;
			}
		}

		public int Power
		{
			get
			{
				if (!m_costpower)
					return 0;
				else
					return m_power;
			}
			set
			{
				m_power = value;
			}
		}

		public int CastTime
		{
			get
			{
				if (m_inchamber)
					return 0;
				else
					return m_casttime;
			}
			set { m_casttime = value; }
		}

		public double Damage
		{
			get { return m_damage; }
			set { m_damage = value; }
		}

		public eDamageType DamageType
		{
			get { return m_damageType; }
		}

		public virtual eSpellType SpellType
		{
			get { return m_spelltype; }
		}

		public int Duration
		{
			get { return m_duration; }
            set { m_duration = value; }
		}

		public virtual int Frequency
		{
			get { return m_frequency; }
		}

		public virtual int Pulse
		{
			get { return m_pulse; }
		}

		public int PulsePower
		{
			get { return m_pulse_power; }
		}

		public int Radius
		{
			get { return m_radius; }
		}

		public int RecastDelay
		{
			get { return m_recastdelay; }
		}

		public int ResurrectHealth
		{
			get { return m_reshealth; }
		}

		public int ResurrectMana
		{
			get { return m_resmana; }
		}

		public double Value
		{
			get { return m_value; }
			set { m_value = value; }
		}

		public byte Concentration
		{
			get { return m_concentration; }
			set { m_concentration = value; }
		}

		public int LifeDrainReturn
		{
			get { return m_lifedrain_return; }
		}

		public int AmnesiaChance
		{
			get { return m_amnesia_chance; }
		}

		public string Message1 { get { return m_message1; } }
		public string Message2 { get { return m_message2; } }
		public string Message3 { get { return m_message3; } }
		public string Message4 { get { return m_message4; } }

		public override eSkillPage SkillType
		{
			get { return NeedInstrument ? eSkillPage.Songs : eSkillPage.Spells; }
		}

		public int InstrumentRequirement
		{
			get { return m_instrumentRequirement; }
		}

		public int Group
		{
			get { return m_spellGroup; }
		}

		public int EffectGroup
		{
			get { return m_effectGroup; }
		}

		public int SubSpellID
		{
			get { return m_subSpellID; }
		}

		public bool MoveCast
		{
			get { return m_moveCast; }
		}

		public bool Uninterruptible
		{
			get { return m_uninterruptible; }
		}
		
		public virtual bool IsFocus
		{
			get { return m_isfocus; }
		}

		/// <summary>
		/// This spell can be sheared even if cast by self
		/// </summary>
		public bool IsShearable
		{
			get { return m_isShearable; }
			set { m_isShearable = value; }
		}

		public bool IsDynamic;

		/// <summary>
		/// Is this spell harmful?
		/// </summary>
		public bool IsHarmful => Target switch
		{
			eSpellTarget.ENEMY or
			eSpellTarget.AREA or
			eSpellTarget.CONE => SpellType != eSpellType.Charm,
			_ => false
		};

		/// <summary>
		/// Is this spell Helpful?
		/// </summary>
		public bool IsHelpful => !IsHarmful;

		/// <summary>
		/// Is this a buff spell?
		/// </summary>
		public bool IsBuff => IsHelpful && (Duration > 0 || Concentration > 0);

		public bool IsDebuff => IsHarmful && (Duration > 0 || Concentration > 0);

		/// <summary>
		/// Is this a healing spell?
		/// </summary>
		public bool IsHealing => SpellType switch
		{
			eSpellType.CureAll or
			eSpellType.CureDisease or
			eSpellType.CureMezz or
			eSpellType.CureNearsight or
			eSpellType.CureNearsightCustom or
			eSpellType.CureNearsightFixed or
			eSpellType.CurePoison or
			eSpellType.CombatHeal or
			eSpellType.Heal or
			eSpellType.HealOverTime or
			eSpellType.HealthRegenBuff or
			eSpellType.MercHeal or
			eSpellType.OmniHeal or
			eSpellType.PBAoEHeal or
			eSpellType.SpreadHeal or
			eSpellType.SummonHealingElemental => true,
			_ => false,
		};

		#endregion

		/// <summary>
		/// Returns the string representation of the Spell
		/// </summary>
		/// <returns></returns>
		public override string ToString()
		{
			return new StringBuilder(32)
				.Append("Name=").Append(Name)
				.Append(", ID=").Append(ID)
				.Append(", SpellType=").Append(SpellType)
				.ToString();
		}

        public Spell(DbSpell dbspell, int requiredLevel)
            : this(dbspell, requiredLevel, false)
        {
        }

        public Spell(string name, int spellId, ushort icon, int level, int tooltipId, eSpellType type)
            : base(name, spellId, icon, level, tooltipId)
        {
			m_spelltype = type;
        }

        public Spell(DbSpell dbspell, int requiredLevel, bool minotaur)
			: base(dbspell.Name, dbspell.SpellID, (ushort) dbspell.Icon, requiredLevel, dbspell.TooltipId)
		{
			m_description = dbspell.Description;
			m_target = Enum.Parse<eSpellTarget>(dbspell.Target, true);
            m_spelltype = Enum.Parse<eSpellType>(dbspell.Type, true);
			m_range = dbspell.Range;
			m_radius = dbspell.Radius;
			m_value = dbspell.Value;
			m_damage = dbspell.Damage;
			m_damageType = (eDamageType) dbspell.DamageType;
			m_concentration = (byte) dbspell.Concentration;
			m_duration = dbspell.Duration * 1000;
			m_frequency = dbspell.Frequency * 100;
			m_pulse = dbspell.Pulse;
			m_pulse_power = dbspell.PulsePower;
			m_power = dbspell.Power;
			m_casttime = (int) (dbspell.CastTime * 1000);
			m_recastdelay = dbspell.RecastDelay * 1000;
			m_reshealth = dbspell.ResurrectHealth;
			m_resmana = dbspell.ResurrectMana;
			m_lifedrain_return = dbspell.LifeDrainReturn;
			m_amnesia_chance = dbspell.AmnesiaChance;
			m_message1 = dbspell.Message1;
			m_message2 = dbspell.Message2;
			m_message3 = dbspell.Message3;
			m_message4 = dbspell.Message4;
			m_effectID = (ushort) dbspell.ClientEffect;
			m_instrumentRequirement = dbspell.InstrumentRequirement;
			m_spellGroup = dbspell.SpellGroup;
			m_effectGroup = dbspell.EffectGroup;
			m_subSpellID = dbspell.SubSpellID;
			m_moveCast = dbspell.MoveCast;
			m_uninterruptible = dbspell.Uninterruptible;
			m_isfocus = dbspell.IsFocus;
			// warlocks
			m_isprimary = dbspell.IsPrimary;
			m_issecondary = dbspell.IsSecondary;
			m_allowbolt = dbspell.AllowBolt;
			m_sharedtimergroup = dbspell.SharedTimerGroup;
			m_minotaurspell = minotaur;
			// Params
			this.Init(dbspell.CustomValues, param => param.KeyName, param => param.Value);
			this.PrewarmParamValue<ushort>(nameof(InternalIconID));
			this.PrewarmParamList<int>(nameof(MultipleSubSpells));
			this.PrewarmParamValue<bool>(nameof(AllowCoexisting));
			if (CustomParamsExtensions.IsSuccessfulRetrieval(this.TryGetParamSingle(nameof(SnareImmunityDuration), out int immunityDuration)) && immunityDuration > 0)
				SnareImmunityDuration = immunityDuration;
		}

		/// <summary>
		/// Make a copy of a spell but change the spell type
		/// Usefull for customization of spells by providing custom spell handelers
		/// </summary>
		/// <param name="spell"></param>
		/// <param name="spellType"></param>
		public Spell(Spell spell, eSpellType spellType) :
			base(spell.Name, spell.ID, spell.Icon, spell.Level, spell.InternalID)
		{
			m_description = spell.Description;
			m_target = spell.Target;
			m_spelltype = spellType; // replace SpellType
			m_range = spell.Range;
			m_radius = spell.Radius;
			m_value = spell.Value;
			m_damage = spell.Damage;
			m_damageType = spell.DamageType;
			m_concentration = spell.Concentration;
			m_duration = spell.Duration;
			m_frequency = spell.Frequency;
			m_pulse = spell.Pulse;
			m_pulse_power = spell.PulsePower;
			m_power = spell.Power;
			m_casttime = spell.CastTime;
			m_recastdelay = spell.RecastDelay;
			m_reshealth = spell.ResurrectHealth;
			m_resmana = spell.ResurrectMana;
			m_lifedrain_return = spell.LifeDrainReturn;
			m_amnesia_chance = spell.AmnesiaChance;
			m_message1 = spell.Message1;
			m_message2 = spell.Message2;
			m_message3 = spell.Message3;
			m_message4 = spell.Message4;
			m_effectID = spell.ClientEffect;
			m_icon = spell.Icon;
			m_instrumentRequirement = spell.InstrumentRequirement;
			m_spellGroup = spell.Group;
			m_effectGroup = spell.EffectGroup;
			m_subSpellID = spell.SubSpellID;
			m_moveCast = spell.MoveCast;
			m_uninterruptible = spell.Uninterruptible;
			m_isfocus = spell.IsFocus;
			m_isprimary = spell.IsPrimary;
			m_issecondary = spell.IsSecondary;
			m_allowbolt = spell.AllowBolt;
			m_sharedtimergroup = spell.SharedTimerGroup;
			m_minotaurspell = spell.m_minotaurspell;
			// Params
			CustomParamsDictionary = new(spell.CustomParamsDictionary);
			SnareImmunityDuration = spell.SnareImmunityDuration;
		}

		/// <summary>
		/// Make a shallow copy of this spell
		/// Always make a copy before attempting to modify any of the spell values
		/// </summary>
		/// <returns></returns>
		public virtual Spell Copy()
		{
			return (Spell)MemberwiseClone();
		}

		public override Skill Clone()
		{
			return (Spell)MemberwiseClone();
		}

		#region Spell Helpers

		public bool IsSnare => SpellType is
			eSpellType.SpeedDecrease or
			eSpellType.StyleSpeedDecrease or
			eSpellType.UnbreakableSpeedDecrease or
			eSpellType.PreventFlight or
			eSpellType.DamageSpeedDecrease or
			eSpellType.HereticSpeedDecrease or
			eSpellType.DamageSpeedDecreaseNoVariance or
			eSpellType.HereticDamageSpeedDecrease or
			eSpellType.VampSpeedDecrease or
			eSpellType.WarlockSpeedDecrease;

		public bool IsPoisonEffect
		{
			get
			{
				switch (ID)
				{
					case 8096: // Weak Essence of Weariness
					case 8097: // Essence of Weariness
					case 8100: // Weak Essence of Lethargy
					case 8101: // Essence of Lethargy
					case 30000: // Minor Lethal Poison
					case 30001: // Minor Weakening Poison
					case 30002: // Minor Imbalancing Poison
					case 30003: // Minor Infectious Serum
					case 30004: // Lesser Lethal Poison
					case 30005: // Lesser Weakening Poison
					case 30006: // Lethal Strike
					case 30007: // Lesser Imbalancing Poison
					case 30008: // Lethal Poison
					case 30009: // Major Weakening Poison
					case 30010: // Major Imbalancing Poison
					case 30012: // Major Lethal Poison
					case 30014: // Lesser Infectious Serum
					case 30015: // Greater Weakening Poison
					case 30016: // Greater Imbalancing Poison
					case 30017: // Greater Lethal Poison
					case 30019: // Minor Enervating Poison
					case 30022: // Minor Crippling Poison
					case 30024: // Minor Lethal Venom
					case 30025: // Infectious Serum
					case 30026: // Lesser Crippling Poison
					case 30028: // Lesser Enervating Poison
					case 30029: // Lesser Lethal Venom
					case 30030: // Major Crippling Poison
					case 30034: // Major Lethal Venom
					case 30036: // Major Enervating Poison
					case 30037: // Major Infectious Serum
					case 30039: // Greater Lethal Venom
					case 30041: // Greater Crippling Poison
					case 30044: // Insidious Lethal Venom
					case 30046: // Greater Enervating Poison
					case 30047: // Greater Infectious Serum
					case 30049: // Lifebane
					case 300211: // Minor Enervating Poison
					case 300281: // Lesser Enervating Poison
					case 300311: // Major Enervating Poison
					case 300461: // Greater Enervating Poison
						return true;
					default:
						return false;
				}
			}
		}

        /// <summary>
        /// Whether or not the spell is instant cast.
        /// </summary>
        public bool IsInstantCast
        {
            get
            {
                return (CastTime <= 0);
            }
        }
        
        /// <summary>
        /// Whether or not the spell is Point Blank Area of Effect
        /// </summary>
        public bool IsPBAoE
        {
        	get
        	{
        		return (Range == 0 && IsAoE);
        	}
        }

		/// <summary>
		/// Whether or not this spell need Instrument (and is a Song)
		/// </summary>
		public bool NeedInstrument
        {
        	get
        	{
        		return InstrumentRequirement != 0;
        	}
        }

		/// <summary>
		/// Whether or not this spell is an Area of Effect Spell
		/// </summary>
		public bool IsAoE
        {
        	get
        	{
        		return Radius > 0;
        	}
        }

		/// <summary>
		/// Whether this spell Has valid SubSpell 
		/// </summary>
		public bool HasSubSpell
        {
        	get
        	{
        		return SubSpellID > 0 || MultipleSubSpells.Count > 0;
        	}
        }

		/// <summary>
		/// Whether this spell has a recast delay (cooldown)
		/// </summary>
		public bool HasRecastDelay
        {
        	get
        	{
        		return RecastDelay > 0;
        	}
        }

		/// <summary>
		/// Whether this spell is concentration based
		/// </summary>
		public bool IsConcentration
        {
        	get
        	{
        		return Concentration > 0;
        	}
        }

		/// <summary>
		/// Whether this spell has power usage.
		/// </summary>
		public bool UsePower
        {
        	get
        	{
        		return Power != 0;
        	}
        }

		/// <summary>
		/// Whether this spell has pulse power usage.
		/// </summary>
		public bool UsePulsePower
        {
        	get
        	{
        		return PulsePower != 0;
        	}
        }

		/// <summary>
		/// Whether this Spell is a pulsing spell (Song/Chant)
		/// </summary>
		public bool IsPulsing
        {
        	get
        	{
        		return Pulse != 0;
        	}
        }

		/// <summary>
		/// Whether this Spell is a Song/Chant
		/// </summary>
		public bool IsChant
        {
        	get
        	{
        		return IsPulsing && !IsFocus;
        	}
        }

		/// <summary>
		/// Whether this Spell is a Pulsing Effect (Dot/Hot...)
		/// </summary>
		public bool IsPulsingEffect
        {
        	get
        	{
        		return Frequency > 0 && !IsPulsing;
        	}
        }

		#endregion
		#region utils

		public ushort InternalIconID
		{
			get
			{
				_ = this.TryGetParamSingle(nameof(InternalIconID), out ushort result);
				return result;
			}
		}

		public IList<int> MultipleSubSpells
		{
			get
			{
				if (CustomParamsExtensions.IsSuccessfulRetrieval(this.TryGetParamList(nameof(MultipleSubSpells), out List<int> result)))
					return result;
				else
					return Array.Empty<int>();
			}
		}

		public bool AllowCoexisting
		{
			get
			{
				_ = this.TryGetParamSingle(nameof(AllowCoexisting), out bool result);
				return result;
			}
		}

		public int CalculateEffectiveRange(GameLiving caster)
		{
			return caster.castingComponent.CalculateSpellRange(this);
		}

		public bool RequiresLosCheck()
		{
			return Target is not eSpellTarget.SELF and not eSpellTarget.GROUP and not eSpellTarget.CONE and not eSpellTarget.PET && Range > 0;
		}

		public string DamageTypeToString()
		{
			return _damageTypeToStringMap.TryGetValue(DamageType, out string result) ? result : $"<{DamageType}>";
		}

		#endregion
	}
}
