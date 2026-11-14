using System.Reflection;
using Blackthorn.GS;
using DOL.GS;
using DOL.GS.ServerProperties;

namespace DOL.AI.Brain
{
    public abstract class StandardMobState : FSMState
    {
        protected StandardMobBrain _brain = null;

        public StandardMobState(StandardMobBrain brain) : base()
        {
            _brain = brain;
        }

        //long thinkCount = 0;
        public override void Think() {

            /*
            if (this._brain?.Body != null && this._brain.Body.Realm == 0 && thinkCount % 5 == 0 && !_brain.Body.Flags.HasFlag(GameNPC.eFlags.PEACE))
            {
                foreach (GamePlayer player in _brain.Body.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                {
                    if (!player.HasPlayerKilledMob(_brain.Body.Name))
                    {
                        player.Out.SendSpellEffectAnimation(_brain.Body, _brain.Body, 11306, 0, false, 1);
                    }
                }
            }
            thinkCount += 1;*/
        }
        public override void Enter() { }
        public override void Exit() { }
    }

    public class StandardMobState_WAKING_UP : StandardMobState
    {
        public override eFSMStateType StateType => eFSMStateType.WAKING_UP;

        public StandardMobState_WAKING_UP(StandardMobBrain brain) : base(brain) { }

        public override void Enter()
        {
            GameNPC body = _brain.Body;

            if (body != null)
            {
                body.StopMoving();
                body.StopAttack();
                body.StopCurrentSpellcast();
                body.TargetObject = null;
            }

            base.Enter();
        }

        public override void Think()
        {
            _brain.FSM.SetCurrentState(eFSMStateType.IDLE);
        }
    }

    public class StandardMobState_IDLE : StandardMobState
    {
        public override eFSMStateType StateType => eFSMStateType.IDLE;

        public StandardMobState_IDLE(StandardMobBrain brain) : base(brain) { }

        public override void Enter()
        {
            GameNPC npc = _brain.Body;
            if (!npc.IsMovingOnPath)
                npc.StopMoving();

            if (npc.IsAtSpawn && npc.Heading != npc.SpawnHeading)
                npc.TurnTo(npc.SpawnHeading);

            base.Enter();
        }

        public override void Think()
        {
            if (_brain.CheckSpells(StandardMobBrain.eCheckSpellType.Defensive))
                return;

            GameNPC npc = _brain.Body;

            if (_brain.IsDefendingTown)
                _brain.FSM.SetCurrentState(eFSMStateType.TOWN_DEFENSE);
            else if (_brain.IsAttackingTown)
                _brain.FSM.SetCurrentState(eFSMStateType.ATTACKING_TOWN);
            else if (npc.CanMoveOnPath)
                _brain.FSM.SetCurrentState(eFSMStateType.PATROLLING);
            else if (!npc.IsAtSpawn && npc is not InvisibleQuestStarterNPC) //[BT] Horrible but lazy
                _brain.FSM.SetCurrentState(eFSMStateType.RETURN_TO_SPAWN);
            else if (_brain.CheckProximityAggro())
                _brain.FSM.SetCurrentState(eFSMStateType.AGGRO);
            else if (npc.CanRoam)
                _brain.FSM.SetCurrentState(eFSMStateType.ROAMING);

            base.Think();
        }
    }

    public class StandardMobState_AGGRO : StandardMobState
    {
        private const int LEAVE_WHEN_OUT_OF_COMBAT_FOR = 25000;
        private long _aggroEndTime; // Used to prevent leaving on the first think tick, due to `InCombatInLast` returning false.
        private long? _callForHelpAt;

        public override eFSMStateType StateType => eFSMStateType.AGGRO;

        public StandardMobState_AGGRO(StandardMobBrain brain) : base(brain) { }

        public override void Enter()
        {
            _brain.Body.Flags &= ~GameNPC.eFlags.STEALTH;
            _aggroEndTime = GameLoop.GameLoopTime + LEAVE_WHEN_OUT_OF_COMBAT_FOR;
            _callForHelpAt = null;
            _brain.OnAggroStateEntered();

            if (_brain.RaidEncounter is { Active: false } raidEncounter && raidEncounter.Owner == _brain && raidEncounter.Snapshot(_brain.Body, _brain))
                _brain.Body.Health = _brain.Body.MaxHealth;

            base.Enter();
        }

        public override void Exit()
        {
            if (_brain.RaidEncounter?.Owner == _brain)
                _brain.RaidEncounter.Clear();

            _brain.ClearAggroList();

            if (_brain.Body.attackComponent.AttackState)
                _brain.Body.StopAttack();

            // Don't stealth NPCs on death to prevent their corpse from immediately disappearing.
            if (_brain.Body.WasStealthed && _brain.Body.IsAlive)
                _brain.Body.Flags |= GameNPC.eFlags.STEALTH;

            _brain.Body.TargetObject = null;
            base.Exit();
        }

