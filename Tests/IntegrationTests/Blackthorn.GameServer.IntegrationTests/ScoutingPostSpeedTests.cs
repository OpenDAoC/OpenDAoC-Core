using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.Spells;

namespace Blackthorn.GameServer.IntegrationTests;

[Collection("game-server")]
public sealed class ScoutingPostSpeedTests
{
    [Fact]
    public void Self_spell_target_selection_redirects_pet_to_player()
    {
        var player = GamePlayer.CreateTestableGamePlayer();
        var pet = new TestPet();
        var handler = new RecordingSpeedHandler(player);

        Assert.Same(player, Assert.Single(handler.SelectTargets(pet)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Direct_application_creates_speed_effect_for_pet_or_subpet(bool useSubpet)
    {
        var player = GamePlayer.CreateTestableGamePlayer();
        var pet = new TestPet();
        pet.SetOwnBrain(new ControlledMobBrain(player));
        var target = pet;
        if (useSubpet)
        {
            target = new TestPet();
            target.SetOwnBrain(new ControlledMobBrain(pet));
        }

        var handler = new RecordingSpeedHandler(player);
        handler.ApplyEffectOnTarget(target);

        var effect = Assert.IsType<SpeedEnhancementECSEffect>(handler.CreatedEffect);
        Assert.Same(target, effect.Owner);
        Assert.Equal(eEffect.MovementSpeedBuff, effect.EffectType);
        Assert.Equal(600_000, effect.Duration);
        Assert.Equal(175, effect.SpellHandler.Spell.Value);
        Assert.Equal(1.0, effect.Effectiveness);
    }

    private sealed class TestPet : GameNPC
    {
        public override bool IsAlive => true;
    }

    private sealed class RecordingSpeedHandler(GamePlayer player) : SpeedOfTheRealmHandler(
        player,
        new Spell(new DbSpell
        {
            Name = "Speed of the Realm",
            Type = eSpellType.SpeedOfTheRealm.ToString(),
            Target = eSpellTarget.SELF.ToString(),
            Value = 175,
            Duration = 600
        }, 50),
        new SpellLine(GlobalSpellsLines.Realm_Spells, "Realm", "", true))
    {
        public ECSGameSpellEffect? CreatedEffect { get; private set; }

        // Exercise the real application checks and duration calculation, stopping
        // before effect startup needs a live world and packet clients.
        public override ECSGameSpellEffect CreateECSEffect(in ECSGameEffectInitParams initParams)
        {
            CreatedEffect = new SpeedEnhancementECSEffect(initParams);
            return CreatedEffect;
        }
    }
}
