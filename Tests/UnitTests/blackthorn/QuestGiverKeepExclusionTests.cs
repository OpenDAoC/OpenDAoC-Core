using System.Reflection;
using Blackthorn.GS;
using DOL.GS;
using DOL.GS.Keeps;

namespace Blackthorn.UnitTests
{
    public sealed class QuestGiverKeepExclusionTests
    {
        [Theory]
        [InlineData("relic-lord", false)]
        [InlineData("supply-script", false)]
        [InlineData("derived-supply-script", false)]
        [InlineData("generic-supply-master", false)]
        [InlineData("keep-guard", false)]
        [InlineData("keep-area", false)]
        [InlineData("daily-quest", false)]
        [InlineData("ordinary-npc", true)]
    public void AllGeneratorsRejectReservedQuestGiversWithoutRequiringKeepAreas(string kind, bool eligible)
        {
            GameNPC npc = kind switch
            {
                "relic-lord" => new RelicTempleLord(),
                "supply-script" => new GameSupplyMaster(),
                "derived-supply-script" => new DerivedSupplyMaster(),
                "generic-supply-master" => new GameNPC { GuildName = "Supply Master" },
                "keep-guard" => new GameKeepGuard(),
                "keep-area" => new NpcInKeepArea(),
                "daily-quest" => new GameNPC { GuildName = "Daily Quest" },
                _ => new GameNPC()
            };
            npc.Name = "Quest giver";
            npc.InternalID = "quest-giver-keep-exclusion";
            npc.Realm = eRealm.Midgard;
            npc.LocalTownController = new NPCArea_TownInfluence();

            if (kind != "keep-area")
                Assert.Empty(npc.CurrentAreas);

            Assert.Equal(eligible, QuestGenBase.IsQuestGiverOk(npc));
            Assert.Equal(eligible, IsTownStarter(typeof(InFieldQuestGen), npc));
            Assert.Equal(eligible, IsTownStarter(typeof(ZoneTaskGen), npc));
        }

        [Fact]
        public void AllGeneratorsRejectTimedSpawnsEvenWhileVisible()
        {
            // A night-only NPC generated against at night looks like any other NPC (no CANTTARGET),
            // but vanishes at dawn and leaves the quest without a giver (Resa in Lough Derg).
            GameNPC npc = new TimedNpc
            {
                Name = "Resa",
                InternalID = "quest-giver-timed-spawn",
                Realm = eRealm.Hibernia,
                LocalTownController = new NPCArea_TownInfluence()
            };

            Assert.False(((GameNPC.eFlags)npc.Flags).HasFlag(GameNPC.eFlags.CANTTARGET));
            Assert.False(QuestGenBase.IsQuestGiverOk(npc));
            Assert.False(IsTownStarter(typeof(InFieldQuestGen), npc));
            Assert.False(IsTownStarter(typeof(ZoneTaskGen), npc));
        }

        private sealed class TimedNpc : HideableNpc { }

        private static bool IsTownStarter(Type generator, GameNPC npc)
        {
            MethodInfo method = generator.GetMethod("IsTownQuestStarterCandidate", BindingFlags.NonPublic | BindingFlags.Static)!;
            return (bool)method.Invoke(null, new object[] { npc })!;
        }

        private sealed class DerivedSupplyMaster : GameSupplyMaster { }

        private sealed class NpcInKeepArea : GameNPC
        {
            private readonly List<IArea> _areas = new() { new KeepArea() };
            public override List<IArea> CurrentAreas => _areas;
        }
    }
}

namespace DOL.GS
{
    // The production implementation is compiled from server scripts, outside GameServer.
    public class GameSupplyMaster : GameNPC { }
}
