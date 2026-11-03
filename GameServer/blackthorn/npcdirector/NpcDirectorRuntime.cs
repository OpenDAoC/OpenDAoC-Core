using System;
using System.Collections.Generic;
using DOL.AI.Brain;
using DOL.GS;
using DOL.GS.PacketHandler;
using DOL.GS.Movement;
using DOL.Logging;

namespace Blackthorn.GS.NpcDirector;

public sealed class NpcDirectorRuntime : IDisposable
{
    private static readonly Logger Log = LoggerManager.Create(typeof(NpcDirectorRuntime));
    internal DirectorExecutionGate Gate { get; }
    private NpcDirectorDefinition _definition;
    private readonly GameNPC _body;
    private readonly StandardMobBrain _brain;
    private readonly bool _questScoped;
    private readonly Func<NpcDirectorEventDefinition, bool> _eventFilter;
    private readonly Dictionary<string, string> _state = new(StringComparer.OrdinalIgnoreCase);
    // Encounter state must not become the owner of a player or NPC. Active world
    // objects are already rooted by their normal world/brain structures, while an
    // object that leaves the world should be collectible immediately.
    private readonly Dictionary<string, WeakReference<GameLiving>> _entities = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _timers = new(StringComparer.OrdinalIgnoreCase);
    private long[] _nextCueTicks;
    private bool[] _completedCombatCues;
    private long _nextScheduledTick = long.MaxValue;
    private bool _disposed;
    public long NextScheduledTick => _nextScheduledTick;
    private readonly List<ScheduledAction> _scheduled = new();
    private readonly List<GameNPC> _summons = new();
    private readonly List<string> _pendingQuestStarts = new();
    private bool _spawned;
    private bool _wasInCombat;
    internal bool HasLiveEncounter
    {
        get
        {
            if (_questEncounterActive && _body?.ObjectState == GameObject.eObjectState.Active && _body.IsAlive)
                return true;
            for (int i = 0; i < _summons.Count; i++)
                if (_summons[i]?.ObjectState == GameObject.eObjectState.Active)
                    return true;
            return false;
        }
    }
    private bool _questEncounterActive;
    private eRealm _originalQuestEncounterRealm;
    private bool _originalQuestEncounterPlayerAttackable;
    private bool _resetAtTether;

    internal bool NeedsTetherMonitor => _resetAtTether && _body?.ObjectState == GameObject.eObjectState.Active &&
        _body.IsAlive && (_brain.HasAggro || _body.TargetObject != null);

    internal int EncounterTickInterval => Math.Max(500, _definition.ThinkInterval);

    public NpcDirectorRuntime(
        NpcDirectorDefinition definition,
        GameNPC body,
        StandardMobBrain brain,
        bool questScoped = false,
        Func<NpcDirectorEventDefinition, bool> eventFilter = null)
    {
        _definition = definition;
        _questScoped = questScoped;
        _eventFilter = eventFilter;
        Gate = body == null ? new DirectorExecutionGate() : DirectorExecutionGate.For(body);
        _nextCueTicks = new long[definition.Cues.Count];
        _completedCombatCues = new bool[definition.Cues.Count];
        _body = body;
        _brain = brain;
        foreach (KeyValuePair<string, string> entry in definition.InitialState)
            _state[entry.Key] = entry.Value;
    }

    public void Reload(NpcDirectorDefinition definition)
    {
        using var ownership = Gate.Enter();
        DespawnSummons();
        ResetCombatState();
        _definition = definition;
        _nextCueTicks = new long[definition.Cues.Count];
        _completedCombatCues = new bool[definition.Cues.Count];
        Dispatch(NpcDirectorEventType.Reload, null);
    }

