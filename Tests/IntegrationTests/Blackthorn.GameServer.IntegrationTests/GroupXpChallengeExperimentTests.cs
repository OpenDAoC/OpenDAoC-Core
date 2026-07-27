using System.Collections.Generic;
using System.Linq;
using Blackthorn.GameServer.IntegrationTests.Infrastructure;
using DOL.Database;
using DOL.GS;
using DOL.GS.PacketHandler;
using DOL.GS.ServerRules;
using static DOL.GS.ServerRules.IServerRules;

namespace Blackthorn.GameServer.IntegrationTests;

/// <summary>
/// Controlled experiment for the group XP divergence report.
///
/// Every member of a group is supposed to receive the same base XP for a shared kill. This drives the real
/// reward path (<see cref="NpcKillRewardProcessor"/>) over a synthetic group and varies two factors:
///
///   1. whether challenge code can fire (mob con relative to the group's highest level player), and
///   2. whether a member levels up part way through the reward loop.
///
/// The reward loop awards members one at a time, and the con colour of the mob is re-derived from the highest
/// level player for each member, so a level up during the loop is visible to everyone processed afterwards.
/// </summary>
[Collection("game-server")]
public sealed class GroupXpChallengeExperimentTests
{
    private const ushort TestRegionId = 998;
    private const ushort TestZoneId = 998;
    private const int SpawnX = 30000;
    private const int SpawnY = 30000;

    private static readonly object WorldLock = new();
    private static bool _worldReady;

