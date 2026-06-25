using DOL.Events;
using DOL.GS;
using DOL.GS.PlayerClass;
namespace DOL.AI.Brain
{
    public class ControlledMobState_WAKING_UP : StandardMobState_WAKING_UP
    {
        private bool _abilitiesChecked;

        public ControlledMobState_WAKING_UP(ControlledMobBrain brain) : base(brain)
        {
            StateType = eFSMStateType.WAKING_UP;
        }

        public override void Enter()
        {
            if (_abilitiesChecked)
                return;

            ControlledMobBrain brain = _brain as ControlledMobBrain;
            brain.Body.SortSpells();
            _abilitiesChecked = true;
        }

        public override void Think()
        {
            ControlledMobBrain brain = _brain as ControlledMobBrain;

            if (brain.AggressionState is eAggressionState.Aggressive)
                brain.FSM.SetCurrentState(eFSMStateType.AGGRO);
            else if (brain.AggressionState is eAggressionState.Defensive)
                brain.FSM.SetCurrentState(eFSMStateType.IDLE);
            else if (brain.AggressionState is eAggressionState.Passive)
                brain.FSM.SetCurrentState(eFSMStateType.PASSIVE);

            brain.Think();
        }
    }

    public class ControlledMobState_DEFENSIVE : StandardMobState_IDLE
    {
        public ControlledMobState_DEFENSIVE(ControlledMobBrain brain) : base(brain)
        {
            StateType = eFSMStateType.IDLE;
        }

        public override void Enter()
        {
            // Don't call base since it makes pets stop moving.
        }

        public override void Think()
        {
            ControlledMobBrain brain = _brain as ControlledMobBrain;
            brain.CheckNearbyMonstersForPetAggro();
            GamePlayer playerOwner = brain.GetPlayerOwner();

            if (playerOwner != null)
            {
                // See if the pet is too far away, if so release it!
                if (brain.IsMainPet && !brain.Body.IsWithinRadius(brain.Owner, ControlledMobBrain.MAX_OWNER_FOLLOW_DIST))
                    playerOwner.CommandNpcRelease(true);
            }

            // Handle state changes.
            if (brain.AggressionState is eAggressionState.Aggressive)
                brain.FSM.SetCurrentState(eFSMStateType.AGGRO);
            else if (brain.AggressionState is eAggressionState.Passive)
                brain.FSM.SetCurrentState(eFSMStateType.PASSIVE);

            // Handle pet movement.
            if (brain.WalkState is eWalkState.Follow && brain.Owner != null)
                brain.Follow(brain.Owner);

            // Cast defensive spells if applicable.
            brain.CheckSpells(StandardMobBrain.eCheckSpellType.Defensive);
            brain.CheckAbilities();
        }
    }

    public class ControlledMobState_AGGRO : StandardMobState_AGGRO
    {
        public ControlledMobState_AGGRO(ControlledMobBrain brain) : base(brain)
        {
            StateType = eFSMStateType.AGGRO;
        }

        public override void Exit()
        {
            _brain.ClearAggroList();

            if (_brain.Body.IsAttacking)
                _brain.Body.StopAttack();

            if (_brain.Body.IsCasting)
                _brain.Body.StopCurrentSpellcast();

            _brain.Body.TargetObject = null;
        }

        public override void Think()
        {
            ControlledMobBrain brain = _brain as ControlledMobBrain;
            brain.CheckNearbyMonstersForPetAggro();
            GamePlayer playerOwner = brain.GetPlayerOwner();

            if (playerOwner != null)
            {
                // See if the pet is too far away, if so release it!
                if (brain.IsMainPet && !brain.Body.IsWithinRadius(brain.Owner, ControlledMobBrain.MAX_OWNER_FOLLOW_DIST))
                    playerOwner.CommandNpcRelease(true);
            }

            // Return to passive if requested, unless confused.
            if (brain.AggressionState is eAggressionState.Passive && !brain.Body.IsConfused)
            {
                brain.FSM.SetCurrentState(eFSMStateType.PASSIVE);
                return;
            }

            if (brain.AggressionState is eAggressionState.Aggressive)
                brain.CheckProximityAggro();

            // this was added in 1.88 : https://camelotherald.fandom.com/wiki/Patch_Notes:_Version_1.88

            // Stop hunting a stealthed player only after they fully drop out of the owner's detection.
            // Check applies regardless of whether the pet is currently attacking or casting - a melee pet that
            // had its attack cancelled by NpcAttackAction is still in AGGRO state and will otherwise continue
            // to follow (and re-attempt to attack) the stealthed target on every subsequent Think tick.
            if (brain.Body.TargetObject is GamePlayer p && p.IsStealthed)
            {
                GamePlayer petOwner = brain.GetPlayerOwner();

                if (petOwner == null || (petOwner.CharacterClass.ID != (int)eCharacterClass.Hunter && !petOwner.CanDetect(p)))
                {
                    brain.OrderedAttackTarget = null;
                    brain.FSM.SetCurrentState(eFSMStateType.IDLE);
                }
            }

            bool hasTarget = brain.HasAggro || brain.OrderedAttackTarget != null;

            // Check for buffs, heals, etc, interrupting melee if not being interrupted.
            if (!hasTarget)
            {
                if (brain.CheckSpells(StandardMobBrain.eCheckSpellType.Defensive))
                    return;

                // Return to defensive if there's no valid target, unless confused.
                if (brain.AggressionState is not eAggressionState.Aggressive && !brain.Body.IsConfused)
                {
                    brain.FSM.SetCurrentState(eFSMStateType.IDLE);
                    return;
                }
            }

            brain.AttackMostWanted();
            brain.CheckAbilities();
        }
    }

    public class ControlledMobState_PASSIVE : StandardMobState
    {
        public ControlledMobState_PASSIVE(ControlledMobBrain brain) : base(brain)
        {
            StateType = eFSMStateType.PASSIVE;
        }

        public override void Enter()
        {
            if (_brain.Body.IsCasting)
                _brain.Body.StopCurrentSpellcast();

            base.Enter();
        }

        public override void Think()
        {
            ControlledMobBrain brain = _brain as ControlledMobBrain;
            brain.CheckNearbyMonstersForPetAggro();
            GamePlayer playerOwner = brain.GetPlayerOwner();

            if (playerOwner != null)
            {
                // See if the pet is too far away, if so release it!
                if (brain.IsMainPet && !brain.Body.IsWithinRadius(brain.Owner, ControlledMobBrain.MAX_OWNER_FOLLOW_DIST))
                    playerOwner.CommandNpcRelease(true);
            }

            // Handle state changes.
            if (brain.AggressionState is eAggressionState.Aggressive)
                brain.FSM.SetCurrentState(eFSMStateType.AGGRO);
            else if (brain.AggressionState is eAggressionState.Defensive)
                brain.FSM.SetCurrentState(eFSMStateType.IDLE);

            // Handle pet movement.
            if (brain.WalkState is eWalkState.Follow && brain.Owner != null)
                brain.Follow(brain.Owner);

            // Cast defensive spells if applicable.
            brain.CheckSpells(StandardMobBrain.eCheckSpellType.Defensive);
            brain.CheckAbilities();
        }
    }
}
