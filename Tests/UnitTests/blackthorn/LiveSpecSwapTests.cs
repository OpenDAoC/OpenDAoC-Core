using DOL.Database;
using DOL.AI.Brain;
using DOL.GS;
using DOL.GS.PacketHandler;
using DOL.GS.RealmAbilities;
using DOL.GS.Spells;
using System.Reflection;

namespace Blackthorn.UnitTests;

public sealed class LiveSpecSwapTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Swap_EndsPetLifetimeEvenWhenAnotherPetIsTargeted(bool targetOtherPet)
    {
        var player = new TestPlayer();
        var pet = new TestPet { Name = "Outgoing spec pet" };
        var brain = new ControlledMobBrain(player) { Body = pet };
        player.InitControlledBrainArray(1);
        player.ControlledBrain = brain;
        var handler = new SpellHandler(player,
            new Spell(new DbSpell { Name = "Summon regression pet", Type = nameof(eSpellType.SummonDruidPet), Target = "Self" }, 50),
            new SpellLine("swap-test-pets", "Test pets", "swap-test-spec", false));
        var lifetime = new ECSGameSpellEffect(new(pet, 60000, 1, handler));
        lifetime.EffectType = eEffect.Pet;
        Assert.True(lifetime.Start());
        if (targetOtherPet)
        {
            var otherPet = new GameNPC { Name = "Another controlled pet" };
            otherPet.SetOwnBrain(new ControlledMobBrain(player));
            player.TargetObject = otherPet;
        }

        try
        {
            player.EndOutgoingEffects();
            Assert.True(lifetime.IsEnded, "The outgoing spec's pet must be released before its skills change.");
        }
        finally
        {
            lifetime.End();
            pet.effectListComponent.BeginTick();
            pet.effectListComponent.EndTick();
        }
    }

    [Theory]
    [InlineData("missing-level")]
    [InlineData("unknown-ra|1")]
    [InlineData("invalid-ra|-1")]
    public void Swap_RejectsInvalidRealmAbilityBeforeChangingSkills(string serializedAbilities)
    {
        var player = new TestPlayer();
        player.Apply(5);

        Assert.Throws<InvalidOperationException>(() => player.Apply(1, serializedAbilities));

        Assert.Equal(5, player.GetAbility("swap-test").Level);
    }

    [Fact]
    public void Swap_ActivatesStoredRealmAbilities_AndRemovesThemWhenLeavingSlot()
    {
        const string key = "live-swap-regression-ra";
        var index = (Dictionary<string, DbAbility>)typeof(SkillBase)
            .GetField("m_abilityIndex", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        index.Add(key, new DbAbility
        {
            KeyName = key, Name = "Swap regression RA", Description = "",
            AbilityID = 31001, InternalID = 31001,
            Implementation = typeof(RealmAbility).FullName
        });
        try
        {
            var player = new TestPlayer();
            player.Apply(1, key + "|1");

            Assert.IsType<RealmAbility>(player.GetAbility(key));
            Assert.Single(player.GetRealmAbilities());

            player.Apply(1);
            Assert.Null(player.GetAbility(key));
            Assert.Empty(player.GetRealmAbilities());
        }
        finally
        {
            index.Remove(key);
        }
    }

    [Fact]
    public void Swap_DowngradesAbilities_AndCanRestoreOutgoingBuild()
    {
        var player = new TestPlayer();
        player.Apply(5);
        Assert.Equal(5, player.GetAbility("swap-test").Level);

        player.Apply(1);
        Assert.Equal(1, player.GetAbility("swap-test").Level);

        player.Apply(5);
        Assert.Equal(5, player.GetAbility("swap-test").Level);
    }

    [Fact]
    public void Swap_PreservesAbsoluteCooldown_AndClearsPendingBackupInput()
    {
        var player = new TestPlayer();
        player.Apply(5);
        Ability ability = player.GetAbility("swap-test");
        player.DisableSkill(ability, 60000);
        int remaining = player.GetSkillDisabledDuration(ability);
        player.styleComponent.AwaitingBackupInput = true;

        player.Apply(1);

        Assert.Equal(remaining, player.GetSkillDisabledDuration(player.GetAbility("swap-test")));
        Assert.False(player.styleComponent.AwaitingBackupInput);
        Assert.Null(player.styleComponent.NextCombatStyle);
        Assert.Null(player.styleComponent.NextCombatBackupStyle);
    }

    [Fact]
    public void SwapState_RejectsDisconnectedPlayer_BeforeDatabaseAccess()
    {
        Assert.False(SpecSwapService.TryValidateLiveSwapState(new TestPlayer(), out string message));
        Assert.Equal("You must be in the world to switch specs.", message);
    }

    private sealed class TestPlayer : BTPlayer
    {
        private readonly TestSpecialization _spec = new();

        public TestPlayer() : base(new GameClient(null)
        {
            Out = new DummyPacketLib(),
            Account = new DbAccount { Name = "live-spec-test", Language = "EN", Characters = [] }
        }, new DbCoreCharacter { Name = "SpecTest", Level = 50, Class = (int)eCharacterClass.Armsman })
        {
            SetCharacterClass((int)eCharacterClass.Armsman);
            AddSpecialization(_spec, false);
            AddSpecialization(new LiveRealmAbilitiesSpecialization("swap-test-ras", "Realm abilities", 0, 31002), false);
        }

        public void Apply(int level, string realmAbilities = "") => ApplyStoredSpecSkills(new DBSpec
        {
            SerializedSpecs = level.ToString(),
            SerializedRealmAbilities = realmAbilities,
            AutomaticBackupStyles = string.Empty
        });

        public override void LoadClassSpecializations(bool sendMessages) { }
        public void EndOutgoingEffects() => EndOutgoingSpecEffects();
        public override void LoadClassSpecFromString(string serializedSpecs) => _spec.Level = int.Parse(serializedSpecs);
    }

    private sealed class TestSpecialization() : Specialization("swap-test-spec", "Swap test", 0)
    {
        public override List<Ability> GetAbilitiesForLiving(GameLiving living) =>
            [new Ability("swap-test", "Swap test", "", 31000, 0, Level, 31000)];
    }

    private sealed class TestPet : GameNPC
    {
        public override bool IsAlive => true;
    }
}