    private static void EnsureWorld()
    {
        lock (WorldLock)
        {
            if (_worldReady)
                return;

            // The test server does not load server properties, so pin the ones the reward path reads
            // to their declared defaults. This keeps the experiment deterministic.
            DOL.GS.ServerProperties.Properties.GROUP_MAX_MEMBER = 8;
            DOL.GS.ServerProperties.Properties.XP_CAP_PERCENT = 125;
            DOL.GS.ServerProperties.Properties.XP_RATE = 1.0;
            DOL.GS.ServerProperties.Properties.RvR_XP_RATE = 1.0;
            DOL.GS.ServerProperties.Properties.MAX_CAMP_BONUS = 0.55;
            DOL.GS.ServerProperties.Properties.MAX_DUNGEON_CAMP_BONUS = 0.66;
            DOL.GS.ServerProperties.Properties.UNIQUE_CLASS_XP_BONUS = 0.05;
            DOL.GS.ServerProperties.Properties.SOLO_XP_BONUS = 0.20;
            DOL.GS.ServerProperties.Properties.GROUP_XP_SCALING = [1.0, 0.82, 0.73, 0.64, 0.55, 0.46, 0.37, 0.28];

            // The outpost bonus calls GameServer.KeepManager, whose lazy start needs the world database.
            // Inject an unloaded manager so GetClosestKeepToSpot finds no keeps and the bonus is simply 0.
            typeof(DOL.GS.GameServer)
                .GetField("m_keepManager", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .SetValue(DOL.GS.GameServer.Instance, new DOL.GS.Keeps.DefaultKeepManager());

            // Con colour goes through EffectiveLevel, which resolves via the property calculators.
            // Without these every living reports level 0 and every mob cons yellow.
            GameLiving.LoadCalculators();

            // Levelling up emits translated messages.
            DOL.GS.ServerProperties.Properties.SERV_LANGUAGE = "EN";
            try { DOL.Language.LanguageMgr.Init(); } catch { /* best effort in a DB-less test server */ }

            if (WorldMgr.GetRegion(TestRegionId) == null)
            {
                WorldMgr.RegisterRegion(new RegionData
                {
                    Id = TestRegionId,
                    Name = "XpTestRegion",
                    Description = "XpTestRegion",
                    Ip = "127.0.0.1",
                    Port = 10000,
                    Expansion = 0,
                    Mobs = []
                });

                WorldMgr.RegisterZone(
                    new ZoneData
                    {
                        ZoneID = TestZoneId, RegionID = TestRegionId,
                        OffX = 0, OffY = 0, Width = 8, Height = 8,
                        Description = "XpTestZone", DivingFlag = 0, WaterLevel = 0,
                        IsLava = false, InGame = true
                    },
                    TestZoneId, TestRegionId, "XpTestZone", 0, 0, 0, 0, 0, true);
            }

            _worldReady = true;
        }
    }

    private static GamePlayer MakePlayer(string name, int level)
    {
        var client = new GameClient(null)
        {
            Out = new DummyPacketLib(),
            Account = new DbAccount { Language = "EN", Name = name, Password = "t", Characters = [] }
        };

        var player = new GamePlayer(client, new DbCoreCharacter());
        player.SetCharacterClass((int) eCharacterClass.Armsman);
        player.Name = name;
        player.Level = (byte) level;
        player.Experience = player.ExperienceForCurrentLevel;
        player.CurrentRegionID = TestRegionId;
        player.X = SpawnX;
        player.Y = SpawnY;
        player.Z = 0;
        return player;
    }

    private static GameNPC MakeNpc(int level)
    {
        var npc = new GameNPC
        {
            Name = "xp test mob",
            Level = (byte) level,
            CurrentRegionID = TestRegionId,
            X = SpawnX, Y = SpawnY, Z = 0
        };
        return npc;
    }

    /// <summary>
    /// Mirrors the body of AbstractServerRules.AwardPlayerOnNpcKill for each member, in processing order,
    /// sharing one EntityCountTotalDamagePair the way a real grouped kill does.
    /// </summary>
    private static List<GroupXpAuditEntry> RunKill(List<GamePlayer> members, GameNPC npc)
    {
        Group group = members[0].Group;
        double totalDamage = members.Count * 100.0;

        foreach (GamePlayer p in members)
            npc.AddXPGainer(p, 100.0);

        int highestLevel = members.Max(p => p.LevelToUse);
        var stats = new EntityCountTotalDamagePair(members.Count, totalDamage, highestLevel);

        var groupStats = new Dictionary<Group, EntityCountTotalDamagePair> { [group] = stats };

        var audits = new List<GroupXpAuditEntry>();

        for (int i = 0; i < members.Count; i++)
        {
            var audit = new GroupXpAuditEntry
            {
                Player = members[i], Group = group,
                ProcessingIndex = i, GroupIndex = members[i].GroupIndex
            };

            var processor = new NpcKillRewardProcessor(
                members[i], npc, stats, totalDamage, groupStats, isGrouped: true,
                downlevelXpPenaltyPercent: 0, audit);
            processor.ProcessRewards();
            audits.Add(audit);
        }

        return audits;
    }

    private static List<GamePlayer> MakeGroup(int size, int level, string tag)
    {
        var members = new List<GamePlayer>();
        GamePlayer leader = MakePlayer($"{tag}_leader", level);
        var group = new Group(leader);
        group.AddMember(leader);
        members.Add(leader);

        for (int i = 1; i < size; i++)
        {
            GamePlayer m = MakePlayer($"{tag}_m{i}", level);
            group.AddMember(m);
            members.Add(m);
        }

        return members;
    }

    /// <param name="mobLevel">controls con colour, i.e. whether challenge code fires</param>
    /// <param name="forceLevelUpOnFirstMember">puts member #0 one XP short of the next level</param>
    private static List<GroupXpAuditEntry> Scenario(int groupSize, int playerLevel, int mobLevel,
        bool forceLevelUpOnFirstMember, string tag)
    {
        EnsureWorld();
        List<GamePlayer> members = MakeGroup(groupSize, playerLevel, tag);
        GameNPC npc = MakeNpc(mobLevel);

        if (forceLevelUpOnFirstMember)
            members[0].Experience = members[0].ExperienceForNextLevel - 1;

        return RunKill(members, npc);
    }

    private static bool BaseXpVaries(List<GroupXpAuditEntry> a) => a.Select(x => x.BaseXpBeforeCap).Distinct().Count() > 1;

    private static void Dump(string label, List<GroupXpAuditEntry> a)
    {
        Console.WriteLine($"\n--- {label} : baseXpVaries={BaseXpVaries(a)} conColorVaries={GroupXpAudit.HasVaryingConColor(a)}");
        foreach (var e in a)
            Console.WriteLine($"    #{e.ProcessingIndex} {e.Player.Name,-22} lvl={e.Level} baseXp={e.BaseXpBeforeCap,14:N0} " +
                              $"con={e.HighestLevelPlayerConColor,-7} high={e.HighestLevelPlayerName,-22} " +
                              $"total={e.TotalReward,14:N0} {(e.LevelAfter != e.LevelBefore ? $"DINGED {e.LevelBefore}->{e.LevelAfter}" : "")}");
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void TwoByTwo_ChallengeCode_And_MidLoopLevelUp()
    {
        // Level 30 rather than 40 because from 40 GainExperience takes the "second stage" branch
        // instead of Level++, so no level up would occur mid loop.
        const int size = 8, lvl = 30;

        // The challenge threshold for >=4 eligible members is Orange. Pick mob levels by searching the
        // con grid rather than guessing, since con bands are several levels wide by level 30:
        //   challengeMob - cons below Orange, and its con colour CHANGES when the highest player dings.
        //   bypassMob    - cons at or above Orange both before and after the ding.
        int challengeMob = -1, bypassMob = -1;

        for (int mob = 1; mob <= 60; mob++)
        {
            ConColor before = CharacterConLevelGrid.GetConColor(CharacterConLevelGrid.GetConLevel(lvl, mob));
            ConColor after = CharacterConLevelGrid.GetConColor(CharacterConLevelGrid.GetConLevel(lvl + 1, mob));

            if (challengeMob < 0 && before < ConColor.Orange && before != ConColor.Grey && after != before)
                challengeMob = mob;

            if (bypassMob < 0 && before >= ConColor.Orange && after >= ConColor.Orange)
                bypassMob = mob;
        }

        Console.WriteLine($"selected challengeMob=lvl {challengeMob} " +
            $"(con {CharacterConLevelGrid.GetConColor(CharacterConLevelGrid.GetConLevel(lvl, challengeMob))}" +
            $" -> {CharacterConLevelGrid.GetConColor(CharacterConLevelGrid.GetConLevel(lvl + 1, challengeMob))} after ding)");
        Console.WriteLine($"selected bypassMob=lvl {bypassMob} " +
            $"(con {CharacterConLevelGrid.GetConColor(CharacterConLevelGrid.GetConLevel(lvl, bypassMob))}" +
            $" -> {CharacterConLevelGrid.GetConColor(CharacterConLevelGrid.GetConLevel(lvl + 1, bypassMob))} after ding)");

        Assert.True(challengeMob > 0 && bypassMob > 0, "could not find suitable mob levels");

        var a = Scenario(size, lvl, bypassMob,   false, "bypass_noding");
        var b = Scenario(size, lvl, bypassMob,   true,  "bypass_ding");
        var c = Scenario(size, lvl, challengeMob, false, "chal_noding");
        var d = Scenario(size, lvl, challengeMob, true,  "chal_ding");

        Dump("challenge BYPASSED + no level-up", a);
        Dump("challenge BYPASSED + level-up", b);
        Dump("challenge ACTIVE   + no level-up", c);
        Dump("challenge ACTIVE   + level-up", d);

        Console.WriteLine("\n================ RESULT ================");
        Console.WriteLine($"  challenge BYPASSED + no level-up : baseXpVaries={BaseXpVaries(a)}");
        Console.WriteLine($"  challenge BYPASSED + level-up    : baseXpVaries={BaseXpVaries(b)}");
        Console.WriteLine($"  challenge ACTIVE   + no level-up : baseXpVaries={BaseXpVaries(c)}");
        Console.WriteLine($"  challenge ACTIVE   + level-up    : baseXpVaries={BaseXpVaries(d)}");
        Console.WriteLine("========================================");

        // Every member of a group receives the same base XP for a shared kill, in all four combinations.
        // Before the con colour was snapshotted, the last of these diverged: the colour was re-derived from
        // the highest level player for each member, so a level up during that player's own award changed
        // what everyone processed after them received. Neither factor did this alone; it needed both.
        Assert.False(BaseXpVaries(a), "base XP should not vary with no challenge code and no level up");
        Assert.False(BaseXpVaries(b), "a level up alone must not change what other members receive");
        Assert.False(BaseXpVaries(c), "challenge code alone must not change what other members receive");
        Assert.False(BaseXpVaries(d), "a mid-loop level up must not change what other members receive");

        // The level up still has to actually happen, otherwise the fourth case proves nothing.
        GroupXpAuditEntry dinger = d.Single(x => x.LevelAfter != x.LevelBefore);
        Assert.Equal(0, dinger.ProcessingIndex);

        // And nobody processed after it may be shortchanged.
        foreach (GroupXpAuditEntry later in d.Where(x => x.ProcessingIndex > dinger.ProcessingIndex))
            Assert.Equal(dinger.BaseXpBeforeCap, later.BaseXpBeforeCap);
    }
}
