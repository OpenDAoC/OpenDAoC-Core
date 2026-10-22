using DOL.Database;
using DOL.GS.Keeps;

namespace Blackthorn.UnitTests;

public sealed class KeepComponentClimbingTests
{
    [Theory]
    [InlineData(1, false, false)]
    [InlineData(2, false, false)]
    [InlineData(1, true, true)]
    [InlineData(2, true, true)]
    [InlineData(9, false, true)]
    [InlineData(27, false, true)]
    public void AdditionalClimbingPreservesWallModel(int skin, bool allowClimbing, bool expected)
    {
        var component = new GameKeepComponent
        {
            Keep = new GameKeep { DBKeep = new DbKeep { BaseLevel = 50 } },
            Skin = skin,
            AllowClimbing = allowClimbing
        };

        Assert.Equal(expected, component.Climbing);
        Assert.Equal(skin, component.Skin);
    }

    [Fact]
    public void AdditionalClimbingDoesNotEnablePortalKeepWalls()
    {
        var component = new GameKeepComponent
        {
            Keep = new GameKeep { DBKeep = new DbKeep { BaseLevel = 100 } },
            Skin = 1,
            AllowClimbing = true
        };

        Assert.False(component.Climbing);
    }

    [Fact]
    public void DatabaseFlagDefaultsOffAndMarksChangesDirty()
    {
        var component = new DbKeepComponent();
        Assert.False(component.AllowClimbing);

        component.Dirty = false;
        component.AllowClimbing = true;

        Assert.True(component.AllowClimbing);
        Assert.True(component.Dirty);
    }
}
