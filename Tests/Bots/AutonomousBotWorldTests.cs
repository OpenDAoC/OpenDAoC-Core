using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using OpenDAoC.Pathing;
using DOL.GS.Bots;
using DOL.GS.ServerProperties;
using DOL.GS.Tests.Integration;
using DOL.Language;

namespace Blackthorn.Bots.Tests;

/// <summary>
/// A solo autonomous bot in a small test world (SQLite server, no navmesh): it finds the camp,
/// walks there, kills monsters for experience, levels, and comes back the same after a save.
/// </summary>
[Collection("bot-server")]
public sealed partial class AutonomousBotWorldTests
{
    private const ushort RegionId = 1; // Albion's home region, where Albion bots look for camps.
    private static readonly object SetupLock = new();
    private static Region _region;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TownErrandsSkipUnreachableNpcAndLeaveTown(bool blockedTrainer)
    {
        Region region = EnsureWorld();
        long previousTime = TestWorld.GameLoopTime;
        GamePlayer gm = TestWorld.CreatePlayer(region, 30_000, 30_000, privLevel: (uint) ePrivLevel.GM);
        BotParty party = null;
        GameTrainer trainer = new() { Name = "town trainer", Realm = eRealm.Albion };
        GameMerchant merchant = new() { Name = "town merchant", Realm = eRealm.Albion };
        IPathfindingMgr previousPathing = PathfindingProvider.Instance;
        try
        {
            TestWorld.SetGameLoopTime(1000);
            Assert.True(AutoBotManager.TrySpawn(gm, 1, eRealm.Albion, 10, eCharacterClass.Armsman,
                out party, out string error), error);
            party.EconomyEnabled = false; // Exercise trainer/merchant errands independently of workshop jobs.
            BotPlayer bot = Assert.Single(party.Members);
            EnterWorld(bot);
            PathfindingProvider.SetPathfindingMgr(new NoRoutePathing());
            // Same XY, different floor, no route up: interacting is impossible.
            TestWorld.AddNpc(trainer, region, bot.X, bot.Y, bot.Z + (blockedTrainer ? 500 : 0));
            TestWorld.AddNpc(merchant, region, bot.X, bot.Y, bot.Z + 500);
            party.Row.LevelAtLastTown = 5;
            party.SetActivity(BotActivity.InTown, "test town visit");

            void Think(int elapsed)
            {
                TestWorld.Tick(elapsed);
                party.ThinkLeader(bot.Brain, elapsed);
            }

            Think(1001);
            Think((int) BotParty.TownNoProgressMilliseconds - 1);
            Assert.Equal(BotActivity.InTown, party.Planner.Activity);
            Assert.DoesNotContain("Can't reach", bot.Brain.LastSaid);
            Think(1);
            Assert.Contains("Can't reach town merchant", bot.Brain.LastSaid);

            if (blockedTrainer)
            {
                Think(1001);
                Think(4001);
            }
            Think(1001); // Finish the visit and remember its level.
            Assert.Equal(10, party.Row.LevelAtLastTown);
            Think(1001);
            Assert.Equal(BotActivity.ChoosingSpot, party.Planner.Activity);
        }
        finally
        {
            PathfindingProvider.SetPathfindingMgr(previousPathing);
            if (party != null)
                AutoBotManager.Delete(party);
            trainer.Delete();
            merchant.Delete();
            TestWorld.RemovePlayer(gm);
            TestWorld.SetGameLoopTime(previousTime);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TownErrandsResumeMerchantAfterRestAndPauseTimers(bool approachingMerchant)
    {
        Region region = EnsureWorld();
        long previousTime = TestWorld.GameLoopTime;
        GamePlayer gm = TestWorld.CreatePlayer(region, 30_000, 30_000, privLevel: (uint) ePrivLevel.GM);
        BotParty party = null;
        GameTrainer trainer = new() { Name = "town trainer", Realm = eRealm.Albion };
        GameMerchant merchant = new() { Name = "town merchant", Realm = eRealm.Albion };
        IPathfindingMgr previousPathing = PathfindingProvider.Instance;
        try
        {
            TestWorld.SetGameLoopTime(1000);
            Assert.True(AutoBotManager.TrySpawn(gm, 1, eRealm.Albion, 10, eCharacterClass.Armsman,
                out party, out string error), error);
            party.EconomyEnabled = false; // Exercise trainer/merchant errands independently of workshop jobs.
            BotPlayer bot = Assert.Single(party.Members);
            EnterWorld(bot);
            PathfindingProvider.SetPathfindingMgr(new NoRoutePathing());
            TestWorld.AddNpc(trainer, region, bot.X, bot.Y, bot.Z);
            TestWorld.AddNpc(merchant, region, bot.X, bot.Y, bot.Z + (approachingMerchant ? 500 : 0));
            party.Row.LevelAtLastTown = 5;
            party.SetActivity(BotActivity.InTown, "test town visit");

            void Think(int elapsed)
            {
                // No navmesh route means no steps; keep the silent bot from timing out as link dead.
                bot.LastPositionUpdatePacketReceivedTime = TestWorld.GameLoopTime + elapsed;
                TestWorld.Tick(elapsed);
                party.ThinkLeader(bot.Brain, elapsed);
            }

            Think(1001);
            if (!approachingMerchant)
                Assert.Contains("Shopping with town merchant", bot.Brain.LastSaid);
            bot.Health = 1;
            Think(1001);
            Assert.Equal(BotActivity.Resting, party.Planner.Activity);
            bot.Health = bot.MaxHealth;
            Think(60_000);
            Assert.Equal(BotActivity.InTown, party.Planner.Activity);
            if (approachingMerchant)
            {
                // The minute spent resting does not consume the approach's progress timeout.
                Assert.DoesNotContain("Can't reach", bot.Brain.LastSaid);
                Think((int) BotParty.TownNoProgressMilliseconds - 1002);
                Assert.DoesNotContain("Can't reach", bot.Brain.LastSaid);
                Think(1);
                Assert.Contains("Can't reach town merchant", bot.Brain.LastSaid);
                PathfindingProvider.SetPathfindingMgr(previousPathing);
            }
            else
            {
                Assert.Contains("Shopping with town merchant", bot.Brain.LastSaid);
                Think(3001); // Finish the remaining interaction time.
            }
            Assert.Equal(5, party.Row.LevelAtLastTown); // The final errand still needs its own turn.
            Think(1001);
            Assert.Equal(10, party.Row.LevelAtLastTown);
            Think(1001);
            Assert.Equal(BotActivity.ChoosingSpot, party.Planner.Activity);
        }
        finally
        {
            PathfindingProvider.SetPathfindingMgr(previousPathing);
            if (party != null)
                AutoBotManager.Delete(party);
            trainer.Delete();
            merchant.Delete();
            TestWorld.RemovePlayer(gm);
            TestWorld.SetGameLoopTime(previousTime);
        }
    }

    [Fact]
    public void CasterLoadsSpellsOnFirstThinkAndImmediatelyAfterInvalidation()
    {
        Region region = EnsureWorld();
        long previousTime = TestWorld.GameLoopTime;
        string key = "bot-spell-cache-test";
        SpellLine line = new(key, key, key, true);
        var specLines = (Dictionary<string, List<Tuple<SpellLine, int>>>) typeof(SkillBase)
            .GetField("m_specsSpellLines", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        BotParty party = null;
        SkillBase.RegisterSpellLine(line);
        specLines.Add(key, new() { Tuple.Create(line, 0) });
        try
        {
            TestWorld.SetGameLoopTime(1000);
            GamePlayer gm = TestWorld.CreatePlayer(region, 30_000, 30_000, privLevel: (uint) ePrivLevel.GM);
            Assert.True(AutoBotManager.TrySpawn(gm, 1, eRealm.Midgard, 45, eCharacterClass.Runemaster,
                out party, out string error), error);
            BotPlayer bot = Assert.Single(party.Members);
            bot.AddSpecialization(new Specialization(key, key, 0));
            SkillBase.AddScriptedSpell(key, new Spell(new DbSpell
            {
                SpellID = 990451, Name = key, Type = "DirectDamage", Target = "Enemy",
                Damage = 100, Range = 1500
            }, 45));
            EnterWorld(bot);
            bot.Brain.Tick();
            Assert.Contains("1 nukes", bot.Brain.SpellSummary);

            SkillBase.AddScriptedSpell(key, new Spell(new DbSpell
            {
                SpellID = 990452, Name = key + " second", Type = "DirectDamage", Target = "Enemy",
                Damage = 50, Range = 1500
            }, 20));
            bot.Brain.ForgetSpells();
            TestWorld.Tick(1000);
            bot.Brain.Tick();
            Assert.Contains("2 nukes", bot.Brain.SpellSummary);
        }
        finally
        {
            if (party != null)
                AutoBotManager.Delete(party);
            specLines.Remove(key);
            SkillBase.UnRegisterSpellLine(key);
            TestWorld.SetGameLoopTime(previousTime);
        }
    }

    [Fact]
    public void QuestCatalogTokenIgnoresProgressButFollowsTheQuestsHeld()
    {
        Region region = EnsureWorld();
        GamePlayer gm = TestWorld.CreatePlayer(region, 30_000, 30_000, privLevel: (uint) ePrivLevel.GM);
        Assert.True(AutoBotManager.TrySpawn(gm, 1, eRealm.Albion, 20, null, out BotParty party, out string error), error);
        try
        {
            BotPlayer bot = party.Members[0];
            string token = GetQuests.CatalogStateToken(bot, false);
            long journal = bot.QuestStateVersion;
            // A kill or step moves the journal, which a bot polls for, but not the catalog it is offered.
            bot.OnQuestProgressChanged();
            Assert.NotEqual(journal, bot.QuestStateVersion);
            Assert.Equal(token, GetQuests.CatalogStateToken(bot, false));
            // Taking, finishing or dropping a quest changes what is on offer.
            bot.OnQuestsChanged();
            Assert.NotEqual(token, GetQuests.CatalogStateToken(bot, false));
        }
        finally
        {
            AutoBotManager.Delete(party);
        }
    }

    [Fact]
    public void RealmObjectiveGathersEligibleBotsBeforeAttackingAndClearRestoresPlanning()
    {
        Region region = EnsureWorld();
        GamePlayer gm = TestWorld.CreatePlayer(region, 30_000, 30_000, privLevel: (uint) ePrivLevel.GM);
        GameNPC dragon = AddMob(region, "objective test dragon", 50, 35_000, 30_000);
        List<BotParty> spawned = new();
        try
        {
            foreach ((eRealm realm, byte level, int size) in new[] { (eRealm.Albion, (byte) 40, 2), (eRealm.Albion, (byte) 39, 1), (eRealm.Midgard, (byte) 40, 1) })
            {
                Assert.True(AutoBotManager.TrySpawn(gm, size, realm, level, null, out BotParty party, out string error), error);
                spawned.Add(party);
                foreach (BotPlayer member in party.Members)
                    EnterWorld(member);
            }
            BotPlayer ready = spawned[0].Members[0];
            BotPlayer traveller = spawned[0].Members[1];
            traveller.MoveTo(region.ID, 27_000, 30_000, gm.Z, 0);
            gm.TargetObject = dragon;
            Assert.True(AutoBotObjectives.TrySet(gm, eRealm.Albion, false, out string message), message);
            AutoBotObjectives.Tick();
            AutoBotObjective objective = AutoBotObjectives.For(ready);
            Assert.NotNull(objective);
            Assert.Equal(2, objective.Participants);
            Assert.Equal(1, objective.Arrived);
            Assert.Equal(BotObjectivePhase.Gathering, objective.Phase);
            Assert.Null(objective.NextTarget(ready));
            Assert.Null(AutoBotObjectives.For(spawned[1].Members[0]));
            Assert.Null(AutoBotObjectives.For(spawned[2].Members[0]));

            // A participant walks independently, even when it is not the party leader.
            int startX = traveller.X;
            for (int step = 0; step < 40; step++)
            {
                TestWorld.Tick(50);
                traveller.Brain.Tick();
            }
            Assert.True(traveller.X > startX, traveller.Brain.LastPathInfo);
            Assert.NotSame(dragon, traveller.TargetObject);
            traveller.MoveTo(region.ID, gm.X, gm.Y, gm.Z, 0);
            TestWorld.Tick(1000);
            AutoBotObjectives.Tick();
            Assert.Equal(BotObjectivePhase.Attacking, objective.Phase);
            Assert.Same(dragon, objective.NextTarget(ready));

            traveller.MoveTo(region.ID, 27_000, 30_000, gm.Z, 0);
            TestWorld.Tick(1000);
            AutoBotObjectives.Tick();
            Assert.Equal(BotObjectivePhase.Attacking, objective.Phase); // Quorum latches once the raid starts.

            Assert.True(AutoBotObjectives.TrySet(gm, eRealm.Midgard, false, out message), message);
            AutoBotObjectives.Tick();
            Assert.NotNull(AutoBotObjectives.For(spawned[2].Members[0]));
            AutoBotObjectives.Clear(eRealm.Albion);
            AutoBotObjectives.Tick();
            Assert.Null(AutoBotObjectives.For(ready));
            Assert.Null(ready.TargetObject);
            Assert.False(ready.attackComponent.AttackState);
            Assert.Equal(BotActivity.Idle, ready.Party.Planner.Activity);
            Assert.NotNull(AutoBotObjectives.For(spawned[2].Members[0]));
        }
        finally
        {
            AutoBotObjectives.Clear(eRealm.Albion);
            AutoBotObjectives.Clear(eRealm.Midgard);
            AutoBotObjectives.Tick();
            foreach (BotParty party in spawned)
                AutoBotManager.Delete(party);
            dragon.Delete();
        }
    }

    [Fact]
    public void SoloBotHuntsLevelsAndComesBackAfterASave()
    {
        Region region = EnsureWorld();
        GamePlayer gm = TestWorld.CreatePlayer(region, 30_000, 30_000, privLevel: (uint) ePrivLevel.GM);

        // A camp of level 5 monsters a few thousand units away, and a much higher one further off.
        for (int i = 0; i < 6; i++)
            AddMob(region, $"camp rat {i}", 5, 34_000 + i * 150, 30_000 + (i % 2) * 150);
        for (int i = 0; i < 4; i++)
            AddMob(region, $"ogre {i}", 40, 50_000 + i * 150, 50_000);

        Assert.True(AutoBotManager.TrySpawn(gm, 1, eRealm.Albion, 5, eCharacterClass.Armsman, out BotParty party, out string message), message);
        BotPlayer bot = Assert.Single(party.Members);
        EnterWorld(bot);
        Assert.Equal(GameObject.eObjectState.Active, bot.ObjectState);
        Assert.Equal(5, bot.Level);

        // One point short of level 6: the first kill levels it.
        bot.Experience = bot.GetExperienceNeededForLevel(6) - 1;
        int specBefore = bot.GetSpecList().Where(spec => spec != null).Max(spec => spec.Level);

        string announcementBeforeHunting = AutoBotManager.LastAnnouncement;
        bool hunted = false;
        int travelTicks = 0, travelTicksMoved = 0, travelTicksStopped = 0;
        int kills = 0;
        long healthyKillAt = -1, longestIdleAfterKill = 0;
        for (int step = 0; step < 20 * 60 * 3 && bot.AutoBot.Kills < 2; step++) // Up to three game minutes.
        {
            (int x, int y) before = (bot.X, bot.Y);
            TestWorld.Tick(50);
            BotService.Instance.Tick();
            ThinkMobs(region, step);
            hunted |= party.Planner.Activity == BotActivity.Hunting;

            // Walking, that is: a fight on the way stops the walk.
            if (party.Planner.Activity == BotActivity.TravellingToSpot && bot.TargetObject is not GameLiving { IsAlive: true })
            {
                travelTicks++;
                if ((bot.X, bot.Y) != before)
                    travelTicksMoved++;
                if (bot.CurrentSpeed == 0)
                    travelTicksStopped++;
            }

            if (bot.AutoBot.Kills != kills)
            {
                kills = bot.AutoBot.Kills;
                healthyKillAt = bot.HealthPercent >= 80 ? TestWorld.GameLoopTime : -1;
            }
            else if (healthyKillAt >= 0 && bot.attackComponent.AttackState)
            {
                longestIdleAfterKill = Math.Max(longestIdleAfterKill, TestWorld.GameLoopTime - healthyKillAt);
                healthyKillAt = -1;
            }
        }

        // Clients animate a running player from a steady stream of moves at speed: walking must
        // advance every game tick, not jump once per think with stops in between.
        Assert.True(travelTicks > 20, $"only {travelTicks} ticks of travel");
        Assert.True(travelTicksMoved >= travelTicks * 0.9, $"moved on {travelTicksMoved} of {travelTicks} travel ticks");
        // Only on arrival, until the next plan (once a second) switches to hunting.
        Assert.True(travelTicksStopped <= 1000 / 50, $"speed was 0 on {travelTicksStopped} of {travelTicks} travel ticks");
        // A healthy bot pulls again right after a kill, not after the game's ten second combat timer.
        Assert.True(longestIdleAfterKill < 4000, $"stood {longestIdleAfterKill} ms after a kill before attacking again");

        Assert.True(hunted, $"never started hunting: {party.Describe()}; said '{bot.Brain.LastSaid}'");
        Assert.NotNull(party.Spot);
        Assert.Equal(5, party.Spot.AverageLevel);
        Assert.True(bot.AutoBot.Kills >= 2, $"{bot.AutoBot.Kills} kills; {party.Describe()}; at ({bot.X},{bot.Y}) hp {bot.HealthPercent}%");
        Assert.True(bot.Level >= 6, "the kill should have levelled the bot");
        Assert.Equal(announcementBeforeHunting, AutoBotManager.LastAnnouncement);

        // A GM examining it sees its progress and what it is doing.
        List<string> examined = bot.GetExamineMessages(gm).Cast<string>().ToList();
        Assert.Contains(examined, line => line.StartsWith($"Level {bot.Level}: ") && line.Contains($"% to level {bot.Level + 1}"));
        Assert.Contains(examined, line => line.StartsWith("Party: "));
        Assert.Contains(examined, line => line.StartsWith("Bot: "));
        Assert.Contains(examined, line => line.StartsWith("Played: ") && line.EndsWith("m."));
        Assert.True(bot.GetSpecList().Where(spec => spec != null).Max(spec => spec.Level) > specBefore, "specs should rise with the level");
        Assert.True(Math.Abs(bot.X - 34_400) < 4000 && Math.Abs(bot.Y - 30_000) < 4000, "it should be hunting at the rat camp, not the ogres");

        // Save, take out of the world, bring back: the same bot at the same level and place.
        long experience = bot.Experience;
        int level = bot.Level;
        (int x, int y) = (bot.X, bot.Y);
        string name = bot.Name;
        string model = $"{bot.Race}/{bot.Model}";
        string id = bot.AutoBot.AutoBotId;
        string Gear(GamePlayer player) => string.Join(",", player.Inventory.EquippedItems.Select(item => $"{item.SlotPosition}:{item.Id_nb}").OrderBy(entry => entry));
        string gear = Gear(bot);

        AutoBotManager.Despawn(party, deactivate: true);
        Assert.Null(AutoBotManager.Find(name));
        Assert.False(GameServer.Database.FindObjectByKey<DBAutoBotParty>(party.Id).Active);

        // It is a real character now: its row and its items are in the database.
        DbCoreCharacter character = DOLDB<DbCoreCharacter>.SelectObject(DB.Column("DOLCharacters_ID").IsEqualTo(id));
        Assert.NotNull(character);
        Assert.Equal(level, character.Level);
        Assert.NotEmpty(GameServer.Database.SelectObjects<DbInventoryItem>(DB.Column("OwnerID").IsEqualTo(id)));

        Assert.True(AutoBotManager.TryRestore(name, out message), message);
        BotParty restored = AutoBotManager.Find(name);
        BotPlayer back = Assert.Single(restored.Members);
        EnterWorld(back);

        Assert.Equal(level, back.Level);
        Assert.Equal(experience, back.Experience);
        Assert.Equal(model, $"{back.Race}/{back.Model}");
        // Same gear as it left with, not a new set.
        Assert.Equal(gear, Gear(back));
        Assert.True(Math.Abs(back.X - x) < 50 && Math.Abs(back.Y - y) < 50, $"restored at ({back.X},{back.Y}), saved at ({x},{y})");
        Assert.True(GameServer.Database.FindObjectByKey<DBAutoBotParty>(restored.Id).Active);

        AutoBotManager.Delete(restored);
        Assert.Null(GameServer.Database.FindObjectByKey<DBAutoBotParty>(restored.Id));
        Assert.Null(DOLDB<DbCoreCharacter>.SelectObject(DB.Column("DOLCharacters_ID").IsEqualTo(id)));
        Assert.Null(DOLDB<DbAccount>.SelectObject(DB.Column("Name").IsEqualTo(character.AccountName)));
        Assert.Empty(GameServer.Database.SelectObjects<DbInventoryItem>(DB.Column("OwnerID").IsEqualTo(id)));
        TestWorld.RemovePlayer(gm);
    }

    [Fact]
    public void FollowersFightNearbyMonstersWhileTheTankPulls()
    {
        Region region = EnsureWorld();
        GamePlayer gm = TestWorld.CreatePlayer(region, 10_000, 50_000, privLevel: (uint) ePrivLevel.GM);
        // A long line of monsters: the ends are well outside the camp, so the tank has to go and get them.
        List<GameNPC> rats = new();
        for (int i = 0; i < 6; i++)
            rats.Add(AddMob(region, $"line rat {i}", 8, 33_650 + i * 460, 50_000));

        Assert.True(AutoBotManager.TrySpawn(gm, 3, eRealm.Albion, 8, eCharacterClass.Armsman, out BotParty party, out string message), message);
        foreach (BotPlayer member in party.Members)
            EnterWorld(member);
        BotPlayer tank = party.Members[0];

        int kills = 0;
        string wanderInfo = "";
        int worstStall = 0;
        Dictionary<BotPlayer, float> lastDistance = new();
        Dictionary<BotPlayer, int> stalledTicks = new();
        int sideFights = 0;
        int ticksPulling = 0;
        float tankFurthest = 0;
        for (int step = 0; step < 20 * 60 * 6 && kills < 6; step++)
        {
            TestWorld.Tick(50);
            BotService.Instance.Tick();
            ThinkMobs(region, step);
            // Each member is credited with every group kill: count the monsters instead.
            kills = rats.Count(rat => !rat.IsAlive);

            if (party.Planner.Activity != BotActivity.Hunting || party.Spot == null)
                continue;

            if (party.CurrentSideTarget is GameNPC side && tank.TargetObject != side
                && party.Members.Any(member => member != tank && member.TargetObject == side && member.attackComponent.AttackState))
                sideFights++;

            float tankOut = Distance2D(tank, party.Spot.Center);
            tankFurthest = Math.Max(tankFurthest, tankOut);
            // The tank is out pulling and nothing is on the group yet: everyone else should be at camp.
            if (tankOut > 700 && party.Members.All(member => member == tank || !BotParty.IsFighting(member)))
            {
                ticksPulling++;
                foreach (BotPlayer member in party.Members.Where(member => member != tank && member.IsAlive))
                {
                    // Followers may take a monster near camp while the tank is busy; without one they stay put.
                    if (member.TargetObject is GameLiving { IsAlive: true })
                    {
                        continue;
                    }
                    // Out of camp with nothing to fight: it must be on its way back, not standing about.
                    float wander = Distance2D(member, party.Spot.Center);
                    float before = lastDistance.TryGetValue(member, out float previous) ? previous : wander;
                    lastDistance[member] = wander;
                    stalledTicks[member] = wander > 450 && wander >= before - 1 ? stalledTicks.GetValueOrDefault(member) + 1 : 0;
                    if (stalledTicks[member] > worstStall)
                    {
                        worstStall = stalledTicks[member];
                        wanderInfo = $"{member.Name} {wander:0} from camp, target {member.TargetObject?.Name} tactic {member.Brain.LastTactic}; tank target {tank.TargetObject?.Name} at {Distance2D(tank, party.Spot.Center):0}; pull {party.PullInfo}";
                    }
                }
            }
        }

        Assert.True(kills >= 4, $"{kills} kills; {party.Describe()}");
        Assert.True(ticksPulling > 0, $"the tank never went out to pull (furthest {tankFurthest:0} from camp at {party.Spot?.Center}); "
            + string.Join(", ", party.Members.Select(m => $"{m.Name} {m.CharacterClass.Name} {m.AutoBot.Kills} kills at ({m.X},{m.Y}) tactic {m.Brain.LastTactic}"))
            + "; tank target " + tank.TargetObject?.Name + " attacking " + tank.attackComponent.AttackState + " speed " + tank.CurrentSpeed + " path " + tank.Brain.LastPathInfo + " error " + tank.Brain.LastError + "; " + party.Describe() + "; pull: " + party.PullInfo + "; alive: " + string.Join(", ", region.Objects.OfType<GameNPC>().Where(n => n.IsAlive && n.Name.StartsWith("line")).Select(n => $"{n.Name}@{n.X}")));
        Assert.True(sideFights > 0, "followers should fight a monster near camp while the tank pulls another");
        Assert.True(worstStall < 40, $"a follower stood {worstStall * 50} ms away from camp with nothing to do: {wanderInfo}");

        AutoBotManager.Delete(party);
        TestWorld.RemovePlayer(gm);
    }

    [Fact]
    public void WholeGroupFightsAPullThatWontComeBack()
    {
        Region region = EnsureWorld();
        GamePlayer gm = TestWorld.CreatePlayer(region, 10_000, 20_000, privLevel: (uint) ePrivLevel.GM);
        List<GameNPC> rats = new();
        for (int i = 0; i < 4; i++)
            rats.Add(AddMob(region, $"camp rat {i}", 8, 34_300 + i * 200, 20_000));
        // Rooted to the spot: the tank can't walk it back to camp, so the group has to go to it.
        GameNPC stuck = AddMob(region, "rooted rat", 8, 35_800, 20_000);
        stuck.MaxSpeedBase = 0;
        rats.Add(stuck);

        Assert.True(AutoBotManager.TrySpawn(gm, 3, eRealm.Albion, 8, eCharacterClass.Armsman, out BotParty party, out string message), message);
        foreach (BotPlayer member in party.Members)
            EnterWorld(member);
        BotPlayer tank = party.Members[0];

        HashSet<string> helpers = new();
        for (int step = 0; step < 20 * 60 * 6 && rats.Any(rat => rat.IsAlive); step++)
        {
            TestWorld.Tick(50);
            BotService.Instance.Tick();
            ThinkMobs(region, step);
            foreach (BotPlayer member in party.Members)
            {
                bool engaged = member.attackComponent.AttackState || member.IsCasting;
                if (member != tank && member.TargetObject == stuck && engaged)
                    helpers.Add(member.Name);
            }
        }

        Assert.False(stuck.IsAlive, $"the rooted rat survived (at {stuck.X},{stuck.Y} hp {stuck.HealthPercent} targeting {stuck.TargetObject?.Name}); helpers: {string.Join(", ", helpers)}; {party.Describe()}; pull: {party.PullInfo}; "
            + string.Join(", ", party.Members.Select(m => $"{m.Name} at ({m.X},{m.Y}) target {m.TargetObject?.Name} tactic {m.Brain.LastTactic} hp {m.HealthPercent} sit {m.IsSitting} speed {m.CurrentSpeed} atk {m.attackComponent.AttackState} range {m.attackComponent.AttackRange} path {m.Brain.LastPathInfo} err {m.Brain.LastError}")));
        Assert.Equal(2, helpers.Count);

        AutoBotManager.Delete(party);
        TestWorld.RemovePlayer(gm);
    }

    [Fact]
    public void RestingBotsSitAndStandToFight()
    {
        Region region = EnsureWorld();
        GamePlayer gm = TestWorld.CreatePlayer(region, 50_000, 10_000, privLevel: (uint) ePrivLevel.GM);
        Assert.True(AutoBotManager.TrySpawn(gm, 1, eRealm.Albion, 10, eCharacterClass.Armsman, out BotParty party, out string message), message);
        BotPlayer bot = Assert.Single(party.Members);
        EnterWorld(bot);

        // Hurt and idle: the party rests and the bot sits where clients can see it.
        bot.Health = bot.MaxHealth / 4;
        for (int step = 0; step < 20 * 5 && !bot.IsSitting; step++)
        {
            TestWorld.Tick(50);
            BotService.Instance.Tick();
        }
        Assert.Equal(BotActivity.Resting, party.Planner.Activity);
        Assert.True(bot.IsSitting, "the bot should sit while resting");
        Assert.True((bot.StateFlags & DOL.GS.PacketHandler.Client.v168.PlayerPositionUpdateHandler.StateFlags.SITTING) != 0, "other clients need the sitting flag");

        // Something attacks it: up and fighting.
        GameNPC wolf = AddMob(region, "rude wolf", 10, bot.X + 100, bot.Y);
        wolf.StartAttack(bot);
        for (int step = 0; step < 20 * 3 && bot.IsSitting; step++)
        {
            TestWorld.Tick(50);
            BotService.Instance.Tick();
            ThinkMobs(region, step);
        }
        Assert.False(bot.IsSitting, "the bot should stand up to fight");
        Assert.True((bot.StateFlags & DOL.GS.PacketHandler.Client.v168.PlayerPositionUpdateHandler.StateFlags.SITTING) == 0);

        AutoBotManager.Delete(party);
        TestWorld.RemovePlayer(gm);
    }

    [Fact]
    public void MorePartiesThanCampsAllHeadOutAndShare()
    {
        EnsureWorld();
        // Midgard's home region on its own: these two camps are the only ones anywhere.
        Region region = TestWorld.CreateRegion(BotParty.HomeRegion(eRealm.Midgard));
        GamePlayer gm = TestWorld.CreatePlayer(region, 20_000, 32_000, privLevel: (uint) ePrivLevel.GM);
        int blue = Enumerable.Range(1, 20).First(level => HuntingSpots.ConOf(10, level) == HuntingSpots.Blue);
        for (int camp = 0; camp < 2; camp++)
        {
            for (int i = 0; i < 5; i++)
                AddMob(region, $"camp {camp} vole {i}", (byte) blue, 10_000 + camp * 20_000 + i * 150, 40_000);
        }

        List<BotParty> parties = new();
        void SpawnAndWait(int count)
        {
            for (int n = 0; n < count; n++)
            {
                Assert.True(AutoBotManager.TrySpawn(gm, 1, eRealm.Midgard, 10, eCharacterClass.Warrior, out BotParty party, out string message), message);
                EnterWorld(party.Members[0]);
                parties.Add(party);
            }
            for (int step = 0; step < 20 * 15 && parties.Any(party => party.Planner.Activity is not (BotActivity.TravellingToSpot or BotActivity.Hunting)); step++)
            {
                TestWorld.Tick(50);
                BotService.Instance.Tick();
            }
        }

        // Two parties take the two camps; two more arrive once both are taken.
        SpawnAndWait(2);
        SpawnAndWait(2);

        // Nobody waits in town for a free camp; the two camps are shared out, two parties each.
        Assert.All(parties, party => Assert.NotNull(party.Spot));
        var perCamp = parties.GroupBy(party => (int) Math.Round(party.Spot.Center.X / 10_000)).Select(group => group.Count()).ToList();
        Assert.Equal(2, perCamp.Count);
        Assert.All(perCamp, count => Assert.Equal(2, count));

        foreach (BotParty party in parties)
            AutoBotManager.Delete(party);
        TestWorld.RemovePlayer(gm);
    }

    private static float Distance2D(System.Numerics.Vector3 a, System.Numerics.Vector3 b) =>
        System.Numerics.Vector2.Distance(new(a.X, a.Y), new(b.X, b.Y));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BotsWearDroppedUpgradesRetainOldGearAndCollectEconomySurplus(bool economy)
    {
        Region region = EnsureWorld();
        GamePlayer gm = TestWorld.CreatePlayer(region, 50_000, 30_000, privLevel: (uint) ePrivLevel.GM);
        Assert.True(AutoBotManager.TrySpawn(gm, 1, eRealm.Albion, 10, eCharacterClass.Armsman, out BotParty party, out string message), message);
        BotPlayer bot = Assert.Single(party.Members);
        party.EconomyEnabled = economy;
        EnterWorld(bot);
        // The stripped-down world does not load class ability tables. Supply the same
        // armor proficiency a live Armsman has, so equipment goes through native checks.
        bot.AddAbility(new Ability(Abilities.AlbArmor, "Albion armor", "", 0, 0, ArmorLevel.Chain, 0));
        DbInventoryItem worn = bot.Inventory.GetItem(eInventorySlot.TorsoArmor);
        Assert.NotNull(worn);

        // Armour factor follows item level here, so a better piece is a higher level one.
        WorldInventoryItem Drop(string name, int level)
        {
            DbItemUnique template = new(worn.Template) { Id_nb = "test_" + Guid.NewGuid().ToString("N"), Name = name, Level = level, IsTradable = true };
            WorldInventoryItem drop = WorldInventoryItem.CreateFromTemplate(template);
            drop.X = bot.X + 50;
            drop.Y = bot.Y;
            drop.Z = bot.Z;
            drop.CurrentRegion = region;
            drop.AddOwner(bot);
            Assert.True(drop.AddToWorld());
            return drop;
        }

        WorldInventoryItem better = Drop("Gleaming Hauberk", bot.Level + 3);
        WorldInventoryItem worse = Drop("Rusty Hauberk", 1);

        // Resting between fights: the party looks over the loot.
        bot.Health = bot.MaxHealth / 4;
        for (int step = 0; step < 20 * 6 && bot.Inventory.GetItem(eInventorySlot.TorsoArmor)?.Name != "Gleaming Hauberk"; step++)
        {
            TestWorld.Tick(50);
            BotService.Instance.Tick();
        }

        Assert.Equal("Gleaming Hauberk", bot.Inventory.GetItem(eInventorySlot.TorsoArmor)?.Name);
        Assert.Equal(economy ? 2 : 1, party.LootedItems);
        Assert.Equal(!economy, worse.ObjectState == GameObject.eObjectState.Active);
        Assert.Contains(bot.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack), item => item == worn);
        Assert.NotEqual(GameObject.eObjectState.Active, better.ObjectState);

        worse.Delete();
        AutoBotManager.Delete(party);
        TestWorld.RemovePlayer(gm);
    }

    [Fact]
    public void BotsWalkRoundMonstersTooStrongForThem()
    {
        Region region = EnsureWorld();
        GamePlayer gm = TestWorld.CreatePlayer(region, 5_000, 60_000, privLevel: (uint) ePrivLevel.GM);
        int blue = Enumerable.Range(1, 20).First(level => HuntingSpots.ConOf(10, level) == HuntingSpots.Blue);
        for (int i = 0; i < 6; i++)
            AddMob(region, $"far vole {i}", (byte) blue, 12_000 + i * 120, 60_000);

        // An aggressive purple standing right on the straight line from town to the camp.
        GameNPC ogre = AddMob(region, "wandering ogre", 30, 8_500, 60_000);
        StandardMobBrain ogreBrain = (StandardMobBrain) ogre.Brain;
        ogreBrain.AggroLevel = 100;
        ogreBrain.AggroRange = 500;

        Assert.True(AutoBotManager.TrySpawn(gm, 1, eRealm.Albion, 10, eCharacterClass.Armsman, out BotParty party, out string message), message);
        BotPlayer bot = Assert.Single(party.Members);
        EnterWorld(bot);

        float closest = float.MaxValue;
        for (int step = 0; step < 20 * 90 && party.Planner.Activity != BotActivity.Hunting; step++)
        {
            TestWorld.Tick(50);
            BotService.Instance.Tick();
            closest = Math.Min(closest, Distance2D(bot, new System.Numerics.Vector3(ogre.X, ogre.Y, 0)));
        }

        Assert.Equal(BotActivity.Hunting, party.Planner.Activity);
        Assert.True(closest > ogreBrain.AggroRange, $"came within {closest:0} of the ogre (aggro range {ogreBrain.AggroRange})");

        ogre.Delete();
        AutoBotManager.Delete(party);
        TestWorld.RemovePlayer(gm);
    }

    [Fact]
    public void BotsKillWhatTheyPassOnTheWay()
    {
        EnsureWorld();
        // Hibernia's home region on its own: no camps left by other tests to wander off to.
        Region region = TestWorld.CreateRegion(BotParty.HomeRegion(eRealm.Hibernia));
        GamePlayer gm = TestWorld.CreatePlayer(region, 20_000, 63_000, privLevel: (uint) ePrivLevel.GM);
        int blue = Enumerable.Range(1, 20).First(level => HuntingSpots.ConOf(10, level) == HuntingSpots.Blue);
        int yellow = Enumerable.Range(1, 20).First(level => HuntingSpots.ConOf(10, level) == HuntingSpots.Yellow);
        for (int i = 0; i < 6; i++)
            AddMob(region, $"far shrew {i}", (byte) blue, 27_000 + i * 120, 63_000);

        // A lone yellow beside the road: players kill what they pass.
        GameNPC boar = AddMob(region, "grumpy boar", (byte) yellow, 23_500, 63_000);
        ((StandardMobBrain) boar.Brain).AggroLevel = 100;
        ((StandardMobBrain) boar.Brain).AggroRange = 400;

        Assert.True(AutoBotManager.TrySpawn(gm, 1, eRealm.Hibernia, 10, eCharacterClass.Hero, out BotParty party, out string message), message);
        BotPlayer bot = Assert.Single(party.Members);
        EnterWorld(bot);

        for (int step = 0; step < 20 * 120 && party.Planner.Activity != BotActivity.Hunting; step++)
        {
            TestWorld.Tick(50);
            BotService.Instance.Tick();
            ThinkMobs(region, step);
        }

        Assert.False(boar.IsAlive, $"the boar by the road should be dead; {party.Describe()}; pull: {party.PullInfo}");
        Assert.Equal(BotActivity.Hunting, party.Planner.Activity);

        boar.Delete();
        AutoBotManager.Delete(party);
        TestWorld.RemovePlayer(gm);
    }

    [Fact]
    public void FallenBotsGetUpClearOfTheMonstersThatKilledThem()
    {
        Region region = EnsureWorld();
        GamePlayer gm = TestWorld.CreatePlayer(region, 40_000, 63_000, privLevel: (uint) ePrivLevel.GM);
        Assert.True(AutoBotManager.TrySpawn(gm, 2, eRealm.Albion, 10, eCharacterClass.Armsman, out BotParty party, out string message), message);
        foreach (BotPlayer member in party.Members)
            EnterWorld(member);
        BotPlayer fallen = party.Members[1];

        // It dies beside an aggressive monster.
        GameNPC troll = AddMob(region, "camp troll", 12, fallen.X + 100, fallen.Y);
        ((StandardMobBrain) troll.Brain).AggroLevel = 100;
        ((StandardMobBrain) troll.Brain).AggroRange = 500;
        fallen.Die(troll);
        Assert.False(fallen.IsAlive);

        for (int step = 0; step < 20 * 40 && !fallen.IsAlive; step++)
        {
            TestWorld.Tick(50);
            BotService.Instance.Tick();
        }

        Assert.True(fallen.IsAlive, "it should have got up");
        float distance = Distance2D(fallen, new System.Numerics.Vector3(troll.X, troll.Y, 0));
        Assert.True(distance > 500, $"got up {distance:0} from the troll (aggro range 500)");

        troll.Delete();
        AutoBotManager.Delete(party);
        TestWorld.RemovePlayer(gm);
    }

    [Fact]
    public void PartiesTurnAndFightWhatJumpsThemOnTheRoad()
    {
        Region region = EnsureWorld();
        GamePlayer gm = TestWorld.CreatePlayer(region, 5_000, 45_000, privLevel: (uint) ePrivLevel.GM);
        int yellow = Enumerable.Range(1, 20).First(level => HuntingSpots.ConOf(10, level) == HuntingSpots.Yellow);
        for (int i = 0; i < 8; i++)
            AddMob(region, $"distant newt {i}", (byte) yellow, 25_000 + i * 120, 45_000);

        Assert.True(AutoBotManager.TrySpawn(gm, 2, eRealm.Albion, 10, eCharacterClass.Armsman, out BotParty party, out string message), message);
        foreach (BotPlayer member in party.Members)
            EnterWorld(member);
        BotPlayer leader = party.Members[0];
        BotPlayer follower = party.Members[1];

        GameNPC ambusher = null;
        bool bothFought = false;
        float leaderStrayed = 0;
        for (int step = 0; step < 20 * 120; step++)
        {
            TestWorld.Tick(50);
            BotService.Instance.Tick();
            ThinkMobs(region, step);

            // Halfway there, something comes for the follower.
            if (ambusher == null && party.Planner.Activity == BotActivity.TravellingToSpot
                && Distance2D(leader, new System.Numerics.Vector3(5_000, 45_000, 0)) > 3_000 && leader.TargetObject is not GameLiving { IsAlive: true })
            {
                ambusher = AddMob(region, "roadside wolf", (byte) yellow, follower.X - 300, follower.Y + 300);
                ambusher.StartAttack(follower);
            }

            if (ambusher != null && ambusher.IsAlive)
            {
                bothFought |= leader.TargetObject == ambusher && follower.TargetObject == ambusher;
                leaderStrayed = Math.Max(leaderStrayed, Distance2D(leader, new System.Numerics.Vector3(ambusher.X, ambusher.Y, 0)));
            }

            if (ambusher != null && !ambusher.IsAlive)
                break;
        }

        Assert.NotNull(ambusher);
        Assert.False(ambusher.IsAlive, $"the wolf survived; {party.Describe()}");
        Assert.True(bothFought, "both should turn on the wolf");
        Assert.True(leaderStrayed < 1500, $"the leader got {leaderStrayed:0} away from the fight");

        AutoBotManager.Delete(party);
        TestWorld.RemovePlayer(gm);
    }

    [Fact]
    public void HealersWithoutDamageSpellsJoinTheFight()
    {
        Region region = EnsureWorld();
        GamePlayer gm = TestWorld.CreatePlayer(region, 60_000, 30_000, privLevel: (uint) ePrivLevel.GM);
        // A group of three always has a tank and a healer; the test world has no spells, like a low
        // level cleric with no smites yet.
        Assert.True(AutoBotManager.TrySpawn(gm, 3, eRealm.Albion, 6, null, out BotParty party, out string message), message);
        foreach (BotPlayer member in party.Members)
            EnterWorld(member);
        BotPlayer healer = party.Members.Single(member => member.Role == BotRole.Healer);

        GameNPC rat = AddMob(region, "cellar rat", 6, party.Members[0].X + 150, party.Members[0].Y);
        rat.StartAttack(party.Members[0]);

        bool healerHit = false;
        for (int step = 0; step < 20 * 60 && rat.IsAlive; step++)
        {
            TestWorld.Tick(50);
            BotService.Instance.Tick();
            ThinkMobs(region, step);
            healerHit |= healer.TargetObject == rat && healer.attackComponent.AttackState;
        }

        Assert.True(healerHit, $"{healer.Name} ({healer.CharacterClass.Name}) stood and watched");

        AutoBotManager.Delete(party);
        TestWorld.RemovePlayer(gm);
    }

    [Fact]
    public void AWipedPartySpawnedInACampGetsUpClearOfIt()
    {
        Region region = EnsureWorld();
        // The party is spawned in the middle of a camp, so its "town" is the camp.
        GamePlayer gm = TestWorld.CreatePlayer(region, 50_000, 50_000, privLevel: (uint) ePrivLevel.GM);
        List<GameNPC> camp = new();
        for (int i = 0; i < 6; i++)
            camp.Add(AddMob(region, $"camp brute {i}", 12, 49_800 + i * 80, 50_100));

        Assert.True(AutoBotManager.TrySpawn(gm, 2, eRealm.Albion, 10, eCharacterClass.Armsman, out BotParty party, out string message), message);
        foreach (BotPlayer member in party.Members)
            EnterWorld(member);

        foreach (BotPlayer member in party.Members)
            member.Die(camp[0]);

        for (int step = 0; step < 20 * 40 && party.Members.Any(member => !member.IsAlive); step++)
        {
            TestWorld.Tick(50);
            BotService.Instance.Tick();
        }

        foreach (BotPlayer member in party.Members)
        {
            Assert.True(member.IsAlive, $"{member.Name} never got up");
            float nearest = camp.Min(mob => Distance2D(member, new System.Numerics.Vector3(mob.X, mob.Y, 0)));
            Assert.True(nearest >= 800, $"{member.Name} got up {nearest:0} from the camp");
        }

        foreach (GameNPC mob in camp)
            mob.Delete();
        AutoBotManager.Delete(party);
        TestWorld.RemovePlayer(gm);
    }

    [Fact]
    public void GroupsFightAFewLevelsAboveInsteadOfRunning()
    {
        Region region = EnsureWorld();
        GamePlayer gm = TestWorld.CreatePlayer(region, 55_000, 55_000, privLevel: (uint) ePrivLevel.GM);
        Assert.True(AutoBotManager.TrySpawn(gm, 3, eRealm.Albion, 5, eCharacterClass.Armsman, out BotParty party, out string message), message);
        foreach (BotPlayer member in party.Members)
            EnterWorld(member);

        // Three levels up is purple at level 5, but no match for three of them.
        GameNPC brownie = AddMob(region, "brownie nomad", 8, party.Members[0].X + 200, party.Members[0].Y);
        brownie.StartAttack(party.Members[1]);

        bool ran = false;
        for (int step = 0; step < 20 * 90 && brownie.IsAlive; step++)
        {
            TestWorld.Tick(50);
            BotService.Instance.Tick();
            ThinkMobs(region, step);
            ran |= party.Members.Any(member => member.Brain.LastTactic.StartsWith("running"));
        }

        Assert.False(ran, "the group ran from a monster three levels above it");
        Assert.False(brownie.IsAlive, $"the brownie survived; {party.Describe()}");

        AutoBotManager.Delete(party);
        TestWorld.RemovePlayer(gm);
    }

    [Fact]
    public void BotsDyingInAFieldFullOfMonstersGetUpWhereNoneAreNear()
    {
        Region region = EnsureWorld();
        GamePlayer gm = TestWorld.CreatePlayer(region, 30_000, 30_000, privLevel: (uint) ePrivLevel.GM);
        Assert.True(AutoBotManager.TrySpawn(gm, 2, eRealm.Albion, 10, eCharacterClass.Armsman, out BotParty party, out string message), message);
        foreach (BotPlayer member in party.Members)
            EnterWorld(member);

        // A forest thick with goblins: one every 600 for 2,400 each way.
        List<GameNPC> goblins = new();
        for (int gx = -4; gx <= 4; gx++)
        {
            for (int gy = -4; gy <= 4; gy++)
                goblins.Add(AddMob(region, $"pygmy goblin {gx},{gy}", 12, 30_000 + gx * 600, 30_000 + gy * 600));
        }

        foreach (BotPlayer member in party.Members)
            member.Die(goblins[0]);

        for (int step = 0; step < 20 * 40 && party.Members.Any(member => !member.IsAlive); step++)
        {
            TestWorld.Tick(50);
            BotService.Instance.Tick();
        }

        foreach (BotPlayer member in party.Members)
        {
            Assert.True(member.IsAlive, $"{member.Name} never got up");
            float nearest = goblins.Min(mob => Distance2D(member, new System.Numerics.Vector3(mob.X, mob.Y, 0)));
            Assert.True(nearest >= BotParty.ReviveClearRadius, $"{member.Name} got up {nearest:0} from a goblin ({member.Brain.LastTactic})");
        }

        AutoBotManager.Delete(party);
        TestWorld.RemovePlayer(gm);
    }

    [Fact]
    public void WanderersJoinANearbyGroupOfTheirLevelWithRoom()
    {
        Region region = EnsureWorld();
        ICollection<BotParty> beforeSpawns = AutoBotManager.LiveParties;
        int beforeSpawnCount = beforeSpawns.Count;
        List<GamePlayer> gms = new();
        GamePlayer Gm(int x, int y)
        {
            GamePlayer gm = TestWorld.CreatePlayer(region, x, y, privLevel: (uint) ePrivLevel.GM);
            gms.Add(gm);
            return gm;
        }

        BotParty SpawnParty(int x, int y, int size, byte level)
        {
            Assert.True(AutoBotManager.TrySpawn(Gm(x, y), size, eRealm.Albion, level, eCharacterClass.Armsman, out BotParty party, out string spawned), spawned);
            foreach (BotPlayer member in party.Members)
                EnterWorld(member);
            // They stay where they are (no Time Trials either): the wanderers have to come to them.
            party.Paused = true;
            party.TrialsEnabled = false;
            return party;
        }

        // Around where the wanderers start: a full group and a group ten levels up close by, a soloer
        // of their level, and a bit further off a group of their level with room.
        BotParty full = SpawnParty(21_000, 10_000, AutoBotManager.MaxPartySize, 10);
        BotParty tooHigh = SpawnParty(20_000, 11_000, 3, 20);
        BotParty solo = SpawnParty(19_000, 10_000, 1, 10);
        BotParty open = SpawnParty(20_000, 7_600, 3, 10);

        Assert.True(AutoBotManager.TrySpawnWanderers(Gm(20_000, 10_000), 2, eRealm.Albion, 10, eCharacterClass.Armsman, out List<BotParty> wanderers, out string message), message);
        Assert.Equal(2, wanderers.Count);
        List<BotPlayer> bots = wanderers.Select(wanderer => Assert.Single(wanderer.Members)).ToList();
        foreach (BotParty wanderer in wanderers)
        {
            Assert.Equal(BotPartyKind.Wanderer, wanderer.Kind);
            DBAutoBotParty row = GameServer.Database.FindObjectByKey<DBAutoBotParty>(wanderer.Id);
            Assert.Equal(nameof(BotPartyKind.Wanderer), row.Kind);
            Assert.Equal(10, row.StartLevel);
            EnterWorld(wanderer.Members[0]);
        }

        Assert.Equal(beforeSpawnCount, beforeSpawns.Count);
        Assert.DoesNotContain(open, beforeSpawns);
        ICollection<BotParty> beforeJoins = AutoBotManager.LiveParties;

        for (int step = 0; step < 20 * 60 && bots.Any(bot => bot.Party != open); step++)
        {
            TestWorld.Tick(50);
            BotService.Instance.Tick();
        }

        foreach (BotPlayer bot in bots)
        {
            Assert.True(bot.Party == open, $"{bot.Name} is in {bot.Party.Describe()}; said '{bot.Brain.LastSaid}'");
            Assert.NotNull(bot.Group);
            Assert.Same(open.Members[0].Group, bot.Group);
            Assert.True(bot.AutoBot.Wanderer);
            DBAutoBot row = GameServer.Database.FindObjectByKey<DBAutoBot>(bot.AutoBot.AutoBotId);
            Assert.Equal(open.Id, row.PartyId);
            Assert.True(row.PartySlot >= 3, $"slot {row.PartySlot}");
            Assert.Same(open, AutoBotManager.Find(bot.Name));
        }
        // Their own parties are gone, from the world and the database.
        foreach (BotParty wanderer in wanderers)
        {
            Assert.Contains(wanderer, beforeJoins);
            Assert.DoesNotContain(wanderer, AutoBotManager.LiveParties);
            Assert.DoesNotContain(wanderer, AutoBotManager.Parties);
            Assert.Null(GameServer.Database.FindObjectByKey<DBAutoBotParty>(wanderer.Id));
        }
        Assert.Equal(5, open.Members.Count);
        Assert.Equal(BotPartyKind.Group, open.Kind);
        Assert.Equal(AutoBotManager.MaxPartySize, full.Members.Count);
        Assert.Equal(3, tooHigh.Members.Count);
        Assert.Single(solo.Members);

        // After a restart they are still in the group.
        string name = bots[0].Name;
        ICollection<BotParty> beforeDespawn = AutoBotManager.LiveParties;
        AutoBotManager.Despawn(open, deactivate: true);
        Assert.Contains(open, beforeDespawn);
        Assert.DoesNotContain(open, AutoBotManager.LiveParties);
        Assert.True(AutoBotManager.TryRestore(name, out message), message);
        BotParty restored = AutoBotManager.Find(name);
        Assert.Contains(restored, AutoBotManager.LiveParties);
        Assert.DoesNotContain(restored, beforeDespawn);
        Assert.Equal(open.Id, restored.Id);
        Assert.Equal(5, restored.Members.Count);
        foreach (BotPlayer member in restored.Members)
            EnterWorld(member);
        Assert.Equal(2, restored.Members.Count(member => member.AutoBot.Wanderer));

        // One outlevels the group by a long way and goes off on its own again.
        BotPlayer drifter = restored.Members.First(member => member.AutoBot.Wanderer);
        ICollection<BotParty> beforeLeave = AutoBotManager.LiveParties;
        drifter.Level = 25;
        for (int step = 0; step < 20 * 10 && drifter.Party == restored; step++)
        {
            TestWorld.Tick(50);
            BotService.Instance.Tick();
        }

        BotParty alone = drifter.Party;
        Assert.Contains(alone, AutoBotManager.LiveParties);
        Assert.DoesNotContain(alone, beforeLeave);
        Assert.NotSame(restored, alone);
        Assert.True(alone.IsWanderer);
        Assert.Same(drifter, Assert.Single(alone.Members));
        Assert.Null(drifter.Group);
        Assert.Equal(4, restored.Members.Count);
        Assert.Equal(nameof(BotPartyKind.Wanderer), GameServer.Database.FindObjectByKey<DBAutoBotParty>(alone.Id).Kind);
        DBAutoBot drifterRow = GameServer.Database.FindObjectByKey<DBAutoBot>(drifter.AutoBot.AutoBotId);
        Assert.Equal(alone.Id, drifterRow.PartyId);
        Assert.False(drifterRow.Wanderer);

        foreach (BotParty party in AutoBotManager.Parties)
            AutoBotManager.Delete(party);
        foreach (GamePlayer gm in gms)
            TestWorld.RemovePlayer(gm);
    }

    /// <summary>
    /// Each test starts with no monsters left by earlier ones in the realms' home regions, or a party
    /// may wander off to an old camp and the test measures the wrong thing.
    /// </summary>
    [Fact]
    public void WhatTheBotsLearnIsSavedAndComesBack()
    {
        EnsureWorld();
        // Rows from earlier runs of this test: start clean.
        const string campKey = "1:6:11:4";
        GameServer.Database.DeleteObject(GameServer.Database.SelectAllObjects<DBAutoBotCamp>().Where(row => row.CampKey == campKey).ToList());
        GameServer.Database.DeleteObject(GameServer.Database.SelectAllObjects<DBAutoBotMob>().Where(row => row.Name == "test cave troll").ToList());
        HuntingSpot camp = new() { Region = 1, Center = new System.Numerics.Vector3(12_345, 23_456, 0) };
        BotLearning.CampTime(camp, 22, 15 * 60_000);
        BotLearning.CampKill(camp, 22);
        for (int i = 0; i < 4; i++)
            BotLearning.MobKilledABot("test cave troll", 22, 8);

        BotLearning.SaveChanged();
        // Saved again after more learning: the second save updates the same rows.
        BotLearning.CampKill(camp, 22);
        BotLearning.SaveChanged();

        DBAutoBotCamp savedCamp = GameServer.Database.FindObjectByKey<DBAutoBotCamp>(campKey);
        Assert.NotNull(savedCamp);
        Assert.Equal(2, savedCamp.Kills);
        Assert.Contains(GameServer.Database.SelectAllObjects<DBAutoBotMob>(), row => row.Name == "test cave troll" && row.Deaths == 4);

        BotLearning.Forget();
        BotLearning.Load();
        Assert.True(BotLearning.IsKnownKiller("Test Cave Troll", 22, 8));
    }

    [Fact]
    public void BotsGetUpAndRestWellClearOfDanger()
    {
        Region region = EnsureWorld();
        GamePlayer gm = TestWorld.CreatePlayer(region, 40_000, 50_000, privLevel: (uint) ePrivLevel.GM);
        Assert.True(AutoBotManager.TrySpawn(gm, 3, eRealm.Albion, 20, eCharacterClass.Armsman, out BotParty party, out string message), message);
        foreach (BotPlayer member in party.Members)
            EnterWorld(member);

        // An aggressive purple monster beside where the party stands, and an ordinary one further off.
        GameNPC purple = AddMob(region, "giant", 35, 40_300, 50_000);
        ((StandardMobBrain) purple.Brain).AggroLevel = 100;
        ((StandardMobBrain) purple.Brain).AggroRange = 500;
        AddMob(region, "rabbit", 18, 38_000, 50_000);
        Assert.True(party.IsDanger(purple));

        WorldPoint? spot = party.NearestSafeSpot(party.Members[0], region.ID, new System.Numerics.Vector3(40_000, 50_000, 0));
        Assert.NotNull(spot);
        float fromPurple = System.Numerics.Vector2.Distance(new(spot.Value.Position.X, spot.Value.Position.Y), new(purple.X, purple.Y));
        Assert.True(fromPurple >= BotParty.DangerClearRadius, $"got up {fromPurple:0} from the purple monster");

        AutoBotManager.Delete(party);
        TestWorld.RemovePlayer(gm);
    }

    private static void ClearMonsters()
    {
        HuntingSpots.ClearCaches();
        BotLearning.Forget();
        BotEvolution.Reset();
        foreach (ushort id in new ushort[] { 1, 100, 200 })
        {
            Region region = WorldMgr.GetRegion(id);
            if (region == null)
                continue;
            foreach (GameNPC npc in region.Objects.OfType<GameNPC>().ToList())
                npc.Delete();
        }
    }

    /// <summary>The test world has no NPC service: run monster brains twice a second so they fight back.</summary>
    private static void ThinkMobs(Region region, int step)
    {
        if (step % 10 != 0)
            return;
        foreach (GameNPC npc in region.Objects.OfType<GameNPC>())
        {
            if (npc.IsAlive && npc.Brain is StandardMobBrain brain)
                brain.Think();
        }
    }

    private static float Distance2D(GameObject obj, System.Numerics.Vector3 point) =>
        System.Numerics.Vector2.Distance(new(obj.X, obj.Y), new(point.X, point.Y));

    /// <summary>What ClientService does for fake clients once the server is open.</summary>
    private static void EnterWorld(BotPlayer bot)
    {
        ClientService.Instance.FakeClientsToAddToWorld.Remove(bot.Client);
        if (bot.ObjectState != GameObject.eObjectState.Active)
            Assert.True(bot.AddToWorld(), $"{bot.Name} {bot.CharacterClass?.Name} could not enter at ({bot.X},{bot.Y}) region {bot.CurrentRegionID} state {bot.ObjectState}");
        bot.LastPositionUpdateZone = bot.CurrentZone;
        bot.Health = bot.MaxHealth;
        bot.Mana = bot.MaxMana;
        bot.Endurance = bot.MaxEndurance;
        TestWorld.Tick(0);
        BotService.Instance.Tick();
    }

    private static GameNPC AddMob(Region region, string name, byte level, int x, int y)
    {
        GameNPC mob = new(new StandardMobBrain()) { Name = name, Level = level, Model = 1, Realm = eRealm.None };
        TestWorld.AddNpc(mob, region, x, y);
        mob.Health = mob.MaxHealth;
        return mob;
    }

    private static Region EnsureWorld()
    {
        lock (SetupLock)
        {
            if (_region != null)
            {
                // xUnit may move the next synchronous test to another worker after an async
                // test completes. The simulation's pools are thread-static, even though the
                // test world itself is shared, so initialize this caller's pools as well.
                TickExecutor callerExecutor = new SerialTickExecutor(new TickExecutorInitParams(static _ => { }, static () => GameLoop.GameLoopTime));
                callerExecutor.Start();
                typeof(GameLoop).GetField("_tickExecutor", BindingFlags.NonPublic | BindingFlags.Static)!
                    .SetValue(null, callerExecutor);
                ClearMonsters();
                return _region;
            }

            DOL.Logging.LoggerManager.InitializeWithExplicitLibrary(string.Empty, DOL.Logging.LogLibrary.None);
            TestGameServer.Install();
            Properties.InitProperties();
            try { LanguageMgr.Init(); } catch { }
            GameLiving.LoadCalculators();
            WorldMgr.Init([]);
            TickExecutor threadPool = new SerialTickExecutor(new TickExecutorInitParams(static _ => { }, static () => GameLoop.GameLoopTime));
            threadPool.Start();
            typeof(GameLoop).GetField("_tickExecutor", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, threadPool);
            ClientService.Instance.BeginTick();
            // Loading a character looks up its house.
            typeof(DOL.GS.Housing.HouseMgr).GetField("_houseList", BindingFlags.NonPublic | BindingFlags.Static)!
                .SetValue(null, new System.Collections.Generic.Dictionary<ushort, System.Collections.Generic.Dictionary<int, DOL.GS.Housing.House>>());
            // Tests check the database straight after a save.
            BotWrites.InBackground = false;
            GameServer.Database.RegisterDataObject(typeof(DBAutoBot));
            GameServer.Database.RegisterDataObject(typeof(DBAutoBotParty));
            GameServer.Database.RegisterDataObject(typeof(DBBotProfile));
            GameServer.Database.RegisterDataObject(typeof(DBAutoBotIncident));
            GameServer.Database.RegisterDataObject(typeof(DBAutoBotCamp));
            GameServer.Database.RegisterDataObject(typeof(DBAutoBotMob));

            _region = TestWorld.CreateRegion(RegionId);
            return _region;
        }
    }
}
