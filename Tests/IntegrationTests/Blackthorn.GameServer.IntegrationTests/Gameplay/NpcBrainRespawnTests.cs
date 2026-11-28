using Blackthorn.GameLab;
using DOL.AI.Brain;
using DOL.GS;

namespace Blackthorn.GameServer.IntegrationTests.Gameplay;

[Collection("game-server")]
public sealed class NpcBrainRespawnTests
{
    [Fact]
    public void Respawn_keeps_the_npcs_own_brain()
    {
        using GameLabWorld game = GameLabWorld.Start();
        GameLabPlayer player = game.SpawnPlayer("BrainCheck");
        RespawningNpc npc = (RespawningNpc)game.SpawnNpc(
            () => new RespawningNpc(),
            "Respawning mob",
            near: player).Value;

        RespawnBrain brain = new();
        npc.SetOwnBrain(brain);

        npc.ProcessDeath(null, null);

        Assert.Same(brain, npc.Brain);
        Assert.Equal(GameObject.eObjectState.Deleted, npc.ObjectState);

        game.AdvanceBy(TimeSpan.FromMilliseconds(10));

        Assert.Same(brain, npc.Brain);
        Assert.Equal(GameObject.eObjectState.Active, npc.ObjectState);
        Assert.True(npc.IsAlive);
    }

    private sealed class RespawningNpc : GameNPC
    {
        public override int RespawnInterval => 1;

        protected override void BuildAmbientTexts()
        {
        }
    }

    private sealed class RespawnBrain : StandardMobBrain
    {
    }
}
