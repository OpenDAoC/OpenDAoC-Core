using DOL.Database;
using DOL.GS;

namespace Blackthorn.UnitTests;

public sealed class StaffAllFocusTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void RemoveSingleFocusBonuses_ClearsSingleFocusAndKeepsTheRest()
    {
        DbInventoryItem staff = new()
        {
            Bonus1Type = (int)eProperty.Focus_Fire, Bonus1 = 50,
            Bonus2Type = (int)eProperty.Focus_Earth, Bonus2 = 30,
            Bonus3Type = (int)eProperty.Focus_Cold, Bonus3 = 50,
            Bonus4Type = (int)eProperty.Intelligence, Bonus4 = 15,
            Bonus5Type = (int)eProperty.AllFocusLevels, Bonus5 = 10,
        };

        int highest = QualityAssessmentService.RemoveSingleFocusBonuses(staff);

        Assert.Equal(50, highest);
        Assert.Equal(0, staff.Bonus1Type);
        Assert.Equal(0, staff.Bonus1);
        Assert.Equal(0, staff.Bonus2Type);
        Assert.Equal(0, staff.Bonus3Type);
        Assert.Equal((int)eProperty.Intelligence, staff.Bonus4Type);
        Assert.Equal(15, staff.Bonus4);
        Assert.Equal((int)eProperty.AllFocusLevels, staff.Bonus5Type);
        Assert.Equal(10, staff.Bonus5);
    }
}
