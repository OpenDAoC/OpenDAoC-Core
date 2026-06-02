using System.Reflection;
using System.Runtime.CompilerServices;
using Blackthorn.GS;
using DOL.GS;
using static DOL.GS.EchoService;

namespace Blackthorn.UnitTests;

public sealed class EchoCampLifecycleTests
{
    [Fact]
    [Trait("Category", "Unit")]
    public void RecordKill_CountsEachCampMobOnlyOnce()
    {
        GameNPC firstMob = CreateUninitializedNpc();
        GameNPC secondMob = CreateUninitializedNpc();
        EchoCamp camp = new("Test Echo Camp", new List<GameNPC>(), EchoCampType.PowerOverMana);
        camp.Members.Add(firstMob);
        camp.Members.Add(secondMob);

        Assert.True(camp.RecordKill(firstMob, firstMob));
        Assert.False(camp.RecordKill(firstMob, firstMob));

        Assert.Equal(1, camp.GetKillProgress());
        Assert.False(camp.IsCleared());

        Assert.True(camp.RecordKill(secondMob, secondMob));

        Assert.Equal(2, camp.GetKillProgress());
        Assert.True(camp.IsCleared());
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ResetProgress_AllowsPreviouslyKilledMembersToCountAgain()
    {
        GameNPC mob = CreateUninitializedNpc();
        EchoCamp camp = new("Test Echo Camp", new List<GameNPC>(), EchoCampType.PowerOverMana);
        camp.Members.Add(mob);

        Assert.True(camp.RecordKill(mob, mob));
        Assert.True(camp.IsCleared());

        camp.ResetProgress();

        Assert.Equal(0, camp.GetKillProgress());
        Assert.False(camp.IsCleared());
        Assert.False(camp.CompletedAndAwaitingRemoval);
        Assert.False(camp.ClearedBroadcastSent);
        Assert.Null(camp.LastKiller);
        Assert.True(camp.RecordKill(mob, mob));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void RemoveEchoCampMarkerForClearedCamp_RemovesMarkerWhenZoneIdIsZero()
    {
        EchoService service = EchoService.Instance;
        List<BTUIMapMarker> markers = GetInternalEchoCampMarkers(service);
        markers.Clear();

        EchoCamp camp = new("Test Echo Camp", new List<GameNPC>(), EchoCampType.PowerOverMana);
        markers.Add(new BTUIMapMarker
        {
            id = $"echocamp_{camp.Id}",
            name = camp.Name,
            type = EMapMarkerType.EchoCamp.GetStringValue(),
            zoneId = 0
        });

        service.RemoveEchoCampMarkerForClearedCamp(0, camp);

        Assert.DoesNotContain(service.EchoCampMapMarkers, marker => marker.id == $"echocamp_{camp.Id}");
    }

    private static List<BTUIMapMarker> GetInternalEchoCampMarkers(EchoService service)
    {
        FieldInfo? field = typeof(EchoService).GetField("_echoCampMapMarkers", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        return Assert.IsType<List<BTUIMapMarker>>(field.GetValue(service));
    }

    private static GameNPC CreateUninitializedNpc()
    {
        return (GameNPC)RuntimeHelpers.GetUninitializedObject(typeof(GameNPC));
    }
}