        public override void Think()
        {
            if (_brain.Body.IsCrowdControlled || EffectListService.GetEffectOnTarget(_brain.Body, eEffect.MovementSpeedDebuff)?.SpellHandler.Spell.Value == 99)
                _aggroEndTime = GameLoop.GameLoopTime + LEAVE_WHEN_OUT_OF_COMBAT_FOR;
            else if (!_brain.Body.InCombatInLast(LEAVE_WHEN_OUT_OF_COMBAT_FOR) && GameServiceUtils.ShouldTick(_aggroEndTime))
            {
                _brain.FSM.SetCurrentState(eFSMStateType.IDLE);
                return;
            }

            _brain.AttackMostWanted();
            _brain.TryCallForHelp(ref _callForHelpAt);

            if (!_brain.HasAggro)
            {
                if (_brain.IsAttackingTown)
                    _brain.FSM.SetCurrentState(eFSMStateType.ATTACKING_TOWN);
                else if (_brain.IsDefendingTown)
                    _brain.FSM.SetCurrentState(eFSMStateType.TOWN_DEFENSE);
                else
                    _brain.FSM.SetCurrentState(eFSMStateType.IDLE);

                return;
            }

            // this was added in 1.88 : https://camelotherald.fandom.com/wiki/Patch_Notes:_Version_1.88
            // Stop hunting a player entering stealth. AttackState can already be false when a mob is
            // kiting its target, so checking it here leaves the mob in AGGRO and following the player.
            GamePlayer stealthedTarget = _brain.Body.TargetObject as GamePlayer;
            if (stealthedTarget == null && _brain.Body.FollowTarget is GamePlayer followedPlayer)
                stealthedTarget = followedPlayer;

            if (stealthedTarget?.IsStealthed == true)
            {
                _brain.FSM.SetCurrentState(eFSMStateType.IDLE);
                return;
            }

            base.Think();
        }
    }

    public class StandardMobState_ROAMING : StandardMobState
    {
        private long _nextRoamingTick;
        private bool _nextRoamingTickSet;
        protected virtual short Speed => NpcMovementComponent.DEFAULT_WALK_SPEED;
        protected virtual int MinCooldown => Properties.GAMENPC_ROAM_COOLDOWN_MIN;
        protected virtual int MaxCooldown => Properties.GAMENPC_ROAM_COOLDOWN_MAX;
        public override eFSMStateType StateType => eFSMStateType.ROAMING;

        public StandardMobState_ROAMING(StandardMobBrain brain) : base(brain) { }

        public override void Enter()
        {
            // Ensure NPCs don't start roaming immediately.
            _nextRoamingTickSet = false;
        }

        public override void Think()
        {
            if (_brain.CheckProximityAggro())
            {
                _brain.FSM.SetCurrentState(eFSMStateType.AGGRO);
                return;
            }

            if (!_brain.Body.IsCasting && !_brain.Body.IsMoving && !_brain.Body.movementComponent.HasActiveResetHeadingTimer)
            {
                if (!_nextRoamingTickSet)
                {
                    _nextRoamingTickSet = true;
                    _nextRoamingTick = GameLoop.GameLoopTime + Util.Random(MinCooldown, MaxCooldown) * 1000;
                }

                if (GameServiceUtils.ShouldTick(_nextRoamingTick))
                {
                    // We're not updating `_nextRoamingTick` here because we want it to be set after the NPC stopped moving.
                    _nextRoamingTickSet = false;
                    _brain.Body.Roam(Speed);
                    _brain.Body.FireAmbientSentence(GameNPC.eAmbientTrigger.roaming, _brain.Body);
                }
            }

            _brain.CheckSpells(StandardMobBrain.eCheckSpellType.Defensive);
            base.Think();
        }
    }

    public class StandardMobState_RETURN_TO_SPAWN : StandardMobState
    {
        protected virtual short Speed => NpcMovementComponent.DEFAULT_WALK_SPEED;
        public override eFSMStateType StateType => eFSMStateType.RETURN_TO_SPAWN;

        public StandardMobState_RETURN_TO_SPAWN(StandardMobBrain brain) : base(brain) { }

        public override void Enter()
        {
            _brain.Body.ReturnToSpawnPoint(Speed);
            base.Enter();
        }

        public override void Think()
        {
            if (_brain.Body.IsAtSpawn)
            {
                _brain.FSM.SetCurrentState(eFSMStateType.IDLE);
                _brain.Body.TurnTo(_brain.Body.SpawnHeading);
            }
            else if (!_brain.Body.IsMoving)
                _brain.Body.ReturnToSpawnPoint(Speed);

            base.Think();
        }
    }

    public class StandardMobState_PATROLLING : StandardMobState
    {
        public override eFSMStateType StateType => eFSMStateType.PATROLLING;

