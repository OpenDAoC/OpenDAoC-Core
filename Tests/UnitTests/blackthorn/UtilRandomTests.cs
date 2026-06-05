using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class UtilRandomTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void Random_AllowsInclusiveIntMaxValueUpperBound()
    {
        int result = Util.Random(0, int.MaxValue);

        Assert.InRange(result, 0, int.MaxValue);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Random_AllowsInclusiveIntMaxValueSingleArgument()
    {
        int result = Util.Random(int.MaxValue);

        Assert.InRange(result, 0, int.MaxValue);
    }
}
