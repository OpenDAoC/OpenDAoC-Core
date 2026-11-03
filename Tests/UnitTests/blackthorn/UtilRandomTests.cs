using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class UtilRandomTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void Random_AllowsHighestSupportedInclusiveUpperBound()
    {
        const int max = int.MaxValue - 1;
        int result = Util.Random(0, max);

        Assert.InRange(result, 0, max);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void Random_SingleArgumentAllowsHighestSupportedInclusiveUpperBound()
    {
        const int max = int.MaxValue - 1;
        int result = Util.Random(max);

        Assert.InRange(result, 0, max);
    }
}