    public void Tick()
    {
        using var ownership = Gate.Enter();
        if (_disposed) return;
        if (_resetAtTether && _body.IsAlive && _body.IsOutOfTetherRange &&
            (_brain.HasAggro || _body.TargetObject != null))
        {
            ResetAtTether();
            return;
        }

        long now = GameLoop.GameLoopTime;
        if (!_spawned)
        {
            _spawned = true;
            Dispatch(NpcDirectorEventType.Spawn, null);
        }

        bool inCombat = _brain.HasAggro || _body.TargetObject != null;
        if (inCombat && !_wasInCombat)
            Dispatch(NpcDirectorEventType.Aggro, null);
        else if (!inCombat && _wasInCombat)
        {
            Dispatch(NpcDirectorEventType.CombatEnd, null);
            ResetCombatState();
        }
        _wasInCombat = inCombat;

        ExecuteScheduled(now);
        IReadOnlyList<NpcDirectorCueDefinition> cues = _definition.Cues;
        for (int i = 0; i < cues.Count; i++)
        {
            NpcDirectorCueDefinition cue = cues[i];
            if (cue.OncePerCombat && _completedCombatCues[i])
                continue;
            if (now < _nextCueTicks[i])
                continue;
            if (!EvaluateAll(cue.Conditions, null))
                continue;

            Execute(cue.Actions, null);
            if (cue.OncePerCombat)
                _completedCombatCues[i] = true;
            if (cue.MaximumIntervalMs > 0)
                _nextCueTicks[i] = now + Util.Random(cue.MinimumIntervalMs, cue.MaximumIntervalMs);
            else
                _nextCueTicks[i] = now + _definition.ThinkInterval;
        }
    }

    public bool OnInteract(GamePlayer player)
    {
        using var ownership = Gate.Enter();
        return Dispatch(NpcDirectorEventType.Interact, player);
    }

    public IReadOnlyList<string> OnWhisper(GamePlayer player, string phrase)
    {
        using var ownership = Gate.Enter();
        _pendingQuestStarts.Clear();
        Dispatch(NpcDirectorEventType.Whisper, player, phrase);
        if (_pendingQuestStarts.Count == 0) return Array.Empty<string>();
        return new List<string>(_pendingQuestStarts);
    }

    public void OnReset()
    {
        using var ownership = Gate.Enter();
        Dispatch(NpcDirectorEventType.Reset, null);
        DespawnSummons();
        ResetCombatState();
    }

    public void OnDeath(GamePlayer player = null)
    {
        using var ownership = Gate.Enter();
        // Death handlers are allowed to create the next encounter (for example, a
        // guardian that rises when the named target falls). Do not clean the summon
        // list after dispatching the event: that would immediately remove anything
        // the death handler just spawned. Existing summons can still be cleaned up
        // explicitly with <despawn-summons /> and all summons are removed by Dispose().
        Dispatch(NpcDirectorEventType.Death, player);
        _resetAtTether = false;
        RestoreQuestEncounter();
    }

    public bool OnReceiveItem(GamePlayer player, string itemId)
    {
        using var ownership = Gate.Enter();
        return Dispatch(NpcDirectorEventType.ReceiveItem, player, itemId);
    }

    private bool Dispatch(NpcDirectorEventType type, GamePlayer eventPlayer, string key = null)
    {
        if (_disposed) return false;
        bool handled = false;
        IReadOnlyList<NpcDirectorEventDefinition> events = _definition.EventIndex.Get(type, key);
        for (int i = 0; i < events.Count; i++)
        {
            NpcDirectorEventDefinition evt = events[i];
            if (_eventFilter != null && !_eventFilter(evt)) continue;
            if (!EvaluateAll(evt.Conditions, eventPlayer)) continue;
            handled = true;
            Execute(evt.Actions, eventPlayer);
        }
        return handled;
    }

    private bool EvaluateAll(IReadOnlyList<NpcDirectorConditionDefinition> conditions, GamePlayer eventPlayer)
    {
        for (int i = 0; i < conditions.Count; i++)
        {
            NpcDirectorConditionDefinition condition = conditions[i];
            bool result = condition.Type switch
            {
                NpcDirectorConditionType.InCombat => _brain.HasAggro || _body.TargetObject != null,
                NpcDirectorConditionType.NotInCombat => !_brain.HasAggro && _body.TargetObject == null,
                NpcDirectorConditionType.HealthAtOrBelow => _body.HealthPercent <= condition.Number,
                NpcDirectorConditionType.HealthAbove => _body.HealthPercent > condition.Number,
                NpcDirectorConditionType.HasTarget => _body.TargetObject != null,
                NpcDirectorConditionType.StateIs => _state.TryGetValue(condition.Name, out string stateValue) && string.Equals(stateValue, condition.Value, StringComparison.OrdinalIgnoreCase),
                NpcDirectorConditionType.ChallengerIsEventPlayer => eventPlayer != null && ResolveEntity("challenger", eventPlayer) == eventPlayer,
                NpcDirectorConditionType.EventPlayerWithin => eventPlayer != null && eventPlayer.IsWithinRadius(_body, condition.Number),
                NpcDirectorConditionType.DbPathExists => MovementMgr.HasUsablePath(condition.Value),
                NpcDirectorConditionType.TimerRunning => _timers.TryGetValue(condition.Name, out long timerEnd) && timerEnd > GameLoop.GameLoopTime,
                NpcDirectorConditionType.TimerElapsed => _timers.TryGetValue(condition.Name, out long elapsedEnd) && elapsedEnd <= GameLoop.GameLoopTime,
                _ => false
            };
            if (!result)
                return false;
        }
        return true;
    }