        public StandardMobState_PATROLLING(StandardMobBrain brain) : base(brain) { }

        public override void Enter()
        {
            if (!_brain.Body.IsMovingOnPath)
                _brain.Body.MoveOnPath(_brain.Body.MaxSpeed);
            base.Enter();
        }

        public override void Exit()
        {
            _brain.Body.StopMovingOnPath();
            base.Exit();
        }

        public override void Think()
        {
            // While NPCs will resume their path after casting a spell or losing aggro, they will do it by moving to the previous node.
            // Need to find a better way to do this, for example by saving the current position and resuming from there.

            if (_brain.CheckSpells(StandardMobBrain.eCheckSpellType.Defensive))
                return;

            if (_brain.CheckProximityAggro())
            {
                _brain.FSM.SetCurrentState(eFSMStateType.AGGRO);
                return;
            }

            if (!_brain.Body.IsMovingOnPath)
            {
                _brain.FSM.SetCurrentState(eFSMStateType.IDLE);
                return;
            }

            base.Think();
        }
    }

    public class StandardMobState_ATTACKING_TOWN : StandardMobState
    {
        protected virtual short Speed => NpcMovementComponent.DEFAULT_WALK_SPEED;
        public override eFSMStateType StateType => eFSMStateType.ATTACKING_TOWN;

        public StandardMobState_ATTACKING_TOWN(StandardMobBrain brain) : base(brain) { }

        public override void Enter()
        {
            _brain.ClearAggroList();
            _brain.Body.StopMovingOnPath();
            base.Enter();
        }

        public override void Think()
        {
            TownInvasionAssignment invasion = _brain.TownInvasion;

            if (invasion == null || !invasion.IsActive)
            {
                _brain.ClearTownInvasion(true);
                _brain.FSM.SetCurrentState(eFSMStateType.RETURN_TO_SPAWN);
                return;
            }

            if (_brain.CheckTownInvasionAggro())
            {
                _brain.FSM.SetCurrentState(eFSMStateType.AGGRO);
                return;
            }

            NPCArea_TownInfluence town = invasion.Town;

            if (town == null || town.ObjectState is not GameObject.eObjectState.Active)
            {
                _brain.ClearTownInvasion(true);
                _brain.FSM.SetCurrentState(eFSMStateType.RETURN_TO_SPAWN);
                return;
            }

            if (_brain.Body.IsCasting || _brain.Body.IsMoving)
            {
                base.Think();
                return;
            }

            if (!_brain.Body.IsWithinRadius(town, invasion.AttackRadius))
            {
                _brain.Body.PathTo(new Point3D(town.X, town.Y, town.Z), _brain.Body.MaxSpeed);
                base.Think();
                return;
            }

            if (GameServiceUtils.ShouldTick(invasion.NextRoamTick))
            {
                invasion.NextRoamTick = GameLoop.GameLoopTime + Util.Random(4, 10) * 1000;
                int radius = Util.Random(100, invasion.RoamRadius);
                double angle = Util.RandomDouble() * System.Math.PI * 2;
                int targetX = town.X + (int) (radius * System.Math.Cos(angle));
                int targetY = town.Y + (int) (radius * System.Math.Sin(angle));
                _brain.Body.PathTo(new Point3D(targetX, targetY, town.Z), Speed);
            }

            base.Think();
        }
    }

    public class StandardMobState_TOWN_DEFENSE : StandardMobState
    {
        protected virtual short Speed => NpcMovementComponent.DEFAULT_WALK_SPEED;
        public override eFSMStateType StateType => eFSMStateType.TOWN_DEFENSE;

        public StandardMobState_TOWN_DEFENSE(StandardMobBrain brain) : base(brain) { }

        public override void Enter()
        {
            _brain.Body.StopMovingOnPath();
            base.Enter();
        }

        public override void Think()
        {
            TownDefenseAssignment defense = _brain.TownDefense;

            if (defense == null || !defense.IsActive)
            {
                _brain.ClearTownDefense(true);
                _brain.FSM.SetCurrentState(eFSMStateType.IDLE);
                return;
            }

            NPCArea_TownInfluence town = defense.Town;

            if (town == null || town.ObjectState is not GameObject.eObjectState.Active)
            {
                _brain.ClearTownDefense(true);
                _brain.FSM.SetCurrentState(eFSMStateType.IDLE);
                return;
            }

            if (_brain.HasAggro)
            {
                _brain.FSM.SetCurrentState(eFSMStateType.AGGRO);
                return;
            }

            if (_brain.CheckTownDefenseAggro())
            {
                _brain.FSM.SetCurrentState(eFSMStateType.AGGRO);
                return;
            }

            if (!_brain.Body.IsWithinRadius(town, defense.DefenseRadius) && !_brain.Body.IsMoving)
                _brain.Body.PathTo(new Point3D(town.X, town.Y, town.Z), Speed);

            base.Think();
        }
    }
}
