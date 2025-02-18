using System;
using System.Collections;
using System.Collections.Generic;
using DOL.Database;
using DOL.GS.Spells;

namespace DOL.GS.RealmAbilities
{
    /// <summary>
    /// Minion Rescue RA
    /// </summary>
    public class BlissfulIgnoranceAbility : RR5RealmAbility
    {
		private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public const int DURATION = 30 * 1000;

        public BlissfulIgnoranceAbility(DbAbility dba, int level) : base(dba, level) { }

        /// <summary>
        /// Action
        /// </summary>
        /// <param name="living"></param>
        public override void Execute(GameLiving living)
        {
            if (CheckPreconditions(living, DEAD | SITTING | MEZZED | STUNNED)) return;

            GamePlayer player = living as GamePlayer;
            if (player != null)
            {
                /*BlissfulIgnoranceEffect BlissfulIgnorance = (BlissfulIgnoranceEffect)player.EffectList.GetOfType(typeof(BlissfulIgnoranceEffect));
                if (BlissfulIgnorance != null)
                    BlissfulIgnorance.Cancel(false);

                new BlissfulIgnoranceEffect().Start(player);*/

                Hashtable table_spells = new Hashtable();
				foreach (Spell spell in SkillBase.GetSpellList("Savagery"))
				{
                    if (spell.Group==0 || spell.Target != eSpellTarget.SELF)
                        continue;

                    if (spell.Level <= player.GetSpellLine("Savagery").Level)
					{
						if (!table_spells.ContainsKey(spell.Group))
                            table_spells.Add(spell.Group, spell);
						else
						{
                            Spell oldspell = (Spell)table_spells[spell.Group];
							if (spell.Level > oldspell.Level)
                                table_spells[spell.Group] = spell;
						}
					}
				}
				foreach (object obj in table_spells.Values)
				{
                    if (obj == null || !(obj is Spell)) continue;
                    Spell spell = obj as Spell;
                    try
					{
						DbSpell db = new DbSpell();
                        db.ClientEffect = spell.ClientEffect;
						db.Icon = spell.Icon;
						db.Name = spell.Name;
						db.Description = spell.Description;
						db.Duration = spell.Duration / 1000;
                        db.Power = 0;
						db.Value = spell.Value;
	                    db.Message1 = string.Empty;
	                    db.Message2 = string.Empty;
	                    db.Message3 = string.Empty;
	                    db.Message4 = string.Empty;
                        db.Type = (spell.SpellType).ToString();
                        db.Target = "Self";
                        db.MoveCast = true;
                        db.Uninterruptible = true;
						
						SpellHandler handler = ScriptMgr.CreateSpellHandler(player, new Spell(db, 0), SkillBase.GetSpellLine("Savagery")) as SpellHandler;
                        if(handler!=null)
                            handler.StartSpell(player);
					}
					catch (Exception e)
					{
						if (log.IsErrorEnabled)
							log.Error("RR5 Savage : use spell, ", e);
					}
				}
            }
            DisableSkill(living);
        }

        public override int GetReUseDelay(int level)
        {
            return 600;
        }

        public override int CostForUpgrade(int level)
        {
            return 7;
        }

        public override bool CheckRequirement(GamePlayer player)
        {
            return player.Level >= 40;
        }

        public override int MaxLevel => 1;

        public override void AddEffectsInfo(IList<string> list)
        {
            list.Add("No penality Hit from self buffs. 30s duration, 5min RUT.");
            list.Add("");
            list.Add("Target: Self");
            list.Add("Duration: 30s");
            list.Add("Casting time: Instant");
        }

    }
}
