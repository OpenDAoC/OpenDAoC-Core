using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS;
using DOL.GS.ServerProperties;
using DOL.GS.Tests.Integration;
using DOL.Language;

namespace Blackthorn.TimeTrials.Tests;

// Uses a real (SQLite) test server, so it runs on its own after the other tests.
[CollectionDefinition("time-trial-server", DisableParallelization = true)]
public sealed class TimeTrialServerCollection
{
}

[Collection("time-trial-server")]
public sealed class TimeTrialStartTests
{
    private const ushort SourceRegionId = 640;
    private const string DefinitionId = "test_start_source_rows";
    private static readonly object SetupLock = new();
    private static Region _sourceRegion;

    [Fact]
    public void LauncherStartClonesTheSameMobsAsAGameLoopStartAndSavesBothRuns()
    {
        Region region = EnsureWorld();
        TimeTrialService service = TimeTrialService.Instance;

        // Started on the game loop: reads the source rows there.
        GamePlayer loopLeader = TestWorld.CreatePlayer(region, 32768, 32768);
        Assert.True(service.TryStartSelectedTrial(loopLeader, DefinitionId, out string loopMessage), loopMessage);
        TimeTrialRunState loopRun = ActiveRun(loopLeader);

        // Started by the launcher: reads the source rows before posting to the game loop.
        GamePlayer launcherLeader = TestWorld.CreatePlayer(region, 32768, 32768);
        Task<(bool Success, string Message)> start = Task.Run(() => service.StartSelectedTrialOnGameLoop(launcherLeader, DefinitionId));
        Stopwatch waited = Stopwatch.StartNew();
        while (!start.IsCompleted && waited.Elapsed < TimeSpan.FromSeconds(30))
        {
            service.Tick();
            Thread.Sleep(1);
        }
        Assert.True(start.IsCompleted, "The launcher start never completed.");
        Assert.True(start.Result.Success, start.Result.Message);
        TimeTrialRunState launcherRun = ActiveRun(launcherLeader);

        // Ten rows, two named: both named plus half of the eight others.
        Assert.Equal(6, loopRun.Instance.ObjectiveMobs.Count);
        Assert.Equal(MobNames(loopRun), MobNames(launcherRun));

        // Closing the instances abandons the runs; that save must land after the start insert.
        WorldMgr.RemoveInstance(loopRun.Instance);
        WorldMgr.RemoveInstance(launcherRun.Instance);
        foreach (TimeTrialRunState run in new[] { loopRun, launcherRun })
        {
            DbTimeTrialRun saved = GameServer.Database.SelectObject<DbTimeTrialRun>(
                DB.Column(nameof(DbTimeTrialRun.RunId)).IsEqualTo(run.RunId));
            Assert.NotNull(saved);
            Assert.Equal("Abandoned", saved.Status);
            Assert.Equal(6, saved.TotalMobs);
            Assert.Single(GameServer.Database.SelectObjects<DbTimeTrialRunParticipant>(
                DB.Column(nameof(DbTimeTrialRunParticipant.RunId)).IsEqualTo(run.RunId)));
        }

        TestWorld.RemovePlayer(loopLeader);
        TestWorld.RemovePlayer(launcherLeader);
    }

    private static TimeTrialRunState ActiveRun(GamePlayer leader)
    {
        TimeTrialService.Instance.TryGetReturnableRun(leader, out TimeTrialRunState run, out _);
        Assert.NotNull(run);
        return run;
    }

    private static List<string> MobNames(TimeTrialRunState run) =>
        run.Instance.ObjectiveMobs.Select(mob => mob.Name).OrderBy(name => name, StringComparer.Ordinal).ToList();

    private static Region EnsureWorld()
    {
        lock (SetupLock)
        {
            if (_sourceRegion != null)
                return _sourceRegion;

            DOL.Logging.LoggerManager.InitializeWithExplicitLibrary(string.Empty, DOL.Logging.LogLibrary.None);
            TestGameServer.Install();
            Properties.InitProperties();
            try { LanguageMgr.Init(); } catch { }
            GameLiving.LoadCalculators();
            SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells, true);
            WorldMgr.Init([]);
            TickExecutor threadPool = new SerialTickExecutor(new TickExecutorInitParams(static _ => { }, static () => GameLoop.GameLoopTime));
            threadPool.Start();
            typeof(GameLoop).GetField("_tickExecutor", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, threadPool);
            ClientService.Instance.BeginTick();

            var regionData = new RegionData { Id = SourceRegionId, Name = "tt-source", Description = "tt-source", Mobs = Array.Empty<DbMob>() };
            var zoneData = new ZoneData { ZoneID = SourceRegionId, RegionID = SourceRegionId, Width = 8, Height = 8, Description = "tt-source-zone" };
            WorldMap<RegionData>("m_regionData")[SourceRegionId] = regionData;
            WorldMap<List<ZoneData>>("m_zonesData")[SourceRegionId] = new List<ZoneData> { zoneData };
            Region region = WorldMgr.RegisterRegion(regionData);
            WorldMgr.RegisterZone(zoneData, SourceRegionId, SourceRegionId, zoneData.Description, 0, 0, 0, 0, 0, true);

            var mobs = new List<DbMob>();
            for (int i = 0; i < 10; i++)
                mobs.Add(new DbMob { Name = $"source mob {i}", Region = SourceRegionId, X = 2000 + i * 500, Y = 3000, Level = 40, Model = 1, IsNamed = i < 2 });
            Assert.True(GameServer.Database.AddObject(mobs));
            Assert.True(GameServer.Database.AddObject(new DbTimeTrialDefinition
            {
                DefinitionId = DefinitionId,
                DisplayName = "Source rows test",
                SourceRegionId = SourceRegionId,
                ObjectiveType = "kill_all_mobs",
                RulesetKey = DefinitionId + "_v1",
                RulesetJson = "{\"minPlayers\":1,\"maxPlayers\":5,\"mobKeepPercent\":50,\"entryPosition\":{\"x\":32768,\"y\":32768,\"z\":0,\"heading\":0}}"
            }));
            // Reload definitions from this database if another test touched the service first.
            typeof(TimeTrialService).GetField("_definitionsLoaded", BindingFlags.NonPublic | BindingFlags.Instance)!
                .SetValue(TimeTrialService.Instance, false);

            _sourceRegion = region;
            return region;
        }
    }

    private static Dictionary<ushort, T> WorldMap<T>(string field)
    {
        FieldInfo info = typeof(WorldMgr).GetField(field, BindingFlags.NonPublic | BindingFlags.Static)!;
        var map = (Dictionary<ushort, T>)info.GetValue(null);
        if (map == null)
        {
            map = new Dictionary<ushort, T>();
            info.SetValue(null, map);
        }
        return map;
    }
}
