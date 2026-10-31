using System;
using System.Linq;
using System.Threading.Tasks;
using DOL.GS;
using DOL.GS.Bots;
using DOL.GS.Tests.Integration;

namespace Blackthorn.Bots.Tests;

public sealed partial class AutonomousBotWorldTests
{
    [Fact]
    public void PartyLevelUsesCurrentMembersAndEvenRoundingWithoutAllocating()
    {
        Region region = EnsureWorld();
        GamePlayer gm = TestWorld.CreatePlayer(region, 30_000, 40_000, privLevel: (uint)ePrivLevel.GM);
        Assert.True(AutoBotManager.TrySpawn(gm, 8, eRealm.Albion, 10, eCharacterClass.Armsman, out BotParty party, out string message), message);
        BotPlayer[] members = party.Members.ToArray();
        try
        {
            foreach (BotPlayer member in members) party.Remove(member);
            Assert.Equal(0, party.Level);
            for (int i = 0; i < members.Length; i++)
            {
                members[i].DBCharacter.Level = 1 + i * 7;
                party.Add(members[i]);
                Assert.Equal((int)Math.Round(party.Members.Average(m => (double)m.Level)), party.Level);
            }
            foreach (BotPlayer member in members) party.Remove(member);
            party.Add(members[0]); party.Add(members[1]);
            // This getter delegates to the character record. Changing that data
            // isolates averaging from level-up rewards and keep-manager startup.
            members[0].DBCharacter.Level = 10; members[1].DBCharacter.Level = 11;
            Assert.Equal(10, party.Level);
            members[0].DBCharacter.Level = 11; members[1].DBCharacter.Level = 12;
            Assert.Equal(12, party.Level);
            members[0].DBCharacter.Level = 12; members[1].DBCharacter.Level = 13;
            Assert.Equal(12, party.Level);
            party.Remove(members[1]);
            members[0].DBCharacter.Level = 50;
            Assert.Equal(50, party.Level);
            party.Add(members[1]);
            Assert.Equal(32, party.Level);

            int sum = 0;
            for (int i = 0; i < 1000; i++) sum += party.Level;
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10_000; i++) sum += party.Level;
            allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
            Assert.Equal(32 * 11_000, sum);
            Assert.Equal(0, allocated);
        }
        finally
        {
            foreach (BotPlayer member in members) party.Remove(member);
            foreach (BotPlayer member in members) party.Add(member);
            AutoBotManager.Delete(party);
            TestWorld.RemovePlayer(gm);
        }
    }

    // World cleanup ticks thread-static game-loop pools initialized by EnsureWorld.
    // The writer only edits membership; keep the fixture and its cleanup on this thread.
#pragma warning disable xUnit1031
    [Fact]
    public void PartyLevelReadsOneMembershipArrayWhileMembershipChanges()
    {
        Region region = EnsureWorld();
        GamePlayer gm = TestWorld.CreatePlayer(region, 30_000, 40_000, privLevel: (uint)ePrivLevel.GM);
        Assert.True(AutoBotManager.TrySpawn(gm, 2, eRealm.Albion, 10, eCharacterClass.Armsman, out BotParty party, out string message), message);
        BotPlayer[] members = party.Members.ToArray();
        Task writer = null;
        try
        {
            members[0].DBCharacter.Level = 10; members[1].DBCharacter.Level = 12;
            writer = Task.Run(() =>
            {
                for (int i = 0; i < 500; i++)
                {
                    party.Remove(members[0]); party.Remove(members[1]);
                    party.Add(members[0]); party.Add(members[1]);
                }
            });
            for (int i = 0; i < 100_000; i++)
            {
                int level = party.Level;
                if (level is not (0 or 10 or 11 or 12)) Assert.Fail($"Unexpected partial-membership average {level}");
            }
            writer.GetAwaiter().GetResult();
            Assert.Equal(11, party.Level);
        }
        finally
        {
            if (writer != null) writer.GetAwaiter().GetResult();
            foreach (BotPlayer member in members) party.Remove(member);
            foreach (BotPlayer member in members) party.Add(member);
            AutoBotManager.Delete(party);
            TestWorld.RemovePlayer(gm);
        }
    }
#pragma warning restore xUnit1031
}
