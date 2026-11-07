using DOL.GS;
using DOL.GS.Keeps;

namespace Blackthorn.UnitTests;

public class KeepDoorResetTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ResetClosesOpenDoor(bool attackable)
    {
        var door = new TestDoor { Attackable = attackable, State = eDoorState.Open };

        door.Reset(eRealm.Albion);

        Assert.Equal(eDoorState.Closed, door.State);
        if (attackable)
            Assert.Equal(door.MaxHealth, door.Health);
    }

    [Fact]
    public void DelayedDeathDoesNotReopenRepairedDoor()
    {
        var door = new TestDoor { Attackable = true, State = eDoorState.Open };
        door.Reset(eRealm.Albion);

        door.Die(null!);

        Assert.Equal(eDoorState.Closed, door.State);
        Assert.Equal(door.MaxHealth, door.Health);
    }

    private sealed class TestDoor : GameKeepDoor
    {
        public bool Attackable { get; init; }
        public override bool IsAttackableDoor => Attackable;
        public override int MaxHealth => 100;
        public override eDoorState State { get; set; }
        public override void CloseDoor() => State = eDoorState.Closed;
    }
}
