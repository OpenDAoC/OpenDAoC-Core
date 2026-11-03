using System;
using System.Runtime.CompilerServices;
using DOL.Database;
using DOL.GS;
using DOL.GS.PacketHandler.Client.v168;
using DOL.GS.Spells;

namespace Blackthorn.UnitTests;

[Collection("Server LoS")]
public sealed class ServerLosAdapterTests
{
    [Fact]
    public void NpcCheckWithoutClientCompletesSynchronouslyAndFailsClosedWithoutWorldGeometry()
    {
        var source = new TestObject { ObjectID = 1 };
        var target = new TestObject { ObjectID = 2 };
        var listener = new RecordingListener();

        Assert.True(LosCheckHandler.Request(source, target, listener));
        Assert.Equal(1, listener.Count);
        Assert.Equal(LosCheckResponse.False, listener.Response);
        Assert.Equal((ushort)2, listener.TargetId);
        Assert.Null(listener.Context);
    }

    [Fact]
    public void ForgedLegacyRepliesCannotChangeServerResultOrInvokeListenerAgain()
    {
        // The compatibility owner carries callback context; a network connection is unnecessary.
        var owner = (GamePlayer)RuntimeHelpers.GetUninitializedObject(typeof(GamePlayer));
        var handler = new LosCheckHandler(owner);
        var source = new TestObject { ObjectID = 1 };
        var target = new TestObject { ObjectID = 2 };
        var listener = new RecordingListener();

        Assert.True(handler.StartLosCheck(source, target, listener));
        handler.HandleLosResponse(1, 2, LosCheckResponse.True);
        handler.HandleLosResponse(1, 2, LosCheckResponse.Timeout);
        Assert.Equal(1, listener.Count);
        Assert.Equal(LosCheckResponse.False, listener.Response);
        Assert.Same(owner, listener.Context);

        Assert.True(handler.StartLosCheck(source, target, listener));
        Assert.Equal(2, listener.Count);
        Assert.Equal(LosCheckResponse.False, listener.Response);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    public void UnregisteredEndpointsDoNotInvokeListener(int sourceId, int targetId)
    {
        var listener = new RecordingListener();
        Assert.False(LosCheckHandler.Request(
            new TestObject { ObjectID = (ushort)sourceId },
            new TestObject { ObjectID = (ushort)targetId }, listener));
        Assert.Equal(0, listener.Count);
    }

    [Fact]
    public void NullArgumentsAreRejected()
    {
        var endpoint = new TestObject { ObjectID = 1 };
        var listener = new RecordingListener();
        Assert.Throws<ArgumentNullException>(() => LosCheckHandler.Request(null!, endpoint, listener));
        Assert.Throws<ArgumentNullException>(() => LosCheckHandler.Request(endpoint, null!, listener));
        Assert.Throws<ArgumentNullException>(() => LosCheckHandler.Request(endpoint, endpoint, null!));
    }

    [Fact]
    public void LegacyPacketBodyIsIgnoredWithoutReadingClientOrPayload()
    {
        // No reads are allowed: even a truncated legacy response must be harmless.
        new LegacyHandlerProbe().Receive();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ConeRequestPreservesExplicitLosPolicyDespiteSkippingInitialTargetCheck(bool checkLos)
    {
        var caster = new GameNPC();
        var component = new RequestPolicyProbe(caster);
        Spell spell = ConeSpell();
        Assert.False(spell.RequiresLosCheck());

        Assert.True(component.RequestCastSpell(spell, TestLine(), checkLos: checkLos));
        Assert.Equal(checkLos, component.ReceivedCheckLos);
    }

    [Fact]
    public void ConeDirectEffectUsesExplicitEndCheckAndDoesNotDamageBlockedTarget()
    {
        var caster = new GameNPC();
        var target = new GameNPC();
        var handler = new ConeDamageProbe(caster, ConeSpell());

        handler.OnDirectEffect(target);

        Assert.Equal(1, handler.EndChecks);
        Assert.Equal(LosCheckResponse.False, handler.LastResponse);
        Assert.Equal(0, handler.DamageCalls);
    }

    [Fact]
    public void ExplicitLosExemptionAllowsConeDirectEffectWithoutEndCheck()
    {
        var caster = new GameNPC();
        var target = new GameNPC();
        var handler = new ConeDamageProbe(caster, ConeSpell()) { CheckLos = false };

        handler.OnDirectEffect(target);

        Assert.Equal(0, handler.EndChecks);
        Assert.Equal(1, handler.DamageCalls);
    }

    private static Spell ConeSpell() => new(new DbSpell
    {
        Name = "Cone LoS regression",
        Type = nameof(eSpellType.DirectDamage),
        Target = "Cone",
        Range = 1500
    }, 50);

    private static SpellLine TestLine() => new("los-test", "LoS test", "los-test", false);

    private sealed class ConeDamageProbe : DirectDamageSpellHandler
    {
        public int EndChecks { get; private set; }
        public LosCheckResponse LastResponse { get; private set; }
        public int DamageCalls { get; private set; }
        public ConeDamageProbe(GameLiving caster, Spell spell) : base(caster, spell, TestLine()) { }
        protected override void DealDamage(GameLiving target) => DamageCalls++;
        public override void OnEndOfCastLosCheck(GameLiving target, LosCheckResponse response)
        {
            EndChecks++;
            LastResponse = response;
            base.OnEndOfCastLosCheck(target, response);
        }
    }

    private sealed class RequestPolicyProbe : CastingComponent
    {
        public bool ReceivedCheckLos { get; private set; }
        public RequestPolicyProbe(GameLiving owner) : base(owner) { }
        protected override bool RequestCastSpellInternal(Spell spell, SpellLine line,
            ISpellCastingAbilityHandler ability, GameLiving target, GamePlayer context, bool checkLos)
        {
            ReceivedCheckLos = checkLos;
            return true;
        }
    }

    private sealed class TestObject : GameObject
    {
        public override eGameObjectType GameObjectType => eGameObjectType.NPC;
    }

    private sealed class LegacyHandlerProbe : CheckLosResponseHandler
    {
        public void Receive() => HandlePacketInternal(null!, null!);
    }

    private sealed class RecordingListener : ILosCheckListener
    {
        public int Count { get; private set; }
        public GamePlayer? Context { get; private set; }
        public LosCheckResponse Response { get; private set; }
        public ushort TargetId { get; private set; }

        public void HandleLosCheckResponse(GamePlayer player, LosCheckResponse response, ushort targetId)
        {
            Count++;
            Context = player;
            Response = response;
            TargetId = targetId;
        }
    }
}
