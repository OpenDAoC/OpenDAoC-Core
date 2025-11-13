using System.Collections.Generic;
using System.Linq;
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
                Name = "Charge Speed Boost",
                Description = "Increases the player's movement rate.",
                Duration = SPEED_DURATION,
                Value = 135,
                Icon = 932,
                ClientEffect = 932,
                Target = "Self",
                RecastDelay = GetReUseDelay(0),
                Type = eSpellType.SpeedEnhancement.ToString(),
                EffectGroup = 10,
                PackageID = "Charge_Speed",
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

            // Create the Charge effect (endurance benefit, 15s)
            ChargeECSGameEffect chargeEffect = ECSGameEffectFactory.Create(
                new(living, CHARGE_DURATION, 1, spellHandler),
                static (in ECSGameEffectInitParams i) => new ChargeECSGameEffect(i));

            // Cast the speed spell (135% speed boost, 7s)
            player.CastSpell(this);

            // Link the speed effect to the charge effect by finding the one with our specific spell ID
            // This allows us to cancel just the speed on attack while keeping the endurance benefit
            var speedEffects = living.effectListComponent.GetSpellEffects(eEffect.MovementSpeedBuff);
            chargeEffect.SpeedEffect = speedEffects.FirstOrDefault(e => e.SpellHandler?.Spell?.ID == SPELL_ID);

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
