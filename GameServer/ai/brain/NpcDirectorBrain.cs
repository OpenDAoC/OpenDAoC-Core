using Blackthorn.GS.NpcDirector;
using DOL.GS;

namespace DOL.AI.Brain;

public sealed class NpcDirectorBrain : StandardMobBrain
{
    private readonly object _lifecycle = new();
    private volatile NpcDirectorDefinition _definition;
    private volatile NpcDirectorRuntime _runtime;
    public string DefinitionId => _definition.Id;

    public NpcDirectorBrain(NpcDirectorDefinition definition)
    {
        _definition = definition;
        AggroLevel = definition.Passive ? 0 : definition.AggroLevel;
        AggroRange = definition.AggroRange;
        ThinkInterval = definition.ThinkInterval;
    }

    public override GameNPC Body
    {
        get => base.Body;
        set
        {
            lock (_lifecycle)
            {
                if (_runtime != null) _runtime.Dispose();
                _runtime = null;
                base.Body = value;
                if (value != null)
                    _runtime = new NpcDirectorRuntime(_definition, value, this);
            }
        }
    }

    protected override bool HasSocialOrCallBaf => _definition.Social || base.HasSocialOrCallBaf;

    public void Reload(NpcDirectorDefinition definition)
    {
        lock (_lifecycle)
        {
            using var ownership = _runtime == null ? default : _runtime.Gate.Enter();
            _definition = definition;
            ThinkInterval = definition.ThinkInterval;
            AggroLevel = definition.Passive ? 0 : definition.AggroLevel;
            AggroRange = definition.AggroRange;
            if (_runtime != null) _runtime.Reload(definition);
        }
    }

    public void HandleInteract(GamePlayer player)
    {
        NpcDirectorRuntime runtime = _runtime;
        if (runtime != null) runtime.OnInteract(player);
    }
    public void HandleWhisper(GamePlayer player, string phrase)
    {
        NpcDirectorRuntime runtime = _runtime;
        if (runtime != null) runtime.OnWhisper(player, phrase);
    }
    public bool HandleReceiveItem(GamePlayer player, string itemId)
    {
        NpcDirectorRuntime runtime = _runtime;
        if (runtime == null) return false;
        return runtime.OnReceiveItem(player, itemId);
    }
    public void HandleReset()
    {
        NpcDirectorRuntime runtime = _runtime;
        if (runtime != null) runtime.OnReset();
    }
    public void HandleDeath()
    {
        NpcDirectorRuntime runtime = _runtime;
        if (runtime != null) runtime.OnDeath();
    }

    public override void Think()
    {
        GameNPC body = Body;
        if (body is TimeDependentSpawnNpc timeDependentSpawn && !body.InCombat)
            timeDependentSpawn.CheckVisibility();

        NpcDirectorRuntime runtime = _runtime;
        if (runtime != null) runtime.Tick();
        base.Think();
    }
}
