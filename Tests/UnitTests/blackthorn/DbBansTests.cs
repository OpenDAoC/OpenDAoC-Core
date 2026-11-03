using DOL.Database;

namespace Blackthorn.UnitTests;

public sealed class DbBansTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void DurationDays_IsPersistedAsRequiredIntegerColumn()
    {
        var tableHandler = new DataTableHandler(typeof(DbBans));
        var durationBinding = tableHandler.FieldElementBindings.Single(binding => binding.ColumnName == nameof(DbBans.DurationDays));

        Assert.Equal(typeof(int), durationBinding.ValueType);
        Assert.Equal(typeof(int), durationBinding.DataColumnType);
        Assert.False(durationBinding.DataElement!.AllowDbNull);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ZeroDuration_IsPermanent()
    {
        var ban = new DbBans
        {
            DateBan = new DateTime(2026, 1, 1),
            DurationDays = 0
        };

        Assert.True(ban.IsActiveAt(new DateTime(2036, 1, 1)));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void PositiveDuration_ExpiresAtTheConfiguredDate()
    {
        var ban = new DbBans
        {
            DateBan = new DateTime(2026, 1, 1),
            DurationDays = 7
        };

        Assert.True(ban.IsActiveAt(new DateTime(2026, 1, 7, 23, 59, 59)));
        Assert.False(ban.IsActiveAt(new DateTime(2026, 1, 8)));
    }
}
