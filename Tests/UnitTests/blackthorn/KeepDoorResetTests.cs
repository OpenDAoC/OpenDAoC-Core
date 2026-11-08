using DOL.GS;
using DOL.GS.Keeps;
using DOL.Database;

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

    [Fact]
    public void ResetResendsClosedStateWhenAlreadyClosed()
    {
        var door = new TestDoor { Attackable = true, State = eDoorState.Closed };

        door.Reset(eRealm.Albion);

        Assert.Equal(1, door.Broadcasts);
    }

    [Fact]
    public void DuplicateInnerDoorTemplatesPreferPositionNearComponent()
    {
        var component = new GameKeepComponent { Keep = new TestKeep() };
        var near = Position("near", 783, -482, 13, 1);
        var distant = Position("distant", 155181, -93037, -5880, 1);
        var postern = Position("postern", 624, -489, 578, 2);
        component.Positions[near.TemplateID] = new[] { near, null, null, null };
        component.Positions[distant.TemplateID] = new[] { distant, null, null, null };
        component.Positions[postern.TemplateID] = new[] { postern, null, null, null };

        Assert.True(component.IsPreferredDoorPosition(near));
        Assert.False(component.IsPreferredDoorPosition(distant));
        Assert.True(component.IsPreferredDoorPosition(postern));
    }

    private static DbKeepPosition Position(string id, int x, int y, int z, int type) => new()
    {
        TemplateID = id, XOff = x, YOff = y, ZOff = z, TemplateType = type,
        ClassType = typeof(GameKeepDoor).FullName!
    };

    private sealed class TestKeep : GameKeep
    {
        public override int Height => 0;
    }

    private sealed class TestDoor : GameKeepDoor
    {
        public bool Attackable { get; init; }
        public override bool IsAttackableDoor => Attackable;
        public override int MaxHealth => 100;
        public override eDoorState State { get; set; }
        public int Broadcasts { get; private set; }
        public override void BroadcastDoorStatus() => Broadcasts++;
        public override void CloseDoor() => State = eDoorState.Closed;
    }
}
