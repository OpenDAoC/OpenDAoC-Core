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
    public void TryRecordDeathAndClaimClear_ClaimsClearWhenLastMemberDies()
    {
        TestNpc firstMob = CreateTestNpc(alive: false);
        TestNpc secondMob = CreateTestNpc(alive: true);
        EchoCamp camp = new("Test Echo Camp", new List<GameNPC>(), EchoCampType.PowerOverMana);
        camp.Members.Add(firstMob);
        camp.Members.Add(secondMob);

        Assert.True(camp.TryRecordDeathAndClaimClear(firstMob, firstMob, out bool claimedClear, out int progress, out int total));

        Assert.False(claimedClear);
        Assert.Equal(1, progress);
        Assert.Equal(2, total);
        Assert.False(camp.IsCleared());

        secondMob.Alive = false;

        Assert.True(camp.TryRecordDeathAndClaimClear(secondMob, secondMob, out claimedClear, out progress, out total));

        Assert.True(claimedClear);
        Assert.Equal(2, camp.GetKillProgress());
        Assert.Equal(2, progress);
        Assert.Equal(2, total);
        Assert.True(camp.IsCleared());
        Assert.False(camp.TryRecordDeathAndClaimClear(secondMob, secondMob, out _, out _, out _));
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void ResetProgress_AllowsPreviouslyKilledMembersToCountAgain()
    {
        TestNpc mob = CreateTestNpc(alive: false);
        EchoCamp camp = new("Test Echo Camp", new List<GameNPC>(), EchoCampType.PowerOverMana);
        camp.Members.Add(mob);

        Assert.True(camp.TryRecordDeathAndClaimClear(mob, mob, out bool claimedClear, out _, out _));
        Assert.True(claimedClear);
        Assert.True(camp.IsCleared());

        mob.Alive = true;
        camp.ResetProgress();

        Assert.Equal(0, camp.GetKillProgress());
        Assert.False(camp.IsCleared());
        Assert.False(camp.CompletedAndAwaitingRemoval);
        Assert.False(camp.ClearedBroadcastSent);
        Assert.Null(camp.LastKiller);

        mob.Alive = false;
        Assert.True(camp.TryRecordDeathAndClaimClear(mob, mob, out claimedClear, out _, out _));
        Assert.True(claimedClear);
    }

    [Fact]
    [Trait("Category", "Unit")]
    public void CanRespawnMemberAsEcho_ReturnsFalseAfterCampIsCompleted()
    {
        EchoCamp camp = new("Test Echo Camp", new List<GameNPC>(), EchoCampType.PowerOverMana);

        Assert.True(camp.CanRespawnMemberAsEcho());

        camp.MarkCompletedAwaitingRemoval();

        Assert.False(camp.CanRespawnMemberAsEcho());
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

    [Fact]
    [Trait("Category", "Unit")]
    public void DespawnCamp_RestartsDeadMemberWithNoRespawnTimer()
    {
        RespawnTrackingNpc mob = (RespawnTrackingNpc)RuntimeHelpers.GetUninitializedObject(typeof(RespawnTrackingNpc));
        mob.Alive = false;

        FieldInfo? brainsField = typeof(GameNPC).GetField("m_brains", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(brainsField);
        brainsField.SetValue(mob, new System.Collections.ArrayList(1));

        EchoCamp camp = new("Test Echo Camp", new List<GameNPC> { mob }, EchoCampType.PowerOverMana)
        {
            Effect = EchoCampEffect.SpellEffect
        };
        mob.EchoCamp = camp;

        EchoService.Instance.DespawnCamp(0, camp, broadcastFading: false);

        Assert.True(mob.RespawnStarted);
        Assert.Null(mob.EchoCamp);
    }

    private static List<BTUIMapMarker> GetInternalEchoCampMarkers(EchoService service)
    {
        FieldInfo? field = typeof(EchoService).GetField("_echoCampMapMarkers", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        return Assert.IsType<List<BTUIMapMarker>>(field.GetValue(service));
    }

    private static TestNpc CreateTestNpc(bool alive)
    {
        TestNpc npc = (TestNpc)RuntimeHelpers.GetUninitializedObject(typeof(TestNpc));
        npc.Alive = alive;
        return npc;
    }

    private sealed class TestNpc : GameNPC
    {
        public bool Alive { get; set; }

        public override bool IsAlive => Alive;
    }

    private sealed class RespawnTrackingNpc : GameNPC
    {
        public bool Alive { get; set; }
        public bool RespawnStarted { get; private set; }

        public override bool IsAlive => Alive;

        public override void StartRespawn()
        {
            RespawnStarted = true;
        }
    }
}
