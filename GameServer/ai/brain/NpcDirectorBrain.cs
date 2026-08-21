using Blackthorn.GS.NpcDirector;
using DOL.GS;

namespace DOL.AI.Brain;

public sealed class NpcDirectorBrain : StandardMobBrain
{
    private NpcDirectorDefinition _definition;
    private NpcDirectorRuntime _runtime;
    public string DefinitionId => _definition.Id;

    public NpcDirectorBrain(NpcDirectorDefinition definition)
    {
        _definition = definition;
        AggroLevel = definition.Passive ? 0 : AggroLevel;
        ThinkInterval = definition.ThinkInterval;
    }

    public override GameNPC Body
    {
        get => base.Body;
        set
        {
            base.Body = value;
            if (value != null)
                _runtime = new NpcDirectorRuntime(_definition, value, this);
        }
    }

    public void Reload(NpcDirectorDefinition definition)
    {
        _definition = definition;
        ThinkInterval = definition.ThinkInterval;
        if (definition.Passive)
            AggroLevel = 0;
        _runtime?.Reload(definition);
    }

    public void HandleInteract(GamePlayer player) => _runtime?.OnInteract(player);
    public void HandleWhisper(GamePlayer player, string phrase) => _runtime?.OnWhisper(player, phrase);
    public bool HandleReceiveItem(GamePlayer player, string itemId) => _runtime?.OnReceiveItem(player, itemId) == true;
    public void HandleReset() => _runtime?.OnReset();
    public void HandleDeath() => _runtime?.OnDeath();

    public override void Think()
    {
        _runtime?.Tick();
        base.Think();
    }
}
