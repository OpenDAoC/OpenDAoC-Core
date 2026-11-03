using System;
using System.Collections.Generic;
using System.Reflection;
using DOL.Database;
using DOL.GS;
using DOL.GS.Bots;
using DOL.GS.Keeps;
using DOL.GS.Tests.Integration;

namespace Blackthorn.Bots.Tests;

public sealed partial class AutonomousBotWorldTests
{
    [Theory]
    [InlineData(false, false, false)] // Follower death, same-region keep.
    [InlineData(true, false, false)]  // Former leader must not drag survivors back to the keep.
    [InlineData(false, true, false)]  // Full party wipe.
    [InlineData(false, false, true)]  // Cross-region border fallback.
    public void FrontierDeathRespawnsAtSafetyWithoutTeleportingBack(bool leaderDies, bool wipe, bool crossRegion)
    {
        using var world = new FrontierDeathWorld(crossRegion);
        BotPlayer fallen = world.Party.Members[leaderDies ? 0 : 1];
        if (wipe)
            foreach (BotPlayer bot in world.Party.Members) bot.Die(world.Killer);
        else fallen.Die(world.Killer);
        world.Advance(26_000);
        Assert.True(fallen.IsAlive);
        Assert.Equal(crossRegion ? (ushort)1 : world.Region.ID, fallen.CurrentRegionID);
        Assert.InRange(fallen.X, 45_000, 52_000);
        if (!wipe)
        {
            Assert.NotSame(fallen, world.Party.Leader);
            Assert.True(fallen.Brain.ReturningFromFrontierRespawn);
            foreach (BotPlayer survivor in world.Party.Members)
                if (survivor != fallen)
                {
                    Assert.Equal(world.Region.ID, survivor.CurrentRegionID);
                    Assert.InRange(survivor.X, 28_000, 32_000);
                }
        }
        else
            foreach (BotPlayer bot in world.Party.Members)
            {
                Assert.True(bot.IsAlive);
                Assert.InRange(bot.X, 45_000, 52_000);
            }
        foreach (BotPlayer bot in world.Party.Members)
            Assert.True(string.IsNullOrEmpty(bot.Brain.LastError), bot.Brain.LastError);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FrontierDeathsUseBindWhenNoSafeKeepOrBorderIsAvailable(bool wipe)
    {
        using var world = new FrontierDeathWorld(false, noDestination: true);
        BotPlayer fallen = world.Party.Members[1];
        if (wipe)
            foreach (BotPlayer bot in world.Party.Members) bot.Die(world.Killer);
        else fallen.Die(world.Killer);
        world.Advance(26_000);
        Assert.True(fallen.IsAlive);
        Assert.Equal(world.Region.ID, fallen.CurrentRegionID);
        Assert.InRange(fallen.X, 29_000, 31_000);
        Assert.DoesNotContain("waiting for a safe friendly", fallen.Brain.LastTactic);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FrontierDeathsWaitWhenNoSafeKeepBorderOrBindIsAvailable(bool wipe)
    {
        using var world = new FrontierDeathWorld(false, noDestination: true, noBind: true);
        BotPlayer fallen = world.Party.Members[1];
        if (wipe)
            foreach (BotPlayer bot in world.Party.Members) bot.Die(world.Killer);
        else fallen.Die(world.Killer);
        world.Advance(26_000);
        Assert.False(fallen.IsAlive);
        Assert.InRange(fallen.X, 29_000, 31_000);
        Assert.Contains("waiting for a safe friendly", fallen.Brain.LastTactic);
    }

    private sealed class FrontierDeathWorld : IDisposable
    {
        public readonly Region Region;
        public readonly BotParty Party;
        public readonly GameNPC Killer;
        private readonly GamePlayer _observer;
        private readonly FieldInfo _manager = typeof(GameServer).GetField("m_keepManager", BindingFlags.Instance | BindingFlags.NonPublic)!;
        private readonly FieldInfo _teleports = typeof(WorldMgr).GetField("m_teleportLocations", BindingFlags.Static | BindingFlags.NonPublic)!;
        private readonly object _oldManager;
        private readonly object _oldTeleports;

        public FrontierDeathWorld(bool crossRegion, bool noDestination = false, bool noBind = false)
        {
            EnsureWorld();
            Region = TestWorld.CreateRegion(11);
            _observer = CreateQuestObserver(Region);
            _oldManager = _manager.GetValue(GameServer.Instance);
            _oldTeleports = _teleports.GetValue(null);
            var manager = new DefaultKeepManager();
            if (!crossRegion && !noDestination)
                manager.Keeps.Add(850, new GameKeep { CurrentRegion = Region, DBKeep = new DbKeep {
                    KeepID = 850, Name = "frontier death test keep", Realm = (byte)eRealm.Albion,
                    Region = Region.ID, X = 50_000, Y = 30_000, Z = 0, BaseLevel = 50 } });
            _manager.SetValue(GameServer.Instance, manager);
            var borders = new Dictionary<eRealm, Dictionary<string, DbTeleport>>();
            if (!noDestination)
                borders[eRealm.Albion] = new() { [":Castle Sauvage"] = new DbTeleport {
                    Type = "", TeleportID = "Castle Sauvage", Realm = (int)eRealm.Albion,
                    RegionID = crossRegion ? (ushort)1 : Region.ID, X = 50_000, Y = 30_000, Z = 0 } };
            _teleports.SetValue(null, borders);
            Assert.True(AutoBotManager.TrySpawn(_observer, 3, eRealm.Albion, 5, eCharacterClass.Armsman, out Party, out string message), message);
            Party.Paused = true;
            Party.QuestsEnabled = false;
            Party.EconomyEnabled = false;
            foreach (BotPlayer bot in Party.Members)
            {
                EnterWorld(bot);
                if (noBind)
                {
                    bot.BindRegion = 0;
                    bot.BindXpos = 0;
                    bot.BindYpos = 0;
                    bot.BindZpos = 0;
                    bot.BindHeading = 0;
                }
            }
            Killer = AddMob(Region, "frontier death test killer", 5, 60_000, 60_000);
        }

        public void Advance(int milliseconds)
        {
            for (int elapsed = 0; elapsed < milliseconds; elapsed += 250)
            {
                TestWorld.Tick(250);
                BotService.Instance.Tick();
            }
        }

        public void Dispose()
        {
            AutoBotManager.Delete(Party);
            Killer.Delete();
            RetaliationWorld.RemoveObserver(_observer);
            _manager.SetValue(GameServer.Instance, _oldManager);
            _teleports.SetValue(null, _oldTeleports);
        }
    }
}