    private void Execute(IReadOnlyList<NpcDirectorActionDefinition> actions, GamePlayer eventPlayer)
    {
        for (int i = 0; i < actions.Count; i++)
        {
            NpcDirectorActionDefinition action = actions[i];
            if (action.DelayMs > 0)
            {
                long due = GameLoop.GameLoopTime + action.DelayMs;
                _scheduled.Add(new ScheduledAction(due, action,
                    eventPlayer == null ? null : new WeakReference<GamePlayer>(eventPlayer)));
                _nextScheduledTick = Math.Min(_nextScheduledTick, due);
                continue;
            }
            ExecuteNow(action, eventPlayer);
        }
    }

    public void ExecuteScheduled(long now)
    {
        using var ownership = Gate.Enter();
        if (_disposed || now < _nextScheduledTick) return;
        _nextScheduledTick = long.MaxValue;
        for (int i = _scheduled.Count - 1; i >= 0; i--)
        {
            if (i >= _scheduled.Count) continue; // An action can reset the encounter.
            ScheduledAction scheduled = _scheduled[i];
            if (scheduled.DueTick > now)
            {
                _nextScheduledTick = Math.Min(_nextScheduledTick, scheduled.DueTick);
                continue;
            }
            _scheduled.RemoveAt(i);
            GamePlayer eventPlayer = null;
            scheduled.EventPlayer?.TryGetTarget(out eventPlayer);
            ExecuteNow(scheduled.Action, eventPlayer);
        }
    }

