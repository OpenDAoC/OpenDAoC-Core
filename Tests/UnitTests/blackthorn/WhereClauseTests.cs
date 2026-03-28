using DOL.Database;

namespace Blackthorn.UnitTests;

public sealed class WhereClauseTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void Empty_in_clause_translates_to_guard_clause()
    {
        var whereClause = DB.Column("Realm").IsIn(Array.Empty<int>());

        Assert.Equal("WHERE 1=0", whereClause.ParameterizedText);
        Assert.Empty(whereClause.Parameters);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Composite_where_clause_builds_expected_sql_and_parameters()
    {
        var whereClause = DB.Column("Name")
            .IsEqualTo("Alice")
            .And(DB.Column("Level").IsGreaterOrEqualTo(50))
            .OrderBy(DB.Column("LastLogin"), descending: true, limit: 25);

        Assert.Equal("WHERE ( Name = @a AND Level >= @b ) ORDER BY LastLogin DESC LIMIT @c", whereClause.ParameterizedText);
        Assert.Collection(
            whereClause.Parameters,
            first =>
            {
                Assert.Equal("@a", first.Name);
                Assert.Equal("Alice", first.Value);
            },
            second =>
            {
                Assert.Equal("@b", second.Name);
                Assert.Equal(50, second.Value);
            },
            third =>
            {
                Assert.Equal("@c", third.Name);
                Assert.Equal(25, third.Value);
            });
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Empty_where_clause_short_circuits_and()
    {
        var whereClause = WhereClause.Empty.And(DB.Column("GuildID").IsNull());

        Assert.Equal("WHERE GuildID IS NULL", whereClause.ParameterizedText);
        Assert.Empty(whereClause.Parameters);
    }
}