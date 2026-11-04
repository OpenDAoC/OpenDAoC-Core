using System;
using System.Collections.Generic;
using DOL.Database;
using DOL.GS;

namespace Blackthorn.Bots.Tests;

public sealed partial class AutonomousBotWorldTests
{
    [Fact]
    public void GuildFinderListingsReadEveryGuildsMembersAtOnceAndFindTheLeaderAmongThem()
    {
        EnsureWorld();
        string first = "gf-" + Guid.NewGuid().ToString("N"), second = "gf-" + Guid.NewGuid().ToString("N");
        List<DbCoreCharacter> characters = new();
        DbCoreCharacter Add(string guild, string account)
        {
            DbCoreCharacter character = new() { Name = "Gf" + Guid.NewGuid().ToString("N")[..8], AccountName = account,
                GuildID = guild, Class = 1, Realm = 1, Level = 1 };
            Assert.True(GameServer.Database.AddObject(character));
            characters.Add(character);
            return character;
        }
        try
        {
            DbCoreCharacter leader = Add(first, "leader-account");
            Add(first, "other-account");
            Add(second, "third-account");
            List<DbGuildFinderListing> listings = new()
            {
                new() { GuildId = first, GuildName = "First", LeaderCharacterId = leader.ObjectId, LeaderName = leader.Name },
                new() { GuildId = second, GuildName = "Second", LeaderCharacterId = "nobody", LeaderName = "Nobody" },
                new() { GuildId = "gf-empty-" + Guid.NewGuid().ToString("N"), GuildName = "Empty", LeaderCharacterId = "nobody" }
            };

            Dictionary<string, List<DbCoreCharacter>> members = GuildFinderApi.LoadMembers(listings);
            Assert.Equal(2, members[first].Count);
            Assert.Single(members[second]);
            Assert.Empty(members[listings[2].GuildId]);

            GuildFinderListingDto own = GuildFinderApi.ToDto(listings[0], "leader-account", members[first]);
            Assert.Equal(2, own.memberCount);
            Assert.True(own.isOwnGuild);
            Assert.False(GuildFinderApi.ToDto(listings[0], "other-account", members[first]).isOwnGuild);
            // Without the preloaded members it still reads them itself, as before.
            Assert.Equal(1, GuildFinderApi.ToDto(listings[1], "third-account").memberCount);
        }
        finally
        {
            foreach (DbCoreCharacter character in characters)
                GameServer.Database.DeleteObject(character);
        }
    }
}
