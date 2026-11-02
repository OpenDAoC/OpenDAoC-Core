using System.Reflection;
using Blackthorn.GameLab;
using DOL.Database;
using DOL.GS;
using DOL.GS.ServerProperties;
using DOL.GS.Spells;

namespace Blackthorn.GameServer.IntegrationTests.Gameplay;

/// <summary>
/// Theurgist summons consume a slot of the player-level pet counter and must release it when
/// the pet dies, despawns, or expires. A leak would permanently block new summons once the cap
/// is reached.
/// </summary>
[Collection("game-server")]
public sealed class TheurgistPetCountTests
{
    private const int PetTemplateId = 990_701;
    private const int SummonSpellId = 990_702;

    [Fact]
    public void Dead_pet_releases_its_pet_limit_slot()
    {
        using var scenario = new PetScenario();
        GameLabWorld game = scenario.Game;
        SummonTheurgistPet handler = scenario.Summon(scenario.Target);

        Assert.IsType<TheurgistIcePet>(handler.Pet);
        AssertPetCount(scenario.Player, 1);

        handler.Pet.ProcessDeath(null, null);
        game.AdvanceBy(TimeSpan.FromMilliseconds(250));

        AssertPetCount(scenario.Player, 0);
        game.ShouldHaveNoErrors();
    }

    [Fact]
    public void Player_can_resummon_after_the_pet_died()
    {
        using var scenario = new PetScenario();
        GameLabWorld game = scenario.Game;
        SummonTheurgistPet first = scenario.Summon(scenario.Target);
        first.Pet.ProcessDeath(null, null);

        game.AdvanceBy(TimeSpan.FromMilliseconds(250));
        AssertPetCount(scenario.Player, 0);

        SummonTheurgistPet second = CreateHandler(scenario.Player);
        Assert.True(second.CheckBeginCast(scenario.Target));
        second.ApplyEffectOnTarget(scenario.Target);
        scenario.Track(second);

        Assert.NotSame(first.Pet, second.Pet);
        AssertPetCount(scenario.Player, 1);
        game.ShouldHaveNoErrors();
    }

    [Fact]
    public void Expired_pet_releases_its_pet_limit_slot_once()
    {
        using var scenario = new PetScenario();
        GameLabWorld game = scenario.Game;
        SummonTheurgistPet handler = scenario.Summon(scenario.Target, durationSeconds: 1);
        AssertPetCount(scenario.Player, 1);

        game.AdvanceBy(TimeSpan.FromMilliseconds(1_500));

        Assert.False(handler.Pet.IsAlive);
        AssertPetCount(scenario.Player, 0);

        SummonTheurgistPet next = CreateHandler(scenario.Player);
        Assert.True(next.CheckBeginCast(scenario.Target));
        next.ApplyEffectOnTarget(scenario.Target);
        scenario.Track(next);
        AssertPetCount(scenario.Player, 1);
        game.ShouldHaveNoErrors();
    }

    [Fact]
    public void Cap_still_blocks_a_new_pet_but_releases_slots_after_all_pets_die()
    {
        using var scenario = new PetScenario();
        GameLabWorld game = scenario.Game;
        int cap = Properties.THEURGIST_PET_CAP;
        for (int i = 0; i < cap; i++)
        {
            scenario.Summon(scenario.Target);
            AssertPetCount(scenario.Player, i + 1);
        }

        game.AdvanceBy(TimeSpan.FromMilliseconds(100));
        Assert.Equal(cap, scenario.Player.Value.PetCount);

        SummonTheurgistPet blocked = CreateHandler(scenario.Player);
        Assert.False(blocked.CheckBeginCast(scenario.Target));
        Assert.Contains(scenario.Player.Output.Messages, message => message.Text == "You have too many controlled creatures!");

        foreach (GameSummonedPet pet in scenario.Pets)
            pet.ProcessDeath(null, null);

        game.AdvanceBy(TimeSpan.FromMilliseconds(250));

        AssertPetCount(scenario.Player, 0);

        SummonTheurgistPet resummoned = CreateHandler(scenario.Player);
        Assert.True(resummoned.CheckBeginCast(scenario.Target));
        resummoned.ApplyEffectOnTarget(scenario.Target);
        scenario.Track(resummoned);
        AssertPetCount(scenario.Player, 1);
        game.ShouldHaveNoErrors();
    }

