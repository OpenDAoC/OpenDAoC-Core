using System;
using System.Collections.Generic;
using System.Reflection;
using DOL.Database;
using DOL.GS;
using DOL.GS.Bots;
using DOL.GS.RealmAbilities;
using DOL.GS.SkillHandler;
using DOL.GS.Tests.Integration;

namespace Blackthorn.Bots.Tests;

public sealed partial class AutonomousBotWorldTests
{
    // The small test world has no class career tables. Keep its realm career across refreshes,
    // and expose injected class abilities through the same specialization API as production.
    private sealed class BotTestRealmSpecialization : LiveRealmAbilitiesSpecialization
    {
        public BotTestRealmSpecialization() : base("bot-test-ras", "Realm Abilities", 0, 990500) { }
        public override bool AllowSave => true;
        public Ability ClassAbility { get; set; }
        protected override List<Ability> GetAbilitiesForLiving(GameLiving living, int level)
        {
            List<Ability> abilities = base.GetAbilitiesForLiving(living, level);
            if (ClassAbility != null) abilities.Add(ClassAbility);
            return abilities;
        }
    }

    private static DbAbility BotAbilityRecord(string key, int id) => new()
    {
        KeyName = key, Name = key, Description = key, AbilityID = id
    };

    private sealed class BotTestRealmCatalogue : IDisposable
    {
        private readonly Dictionary<int, List<string>> _classes = (Dictionary<int, List<string>>) typeof(SkillBase)
            .GetField("m_classRealmAbilities", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        private readonly Dictionary<string, DbAbility> _abilities = (Dictionary<string, DbAbility>) typeof(SkillBase)
            .GetField("m_abilityIndex", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        private readonly Dictionary<string, DbAbility> _previous = new();
        private readonly int _classId;
        private readonly List<string> _previousClass;

        public BotTestRealmCatalogue(BotPlayer bot, params RealmAbility[] abilities)
        {
            _classId = bot.CharacterClass.ID;
            _classes.TryGetValue(_classId, out _previousClass);
            List<string> keys = new();
            foreach (RealmAbility ability in abilities)
            {
                _abilities.TryGetValue(ability.KeyName, out DbAbility previous);
                _previous.Add(ability.KeyName, previous);
                DbAbility record = BotAbilityRecord(ability.KeyName, ability.ID);
                record.Implementation = ability.GetType().FullName;
                _abilities[ability.KeyName] = record;
                keys.Add(ability.KeyName);
            }
            _classes[_classId] = keys;
        }

        public void Dispose()
        {
            if (_previousClass == null) _classes.Remove(_classId);
            else _classes[_classId] = _previousClass;
            foreach (var entry in _previous)
            {
                if (entry.Value == null) _abilities.Remove(entry.Key);
                else _abilities[entry.Key] = entry.Value;
            }
        }
    }

    private void WithRealmAbilityBot(Action<BotPlayer> test, eCharacterClass characterClass = eCharacterClass.Armsman)
    {
        Region region = EnsureWorld();
        long previousTime = TestWorld.GameLoopTime;
        GamePlayer gm = TestWorld.CreatePlayer(region, 30000, 30000, privLevel: 2);
        BotParty party = null;
        try
        {
            TestWorld.SetGameLoopTime(10000);
            Assert.True(AutoBotManager.TrySpawn(gm, 1, BotRoles.RealmOf(characterClass), 50, characterClass,
                out party, out string error), error);
            BotPlayer bot = Assert.Single(party.Members);
            EnterWorld(bot);
            bot.AddSpecialization(new BotTestRealmSpecialization());
            test(bot);
        }
        finally
        {
            if (party != null) AutoBotManager.Delete(party);
            TestWorld.RemovePlayer(gm);
            TestWorld.SetGameLoopTime(previousTime);
        }
    }

    [Fact]
    public void RealmTrainingSavesForActivesAndNeverOverspends()
    {
        WithRealmAbilityBot(bot =>
        {
            RealmAbility purge = new PurgeAbility(BotAbilityRecord("Purge", 9501), 0);
            RealmAbility strength = new RAStrengthEnhancer(BotAbilityRecord("AugStr", 9502), 0);
            using var catalogue = new BotTestRealmCatalogue(bot, strength, purge);
            int cost = purge.CostForUpgrade(0);
            bot.RealmLevel = cost - 1;
            Assert.False(bot.TrainRealmAbilities());
            Assert.Empty(bot.GetRealmAbilities());
            bot.RealmLevel = cost;
            Assert.True(bot.TrainRealmAbilities());
            Assert.Equal(1, Assert.Single(bot.GetRealmAbilities()).Level);
            Assert.Equal(0, bot.RealmSpecialtyPoints);
            bot.RealmLevel++;
            Assert.True(bot.TrainRealmAbilities());
            Assert.Equal(1, bot.GetAbility("AugStr").Level);
            Assert.True(bot.AbilityBonus[eProperty.Strength] > 0);
            Assert.Equal(0, bot.RealmSpecialtyPoints);
            Assert.False(bot.TrainRealmAbilities());
        });
    }

    [Fact]
    public void RealmTrainingHonorsPrerequisitesMaximumRanksAndRole()
    {
        WithRealmAbilityBot(bot =>
        {
            RealmAbility firstAid = new AtlasOF_FirstAid(BotAbilityRecord("AtlasOF_FirstAid", 9503), 0);
            RealmAbility ignorePain = new AtlasOF_IgnorePain(BotAbilityRecord("AtlasOF_IgnorePain", 9504), 0);
            bot.RealmLevel = 100;
            using (var catalogue = new BotTestRealmCatalogue(bot, ignorePain))
                Assert.False(bot.TrainRealmAbilities());
            Assert.Null(bot.GetAbility("AtlasOF_IgnorePain"));
            using (var catalogue = new BotTestRealmCatalogue(bot, ignorePain, firstAid))
                Assert.True(bot.TrainRealmAbilities());
            Assert.Equal(1, bot.GetAbility("AtlasOF_IgnorePain").Level);
            Assert.InRange(bot.GetAbility("AtlasOF_FirstAid").Level, 1, firstAid.MaxLevel);
            Assert.True(bot.RealmSpecialtyPoints >= 0);

            bot.Role = BotRole.Caster;
            RealmAbility strength = new RAStrengthEnhancer(BotAbilityRecord("AugStr", 9505), 0);
            RealmAbility dexterity = new RADexterityEnhancer(BotAbilityRecord("AugDex", 9506), 0);
            int spent = bot.RealmLevel - bot.RealmSpecialtyPoints;
            bot.RealmLevel = spent + 1;
            using var roleCatalogue = new BotTestRealmCatalogue(bot, strength, dexterity);
            Assert.True(bot.TrainRealmAbilities());
            Assert.Null(bot.GetAbility("AugStr"));
            Assert.Equal(1, bot.GetAbility("AugDex").Level);
        });
    }

    [Fact]
    public void CombatRealmHealUsesPlayerQueueAndRespectsCooldown()
    {
        WithRealmAbilityBot(bot =>
        {
            var heal = new XIgnorePainAbility(BotAbilityRecord("IgnorePain", 9507), 1);
            bot.AddRealmAbility(heal, false);
            bot.RefreshSpecDependantSkills(false);
            bot.Health = bot.MaxHealth / 4;
            int before = bot.Health;
            GameNPC enemy = new() { Name = "ability target" };
            TestWorld.AddNpc(enemy, bot.CurrentRegion, bot.X + 100, bot.Y, bot.Z);
            try
            {
                Assert.True((bool) InvokeBrain(bot, "TryCombatAbility", enemy, TestWorld.GameLoopTime));
                Assert.Equal(before, bot.Health); // Request is handled by the ECS casting service.
                TestWorld.Advance(100);
                Assert.True(bot.Health > before);
                Assert.True(bot.GetSkillDisabledDuration(heal) > 0);
                TestWorld.Tick(2000);
                bot.Health = before;
                Assert.False((bool) InvokeBrain(bot, "TryCombatAbility", enemy, TestWorld.GameLoopTime));
            }
            finally { enemy.Delete(); }
        });
    }

    [Fact]
    public void ClassCombatActiveUsesHandlerAndDoesNotRepeatDuringCooldown()
    {
        WithRealmAbilityBot(bot =>
        {
            var handlers = (Dictionary<string, Func<IAbilityActionHandler>>) typeof(SkillBase)
                .GetField("m_abilityActionHandler", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            handlers.TryGetValue(Abilities.Berserk, out var previous);
            handlers[Abilities.Berserk] = () => new BerserkAbilityHandler();
            Ability berserk = new(BotAbilityRecord(Abilities.Berserk, 9508), 1);
            ((BotTestRealmSpecialization) bot.GetSpecializationByName("bot-test-ras")).ClassAbility = berserk;
            bot.AddAbility(berserk, false);
            GameNPC enemy = new() { Name = "berserk target" };
            TestWorld.AddNpc(enemy, bot.CurrentRegion, bot.X + 100, bot.Y, bot.Z);
            try
            {
                Assert.True((bool) InvokeBrain(bot, "TryCombatAbility", enemy, TestWorld.GameLoopTime));
                TestWorld.Advance(100);
                Assert.True(bot.GetSkillDisabledDuration(berserk) > 0);
                Assert.NotNull(EffectListService.GetEffectOnTarget(bot, eEffect.Berserk));
                TestWorld.Tick(2000);
                Assert.False((bool) InvokeBrain(bot, "TryCombatAbility", enemy, TestWorld.GameLoopTime));
            }
            finally
            {
                enemy.Delete();
                if (previous == null) handlers.Remove(Abilities.Berserk);
                else handlers[Abilities.Berserk] = previous;
            }
        }, eCharacterClass.Berserker);
    }

    [Fact]
    public void RealmTrainingHonorsCharacterLevelAndDoesNotBuyFreeRankFiveAbilities()
    {
        WithRealmAbilityBot(bot =>
        {
            bot.Level = 10;
            bot.RealmLevel = 100;
            RealmAbility[] available =
            {
                new PurgeAbility(BotAbilityRecord("Purge", 9509), 0),
                new RR5RealmAbility(BotAbilityRecord("IgnorePain", 9510), 0)
            };
            using var catalogue = new BotTestRealmCatalogue(bot, available);
            Assert.False(bot.TrainRealmAbilities());
            Assert.Empty(bot.GetRealmAbilities());
        });
    }

    [Fact]
    public void BotsDiscoverUnlistedAbilitiesFromTheSameCatalogueAsPlayers()
    {
        WithRealmAbilityBot(bot =>
        {
            var unlisted = new TimedRealmAbility(BotAbilityRecord("test-new-class-ra", 9511), 0);
            var free = new RR5RealmAbility(BotAbilityRecord("test-free-rr5", 9512), 0);
            using var catalogue = new BotTestRealmCatalogue(bot, free, unlisted);
            GamePlayer player = TestWorld.CreatePlayer(bot.CurrentRegion, bot.X + 200, bot.Y,
                characterClass: bot.CharacterClass.ID);
            try
            {
                player.Level = bot.Level;
                player.AddSpecialization(new BotTestRealmSpecialization());
                int cost = unlisted.CostForUpgrade(0);
                player.RealmLevel = cost;
                bot.RealmLevel = cost;
                RealmAbility offeredToPlayer = Assert.Single(RealmAbilityTraining.GetAvailableAbilities(player));
                RealmAbility offeredToBot = Assert.Single(RealmAbilityTraining.GetAvailableAbilities(bot));
                Assert.Equal("test-new-class-ra", offeredToPlayer.KeyName);
                Assert.Equal(offeredToPlayer.KeyName, offeredToBot.KeyName);
                Assert.Equal(RealmAbilityTrainingResult.InvalidLevel,
                    RealmAbilityTraining.TryTrain(player, offeredToPlayer, offeredToPlayer.MaxLevel + 1, out _));
                Assert.Equal(RealmAbilityTrainingResult.Success,
                    RealmAbilityTraining.TryTrain(player, offeredToPlayer, 1, out int paid));
                player.RefreshSpecDependantSkills(false);
                Assert.Equal(cost, paid);
                Assert.True(bot.TrainRealmAbilities());
                Assert.Equal(player.RealmSpecialtyPoints, bot.RealmSpecialtyPoints);
                Assert.Equal(player.GetAbility(unlisted.KeyName).Level, bot.GetAbility(unlisted.KeyName).Level);
                Assert.Equal(0, bot.RealmSpecialtyPoints);
            }
            finally { TestWorld.RemovePlayer(player); }
        });
    }

    [Fact]
    public void SharedRealmTrainerChargesOnlyNewRanksAndEnforcesPrerequisites()
    {
        WithRealmAbilityBot(bot =>
        {
            var firstAid = new AtlasOF_FirstAid(BotAbilityRecord("test-trainer-firstaid", 9513), 0);
            var ignorePain = new AtlasOF_IgnorePain(BotAbilityRecord("test-trainer-ignorepain", 9514), 0);
            using var catalogue = new BotTestRealmCatalogue(bot, firstAid, ignorePain);
            bot.RealmLevel = 100;
            List<RealmAbility> offered = RealmAbilityTraining.GetAvailableAbilities(bot);
            Assert.Equal(RealmAbilityTrainingResult.RequirementsNotMet,
                RealmAbilityTraining.TryTrain(bot, offered[1], 1, out _));
            int firstCost = firstAid.CostForUpgrade(0) + firstAid.CostForUpgrade(1);
            Assert.Equal(RealmAbilityTrainingResult.Success,
                RealmAbilityTraining.TryTrain(bot, offered[0], 2, out int paid));
            Assert.Equal(firstCost, paid);
            bot.RefreshSpecDependantSkills(false);
            Assert.Equal(RealmAbilityTrainingResult.Success,
                RealmAbilityTraining.TryTrain(bot, offered[0], 3, out paid));
            Assert.Equal(firstAid.CostForUpgrade(2), paid);
            Assert.Equal(100 - firstCost - paid, bot.RealmSpecialtyPoints);
            Assert.Equal(RealmAbilityTrainingResult.AlreadyTrained,
                RealmAbilityTraining.TryTrain(bot, offered[0], 3, out _));
            int spent = 100 - bot.RealmSpecialtyPoints;
            bot.RealmLevel = spent;
            Assert.Equal(RealmAbilityTrainingResult.InsufficientPoints,
                RealmAbilityTraining.TryTrain(bot, offered[1], 1, out _));
            Assert.Equal(0, bot.RealmSpecialtyPoints);
            Assert.Equal(3, RealmAbilityTraining.GetTrainedLevel(bot, firstAid.KeyName));
        });
    }

    [Fact]
    public void CombatAbilityConditionsAvoidWastingResourcesAndAllowPurgeWhileControlled()
    {
        WithRealmAbilityBot(bot =>
        {
            Assert.False((bool) InvokeBrain(bot, "ShouldUseCombatAbility", "IgnorePain", null));
            bot.Health = bot.MaxHealth / 4;
            Assert.True((bool) InvokeBrain(bot, "ShouldUseCombatAbility", "IgnorePain", null));
            bot.IsStunned = true;
            Assert.True((bool) InvokeBrain(bot, "ShouldUseCombatAbility", "Purge", null));
            Assert.False((bool) InvokeBrain(bot, "ShouldUseCombatAbility", "IgnorePain", null));
            bot.IsStunned = false;
            Assert.False((bool) InvokeBrain(bot, "ShouldUseCombatAbility", "Purge", null));
            Assert.False((bool) InvokeBrain(bot, "TryCombatAbility", null, TestWorld.GameLoopTime));
        });
    }
}
