using System.Collections.Generic;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.Spells;

namespace DOL.GS.RealmAbilities
{
    public class ChargeAbility(DbAbility dba, int level) : TimedRealmAbility(dba, level), ISpellCastingAbilityHandler
    {
        /// <summary>
        /// Spell ID for the Charge spell which is used to identify the spell.
        /// </summary>
        public const int SPELL_ID = 30_678;
        public const int CHARGE_DURATION = 15000; // in milliseconds
        private const int SPEED_DURATION = 7;     // in seconds
        private const int UPGRADE_COSTS = 7;
        private const int MAX_LEVEL = 1;
        private const int REQUIRED_PLAYER_LEVEL = 40;

        private DbSpell _dbSpell;
        public override string KeyName => dba.KeyName;
        public override string Name => dba.Name;
        public override ushort Icon => (ushort)dba.IconID;
        public override int MaxLevel => MAX_LEVEL;
        public Spell Spell { get; private set; }
        public SpellLine SpellLine { get; private set; }
        public Ability Ability => this;

        protected virtual void CreateSpell()
        {
            // Create spell on demand
            _dbSpell = new DbSpell
            {
                SpellID = SPELL_ID,
                Name = "Change Speed Boost",
                Description = "Increases the player's movement rate.",
                Duration = SPEED_DURATION,
                Value = 135,
                Icon = 932,
                ClientEffect = 932,
                Target = "Self",
                RecastDelay = GetReUseDelay(0),
                Type = eSpellType.SpeedEnhancement.ToString(),
                EffectGroup = 10,
                PackageID = "Change_Speed",
                TooltipId = 932
            };

            Spell = new Spell(_dbSpell, REQUIRED_PLAYER_LEVEL);
            SpellLine = GlobalSpellsLines.RealmSpellsSpellLine;
        }

        public override void Execute(GameLiving living)
        {
            if (living is not GamePlayer player) return;
            if (CheckPreconditions(living, DEAD | SITTING | MEZZED | STUNNED)) return;

            if (ServerProperties.Properties.ENABLE_CHARGE_TARGET && (living.TargetObject is not GamePlayer ||
                                                                     (living.TargetObject is GamePlayer enemy &&
                                                                      enemy.Realm == living.Realm)))
            {
                player.Out.SendMessage($"You can only charge enemy players.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                return;
            }

            CreateSpell();
            ISpellHandler spellHandler = ScriptMgr.CreateSpellHandler(player, Spell, SpellLine);
            ECSGameEffectFactory.Create(new(living, CHARGE_DURATION, 1, spellHandler), static (in ECSGameEffectInitParams i) => new ChargeECSGameEffect(i));
            player.CastSpell(this);
            DisableSkill(player);
        }

        /// <summary>
        /// Reuse delay in seconds
        /// </summary>
        /// <param name="level"></param>
        /// <returns>Reuse delay in seconds</returns>
        public override int GetReUseDelay(int level)
        {
            return 300; // = 5 Minutes
        }

        /// <summary>
        /// Charge costs 7 points to upgrade
        /// </summary>
        /// <param name="level">can be ignored,  it's only 1 level</param>
        /// <returns></returns>
        public override int CostForUpgrade(int level)
        {
            return UPGRADE_COSTS;
        }

        public override bool CheckRequirement(GamePlayer player)
        {
            return player.Level >= REQUIRED_PLAYER_LEVEL;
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
            list.Add($"Re-Use Time: {GetReUseDelay(0) / 60} minutes");
        }
    }
}
