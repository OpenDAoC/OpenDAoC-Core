using System.Collections.Generic;
using System.Numerics;
using System.Reflection;
using DOL.Database;
using DOL.GS;
using DOL.GS.Bots;
using DOL.GS.Tests.Integration;

namespace Blackthorn.Bots.Tests;

public sealed partial class AutonomousBotWorldTests
{
    [Fact]
    public void BotsRunUpToEnemiesWithinRangeToCastPointBlankDirectDamage()
    {
        using var world = new RetaliationWorld(1);
        BotPlayer bot = world.Party.Leader;
        bot.Role = BotRole.Caster;
        var line = new SpellLine("bot-pbae-test", "bot-pbae-test", "bot-pbae-test", true);
        Spell pbae = new(new DbSpell { SpellID = 70011, Name = "test pbae", Type = "DirectDamage", Target = "Enemy",
            Damage = 50, DamageType = (int)eDamageType.Cold, CastTime = 2, Range = 0, Radius = 350 }, 1);
        var pbaes = (List<(Spell, SpellLine)>)typeof(BotBrain).GetField("_pbaes", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(bot.Brain)!;
        pbaes.Clear();
        pbaes.Add((pbae, line));
        bot.Mana = bot.MaxMana;
        TestWorld.Tick(50);

        // Beyond 1500: left to the usual combat code.
        world.Enemy.OnPositionUpdateFromPacket(new Vector3(bot.X + 2000, bot.Y, bot.Z));
        Assert.False(bot.Brain.TryPointBlankRush(world.Enemy, 50));

        // Within 1500: run in.
        world.Enemy.OnPositionUpdateFromPacket(new Vector3(bot.X + 1000, bot.Y, bot.Z));
        Assert.True(bot.Brain.TryPointBlankRush(world.Enemy, 50));
        Assert.StartsWith("running in", bot.Brain.LastPointBlankInfo);

        // In the radius: cast it.
        world.Enemy.OnPositionUpdateFromPacket(new Vector3(bot.X + 100, bot.Y, bot.Z));
        Assert.True(bot.Brain.TryPointBlankRush(world.Enemy, 50));
        Assert.StartsWith("point blank", bot.Brain.LastPointBlankInfo);
    }
}
