using System.Collections.Generic;
using DOL.Database;
using DOL.GS.Effects;
using DOL.GS.PacketHandler;
using DOL.GS.Spells;

namespace DOL.GS.RealmAbilities
{
    public class AtlasOF_ShadowRun : TimedRealmAbility
    {
        public AtlasOF_ShadowRun(DbAbility dba, int level) : base(dba, level) { }
        
        int m_duration = 60000; // 60s (1 minute)

        public override int MaxLevel { get { return 1; } }
        public override int CostForUpgrade(int level) { return 10; }
        public override int GetReUseDelay(int level) { return 1800; } // 30 mins
        public override bool CheckRequirement(GamePlayer player) { return player.Level >= 40; }

        public override void Execute(GameLiving living)
        {
            GamePlayer player = living as GamePlayer;
            if (CheckPreconditions(living, DEAD | SITTING | MEZZED | STUNNED)) return;

            // Check if player is stealthed
            if (!player.IsStealthed)
            {
                player.Out.SendMessage("You must be stealthed to use Shadow Run!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            DisableSkill(living);

            ECSGameEffectFactory.Create(new(player, m_duration, 1, CreateSpell(living)), static (in ECSGameEffectInitParams i) => new AtlasOF_ShadowRunECSEffect(i));
        }
        
        private SpellHandler CreateSpell(GameLiving owner)
        {
            DbSpell tmpSpell = new DbSpell();
            tmpSpell.Name = "Shadow Run";
            tmpSpell.Icon = 4278;
            tmpSpell.ClientEffect = 7014;
            tmpSpell.Damage = 0;
            tmpSpell.DamageType = 0;
            tmpSpell.Target = eSpellTarget.SELF.ToString();
            tmpSpell.Radius = 0;
            tmpSpell.Type = eSpellType.OffensiveProc.ToString();
            tmpSpell.Value = 0;
            tmpSpell.Duration = 60;
            tmpSpell.Pulse = 0;
            tmpSpell.PulsePower = 0;
            tmpSpell.Power = 0;
            tmpSpell.CastTime = 0;
            tmpSpell.EffectGroup = 0; // stacks with other damage adds
            tmpSpell.Range = 0;
            tmpSpell.Description = "Stay stealthed when taking damage and bypass next positional requirement. Effect ends on attack.";
            SpellLine spellLine = GlobalSpellsLines.RealmSpellsSpellLine;
            return ScriptMgr.CreateSpellHandler(owner, new Spell(tmpSpell, 0) , spellLine) as SpellHandler;
        }

        public override IList<string> DelveInfo
        {
            get
            {
                var delveInfoList = new List<string>();
                delveInfoList.Add("Remain stealthed when taking damage.");
                delveInfoList.Add("Your next positional style ignores positioning requirements.");
                delveInfoList.Add("Effect ends when you attack, granting brief CC immunity.");
                delveInfoList.Add("Duration: 60 seconds or until attack");
                delveInfoList.Add("Casting time: instant");

                return delveInfoList;
            }
        }
        
        public override void AddEffectsInfo(IList<string> list)
        {
            list.Add("Remain stealthed when taking damage.");
            list.Add("Your next positional style ignores positioning requirements.");
            list.Add("Effect ends when you attack, granting brief CC immunity.");
            list.Add("Duration: 60 seconds or until attack");
            list.Add("Casting time: instant");
        }
    }
}