using System.Collections.Generic;
using DOL.Database;
using DOL.GS.Effects;
using DOL.GS.Spells;

namespace DOL.GS.RealmAbilities
{
    public class AtlasOF_ShadowRun : TimedRealmAbility
    {
        public AtlasOF_ShadowRun(DbAbility dba, int level) : base(dba, level) { }
        
        int m_duration = 3000; // 3s

        public override int MaxLevel { get { return 1; } }
        public override int CostForUpgrade(int level) { return 10; }
        public override int GetReUseDelay(int level) { return 1800; } // 30 mins
        public override bool CheckRequirement(GamePlayer player) { return player.Level >= 40; }

        public override void Execute(GameLiving living)
        {
            GamePlayer player = living as GamePlayer;
            if (CheckPreconditions(living, DEAD | SITTING | MEZZED | STUNNED)) return;

            //DisableSkill(living);

            new AtlasOF_ShadowRunECSEffect(new ECSGameEffectInitParams(player, m_duration, 1, CreateSpell(living)));
        }
        
        private SpellHandler CreateSpell(GameLiving owner)
        {
            DbSpell tmpSpell = new DbSpell();
            tmpSpell.Name = "Shadow Run";
            tmpSpell.Icon = 4278;
            tmpSpell.ClientEffect = 7014;
            tmpSpell.Damage = 0;
            tmpSpell.DamageType = 0;
            tmpSpell.Target = "Self";
            tmpSpell.Radius = 0;
            tmpSpell.Type = eSpellType.OffensiveProc.ToString();
            tmpSpell.Value = 0;
            tmpSpell.Duration = 3;
            tmpSpell.Pulse = 0;
            tmpSpell.PulsePower = 0;
            tmpSpell.Power = 0;
            tmpSpell.CastTime = 0;
            tmpSpell.EffectGroup = 0; // stacks with other damage adds
            tmpSpell.Range = 0;
            tmpSpell.Description = "Allows the next positional style to ignore requirements, and provides immunity to one crowd control effect.";
            SpellLine spellLine = GlobalSpellsLines.RealmSpellsSpellLine;
            return ScriptMgr.CreateSpellHandler(owner, new Spell(tmpSpell, 0) , spellLine) as SpellHandler;
        }

        public override IList<string> DelveInfo
        {
            get
            {
                var delveInfoList = new List<string>();
                delveInfoList.Add("Your next positional style ignores positioning requirements.");
                delveInfoList.Add("Immunity to one crowd control effect.");
                delveInfoList.Add("Duration: 3 seconds");
                delveInfoList.Add("Casting time: instant");

                return delveInfoList;
            }
        }
        
        public override void AddEffectsInfo(IList<string> list)
        {
            list.Add("Your next positional style ignores positioning requirements.");
            list.Add("Immunity to one crowd control effect.");
            list.Add("Duration: 3 seconds");
            list.Add("Casting time: instant");
        }
    }
}