    private void ExecuteNow(NpcDirectorActionDefinition action, GamePlayer eventPlayer)
    {
        GameLiving target = ResolveEntity(action.Target, eventPlayer);
        switch (action.Type)
        {
            case NpcDirectorActionType.RememberTarget:
                if (_body.TargetObject is GameLiving marked)
                    _entities[action.Target] = new WeakReference<GameLiving>(marked);
                else _entities.Remove(action.Target);
                break;
            case NpcDirectorActionType.AreaDamage:
                if (!_body.IsAlive || _body.ObjectState != GameObject.eObjectState.Active || target == null
                    || target.CurrentRegion != _body.CurrentRegion) break;
                ushort.TryParse(action.Value, out ushort impactEffect);
                if (impactEffect > 0) PlayEffect(target, impactEffect, WorldMgr.VISIBILITY_DISTANCE);
                foreach (GamePlayer victim in target.GetPlayersInRadius((ushort)action.Number))
                {
                    if (!victim.IsAlive || victim.ObjectState != GameObject.eObjectState.Active
                        || (action.InnerRadius > 0 && victim.IsWithinRadius(target, action.InnerRadius))
                        || !GameServer.ServerRules.IsAllowedToAttack(_body, victim, true)) continue;
                    if (impactEffect > 0 && victim != target)
                        victim.Out.SendSpellEffectAnimation(_body, victim, impactEffect, 0, false, 1);
                    victim.TakeDamage(_body, eDamageType.Body, Math.Max(1, (int)((long)victim.MaxHealth * action.SecondaryNumber / 100)), 0);
                }
                break;
            case NpcDirectorActionType.Say:
                _body.Say(Render(action.Text, eventPlayer, target));
                break;
            case NpcDirectorActionType.SayToPlayer:
                if (target is GamePlayer player)
                    _body.SayTo(player, Render(action.Text, eventPlayer, target));
                break;
            case NpcDirectorActionType.SayRandomToPlayer:
                if (target is GamePlayer randomPlayer && action.TextOptions.Count > 0)
                {
                    string selected = action.TextOptions[Util.Random(action.TextOptions.Count - 1)];
                    _body.SayTo(randomPlayer, Render(selected, eventPlayer, target));
                }
                break;
            case NpcDirectorActionType.Broadcast:
                Message.MessageToArea(_body, Render(action.Text, eventPlayer, target), eChatType.CT_Broadcast, eChatLoc.CL_SystemWindow, (ushort)action.Number);
                break;
            case NpcDirectorActionType.SetState:
                _state[action.Target] = action.Value;
                break;
            case NpcDirectorActionType.ClearState:
                _state.Remove(action.Target);
                _entities.Remove(action.Target);
                break;
            case NpcDirectorActionType.RememberEventPlayer:
                if (eventPlayer != null)
                    _entities[action.Target] = new WeakReference<GameLiving>(eventPlayer);
                break;
            case NpcDirectorActionType.StartAttack:
                if (target != null && target.IsAlive)
                {
                    _brain.AddToAggroList(target, 100);
                    _resetAtTether = action.ResetAtTether;
                    PrepareQuestEncounter(target);
                    _body.TargetObject = target;
                    _body.attackComponent.RequestStartAttack(target);
                }
                break;
            case NpcDirectorActionType.StopAttack:
                _body.StopAttack();
                break;
            case NpcDirectorActionType.Cast:
                if (target != null)
                {
                    int spellId = 0;
                    if (!int.TryParse(action.Value, out spellId) && Blackthorn.GS.SpellDirector.SpellDirectorRegistry.TryGet(action.Value, out Blackthorn.GS.SpellDirector.SpellDirectorDefinition authored))
                        spellId = authored.Id;
                    Spell spell = SkillBase.GetSpellByID(spellId);
                    if (spell != null)
                    {
                        GameObject previous = _body.TargetObject;
                        _body.TargetObject = target;
                        _body.CastSpell(spell, SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells), false);
                        _body.TargetObject = previous;
                    }
                }
                break;
            case NpcDirectorActionType.StartTimer:
                _timers[action.Target] = GameLoop.GameLoopTime + action.Number;
                break;
            case NpcDirectorActionType.CancelTimer:
                _timers.Remove(action.Target);
                break;
            case NpcDirectorActionType.FollowDbPath:
                PathPoint path = MovementMgr.LoadPath(action.Value);
                if (path != null)
                {
                    _body.PathID = action.Value;
                    _body.CurrentPathPoint = path;
                    _body.MoveOnPath(action.Number > 0 ? (short)action.Number : path.MaxSpeed);
                }
                break;
            case NpcDirectorActionType.ReturnToSpawn:
                _body.ReturnToSpawnPoint(action.Number > 0 ? (short)action.Number : _body.MaxSpeed);
                break;
            case NpcDirectorActionType.RestoreHealth:
                _body.Health = Math.Min(_body.MaxHealth, _body.MaxHealth * action.Number / 100);
                break;
            case NpcDirectorActionType.Emote:
                if ((action.DelayMs == 0 || _body.IsAlive) && Enum.TryParse(action.Value, true, out eEmote emote))
                    _body.Emote(emote);
                break;
            case NpcDirectorActionType.AddThreat:
                if (target != null && target.IsAlive)
                    _brain.AddToAggroList(target, action.Number);
                break;
            case NpcDirectorActionType.ClearThreat:
                _brain.ClearAggroList();
                break;
            case NpcDirectorActionType.TurnTo:
                if (target != null)
                    _body.TurnTo(target, action.Number);
                break;
            case NpcDirectorActionType.FollowTarget:
                if (target != null && target.IsAlive)
                    _body.Follow(target, action.Number, action.SecondaryNumber);
                break;
            case NpcDirectorActionType.StopFollowing:
                _body.StopFollowing();
                break;
            case NpcDirectorActionType.SetModel:
                _body.Model = (ushort)action.Number;
                break;
            case NpcDirectorActionType.SetSize:
                _body.Size = (byte)action.Number;
                break;
            case NpcDirectorActionType.SwitchWeapon:
                if (Enum.TryParse(action.Value, true, out eActiveWeaponSlot weaponSlot))
                    _body.SwitchWeapon(weaponSlot);
                break;
            case NpcDirectorActionType.PlayEffect:
                if (target != null && target.CurrentRegion == _body.CurrentRegion
                    && (action.DelayMs == 0 || _body.IsAlive) && ushort.TryParse(action.Value, out ushort effectId))
                    PlayEffect(target, effectId, action.Number);
                break;
            case NpcDirectorActionType.SpawnNpcTemplate:
                SpawnNpcTemplate(action, target);
                break;
            case NpcDirectorActionType.SpawnNpcDirector:
                SpawnNpcDirector(action, target);
                break;
            case NpcDirectorActionType.DespawnSummons:
                DespawnSummons();
                break;
            case NpcDirectorActionType.ResetEncounter:
                OnReset();
                _body.StopAttack();
                _body.ReturnToSpawnPoint(_body.MaxSpeed);
                _body.Health = _body.MaxHealth;
                _resetAtTether = false;
                break;
            case NpcDirectorActionType.StartQuest:
                if (!_questScoped || eventPlayer == null || string.IsNullOrWhiteSpace(action.Value))
                {
                    Log.Warn($"NPC Director '{_definition.Id}' ignored a quest start without a quest-scoped event player or quest ID.");
                    break;
                }
                _pendingQuestStarts.Add(action.Value);
                break;
        }
    }

    private void PlayEffect(GameLiving target, ushort effectId, int radius)
    {
        // Anchor visibility to the effect recipient: marked players can move away from the boss.
        foreach (GamePlayer viewer in target.GetPlayersInRadius((ushort)radius))
            viewer.Out.SendSpellEffectAnimation(_body, target, effectId, 0, false, 1);
    }

    private GameLiving ResolveEntity(string selector, GamePlayer eventPlayer)
    {
        if (string.IsNullOrWhiteSpace(selector) || selector.Equals("current-target", StringComparison.OrdinalIgnoreCase))
            return _body.TargetObject as GameLiving;
        if (selector.Equals("self", StringComparison.OrdinalIgnoreCase)) return _body;
        if (selector.Equals("event-player", StringComparison.OrdinalIgnoreCase)) return eventPlayer;
        if (selector.StartsWith("director:", StringComparison.OrdinalIgnoreCase))
        {
            string definitionId = selector["director:".Length..];
            foreach (GameNPC nearby in _body.GetNPCsInRadius(1000))
            {
                if (nearby.Brain is NpcDirectorBrain director &&
                    string.Equals(director.DefinitionId, definitionId, StringComparison.OrdinalIgnoreCase) &&
                    nearby.IsAlive)
                    return nearby;
            }
            return null;
        }
        if (!_entities.TryGetValue(selector, out WeakReference<GameLiving> entityReference) ||
            !entityReference.TryGetTarget(out GameLiving entity) ||
            entity.ObjectState != GameObject.eObjectState.Active)
        {
            _entities.Remove(selector);
            return null;
        }

        return entity;
    }

    private void SpawnNpcTemplate(NpcDirectorActionDefinition action, GameLiving target)
    {
        if (!int.TryParse(action.Value, out int templateId))
            return;

        NpcTemplate template = NpcTemplateMgr.GetTemplate(templateId);
        if (template == null)
            return;

        for (int i = 0; i < action.Number; i++)
        {
            GameNPC summon = new DirectorSpawnNpc();
            summon.LoadTemplate(template);
            summon.RespawnInterval = -1;
            summon.CurrentRegion = _body.CurrentRegion;
            summon.X = _body.X + Util.Random(-action.SecondaryNumber, action.SecondaryNumber);
            summon.Y = _body.Y + Util.Random(-action.SecondaryNumber, action.SecondaryNumber);
            summon.Z = _body.Z;
            summon.Heading = _body.Heading;
            if (_body.CurrentRegion is TimeTrialInstance)
            {
                summon.Level = _body.Level;
                summon.Health = summon.MaxHealth;
            }
            if (!summon.AddToWorld())
                continue;

            _summons.Add(summon);
            ArmSummonAgainstTarget(summon, target);
        }
    }

    private void SpawnNpcDirector(NpcDirectorActionDefinition action, GameLiving target)
    {
        Region region = action.Spawn == null ? _body.CurrentRegion : WorldMgr.GetRegion(action.Spawn.RegionId);
        if (region == null)
        {
            Log.Warn($"NPC Director '{_definition.Id}' could not resolve summon region {(action.Spawn?.RegionId ?? _body.CurrentRegionID)}.");
            return;
        }

        for (int i = 0; i < action.Number; i++)
        {
            int x = action.Spawn?.X ?? _body.X + Util.Random(-action.SecondaryNumber, action.SecondaryNumber);
            int y = action.Spawn?.Y ?? _body.Y + Util.Random(-action.SecondaryNumber, action.SecondaryNumber);
            int z = action.Spawn?.Z ?? _body.Z;
            ushort heading = action.Spawn?.Heading ?? _body.Heading;
            if (!NpcDirectorRegistry.TrySpawnAt(action.Value, region, x, y, z, heading, out GameNPC summon))
            {
                Log.Warn($"NPC Director '{_definition.Id}' could not spawn summon '{action.Value}' in region {region.ID}.");
                continue;
            }

            summon.RespawnInterval = -1;
            if (_body.CurrentRegion is TimeTrialInstance)
            {
                summon.Level = _body.Level;
                summon.Health = summon.MaxHealth;
            }
            _summons.Add(summon);
            Log.Info($"NPC Director '{_definition.Id}' spawned summon '{action.Value}' in region {region.ID} at {summon.X},{summon.Y},{summon.Z}.");
            ArmSummonAgainstTarget(summon, target);
        }
    }

    private static void ArmSummonAgainstTarget(GameNPC summon, GameLiving target)
    {
        if (summon == null || target == null || !target.IsAlive || summon.Brain is not StandardMobBrain summonBrain)
            return;

        summonBrain.AddToAggroList(target, 100);
        // A summon target is explicit quest-authored intent. Player targets still
        // go through the normal encounter attackability override, but NPC targets
        // must not be rejected by the player/realm gate: this is how scripted
        // encounters such as Morgana attacking Lunaris are authored.
        if (target is not GamePlayer ||
            GameServer.ServerRules.IsAllowedToAttack(summon, target, true) ||
            NpcDirectorRegistry.IsPlayerAttackable(summon))
        {
            summon.TargetObject = target;
            summon.attackComponent.RequestStartAttack(target);
        }
    }

    private void PrepareQuestEncounter(GameLiving target)
    {
        if (!_questScoped || target is not GamePlayer || _questEncounterActive || _body == null || _body.Brain is NpcDirectorBrain)
            return;

        _originalQuestEncounterRealm = _body.Realm;
        _originalQuestEncounterPlayerAttackable = NpcDirectorRegistry.IsPlayerAttackable(_body);
        _body.Realm = eRealm.None;
        _body.TempProperties.SetProperty(NpcDirectorRegistry.PlayerAttackableProperty, true);
        _questEncounterActive = true;
    }

    private void ResetAtTether()
    {
        _body.MoveInRegion(_body.CurrentRegionID, _body.SpawnPoint.X, _body.SpawnPoint.Y, _body.SpawnPoint.Z, _body.SpawnHeading);
        _body.Health = _body.MaxHealth;

        foreach (ECSGameEffect effect in _body.effectListComponent.GetEffects())
        {
            if (effect.SpellHandler?.Spell.IsHarmful == true)
                effect.End();
        }

        _brain.ClearAggroList();
        _brain.FSM.SetCurrentState(eFSMStateType.IDLE);
        _resetAtTether = false;
        RestoreQuestEncounter();
    }

    private void DespawnSummons()
    {
        for (int i = _summons.Count - 1; i >= 0; i--)
        {
            GameNPC summon = _summons[i];
            if (summon?.ObjectState == GameObject.eObjectState.Active)
                summon.RemoveFromWorld();
        }
        _summons.Clear();
    }

    internal void DespawnOwnedSummons()
    {
        using var ownership = Gate.Enter();
        if (_disposed) return;
        DespawnSummons();
    }

    private string Render(string text, GamePlayer eventPlayer, GameLiving target)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        string rendered = text.Replace("{self.name}", _body.Name, StringComparison.OrdinalIgnoreCase);
        rendered = rendered.Replace("{player.name}", eventPlayer?.Name ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        rendered = rendered.Replace("{target.name}", target?.Name ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        if (_entities.TryGetValue("challenger", out WeakReference<GameLiving> challengerReference))
        {
            if (challengerReference.TryGetTarget(out GameLiving challenger))
                rendered = rendered.Replace("{challenger.name}", challenger.Name ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            else
                _entities.Remove("challenger");
        }
        return rendered;
    }

    private void ResetCombatState()
    {
        Array.Clear(_completedCombatCues);
        Array.Clear(_nextCueTicks);
        _scheduled.Clear();
        _nextScheduledTick = long.MaxValue;
        _timers.Clear();
    }

    public void Dispose()
    {
        using var ownership = Gate.Enter();
        if (_disposed) return;
        _disposed = true;
        ResetCombatState();
        DespawnSummons();
        RestoreQuestEncounter();
        _entities.Clear();
        _state.Clear();
    }

    private void RestoreQuestEncounter()
    {
        if (!_questEncounterActive || _body == null)
            return;

        _body.StopAttack();
        _body.TargetObject = null;
        _body.Realm = _originalQuestEncounterRealm;
        _body.TempProperties.SetProperty(
            NpcDirectorRegistry.PlayerAttackableProperty,
            _originalQuestEncounterPlayerAttackable ? true : null);
        _questEncounterActive = false;
    }

    private readonly record struct ScheduledAction(
        long DueTick,
        NpcDirectorActionDefinition Action,
        WeakReference<GamePlayer> EventPlayer);
}
