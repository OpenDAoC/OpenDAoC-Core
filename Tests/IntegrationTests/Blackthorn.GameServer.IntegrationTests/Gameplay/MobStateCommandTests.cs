using Blackthorn.GameLab;
using DOL.AI.Brain;
using DOL.GS;
using DOL.GS.Commands;
using Xunit.Abstractions;

namespace Blackthorn.GameServer.IntegrationTests.Gameplay;

public sealed class MobStateCommandTests(ITestOutputHelper output)
{
    // /mob state shows whether the brain is thinking and the inputs of the AGGRO "stop hunting a stealthed player" check.
    [Fact]
    public void Mob_state_shows_think_and_stealth_check_data()
    {
        GameLabWorld game = GameLabWorld.Start();
        try
        {
            GameLabPlayer player = game.SpawnPlayer(new GameLabPlayerSpec("Kiter", eRealm.Midgard, 20,
                new GameLabPosition(1, 10_000, 10_000, 0, 0), eCharacterClass.Shadowblade));
            GamePlayer p = player.Value;
            GameNPC mob = game.SpawnNpc(() => new VisibleNpc(), "Fressen", player).Value;
            SlowBrain brain = new();
            mob.SetOwnBrain(brain);
            mob.Realm = eRealm.None;
            mob.Level = 15;
            mob.Health = mob.MaxHealth;
            brain.Start();
            brain.AddToAggroList(p, 100);

            for (int i = 0; i < 8; i++)
            {
                game.AdvanceBy(TimeSpan.FromMilliseconds(250));
                p.Health = p.MaxHealth;
            }

            // Stealth, then keep the brain from thinking so the mob is still hunting when the command runs.
            p.Stealth(true);
            brain.Frozen = true;
            brain.NextThinkTick = GameLoop.GameLoopTime + 60_000;
            game.AdvanceBy(TimeSpan.FromMilliseconds(100));

            p.TargetObject = mob;
            player.Output.CustomTextWindows.Clear();
            new MobCommandHandler().OnCommand(p.Client, ["&mob", "state"]);
            List<string> lines = Assert.Single(player.Output.CustomTextWindows).Lines;

            foreach (string line in lines)
                output.WriteLine(line);

            Assert.Contains(lines, l => l.StartsWith("Thinking: yes (") && l.Contains("IsActive=True"));
            Assert.Contains(lines, l => l.StartsWith("NextThinkIn: ") && l.Contains("TotalThinks: "));
            Assert.Contains(lines, l => l == "TargetStealthed: True IsAttacking: True StealthDropDue: True");
            Assert.Contains(lines, l => l.StartsWith("ServerBuild: ") && l.EndsWith(" UTC"));

            // A stopped brain is reported as not thinking.
            brain.Stop();
            player.Output.CustomTextWindows.Clear();
            game.AdvanceBy(TimeSpan.FromMilliseconds(100));
            new MobCommandHandler().OnCommand(p.Client, ["&mob", "state"]);
            Assert.Contains(Assert.Single(player.Output.CustomTextWindows).Lines, l => l.StartsWith("Thinking: no (stopped)"));
            p.Stealth(false);
        }
        finally
        {
            try { game.Dispose(); } catch (NullReferenceException) { }
        }
    }

    private sealed class SlowBrain : StandardMobBrain
    {
        public bool Frozen { get; set; }
        public override int ThinkInterval => Frozen ? 60_000 : base.ThinkInterval;
    }

    private sealed class VisibleNpc : GameNPC
    {
        public override bool IsVisibleToPlayers => true;
    }
}
