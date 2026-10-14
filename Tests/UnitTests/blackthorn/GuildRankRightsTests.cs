using System.Linq;
using DOL.Database;
using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class GuildRankRightsTests
{
    [Fact]
    public void RankEditorCoversEveryRightOnTheRankTable()
    {
        string[] tableRights = typeof(DbGuildRank).GetProperties()
            .Where(property => property.PropertyType == typeof(bool) && property.DeclaringType == typeof(DbGuildRank))
            .Select(property => property.Name)
            .OrderBy(name => name)
            .ToArray();

        string[] editorRights = GuildWindowApi.RankRights.Select(right => right.Key).OrderBy(name => name).ToArray();

        Assert.Equal(tableRights, editorRights);
    }

    [Fact]
    public void EachRightReadsAndWritesItsOwnColumn()
    {
        foreach (var right in GuildWindowApi.RankRights)
        {
            DbGuildRank rank = new();
            right.Set(rank, true);

            Assert.True(right.Get(rank));
            Assert.Equal(1, GuildWindowApi.RankRights.Count(other => other.Get(rank)));
        }
    }
}