    private static SummonTheurgistPet CreateHandler(GameLabPlayer player, int durationSeconds = 60)
    {
        var dbSpell = new DbSpell
        {
            SpellID = SummonSpellId,
            Name = "Call Ice Elemental",
            Type = eSpellType.SummonTheurgistPet.ToString(),
            Target = eSpellTarget.ENEMY.ToString(),
            LifeDrainReturn = PetTemplateId,
            Duration = durationSeconds,
            Damage = -100,
            Value = 50,
            Range = 0,
            CastTime = 0
        };
        var spell = new Spell(dbSpell, 50);
        var line = new SpellLine("Theurgist pet test", "Theurgist pet test", "Theurgist", true);
        return new SummonTheurgistPet(player.Value, spell, line);
    }

    private static void AssertPetCount(GameLabPlayer player, int expected)
    {
        Assert.Equal(expected, player.Value.PetCount);
        Assert.InRange(player.Value.PetCount, 0, Properties.THEURGIST_PET_CAP);
    }

    /// <summary>
    /// Owns the GameLab world and the shared NPC template, removing both at the end of a test.
    /// </summary>
    private sealed class PetScenario : IDisposable
    {
        private static readonly PropertyInfo NpcManagerProperty = typeof(DOL.GS.GameServer).GetProperty(
            nameof(DOL.GS.GameServer.NpcManager),
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;

        private readonly object? _previousNpcManager;
        private readonly List<GameSummonedPet> _pets = [];

        public PetScenario()
        {
            Game = GameLabWorld.Start();
            _previousNpcManager = NpcManagerProperty.GetValue(DOL.GS.GameServer.Instance);
            if (DOL.GS.GameServer.Instance.NpcManager is null)
                NpcManagerProperty.SetValue(DOL.GS.GameServer.Instance, new NpcManager(DOL.GS.GameServer.Instance));
            Player = Game.SpawnPlayer(builder => builder
                .Named("Theurgist")
                .InRealm(eRealm.Albion)
                .AsClass(eCharacterClass.Theurgist)
                .AtLevel(50));
            Target = Game.SpawnNpc(() => new GameNPC(), "target", near: Player).Value;
            Target.Realm = eRealm.None;
            Target.Level = 50;
            Target.Health = Target.MaxHealth;
            NpcTemplateMgr.AddTemplate(new NpcTemplate
            {
                TemplateId = PetTemplateId,
                Name = "summoned ice elemental",
                Level = "50"
            });
        }

        public GameLabWorld Game { get; }
        public GameLabPlayer Player { get; }
        public GameNPC Target { get; }
        public IReadOnlyList<GameSummonedPet> Pets => _pets;

        public SummonTheurgistPet Summon(GameNPC target, int durationSeconds = 60)
        {
            SummonTheurgistPet handler = CreateHandler(Player, durationSeconds);
            Assert.True(handler.CheckBeginCast(target));
            handler.ApplyEffectOnTarget(target);
            Track(handler);
            return handler;
        }

        public void Track(SummonTheurgistPet handler)
        {
            _pets.Add(handler.Pet);
        }

        public void Dispose()
        {
            bool killedPet = false;
            foreach (GameSummonedPet pet in _pets)
            {
                if (pet.ObjectState is GameObject.eObjectState.Deleted)
                    continue;

                pet.ProcessDeath(null, null);
                killedPet = true;
            }

            if (killedPet)
                Game.AdvanceBy(TimeSpan.FromMilliseconds(250));

            Game.Dispose();
            NpcTemplateMgr.RemoveTemplate(new NpcTemplate { TemplateId = PetTemplateId });
            NpcManagerProperty.SetValue(DOL.GS.GameServer.Instance, _previousNpcManager);
        }
    }
}
