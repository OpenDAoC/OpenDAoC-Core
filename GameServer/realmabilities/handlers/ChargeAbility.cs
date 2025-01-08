using System.Collections.Generic;
using System.Reflection;
using DOL.GS;
using DOL.GS.PacketHandler;
using DOL.GS.Effects;
using DOL.Database;
using DOL.GS.Spells;
using static System.Net.Mime.MediaTypeNames;

namespace DOL.GS.RealmAbilities
{
	public class ChargeAbility : TimedRealmAbility, ISpellCastingAbilityHandler
	{
		public const int DURATION = 15000;
		public const int SPEED_DURATION = 7000;

		private DbSpell m_speed_dbspell;
		private Spell m_speed_spell = null;
		private SpellLine m_speed_spellline;
		private GamePlayer m_player;
		public ChargeAbility(DbAbility dba, int level) : base(dba, level) { }

		public Spell Spell { get { return m_speed_spell; } }
		public SpellLine SpellLine { get { return m_speed_spellline; } }
		public Ability Ability { get { return this; } }

        // no charge when snared - not used for BT
		/*  
        public override bool CheckPreconditions(GameLiving living, long bitmask)
		{
        		lock (living.EffectList)
        	{
				var effect = EffectListService.GetSpellEffectOnTarget(living, eEffect.MovementSpeedDebuff);
        		if (effect != null && effect.SpellHandler.Spell.Value != 99)
        	{
				GamePlayer player = living as GamePlayer;
        			if (player != null) player.Out.SendMessage("You may not use this ability while snared!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
        			return true;
			 }
        }
        	return base.CheckPreconditions(living, bitmask);
        }
        */ 

        public virtual void CreateSpell()
		{
			m_speed_spell = SkillBase.GetSpellByID(30678);
			m_speed_spellline = new SpellLine(GlobalSpellsLines.Realm_Spells, string.Empty, string.Empty, true);
		}
		public override void Execute(GameLiving living)
		{
			if (living == null) return;
			if (CheckPreconditions(living, DEAD | SITTING | MEZZED | STUNNED)) return;
            
            if (ServerProperties.Properties.ENABLE_CHARGE_TARGET && (living.TargetObject is not GamePlayer ||
                                                                     (living.TargetObject is GamePlayer enemy && enemy.Realm == living.Realm)))
			{
				if(living is GamePlayer p)p.Out.SendMessage($"You can only charge enemy players.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}
			if (living is GamePlayer player)
				m_player = player;

			ChargeECSGameEffect charge = (ChargeECSGameEffect)EffectListService.GetEffectOnTarget(living, eEffect.Charge);
			if (charge != null)
				charge.Cancel(false);

			CreateSpell();

			new ChargeECSGameEffect(new ECSGameEffectInitParams(living, DURATION, 1, null));

			if (m_speed_spell != null)
				m_player.CastSpell(m_speed_spell, m_speed_spellline, this);
		}

		public override int GetReUseDelay(int level)
		{
			return 900;
			/*
			if(ServerProperties.Properties.USE_NEW_ACTIVES_RAS_SCALING)
			{
				switch (level)
				{
					case 1: return 900;
					case 2: return 600;
					case 3: return 300;
					case 4: return 180;
					case 5: return 90;
					default: return 600;
				}				
			}
			else
			{
				switch (level)
				{
						case 1: return 900;
						case 2: return 300;
						case 3: return 90;
				}
				return 600;
			}*/
		}
		public override int MaxLevel { get { return 1; } }

		public override bool CheckRequirement(GamePlayer player)
		{
			return player.Level >= 40;
		}

		public override void AddDelve(ref MiniDelveWriter w)
		{
			w.AddKeyValuePair("Charge: ", "The user does not consume endurance while sprinting for 15 seconds and recieves a 135% speed boost for the first 7 seconds. This speed boost only breaks upon taking any offensive action or when its duration runs out. This ability does not grant CC immunity.");
		}
		
		public override void AddEffectsInfo(IList<string> list)
		{
			list.Add("Target: Self");
			list.Add("Duration: 15 sec - Sprint cost");
			list.Add("Duration: 7 sec - Speed Boost");
			list.Add("Casting time: instant");
		}

		public override void AddReUseDelayInfo(IList<string> list)
		{
			list.Add("Re-Use Time: 5 minutes");
		}
	}
}
