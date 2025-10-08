using DOL.Database;
using DOL.GS.Effects;
using DOL.GS.PacketHandler;
using DOL.GS.Spells;
using System.Collections.Generic;
using static StackExchange.Redis.Role;

namespace DOL.GS.RealmAbilities
{
    public class AtlasOF_Viper : TimedRealmAbility
    {
        private const int VIPER_SPELL_EFFECT_ID = 866;

        public AtlasOF_Viper(DbAbility dba, int level) : base(dba, level) { }
        int m_duration = 30000; // 30s
        

        public override int MaxLevel { get { return 1; } }
        public override int CostForUpgrade(int level) { return 14; }
        public override int GetReUseDelay(int level) { return 1800; } // 30 mins
        public override bool CheckRequirement(GamePlayer player) { return player.Level >= 40; }
        public override void Execute(GameLiving living)
        {
            GamePlayer player = living as GamePlayer;
            if (CheckPreconditions(living, DEAD | SITTING | MEZZED | STUNNED)) return;

            DisableSkill(living);

            SendCasterSpellEffectAndCastMessage(living, VIPER_SPELL_EFFECT_ID, true);
            

            ECSGameEffectFactory.Create(new(player, m_duration, 1, CreateSpell(living)), static (in ECSGameEffectInitParams i) => new AtlasOF_ViperECSEffect(i));
        }
        
        private SpellHandler CreateSpell(GameLiving owner)
        {
            DbSpell tmpSpell = new DbSpell();
            tmpSpell.Name = "Viper";
            tmpSpell.Icon = 4283;
            tmpSpell.ClientEffect = VIPER_SPELL_EFFECT_ID;
            tmpSpell.Damage = 0;
            tmpSpell.DamageType = 0;
            tmpSpell.Target = eSpellTarget.SELF.ToString();
            tmpSpell.Radius = 0;
            tmpSpell.Type = eSpellType.OffensiveProc.ToString();
            tmpSpell.Value = 0;
            tmpSpell.Duration = 30;
            tmpSpell.Pulse = 0;
            tmpSpell.PulsePower = 0;
            tmpSpell.Power = 0;
            tmpSpell.CastTime = 0;
            tmpSpell.EffectGroup = 0;
            tmpSpell.Range = 0;
            tmpSpell.Description = "Your damage-over-time poisons will deal double damage.";
            SpellLine spellLine = GlobalSpellsLines.RealmSpellsSpellLine;
            return ScriptMgr.CreateSpellHandler(owner, new Spell(tmpSpell, 0) , spellLine) as SpellHandler;
        }

        public override IList<string> DelveInfo
        {
            get
            {
                var delveInfoList = new List<string>();
                delveInfoList.Add("Damage-Over-Time effects will deal double damage for 30 seconds");
                delveInfoList.Add("Casting time: instant");

                return delveInfoList;
            }
        }
        
        public override void AddEffectsInfo(IList<string> list)
        {
            list.Add("Damage-Over-Time effects will deal double damage for 30 seconds");
            list.Add("Casting time: instant");
        }
    }
}